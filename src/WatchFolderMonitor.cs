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
        internal const int MaxZipEntries = 256;
        internal const int MaxJsonCandidates = 32;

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
            if (String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase)) {
                string xmlText;
                if (OfflineVehicleOrderParser.TryDecodeXmlBytes(bytes, out xmlText))
                    return new[] { xmlText };
            }
            return new[] { DecodeUtf8Strict(bytes) };
        }

        internal static string[] LoadCandidatesForKind(string[] filePaths, string kind)
        {
            if (filePaths == null || filePaths.Length == 0)
                throw new InvalidOperationException(Strings.Get("StatusImportFailed"));

            if (kind == "FscActivate")
                return LoadFscCandidates(filePaths, false);

            if (kind == "KdsOffline" && filePaths.Length > 1) {
                List<KeyValuePair<string, byte[]>> packed = new List<KeyValuePair<string, byte[]>>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                if (filePaths.Length > 64)
                    throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                for (int i = 0; i < filePaths.Length; i++) {
                    FileInfo info = ValidateReadableFile(filePaths[i]);
                    if (!String.Equals(Path.GetExtension(info.FullName), ".json", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
                    if (!seen.Add(info.Name))
                        throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
                    byte[] bytes = File.ReadAllBytes(info.FullName);
                    DecodeUtf8Strict(bytes);
                    total += bytes.Length;
                    if (total > MaxPayloadBytes)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    packed.Add(new KeyValuePair<string, byte[]>(info.Name, bytes));
                }
                return new[] { BuildFileListBundle("kdsfiles", packed) };
            }

            if (filePaths.Length > 1)
                throw new InvalidOperationException(Strings.Get("StatusImportFailed"));

            string singlePath = ValidateReadableFile(filePaths[0]).FullName;
            string ext = Path.GetExtension(singlePath);
            if (kind == "KdsOffline") {
                if (String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase)) {
                    byte[] zipBytes = File.ReadAllBytes(singlePath);
                    return new[] { BuildSingleZipBundle("kdszip", Path.GetFileName(singlePath), zipBytes) };
                }
                if (String.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase)) {
                    byte[] jsonBytes = File.ReadAllBytes(singlePath);
                    DecodeUtf8Strict(jsonBytes);
                    return new[] { BuildSingleZipBundle("kdsjson", Path.GetFileName(singlePath), jsonBytes) };
                }
                throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
            }
            if (kind == "SecureCoding" && String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase)) {
                byte[] zipBytes = File.ReadAllBytes(singlePath);
                if (ZipHasExtension(zipBytes, ".ncd")) {
                    string bundle = BuildSingleZipBundle("ncdzip", Path.GetFileName(singlePath), zipBytes);
                    return new[] { bundle };
                }
            }
            return LoadCandidateTexts(singlePath);
        }

        internal static string[] LoadCandidatesForWatch(string[] filePaths, string kind)
        {
            if (kind == "FscActivate") {
                if (filePaths == null || filePaths.Length == 0)
                    throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
                return LoadFscCandidates(filePaths, true);
            }
            return LoadCandidatesForKind(filePaths, kind);
        }

        private static string[] LoadFscCandidates(string[] filePaths, bool skipInvalidEntries)
        {
            List<KeyValuePair<string, byte[]>> packed = new List<KeyValuePair<string, byte[]>>();
            HashSet<string> addedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasStandaloneFsc = false;
            bool hasCertInList = false;
            string firstFscDir = null;

            if (filePaths.Length == 1) {
                FileInfo single;
                if (skipInvalidEntries) {
                    if (!TryValidateReadableFile(filePaths[0], out single))
                        throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
                } else {
                    single = ValidateReadableFile(filePaths[0]);
                }
                string ext = Path.GetExtension(single.FullName);
                if (String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
                    return new[] { DecodeUtf8Strict(File.ReadAllBytes(single.FullName)) };
            }

            long total = 0;
            for (int i = 0; i < filePaths.Length && packed.Count < MaxZipEntries; i++) {
                string candidatePath = filePaths[i];
                string rawExt = Path.GetExtension(candidatePath ?? string.Empty);
                FileInfo info;
                if (skipInvalidEntries || IsCertExt(rawExt)) {
                    if (!TryValidateReadableFile(candidatePath, out info)) continue;
                } else {
                    info = ValidateReadableFile(candidatePath);
                }
                if (!addedPaths.Add(info.FullName)) continue;
                string ext = Path.GetExtension(info.FullName);
                if (!IsFscBatchExtension(ext)) {
                    if (skipInvalidEntries) continue;
                    throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
                }
                if (String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase)) {
                    hasStandaloneFsc = true;
                    if (firstFscDir == null) firstFscDir = Path.GetDirectoryName(info.FullName);
                }
                byte[] bytes;
                try { bytes = File.ReadAllBytes(info.FullName); }
                catch (IOException) { if (skipInvalidEntries || IsCertExt(ext)) continue; throw; }
                catch (UnauthorizedAccessException) { if (skipInvalidEntries || IsCertExt(ext)) continue; throw; }
                if (IsCertExt(ext)) hasCertInList = true;
                total += bytes.Length;
                if (total > MaxPayloadBytes * 2L)
                    throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                packed.Add(new KeyValuePair<string, byte[]>(info.Name, bytes));
            }

            if (hasStandaloneFsc && !hasCertInList && !String.IsNullOrEmpty(firstFscDir)) {
                string dir = firstFscDir;
                if (Directory.Exists(dir)) {
                    string[] dirFiles = Directory.GetFiles(dir);
                    Array.Sort(dirFiles, StringComparer.OrdinalIgnoreCase);
                    int certAdded = 0;
                    for (int i = 0; i < dirFiles.Length && certAdded < 64 && packed.Count < MaxZipEntries; i++) {
                        string ce = Path.GetExtension(dirFiles[i]);
                        if (!IsCertExt(ce)) continue;
                        FileInfo ci;
                        if (!TryValidateReadableFile(dirFiles[i], out ci)) continue;
                        if (!addedPaths.Add(ci.FullName)) continue;
                        byte[] cBytes;
                        try { cBytes = File.ReadAllBytes(ci.FullName); }
                        catch (IOException) { continue; }
                        catch (UnauthorizedAccessException) { continue; }
                        total += cBytes.Length;
                        if (total > MaxPayloadBytes * 2L) break;
                        packed.Add(new KeyValuePair<string, byte[]>(ci.Name, cBytes));
                        certAdded++;
                    }
                }
            }

            if (packed.Count == 0)
                throw new InvalidOperationException(Strings.Get("StatusImportFailed"));

            return new[] { BuildFileListBundle("fsc", packed) };
        }

        internal static bool TryValidateReadableFile(string filePath, out FileInfo info)
        {
            info = null;
            if (String.IsNullOrWhiteSpace(filePath)) return false;
            FileInfo fi = new FileInfo(filePath);
            if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxPayloadBytes || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            info = fi;
            return true;
        }

        private static FileInfo ValidateReadableFile(string filePath)
        {
            if (String.IsNullOrWhiteSpace(filePath)) throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
            FileInfo info = new FileInfo(filePath);
            if (!info.Exists || info.Length == 0 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(Strings.Get("StatusImportFailed"));
            if (info.Length > MaxPayloadBytes)
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
            return info;
        }

        private static bool ZipHasExtension(byte[] zipBytes, string ext)
        {
            using (MemoryStream ms = new MemoryStream(zipBytes, false))
            using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Read)) {
                if (archive.Entries.Count > MaxZipEntries)
                    throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                foreach (ZipArchiveEntry entry in archive.Entries) {
                    if (String.IsNullOrEmpty(entry.Name) || !IsSafeZipEntryPath(entry.FullName)) continue;
                    if (entry.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        private static bool IsFscBatchExtension(string ext)
        {
            return String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase)
                || String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase)
                || String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase)
                || IsCertExt(ext);
        }

        private static bool IsCertExt(string ext)
        {
            return String.Equals(ext, ".der", StringComparison.OrdinalIgnoreCase)
                || String.Equals(ext, ".cer", StringComparison.OrdinalIgnoreCase)
                || String.Equals(ext, ".crt", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildSingleZipBundle(string kind, string fileName, byte[] bytes)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"__bridgeBundle\":\"").Append(EscapeJson(kind)).Append("\",\"name\":\"");
            sb.Append(EscapeJson(fileName ?? "reply.zip")).Append("\",\"b64\":\"");
            sb.Append(Convert.ToBase64String(bytes)).Append("\"}");
            return sb.ToString();
        }

        private static string BuildFileListBundle(string kind, List<KeyValuePair<string, byte[]>> files)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"__bridgeBundle\":\"").Append(EscapeJson(kind)).Append("\",\"files\":[");
            for (int i = 0; i < files.Count; i++) {
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":\"").Append(EscapeJson(files[i].Key)).Append("\",\"b64\":\"");
                sb.Append(Convert.ToBase64String(files[i].Value)).Append("\"}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string EscapeJson(string s)
        {
            if (String.IsNullOrEmpty(s)) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c < ' ') continue;
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static string[] LoadFromZip(string zipPath)
        {
            List<string> results = new List<string>();
            using (ZipArchive archive = ZipFile.OpenRead(zipPath)) {
                if (archive.Entries.Count > MaxZipEntries)
                    throw new InvalidOperationException(Strings.Get("ErrZipTooManyFiles"));
                long totalCopied = 0;
                foreach (ZipArchiveEntry entry in archive.Entries) {
                    if (String.IsNullOrEmpty(entry.Name)) continue;
                    if (!IsSafeZipEntryPath(entry.FullName)) continue;
                    if (!entry.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.Length == 0) continue;
                    if (results.Count >= MaxJsonCandidates)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooManyFiles"));
                    if (entry.Length < 0 || entry.Length > MaxPayloadBytes)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    using (Stream stream = entry.Open())
                    using (MemoryStream ms = new MemoryStream()) {
                        byte[] buffer = new byte[8192];
                        int read;
                        long copied = 0;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                            copied += read;
                            totalCopied += read;
                            if (copied > MaxPayloadBytes || totalCopied > MaxPayloadBytes * 2)
                                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                            ms.Write(buffer, 0, read);
                        }
                        if (copied == 0) continue;
                        results.Add(DecodeUtf8Strict(ms.ToArray()));
                    }
                }
            }
            if (results.Count == 0) throw new InvalidOperationException(Strings.Get("ErrZipNoJson"));
            return results.ToArray();
        }

        private static bool IsSafeZipEntryPath(string fullName)
        {
            if (String.IsNullOrWhiteSpace(fullName)) return false;
            if (fullName.StartsWith("/", StringComparison.Ordinal) || fullName.StartsWith("\\", StringComparison.Ordinal)) return false;
            for (int i = 0; i < fullName.Length; i++) {
                if (fullName[i] < 0x20 || fullName[i] == ':' || fullName[i] == '|' || fullName[i] == '<' || fullName[i] == '>' || fullName[i] == '"')
                    return false;
            }
            if (fullName.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            return true;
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
        private readonly HashSet<string> initialStamps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> ignoredStamps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> rejectedKdsStamps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> exportedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object gate = new object();
        private readonly object deliveryGate = new object();
        private string lastDeliveredSignature = String.Empty;
        private FileSystemWatcher watcher;
        private Timer pollTimer;
        private volatile bool disposed;

        internal bool AutoExportSucceeded { get; private set; }
        internal string LastExportError { get; private set; }

        internal WatchFolderMonitor(string directory, AuthRequest request, bool autoExport, Action<string[]> onCandidates)
        {
            this.directory = Path.GetFullPath(directory);
            this.request = request;
            this.onCandidates = onCandidates;
            if (!Directory.Exists(this.directory))
                throw new DirectoryNotFoundException(this.directory);
            EnsureNoReparseAncestors(this.directory);

            if (autoExport) {
                string exportPath = Path.Combine(this.directory, request.DefaultFileName);
                try {
                    if (!File.Exists(exportPath) || (File.GetAttributes(exportPath) & FileAttributes.ReparsePoint) == 0) {
                        CaptureStore.ExportRequest(request, exportPath);
                        exportedFiles.Add(exportPath);
                        RecordStamp(exportPath);
                        AutoExportSucceeded = true;
                    }
                }
                catch (Exception ex) {
                    LastExportError = ex.Message ?? String.Empty;
                }
            }

            foreach (string existing in EnumerateFiles()) {
                string stamp = BuildStamp(existing);
                if (stamp != null) {
                    initialStamps.Add(stamp);
                    ignoredStamps.Add(stamp);
                }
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

        private static void EnsureNoReparseAncestors(string directoryPath)
        {
            string root = Path.GetPathRoot(directoryPath);
            string current = directoryPath;
            while (!String.IsNullOrEmpty(current) && !String.Equals(current, root, StringComparison.OrdinalIgnoreCase)) {
                if (Directory.Exists(current)) {
                    DirectoryInfo di = new DirectoryInfo(current);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Reparse points are not allowed in watch folder path: " + current);
                }
                string parent = Path.GetDirectoryName(current);
                if (String.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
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
            try {
                FileInfo info = new FileInfo(path);
                if (!info.Exists) return null;
                return info.FullName + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
            }
            catch (Exception) {
                return null;
            }
        }

        private void RecordStamp(string path)
        {
            string stamp = BuildStamp(path);
            if (stamp != null) ignoredStamps.Add(stamp);
        }

        private bool IsCandidateExtension(string path)
        {
            string ext = Path.GetExtension(path);
            if (String.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
                return true;
            if (request != null && request.Kind == "FscActivate")
                return IsFscPrimaryExtension(ext) || IsFscCertExtension(ext);
            if (request != null && request.Kind == "VehicleOrder")
                return String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private static bool IsFscPrimaryExtension(string ext)
        {
            return String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFscCertExtension(string ext)
        {
            return String.Equals(ext, ".der", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext, ".cer", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext, ".crt", StringComparison.OrdinalIgnoreCase);
        }

        internal void ScanNow()
        {
            ScanDirectory();
        }

        private void ScanDirectory()
        {
            try {
                foreach (string path in EnumerateFiles()) {
                    if (disposed) return;
                    ProcessPath(path);
                }
            }
            catch (Exception) { }
        }

        private void ProcessPath(string path)
        {
            try {
                if (disposed || String.IsNullOrEmpty(path) || !IsCandidateExtension(path)) return;
                string[] toDeliver = null;
                lock (gate) {
                    if (disposed) return;
                    if (exportedFiles.Contains(path)) return;
                    string stamp = BuildStamp(path);
                    if (stamp == null || ignoredStamps.Contains(stamp)) return;

                    string ext = Path.GetExtension(path);
                    if (request != null && !String.IsNullOrEmpty(request.RequestSha256)
                        && String.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase)
                        && IsRequestSelfEcho(path, request)) {
                        ignoredStamps.Add(stamp);
                        return;
                    }
                    string kind = request != null ? request.Kind : string.Empty;
                    string[] candidates;
                    List<string> bundledStamps = null;

                    if (kind == "FscActivate") {
                        if (IsFscCertExtension(ext)) {
                            ignoredStamps.Add(stamp);
                            ignoredStamps.RemoveWhere(delegate(string s) {
                                return s.IndexOf(".fsc|", StringComparison.OrdinalIgnoreCase) >= 0 && !initialStamps.Contains(s);
                            });
                            bool anyPrimary = false;
                            foreach (string other in EnumerateFiles()) {
                                string oExt = Path.GetExtension(other);
                                string oStamp = BuildStamp(other);
                                FileInfo oInfo;
                                if (!exportedFiles.Contains(other) && IsFscPrimaryExtension(oExt) && oStamp != null && !initialStamps.Contains(oStamp) &&
                                    ReplyFileLoader.TryValidateReadableFile(other, out oInfo)) {
                                    anyPrimary = true;
                                    break;
                                }
                            }
                            if (!anyPrimary) return;
                        }

                        List<string> fscBatch = new List<string>();
                        bool hasPrimaryInBatch = false;
                        string[] dirFiles = EnumerateFiles();
                        Array.Sort(dirFiles, StringComparer.OrdinalIgnoreCase);
                        for (int i = 0; i < dirFiles.Length && fscBatch.Count < ReplyFileLoader.MaxZipEntries; i++) {
                            string candidatePath = dirFiles[i];
                            if (exportedFiles.Contains(candidatePath)) continue;
                            string ce = Path.GetExtension(candidatePath);
                            if (IsFscCertExtension(ce)) {
                                FileInfo certInfo;
                                if (ReplyFileLoader.TryValidateReadableFile(candidatePath, out certInfo))
                                    fscBatch.Add(candidatePath);
                                continue;
                            }
                            if (IsFscPrimaryExtension(ce)) {
                                bool isCurrent = String.Equals(candidatePath, path, StringComparison.OrdinalIgnoreCase);
                                FileInfo primaryInfo;
                                if (!ReplyFileLoader.TryValidateReadableFile(candidatePath, out primaryInfo)) {
                                    if (isCurrent) {
                                        try {
                                            FileInfo curInfo = new FileInfo(candidatePath);
                                            if (curInfo.Exists && (curInfo.Length > ReplyFileLoader.MaxPayloadBytes || (curInfo.Attributes & FileAttributes.ReparsePoint) != 0))
                                                ignoredStamps.Add(stamp);
                                        }
                                        catch (Exception) { }
                                    }
                                    continue;
                                }
                                string cStamp = isCurrent ? stamp : BuildStamp(candidatePath);
                                if (isCurrent || (cStamp != null && !ignoredStamps.Contains(cStamp))) {
                                    fscBatch.Add(candidatePath);
                                    hasPrimaryInBatch = true;
                                }
                            }
                        }
                        if (!hasPrimaryInBatch || fscBatch.Count == 0) return;
                        candidates = TryLoadBatchWithRetry(fscBatch.ToArray(), kind, true);
                    } else if (kind == "KdsOffline" && String.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase)) {
                        FileInfo curFileInfo;
                        if (!ReplyFileLoader.TryValidateReadableFile(path, out curFileInfo)) {
                            try {
                                FileInfo curRawInfo = new FileInfo(path);
                                if (curRawInfo.Exists && (curRawInfo.Length > ReplyFileLoader.MaxPayloadBytes || (curRawInfo.Attributes & FileAttributes.ReparsePoint) != 0))
                                    ignoredStamps.Add(stamp);
                            }
                            catch (Exception) { }
                            return;
                        }
                        byte[] curRawBytes = TryReadBytesWithRetry(curFileInfo.FullName);
                        if (curRawBytes == null) return;
                        if (IsRequestSelfEchoBytes(curRawBytes, request)) {
                            ignoredStamps.Add(stamp);
                            return;
                        }
                        string curEntryName;
                        int curKdsId;
                        byte[] curValidated;
                        if (!ReplyAdapter.TryValidateKdsJsonEntry(request, curRawBytes, Path.GetFileName(path), out curEntryName, out curKdsId, out curValidated)) {
                            rejectedKdsStamps.Add(stamp);
                            ignoredStamps.Add(stamp);
                            bundledStamps = null;
                            candidates = TryLoadBatchWithRetry(new[] { path }, kind, false);
                        } else {
                            List<string> kdsBatch = new List<string>();
                            bundledStamps = new List<string>();
                            List<DateTime> kdsWriteTimes = new List<DateTime>();
                            Dictionary<int, int> entryIndexByKdsId = new Dictionary<int, int>();
                            string[] dirFiles = EnumerateFiles();
                            Array.Sort(dirFiles, StringComparer.OrdinalIgnoreCase);
                            for (int i = 0; i < dirFiles.Length && kdsBatch.Count < 64; i++) {
                                string candidatePath = dirFiles[i];
                                if (exportedFiles.Contains(candidatePath)) continue;
                                if (!String.Equals(Path.GetExtension(candidatePath), ".json", StringComparison.OrdinalIgnoreCase)) continue;
                                bool isCurrent = String.Equals(candidatePath, path, StringComparison.OrdinalIgnoreCase);
                                FileInfo kdsInfo;
                                if (!ReplyFileLoader.TryValidateReadableFile(candidatePath, out kdsInfo)) continue;
                                string cStamp = isCurrent ? stamp : BuildStamp(candidatePath);
                                if (cStamp == null || initialStamps.Contains(cStamp) || rejectedKdsStamps.Contains(cStamp)) continue;
                                byte[] rawBytes = isCurrent ? curRawBytes : TryReadBytesWithRetry(kdsInfo.FullName);
                                if (rawBytes == null) continue;
                                if (!isCurrent && IsRequestSelfEchoBytes(rawBytes, request)) {
                                    ignoredStamps.Add(cStamp);
                                    continue;
                                }
                                string entryName;
                                int entryKdsId;
                                byte[] validatedBytes;
                                if (!ReplyAdapter.TryValidateKdsJsonEntry(request, rawBytes, Path.GetFileName(candidatePath), out entryName, out entryKdsId, out validatedBytes)) {
                                    rejectedKdsStamps.Add(cStamp);
                                    ignoredStamps.Add(cStamp);
                                    continue;
                                }
                                int prevIdx;
                                if (entryIndexByKdsId.TryGetValue(entryKdsId, out prevIdx)) {
                                    if (kdsInfo.LastWriteTimeUtc > kdsWriteTimes[prevIdx] ||
                                        (kdsInfo.LastWriteTimeUtc == kdsWriteTimes[prevIdx] && isCurrent)) {
                                        rejectedKdsStamps.Add(bundledStamps[prevIdx]);
                                        ignoredStamps.Add(bundledStamps[prevIdx]);
                                        kdsBatch[prevIdx] = candidatePath;
                                        bundledStamps[prevIdx] = cStamp;
                                        kdsWriteTimes[prevIdx] = kdsInfo.LastWriteTimeUtc;
                                    } else {
                                        rejectedKdsStamps.Add(cStamp);
                                        ignoredStamps.Add(cStamp);
                                    }
                                    continue;
                                }
                                entryIndexByKdsId[entryKdsId] = kdsBatch.Count;
                                kdsBatch.Add(candidatePath);
                                bundledStamps.Add(cStamp);
                                kdsWriteTimes.Add(kdsInfo.LastWriteTimeUtc);
                            }
                            if (kdsBatch.Count > 0) {
                                candidates = TryLoadBatchWithRetry(kdsBatch.ToArray(), kind, false);
                            } else {
                                return;
                            }
                        }
                    } else {
                        candidates = TryLoadBatchWithRetry(new[] { path }, kind, false);
                    }

                    if (candidates == null || candidates.Length == 0) return;

                    if (candidates.Length == 1) {
                        byte[] bytes = Encoding.UTF8.GetBytes(candidates[0]);
                        if (AuthRequest.Hash(bytes) == request.RequestSha256) {
                            ignoredStamps.Add(stamp);
                            return;
                        }
                    }
                    ignoredStamps.Add(stamp);
                    if (bundledStamps != null) {
                        for (int bs = 0; bs < bundledStamps.Count; bs++) ignoredStamps.Add(bundledStamps[bs]);
                    }
                    string batchSignature = AuthRequest.Hash(Encoding.UTF8.GetBytes(String.Join("\n", candidates)));
                    if (String.Equals(batchSignature, lastDeliveredSignature, StringComparison.Ordinal)) {
                        return;
                    }
                    lastDeliveredSignature = batchSignature;
                    toDeliver = candidates;
                }
                if (toDeliver != null && !disposed) {
                    lock (deliveryGate) {
                        if (!disposed) {
                            try { onCandidates(toDeliver); }
                            catch (Exception) { }
                        }
                    }
                }
            }
            catch (Exception) { }
        }

        private static bool IsRequestSelfEcho(string path, AuthRequest req)
        {
            FileInfo info;
            if (!ReplyFileLoader.TryValidateReadableFile(path, out info)) return false;
            byte[] raw = TryReadBytesWithRetry(info.FullName);
            return raw != null && IsRequestSelfEchoBytes(raw, req);
        }

        private static byte[] TryReadBytesWithRetry(string fullPath)
        {
            for (int attempt = 0; attempt < 5; attempt++) {
                try {
                    return File.ReadAllBytes(fullPath);
                }
                catch (IOException) { Thread.Sleep(80); }
                catch (UnauthorizedAccessException) { Thread.Sleep(80); }
                catch (Exception) { return null; }
            }
            return null;
        }

        internal static bool IsRequestSelfEchoBytes(byte[] raw, AuthRequest req)
        {
            if (raw == null || req == null || String.IsNullOrEmpty(req.RequestSha256)) return false;
            if (AuthRequest.Hash(raw) == req.RequestSha256) return true;
            try {
                string text;
                using (MemoryStream ms = new MemoryStream(raw, false))
                using (StreamReader reader = new StreamReader(ms, new UTF8Encoding(false, true), true))
                    text = reader.ReadToEnd();
                return AuthRequest.Hash(Encoding.UTF8.GetBytes(text)) == req.RequestSha256;
            }
            catch (Exception) {
                return false;
            }
        }

        private static string[] TryLoadBatchWithRetry(string[] paths, string kind, bool fromWatch)
        {
            for (int attempt = 0; attempt < 5; attempt++) {
                try {
                    return fromWatch
                        ? ReplyFileLoader.LoadCandidatesForWatch(paths, kind)
                        : ReplyFileLoader.LoadCandidatesForKind(paths, kind);
                }
                catch (InvalidDataException) { return null; }
                catch (IOException) { Thread.Sleep(80); }
                catch (UnauthorizedAccessException) { Thread.Sleep(80); }
                catch (InvalidOperationException) { return null; }
                catch (DecoderFallbackException) { return null; }
                catch (ArgumentException) { return null; }
                catch (NotSupportedException) { return null; }
            }
            return null;
        }

        public void Dispose()
        {
            Timer timerToDispose;
            FileSystemWatcher watcherToDispose;
            lock (gate) {
                if (disposed) return;
                disposed = true;
                timerToDispose = pollTimer;
                pollTimer = null;
                watcherToDispose = watcher;
                watcher = null;
            }
            if (timerToDispose != null) {
                try { timerToDispose.Dispose(); }
                catch (Exception) { }
            }
            if (watcherToDispose != null) {
                try { watcherToDispose.Created -= OnFsEvent; }
                catch (Exception) { }
                try { watcherToDispose.Changed -= OnFsEvent; }
                catch (Exception) { }
                try { watcherToDispose.Renamed -= OnFsRenamed; }
                catch (Exception) { }
                try { watcherToDispose.EnableRaisingEvents = false; }
                catch (Exception) { }
                try { watcherToDispose.Dispose(); }
                catch (Exception) { }
            }
        }
    }
}
