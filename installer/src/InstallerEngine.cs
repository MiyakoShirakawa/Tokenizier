using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Bridge.SfaPatch
{
    internal sealed class EmbeddedFile
    {
        internal readonly string Name, Hash;
        internal EmbeddedFile(string name, string hash) { Name = name; Hash = hash; }
    }

    internal sealed class ModuleReport
    {
        public string id { get; set; }
        public string status { get; set; }
        public string reason { get; set; }
        public string[] methods { get; set; }
    }

    internal sealed class OperationResult
    {
        public bool ok { get; set; }
        public string status { get; set; }
        public bool canInstall { get; set; }
        public bool canRestore { get; set; }
        public string message { get; set; }
        public string messageKey { get; set; }
        public string error { get; set; }
        public string istaVersion { get; set; }
        public ModuleReport[] modules { get; set; }

        internal static OperationResult Failure(string text, string key = "ErrGeneric")
        {
            return new OperationResult {
                ok = false, status = "", message = text, messageKey = key, error = "", istaVersion = "", modules = new ModuleReport[0]
            };
        }
    }

    internal static class IstaPathDetector
    {
        internal static string ValidateRoot(string candidate)
        {
            if (String.IsNullOrWhiteSpace(candidate)) return null;
            try {
                string full = Path.GetFullPath(candidate.Trim());
                string root = full == Path.GetPathRoot(full) ? full : full.TrimEnd(Path.DirectorySeparatorChar);
                if (root.StartsWith(@"\\", StringComparison.Ordinal)) return null;
                if (new DriveInfo(Path.GetPathRoot(root)).DriveType == DriveType.Network) return null;
                if (!Directory.Exists(root)) return null;
                string gui = Path.Combine(root, @"TesterGUI\bin\Release\ISTAGUI.exe");
                if (!File.Exists(gui)) return null;
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return null;
                return root;
            }
            catch (Exception) {
                return null;
            }
        }

        internal static string DetectBest(string preferredRoot)
        {
            string valid = ValidateRoot(preferredRoot);
            if (valid != null) return valid;

            string saved = InstallerSettings.Load().LastIstaPath;
            valid = ValidateRoot(saved);
            if (valid != null) return valid;

            foreach (string reg in new[] {
                @"SOFTWARE\WOW6432Node\BMWGroup\ISPI\Rheingold",
                @"SOFTWARE\BMWGroup\ISPI\Rheingold",
                @"SOFTWARE\WOW6432Node\BMWGroup\ISPI\ISTA",
                @"SOFTWARE\BMWGroup\ISPI\ISTA"
            }) {
                foreach (string valueName in new[] { "InstallLocation", "InstallPath" }) {
                    try {
                        using (RegistryKey key = Registry.LocalMachine.OpenSubKey(reg)) {
                            if (key != null) {
                                string candidate = key.GetValue(valueName) as string;
                                valid = ValidateRoot(candidate);
                                if (valid != null) return valid;
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }

            foreach (string common in new[] {
                @"E:\ISTA", @"C:\EC-APPS\ISTA", @"D:\ISTA", @"C:\ISTA",
                @"C:\Program Files (x86)\BMW\ISPI\TRIC\ISTA",
                @"C:\Program Files\BMW\ISPI\TRIC\ISTA"
            }) {
                valid = ValidateRoot(common);
                if (valid != null) return valid;
            }
            return null;
        }
    }

    internal sealed class InstallerSettings
    {
        public string Language { get; set; }
        public string LastIstaPath { get; set; }

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BridgeMobility", "IstaManualAuth", "settings.json");
            }
        }

        internal static InstallerSettings Load()
        {
            InstallerSettings s = new InstallerSettings { Language = "", LastIstaPath = "" };
            try {
                string path = SettingsPath;
                InstallerEngine.RejectLinks(path);
                if (!File.Exists(path)) return s;
                Dictionary<string, object> dict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                if (dict != null) {
                    object lang, ista;
                    if (dict.TryGetValue("language", out lang) && lang is string) s.Language = (string)lang;
                    if (dict.TryGetValue("lastIstaPath", out ista) && ista is string) s.LastIstaPath = (string)ista;
                }
            }
            catch (Exception) { }
            return s;
        }

        internal static void SaveFields(string language, string lastIstaPath)
        {
            try {
                string path = SettingsPath;
                InstallerEngine.RejectLinks(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                InstallerEngine.RejectLinks(path);
                Dictionary<string, object> dict = new Dictionary<string, object>();
                if (File.Exists(path)) {
                    try {
                        Dictionary<string, object> existing = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                        if (existing != null) dict = existing;
                    }
                    catch (Exception) { }
                }
                if (language != null) dict["language"] = language;
                if (lastIstaPath != null) dict["lastIstaPath"] = lastIstaPath;
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(dict), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }

    internal sealed class PackageWorkspace : IDisposable
    {
        internal readonly string Root;
        private readonly List<FileStream> locks = new List<FileStream>();
        private bool disposed, created;
        private readonly PathGuard paths = new PathGuard();

        internal static byte[] Resource(EmbeddedFile file)
        {
            using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream("SfaPayload." + file.Name)) {
                if (input == null) throw new InvalidDataException("补丁文件不完整。");
                using (MemoryStream copy = new MemoryStream()) {
                    input.CopyTo(copy);
                    byte[] bytes = copy.ToArray();
                    if (Hash(bytes) != file.Hash) throw new InvalidDataException("补丁文件校验失败。");
                    return bytes;
                }
            }
        }

        internal static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal PackageWorkspace()
        {
            string parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
            paths.Pin(parent);
            InstallerEngine.RejectLinks(parent);
            Root = Path.Combine(parent, "SFA-Patch-" + Guid.NewGuid().ToString("N"));
            try {
                PathGuard.CreatePrivateDirectory(Root); created = true;
                paths.Pin(Root);
                PathGuard.SetHighIntegrity(Root);
                foreach (EmbeddedFile file in PayloadCatalog.Files) {
                    if (Path.GetFileName(file.Name) != file.Name) throw new InvalidDataException("补丁文件名无效。");
                    string path = Path.Combine(Root, file.Name);
                    using (FileStream output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        byte[] bytes = Resource(file); output.Write(bytes, 0, bytes.Length); output.Flush(true);
                    }
                    FileStream lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    locks.Add(lease);
                    using (SHA256 sha = SHA256.Create()) {
                        if (BitConverter.ToString(sha.ComputeHash(lease)).Replace("-", "").ToLowerInvariant() != file.Hash)
                            throw new InvalidDataException("补丁文件校验失败。");
                    }
                    lease.Position = 0;
                }
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (disposed) return; disposed = true;
            foreach (FileStream lease in locks) lease.Dispose(); locks.Clear();
            try {
                string parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp").TrimEnd(Path.DirectorySeparatorChar);
                if (!created || Path.GetDirectoryName(Root) != parent || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(Root), "^SFA-Patch-[a-f0-9]{32}$")) return;
                InstallerEngine.RejectLinks(Root);
                RemoveOwnedDirectory(Root);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { paths.Dispose(); }
        }

        private void RemoveOwnedDirectory(string directory)
        {
            InstallerEngine.RejectLinks(directory);
            foreach (string item in Directory.GetFileSystemEntries(directory)) {
                InstallerEngine.RejectLinks(item);
                if (Directory.Exists(item)) RemoveOwnedDirectory(item); else File.Delete(item);
            }
            paths.Release(directory);
            Directory.Delete(directory, false);
        }
    }

    internal sealed class InstallerEngine : IDisposable
    {
        internal readonly string Root;
        private readonly PathGuard selection = new PathGuard();

        internal InstallerEngine(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) throw InputError("ErrNotIstaDir", "请选择包含 TesterGUI 文件夹的 ISTA 根目录。", null);
            string full = Path.GetFullPath(root);
            Root = full == Path.GetPathRoot(full) ? full : full.TrimEnd(Path.DirectorySeparatorChar);
            if (Root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(Root)).DriveType == DriveType.Network)
                throw InputError("ErrNetworkDrive", "请使用本地磁盘上的 ISTA 目录。", null);
            RejectLinks(Root);
            try {
                string bin = Path.Combine(Root, @"TesterGUI\bin\Release");
                selection.Pin(bin);
                using (FileStream gui = selection.Read(Path.Combine(bin, "ISTAGUI.exe"))) { }
            }
            catch (IOException error) {
                selection.Dispose();
                if (error.Message != null && error.Message.IndexOf("reparse", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw InputError("ErrReparse", "安装路径包含不受支持的链接，请使用实际目录。", error);
                throw InputError("ErrNotIstaDir", "请选择包含 TesterGUI 文件夹的 ISTA 根目录。", error);
            }
            catch { selection.Dispose(); throw; }
        }

        private static InvalidDataException InputError(string errorKey, string message, Exception inner)
        {
            InvalidDataException ex = inner == null ? new InvalidDataException(message) : new InvalidDataException(message, inner);
            ex.Data["ErrorKey"] = errorKey;
            return ex;
        }

        internal static void RejectLinks(string path)
        {
            string full = Path.GetFullPath(path);
            for (string cursor = full; !String.IsNullOrEmpty(cursor); cursor = Path.GetDirectoryName(cursor)) {
                if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                    throw InputError("ErrReparse", "安装路径包含不受支持的链接，请使用实际目录。", null);
                if (cursor == Path.GetPathRoot(cursor)) break;
            }
        }

        internal OperationResult Execute(string action)
        {
            if (action != "Inspect" && action != "Apply" && action != "Revert") throw new ArgumentException("Unsupported action.");
            string lockName = @"Global\BridgeMobility.SfaPatch." + PackageWorkspace.Hash(Encoding.UTF8.GetBytes(Root.ToUpperInvariant()));
            using (Mutex gate = new Mutex(false, lockName)) {
                bool acquired;
                try { acquired = gate.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return OperationResult.Failure("另一项补丁操作正在进行，请稍后重试。", "ErrBusy");
                try {
                    selection.Pin(Path.Combine(Root, @"TesterGUI\bin\Release"));
                    using (PackageWorkspace workspace = new PackageWorkspace()) {
                        string script = "$ProgressPreference='SilentlyContinue'\n$ErrorActionPreference='Stop'\n[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false)\n" +
                            "$ctx=$env:SFA_PATCH_CONTEXT | ConvertFrom-Json\n" +
                            "Add-Type -Path (Join-Path $ctx.PackagePath 'PathGuard.cs')\n" +
                            "$manager=Join-Path $ctx.PackagePath 'manage.ps1'\n$runner=Join-Path $ctx.PackagePath 'Runner.ps1'\n" +
                            "if((Get-FileHash -LiteralPath $manager).Hash -ine '" + Pin("manage.ps1") + "' -or (Get-FileHash -LiteralPath $runner).Hash -ine '" + Pin("Runner.ps1") + "') {throw 'Patch script hash mismatch.'}\n" +
                            ". ([ScriptBlock]::Create([IO.File]::ReadAllText($manager,[Text.Encoding]::UTF8))) -Action DryRun -IstaPath $ctx.Root -PackagePath $ctx.PackagePath\n" +
                            "& ([ScriptBlock]::Create([IO.File]::ReadAllText($runner,[Text.Encoding]::UTF8))) -Root $ctx.Root -PackagePath $ctx.PackagePath -Action $ctx.Action\n";
                        ProcessStartInfo start = new ProcessStartInfo {
                            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
                            Arguments = "-NoLogo -NoProfile -NonInteractive -InputFormat None -OutputFormat Text -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System)
                        };
                        // PowerShell 7's inherited module path can hide the bundled Windows PowerShell commands.
                        start.EnvironmentVariables["PSModulePath"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\Modules");
                        start.EnvironmentVariables["SFA_PATCH_CONTEXT"] = new JavaScriptSerializer().Serialize(new { Root = Root, PackagePath = workspace.Root, Action = action });
                        start.EnvironmentVariables["SFA_PATCH_ID"] = PayloadCatalog.PatchId;
                        using (Process process = new Process { StartInfo = start }) {
                            StringBuilder output = new StringBuilder(), errors = new StringBuilder();
                            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) output.AppendLine(e.Data); };
                            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) errors.AppendLine(e.Data); };
                            process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
                            if (process.ExitCode != 0 || errors.Length > 0) {
                                OperationResult failure = OperationResult.Failure("无法运行安装检查，请确认 Windows PowerShell 可用。", "ErrPowerShell");
                                failure.error = errors.ToString(); return failure;
                            }
                            OperationResult result;
                            try { result = new JavaScriptSerializer().Deserialize<OperationResult>(output.ToString()); }
                            catch (ArgumentException) { throw new InvalidDataException("无法读取安装结果。"); }
                            if (result == null || String.IsNullOrWhiteSpace(result.message)) throw new InvalidDataException("无法读取安装结果。");
                            return result;
                        }
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        public void Dispose() { selection.Dispose(); }

        private static string Pin(string name)
        {
            return Array.Find(PayloadCatalog.Files, f => f.Name == name).Hash;
        }
    }
}
