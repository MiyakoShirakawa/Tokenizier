using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace Bridge.IstaManualAuth
{
    internal static class ReplyFileLoader
    {
        internal const long MaxPayloadBytes = 16 * 1024 * 1024;

        internal static string[] LoadCandidateTexts(string filePath)
        {
            if (String.IsNullOrWhiteSpace(filePath)) throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
            FileInfo info = new FileInfo(filePath);
            if (!info.Exists || info.Length == 0 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
            if (info.Length > MaxPayloadBytes)
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));

            string ext = Path.GetExtension(info.FullName);
            if (String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
                return LoadFromZip(info.FullName);

            byte[] bytes = File.ReadAllBytes(info.FullName);
            return new[] { DecodeUtf8Strict(bytes) };
        }

        private static string[] LoadFromZip(string zipPath)
        {
            List<string> results = new List<string>();
            using (ZipArchive archive = ZipFile.OpenRead(zipPath)) {
                long totalUncompressed = 0;
                foreach (ZipArchiveEntry entry in archive.Entries) {
                    if (String.IsNullOrEmpty(entry.Name)) continue;
                    if (entry.FullName.Contains("..")) continue;
                    if (!entry.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.Length <= 0 || entry.Length > MaxPayloadBytes)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    totalUncompressed += entry.Length;
                    if (totalUncompressed > MaxPayloadBytes * 2)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    using (Stream stream = entry.Open())
                    using (MemoryStream ms = new MemoryStream()) {
                        byte[] buffer = new byte[8192];
                        int read;
                        long copied = 0;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                            copied += read;
                            if (copied > MaxPayloadBytes)
                                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                            ms.Write(buffer, 0, read);
                        }
                        results.Add(DecodeUtf8Strict(ms.ToArray()));
                    }
                }
            }
            if (results.Count == 0) throw new InvalidOperationException(Strings.Get("ErrZipNoJson"));
            return results.ToArray();
        }

        private static string DecodeUtf8Strict(byte[] bytes)
        {
            using (MemoryStream ms = new MemoryStream(bytes, false))
            using (StreamReader reader = new StreamReader(ms, new UTF8Encoding(false, true), true))
                return reader.ReadToEnd();
        }
    }

    internal sealed class WatchFolderMonitor : IDisposable
    {
        private readonly string directory;
        private readonly AuthRequest request;
        private readonly Action<string[]> onCandidates;
        private readonly HashSet<string> ignoredStamps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> exportedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object gate = new object();
        private FileSystemWatcher watcher;
        private Timer pollTimer;
        private bool disposed;

        internal WatchFolderMonitor(string directory, AuthRequest request, bool autoExport, Action<string[]> onCandidates)
        {
            this.directory = Path.GetFullPath(directory);
            this.request = request;
            this.onCandidates = onCandidates;
            if (!Directory.Exists(this.directory))
                throw new DirectoryNotFoundException(this.directory);

            if (autoExport) {
                string exportPath = Path.Combine(this.directory, request.DefaultFileName);
                try {
                    exportedFiles.Add(exportPath);
                    CaptureStore.ExportRequest(request, exportPath);
                    RecordStamp(exportPath);
                }
                catch (Exception) { }
            }

            foreach (string existing in EnumerateFiles()) {
                RecordStamp(existing);
            }

            watcher = new FileSystemWatcher(this.directory) {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += OnFsEvent;
            watcher.Changed += OnFsEvent;
            watcher.Renamed += OnFsRenamed;
            watcher.EnableRaisingEvents = true;

            pollTimer = new Timer(delegate { ScanDirectory(); }, null, 500, 500);
        }

        private void OnFsEvent(object sender, FileSystemEventArgs e) { ProcessPath(e.FullPath); }
        private void OnFsRenamed(object sender, RenamedEventArgs e) { ProcessPath(e.FullPath); }

        private string[] EnumerateFiles()
        {
            try { return Directory.GetFiles(directory); }
            catch (Exception) { return new string[0]; }
        }

        private static string BuildStamp(string path)
        {
            FileInfo info = new FileInfo(path);
            if (!info.Exists) return null;
            return info.FullName + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
        }

        private void RecordStamp(string path)
        {
            string stamp = BuildStamp(path);
            if (stamp != null) ignoredStamps.Add(stamp);
        }

        private static bool IsCandidateExtension(string path)
        {
            string ext = Path.GetExtension(path);
            return String.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase);
        }

        internal void ScanNow()
        {
            ScanDirectory();
        }

        private void ScanDirectory()
        {
            foreach (string path in EnumerateFiles()) {
                if (disposed) return;
                ProcessPath(path);
            }
        }

        private void ProcessPath(string path)
        {
            if (disposed || String.IsNullOrEmpty(path) || !IsCandidateExtension(path)) return;
            lock (gate) {
                if (disposed) return;
                if (exportedFiles.Contains(path)) return;
                string stamp = BuildStamp(path);
                if (stamp == null || ignoredStamps.Contains(stamp)) return;

                string[] candidates = TryLoadWithRetry(path);
                if (candidates == null || candidates.Length == 0) return;

                if (candidates.Length == 1) {
                    byte[] bytes = Encoding.UTF8.GetBytes(candidates[0]);
                    if (AuthRequest.Hash(bytes) == request.RequestSha256) {
                        ignoredStamps.Add(stamp);
                        return;
                    }
                }
                ignoredStamps.Add(stamp);
                try { onCandidates(candidates); }
                catch (Exception) { }
            }
        }

        private static string[] TryLoadWithRetry(string path)
        {
            for (int attempt = 0; attempt < 5; attempt++) {
                try {
                    return ReplyFileLoader.LoadCandidateTexts(path);
                }
                catch (IOException) { Thread.Sleep(80); }
                catch (UnauthorizedAccessException) { Thread.Sleep(80); }
                catch (InvalidOperationException) { return null; }
            }
            return null;
        }

        public void Dispose()
        {
            lock (gate) {
                if (disposed) return;
                disposed = true;
                if (pollTimer != null) { pollTimer.Dispose(); pollTimer = null; }
                if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; }
            }
        }
    }
}
