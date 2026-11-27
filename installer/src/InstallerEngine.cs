using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Bridge.IstaManualAuth;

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
        public bool WatchEnabled { get; set; }
        public string WatchDirectory { get; set; }
        public bool AutoExportToWatch { get; set; }
        public int TimeoutSeconds { get; set; }

        private static string SettingsPath
        {
            get { return WorkbenchStorage.SettingsPath; }
        }

        private static string UserSettingsPath
        {
            get { return WorkbenchStorage.UserSettingsPath; }
        }

        private static int ClampTimeout(int raw)
        {
            if (raw < 60) return 60;
            if (raw > 3600) return 3600;
            return raw;
        }

        internal static InstallerSettings Load()
        {
            InstallerSettings s = new InstallerSettings {
                Language = "",
                LastIstaPath = "",
                WatchEnabled = false,
                WatchDirectory = "",
                AutoExportToWatch = false,
                TimeoutSeconds = 600
            };
            bool hasShared = false;
            DateTime sharedWriteUtc = DateTime.MinValue;
            try {
                string path = SettingsPath;
                InstallerEngine.RejectLinks(path);
                if (File.Exists(path)) {
                    sharedWriteUtc = File.GetLastWriteTimeUtc(path);
                    hasShared = true;
                    Dictionary<string, object> dict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                    ApplySettingsDictionary(s, dict, true);
                }
            }
            catch (Exception) { }

            if (!WorkbenchStorage.EnforceAclsInTest) {
                try {
                    string userPath = UserSettingsPath;
                    string userDir = String.IsNullOrEmpty(userPath) ? null : Path.GetDirectoryName(userPath);
                    if (!String.IsNullOrEmpty(userDir) && File.Exists(userPath)) {
                        WorkbenchStorage.EnsureChildPathSafe(userDir, userPath);
                        FileInfo ufi = new FileInfo(userPath);
                        if (ufi.Exists && ufi.Length > 0 && ufi.Length <= 65536 && (ufi.Attributes & FileAttributes.ReparsePoint) == 0) {
                            if (!hasShared || ufi.LastWriteTimeUtc > sharedWriteUtc) {
                                Dictionary<string, object> userDict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(userPath, Encoding.UTF8));
                                ApplySettingsDictionary(s, userDict, false);
                            }
                        }
                    }
                }
                catch (Exception) { }
            }
            return s;
        }

        private static void ApplySettingsDictionary(InstallerSettings s, Dictionary<string, object> dict, bool includeLastIstaPath)
        {
            if (dict == null) return;
            object val;
            if (dict.TryGetValue("language", out val) && val is string) s.Language = (string)val;
            if (includeLastIstaPath && dict.TryGetValue("lastIstaPath", out val) && val is string) s.LastIstaPath = (string)val;
            if (dict.TryGetValue("watchEnabled", out val) && val is bool) s.WatchEnabled = (bool)val;
            if (dict.TryGetValue("watchDirectory", out val) && val is string) {
                string rawDir = (string)val;
                if (String.IsNullOrWhiteSpace(rawDir)) {
                    s.WatchDirectory = "";
                    if (s.WatchEnabled) s.WatchEnabled = false;
                } else {
                    string norm;
                    string errKey;
                    if (WorkbenchStorage.TryValidateWatchDirectory(rawDir, out norm, out errKey)) {
                        s.WatchDirectory = norm;
                    } else {
                        s.WatchDirectory = "";
                        s.WatchEnabled = false;
                    }
                }
            }
            if (dict.TryGetValue("autoExportToWatch", out val) && val is bool) s.AutoExportToWatch = (bool)val;
            if (dict.TryGetValue("timeoutSeconds", out val) && (val is int || val is long || val is decimal)) {
                s.TimeoutSeconds = ClampTimeout(Convert.ToInt32(val, CultureInfo.InvariantCulture));
            }
        }

        internal static void SaveFields(string language, string lastIstaPath)
        {
            try {
                Dictionary<string, object> dict = LoadMergedDictionaryForSave();
                if (language != null) dict["language"] = language;
                if (lastIstaPath != null) dict["lastIstaPath"] = lastIstaPath;
                WriteRawDictionary(dict);
            }
            catch (Exception) { }
        }

        internal static bool SaveAll(InstallerSettings settings)
        {
            if (settings == null) return false;
            try {
                Dictionary<string, object> dict = LoadMergedDictionaryForSave();
                if (settings.Language != null) dict["language"] = settings.Language;
                if (settings.LastIstaPath != null) dict["lastIstaPath"] = settings.LastIstaPath;
                dict["watchEnabled"] = settings.WatchEnabled;
                dict["watchDirectory"] = settings.WatchDirectory ?? "";
                dict["autoExportToWatch"] = settings.AutoExportToWatch;
                dict["timeoutSeconds"] = ClampTimeout(settings.TimeoutSeconds);
                WriteRawDictionary(dict);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        internal static bool ValidateWatchDirectory(string candidate, bool watchEnabled, out string errorKey)
        {
            errorKey = null;
            if (String.IsNullOrWhiteSpace(candidate)) {
                if (watchEnabled) {
                    errorKey = "ErrWatchDirRequired";
                    return false;
                }
                return true;
            }

            string normalized;
            if (!WorkbenchStorage.TryValidateWatchDirectory(candidate, out normalized, out errorKey)) {
                return false;
            }

            if (watchEnabled && !Directory.Exists(normalized)) {
                errorKey = "ErrWatchDirMissing";
                return false;
            }

            return true;
        }

        internal static string NormalizeWatchDirectory(string candidate)
        {
            if (String.IsNullOrWhiteSpace(candidate)) return "";
            string full = Path.GetFullPath(candidate.Trim());
            string root = Path.GetPathRoot(full);
            if (!String.IsNullOrEmpty(root) && String.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return full;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static Dictionary<string, object> LoadMergedDictionaryForSave()
        {
            Dictionary<string, object> merged = new Dictionary<string, object>();
            string path = SettingsPath;
            InstallerEngine.RejectLinks(path);
            bool hasShared = false;
            DateTime sharedWriteUtc = DateTime.MinValue;
            if (File.Exists(path)) {
                try {
                    sharedWriteUtc = File.GetLastWriteTimeUtc(path);
                    hasShared = true;
                    Dictionary<string, object> existing = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                    if (existing != null) {
                        foreach (KeyValuePair<string, object> kv in existing) merged[kv.Key] = kv.Value;
                    }
                }
                catch (Exception) { }
            }

            if (!WorkbenchStorage.EnforceAclsInTest) {
                try {
                    string userPath = UserSettingsPath;
                    string userDir = String.IsNullOrEmpty(userPath) ? null : Path.GetDirectoryName(userPath);
                    if (!String.IsNullOrEmpty(userDir) && File.Exists(userPath)) {
                        WorkbenchStorage.EnsureChildPathSafe(userDir, userPath);
                        FileInfo ufi = new FileInfo(userPath);
                        if (ufi.Exists && ufi.Length > 0 && ufi.Length <= 65536 && (ufi.Attributes & FileAttributes.ReparsePoint) == 0) {
                            if (!hasShared || ufi.LastWriteTimeUtc > sharedWriteUtc) {
                                Dictionary<string, object> userDict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(userPath, Encoding.UTF8));
                                if (userDict != null) {
                                    InstallerSettings parsed = Load();
                                    merged["language"] = parsed.Language ?? "";
                                    merged["watchEnabled"] = parsed.WatchEnabled;
                                    merged["watchDirectory"] = parsed.WatchDirectory ?? "";
                                    merged["autoExportToWatch"] = parsed.AutoExportToWatch;
                                    merged["timeoutSeconds"] = ClampTimeout(parsed.TimeoutSeconds);
                                }
                            }
                        }
                    }
                }
                catch (Exception) { }
            }
            return merged;
        }

        private static void WriteRawDictionary(Dictionary<string, object> dict)
        {
            if (!WorkbenchStorage.IsAdministrator()) {
                string userPath = UserSettingsPath;
                string userDir = String.IsNullOrEmpty(userPath) ? null : Path.GetDirectoryName(userPath);
                if (String.IsNullOrEmpty(userDir)) throw new IOException("Missing user settings directory.");
                WorkbenchStorage.RejectReparseAncestors(userDir);
                if (!Directory.Exists(userDir)) Directory.CreateDirectory(userDir);
                Dictionary<string, object> userCopy = new Dictionary<string, object>(dict);
                userCopy.Remove("lastIstaPath");
                byte[] ubytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(userCopy));
                WorkbenchStorage.WriteProtectedFileAtomic(userDir, userPath, ubytes);
                return;
            }
            WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
            string path = SettingsPath;
            InstallerEngine.RejectLinks(path);
            byte[] bytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(dict));
            WorkbenchStorage.WriteProtectedFileAtomic(WorkbenchStorage.WorkbenchRoot, path, bytes);
            WorkbenchStorage.DeleteUserSettingsOverlay();
        }
    }

    internal sealed class PackageWorkspace : IDisposable
    {
        internal readonly string Root;
        private readonly List<FileStream> locks = new List<FileStream>();
        private bool disposed, created;
        private readonly PathGuard paths = new PathGuard();

        private static InvalidDataException PayloadError(string message)
        {
            InvalidDataException ex = new InvalidDataException(message);
            ex.Data["ErrorKey"] = "ErrFileMismatch";
            return ex;
        }

        internal static byte[] Resource(EmbeddedFile file)
        {
            using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream("SfaPayload." + file.Name)) {
                if (input == null) throw PayloadError("补丁文件不完整。");
                using (MemoryStream copy = new MemoryStream()) {
                    input.CopyTo(copy);
                    byte[] bytes = copy.ToArray();
                    if (Hash(bytes) != file.Hash) throw PayloadError("补丁文件校验失败。");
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
            SweepStaleWorkspaces(parent);
            Root = Path.Combine(parent, "SFA-Patch-" + Guid.NewGuid().ToString("N"));
            try {
                PathGuard.CreatePrivateDirectory(Root); created = true;
                paths.Pin(Root);
                PathGuard.SetHighIntegrity(Root);
                foreach (EmbeddedFile file in PayloadCatalog.Files) {
                    if (Path.GetFileName(file.Name) != file.Name) throw PayloadError("补丁文件名无效。");
                    string path = Path.Combine(Root, file.Name);
                    using (FileStream output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        byte[] bytes = Resource(file); output.Write(bytes, 0, bytes.Length); output.Flush(true);
                    }
                    FileStream lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    locks.Add(lease);
                    using (SHA256 sha = SHA256.Create()) {
                        if (BitConverter.ToString(sha.ComputeHash(lease)).Replace("-", "").ToLowerInvariant() != file.Hash)
                            throw PayloadError("补丁文件校验失败。");
                    }
                    lease.Position = 0;
                }
            }
            catch { Dispose(); throw; }
        }

        private static void SweepStaleWorkspaces(string parent)
        {
            try {
                DateTime cutoff = DateTime.UtcNow.AddHours(-2);
                string[] dirs = Directory.GetDirectories(parent, "SFA-Patch-*");
                for (int i = 0; i < dirs.Length; i++) {
                    string dir = dirs[i];
                    string leaf = Path.GetFileName(dir);
                    if (!System.Text.RegularExpressions.Regex.IsMatch(leaf, "^SFA-Patch-[a-f0-9]{32}$")) continue;
                    try {
                        FileAttributes attrs = File.GetAttributes(dir);
                        if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                        if (Directory.GetCreationTimeUtc(dir) >= cutoff) continue;
                        DeleteStaleTree(dir);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        private static void DeleteStaleTree(string directory)
        {
            InstallerEngine.RejectLinks(directory);
            string[] entries = Directory.GetFileSystemEntries(directory);
            for (int i = 0; i < entries.Length; i++) {
                InstallerEngine.RejectLinks(entries[i]);
                if (Directory.Exists(entries[i])) DeleteStaleTree(entries[i]);
                else File.Delete(entries[i]);
            }
            Directory.Delete(directory, false);
        }

        public void Dispose()
        {
            if (disposed) return; disposed = true;
            foreach (FileStream lease in locks) lease.Dispose(); locks.Clear();
            try {
                string parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp").TrimEnd(Path.DirectorySeparatorChar);
                string rootParent = String.IsNullOrEmpty(Root) ? "" : (Path.GetDirectoryName(Root) ?? "").TrimEnd(Path.DirectorySeparatorChar);
                if (!created || !String.Equals(rootParent, parent, StringComparison.OrdinalIgnoreCase) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(Root), "^SFA-Patch-[a-f0-9]{32}$")) return;
                for (int attempt = 0; attempt < 3; attempt++) {
                    try {
                        if (!Directory.Exists(Root)) break;
                        InstallerEngine.RejectLinks(Root);
                        RemoveOwnedDirectory(Root);
                        break;
                    }
                    catch (IOException) {
                        if (attempt < 2) Thread.Sleep(50);
                    }
                    catch (UnauthorizedAccessException) {
                        if (attempt < 2) Thread.Sleep(50);
                    }
                }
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
                        start.EnvironmentVariables["PSModulePath"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\Modules");
                        start.EnvironmentVariables["SFA_PATCH_CONTEXT"] = new JavaScriptSerializer().Serialize(new { Root = Root, PackagePath = workspace.Root, Action = action });
                        start.EnvironmentVariables["SFA_PATCH_ID"] = PayloadCatalog.PatchId;
                        using (Process process = new Process { StartInfo = start }) {
                            StringBuilder output = new StringBuilder(), errors = new StringBuilder();
                            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) output.AppendLine(e.Data); };
                            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) errors.AppendLine(e.Data); };
                            process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
                            if (process.ExitCode != 0) {
                                OperationResult failure = OperationResult.Failure("无法运行安装检查，请确认 Windows PowerShell 可用。", "ErrPowerShell");
                                failure.error = errors.ToString(); return failure;
                            }
                            OperationResult result = TryParseOperationResult(output.ToString());
                            if (result == null || String.IsNullOrWhiteSpace(result.message)) {
                                if (errors.Length > 0) {
                                    OperationResult failure = OperationResult.Failure("无法运行安装检查，请确认 Windows PowerShell 可用。", "ErrPowerShell");
                                    failure.error = errors.ToString(); return failure;
                                }
                                throw new InvalidDataException("无法读取安装结果。");
                            }
                            return result;
                        }
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static OperationResult TryParseOperationResult(string rawOutput)
        {
            if (String.IsNullOrWhiteSpace(rawOutput)) return null;
            string trimmed = rawOutput.Trim();
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            try {
                OperationResult parsed = serializer.Deserialize<OperationResult>(trimmed);
                if (parsed != null && !String.IsNullOrWhiteSpace(parsed.message)) return parsed;
            }
            catch (ArgumentException) { }

            string[] lines = trimmed.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0; i--) {
                string line = lines[i].Trim();
                if (!line.StartsWith("{", StringComparison.Ordinal)) continue;
                try {
                    OperationResult parsed = serializer.Deserialize<OperationResult>(line);
                    if (parsed != null && !String.IsNullOrWhiteSpace(parsed.message)) return parsed;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        public void Dispose() { selection.Dispose(); }

        private static string Pin(string name)
        {
            return Array.Find(PayloadCatalog.Files, f => f.Name == name).Hash;
        }
    }

    internal static class ShortcutCreator
    {
        private const string WorkbenchBinaryName = "ISTA离线工作台.exe";
        private const string PreviousBinaryName = "SFA安全认证补丁.exe";
        private const string ShortcutFileName = "ISTA 离线工作台.lnk";
        private const string DeployManifestName = "workbench-deploy.json";
        private const string BackupFolderName = "_manual-auth-backup";

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        internal static string DesktopOverrideForTest { get; set; }

        private sealed class DeployRecord
        {
            internal string IstaRoot;
            internal string DeployedBinaryPath;
            internal bool DeployedBinaryOwned;
            internal string ShortcutPath;
            internal bool ShortcutOwned;
        }

        internal static bool TryCreateWorkbenchShortcut(string targetExePath, string description)
        {
            try {
                if (String.IsNullOrWhiteSpace(targetExePath) || !File.Exists(targetExePath)) return false;
                string fullExe = Path.GetFullPath(targetExePath);
                InstallerEngine.RejectLinks(fullExe);
                string desktop = ResolveInteractiveDesktopDirectory();
                if (String.IsNullOrWhiteSpace(desktop)) return false;
                if (!Directory.Exists(desktop)) Directory.CreateDirectory(desktop);
                InstallerEngine.RejectLinks(desktop);
                string linkPath = Path.Combine(desktop, ShortcutFileName);
                InstallerEngine.RejectLinks(linkPath);
                if (File.Exists(linkPath) && !IsOwnedOrMatchingShortcut(linkPath, fullExe, null)) {
                    return false;
                }
                return WriteShortcutLink(linkPath, fullExe, description);
            }
            catch (Exception) {
                return false;
            }
        }

        internal static string DeployWorkbenchBinary(string istaRoot, string sourceExePath)
        {
            string fallback = ResolveSourceExecutable(sourceExePath);
            if (String.IsNullOrWhiteSpace(istaRoot)) return fallback;
            try {
                string root = NormalizeRoot(istaRoot);
                if (!Directory.Exists(root)) return fallback;
                InstallerEngine.RejectLinks(root);

                if (String.IsNullOrWhiteSpace(fallback) || !File.Exists(fallback)) return fallback;
                string fullSource = Path.GetFullPath(fallback);
                InstallerEngine.RejectLinks(fullSource);

                string destExe = Path.Combine(root, WorkbenchBinaryName);
                InstallerEngine.RejectLinks(destExe);

                DeployRecord rec = TryLoadDeployRecord(root) ?? new DeployRecord { IstaRoot = root };
                rec.IstaRoot = root;

                bool deployedOk = false;
                if (String.Equals(fullSource, destExe, StringComparison.OrdinalIgnoreCase)) {
                    deployedOk = true;
                } else {
                    try {
                        bool sameHash = File.Exists(destExe) &&
                            String.Equals(ComputeFileSha256(fullSource), ComputeFileSha256(destExe), StringComparison.OrdinalIgnoreCase);
                        if (!sameHash) {
                            string tempExe = Path.Combine(root, ".ISTA离线工作台." + Guid.NewGuid().ToString("N") + ".tmp");
                            try {
                                File.Copy(fullSource, tempExe, false);
                                InstallerEngine.RejectLinks(destExe);
                                if (File.Exists(destExe)) {
                                    File.Replace(tempExe, destExe, null, true);
                                } else {
                                    File.Move(tempExe, destExe);
                                }
                            }
                            finally {
                                try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch (Exception) { }
                            }
                        }
                        deployedOk = File.Exists(destExe);
                    }
                    catch (IOException) {
                        deployedOk = File.Exists(destExe);
                    }
                    catch (UnauthorizedAccessException) {
                        deployedOk = File.Exists(destExe);
                    }
                }

                TryDeleteStalePreviousBinary(root);

                if (deployedOk) {
                    rec.DeployedBinaryPath = destExe;
                    rec.DeployedBinaryOwned = true;
                    TrySaveDeployRecord(root, rec);
                    return destExe;
                }
                return fullSource;
            }
            catch (Exception) {
                return fallback;
            }
        }

        internal static bool TryCreateOwnedWorkbenchShortcut(string istaRoot, string sourceExePath, string description)
        {
            if (String.IsNullOrWhiteSpace(istaRoot)) return false;
            try {
                string root = NormalizeRoot(istaRoot);
                if (!Directory.Exists(root)) return false;
                InstallerEngine.RejectLinks(root);

                string targetExe = DeployWorkbenchBinary(root, sourceExePath);
                if (String.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe)) return false;
                string fullExe = Path.GetFullPath(targetExe);
                InstallerEngine.RejectLinks(fullExe);

                string desktop = ResolveInteractiveDesktopDirectory();
                if (String.IsNullOrWhiteSpace(desktop)) return false;
                if (!Directory.Exists(desktop)) Directory.CreateDirectory(desktop);
                InstallerEngine.RejectLinks(desktop);

                string linkPath = Path.Combine(desktop, ShortcutFileName);
                InstallerEngine.RejectLinks(linkPath);

                DeployRecord rec = TryLoadDeployRecord(root) ?? new DeployRecord { IstaRoot = root };
                rec.IstaRoot = root;

                if (File.Exists(linkPath) && !IsOwnedOrMatchingShortcut(linkPath, fullExe, rec)) {
                    return false;
                }

                if (!WriteShortcutLink(linkPath, fullExe, description)) {
                    return false;
                }

                rec.ShortcutPath = linkPath;
                rec.ShortcutOwned = true;
                if (String.Equals(fullExe, Path.Combine(root, WorkbenchBinaryName), StringComparison.OrdinalIgnoreCase)) {
                    rec.DeployedBinaryPath = fullExe;
                    rec.DeployedBinaryOwned = true;
                }
                TrySaveDeployRecord(root, rec);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        internal static bool HasOwnedArtifacts(string istaRoot)
        {
            if (String.IsNullOrWhiteSpace(istaRoot)) return false;
            try {
                string root = NormalizeRoot(istaRoot);
                string manifestPath = Path.Combine(root, BackupFolderName, DeployManifestName);
                if (!File.Exists(manifestPath)) return false;
                InstallerEngine.RejectLinks(manifestPath);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        internal static bool HasWorkbenchShortcut(string istaRoot)
        {
            try {
                string expectedExe = String.IsNullOrWhiteSpace(istaRoot) ? null : Path.Combine(NormalizeRoot(istaRoot), WorkbenchBinaryName);
                if (!String.IsNullOrWhiteSpace(istaRoot)) {
                    string root = NormalizeRoot(istaRoot);
                    DeployRecord rec = TryLoadDeployRecord(root);
                    if (rec != null && rec.ShortcutOwned && !String.IsNullOrWhiteSpace(rec.ShortcutPath) && File.Exists(rec.ShortcutPath)) {
                        if ((File.GetAttributes(rec.ShortcutPath) & FileAttributes.ReparsePoint) == 0 &&
                            IsValidLiveWorkbenchShortcut(rec.ShortcutPath, expectedExe, rec)) {
                            return true;
                        }
                    }
                }
                string desktop = ResolveInteractiveDesktopDirectory();
                if (String.IsNullOrWhiteSpace(desktop)) return false;
                string linkPath = Path.Combine(desktop, ShortcutFileName);
                if (!File.Exists(linkPath)) return false;
                if ((File.GetAttributes(linkPath) & FileAttributes.ReparsePoint) != 0) return false;
                return IsValidLiveWorkbenchShortcut(linkPath, expectedExe, null);
            }
            catch (Exception) {
                return false;
            }
        }

        private static bool IsValidLiveWorkbenchShortcut(string linkPath, string expectedExe, DeployRecord rec)
        {
            string target = TryReadShortcutTarget(linkPath);
            if (String.IsNullOrWhiteSpace(target)) return false;
            try {
                string fullTarget = Path.GetFullPath(target);
                if (!File.Exists(fullTarget)) return false;
                if ((File.GetAttributes(fullTarget) & FileAttributes.ReparsePoint) != 0) return false;
            }
            catch (Exception) {
                return false;
            }
            return IsOwnedOrMatchingShortcut(linkPath, expectedExe, rec);
        }

        internal static void CleanupOwnedArtifacts(string istaRoot)
        {
            if (String.IsNullOrWhiteSpace(istaRoot)) return;
            try {
                string root = NormalizeRoot(istaRoot);
                InstallerEngine.RejectLinks(root);
                TryDeleteStalePreviousBinary(root);

                DeployRecord rec = TryLoadDeployRecord(root);
                if (rec != null) {
                    if (rec.ShortcutOwned && !String.IsNullOrWhiteSpace(rec.ShortcutPath)) {
                        try {
                            string fullLink = Path.GetFullPath(rec.ShortcutPath);
                            InstallerEngine.RejectLinks(fullLink);
                            if (String.Equals(Path.GetFileName(fullLink), ShortcutFileName, StringComparison.OrdinalIgnoreCase) &&
                                File.Exists(fullLink) &&
                                IsOwnedOrMatchingShortcut(fullLink, rec.DeployedBinaryPath, rec)) {
                                File.Delete(fullLink);
                            }
                        }
                        catch (Exception) { }
                    }

                    if (rec.DeployedBinaryOwned && !String.IsNullOrWhiteSpace(rec.DeployedBinaryPath)) {
                        try {
                            string fullBin = Path.GetFullPath(rec.DeployedBinaryPath);
                            string expectedBin = Path.Combine(root, WorkbenchBinaryName);
                            string manifestPath = Path.Combine(root, BackupFolderName, DeployManifestName);
                            if (String.Equals(fullBin, expectedBin, StringComparison.OrdinalIgnoreCase)) {
                                InstallerEngine.RejectLinks(fullBin);
                                if (File.Exists(fullBin)) {
                                    try {
                                        File.Delete(fullBin);
                                    }
                                    catch (Exception ex) {
                                        if ((ex is IOException || ex is UnauthorizedAccessException) && IsCurrentProcessImage(fullBin)) {
                                            SchedulePostExitBinaryDelete(fullBin, manifestPath);
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception) { }
                    }
                }

                DeleteDeployRecord(root);
            }
            catch (Exception) { }
        }

        private static string NormalizeRoot(string istaRoot)
        {
            string full = Path.GetFullPath(istaRoot.Trim());
            return full == Path.GetPathRoot(full) ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static string ResolveSourceExecutable(string sourceExePath)
        {
            if (!String.IsNullOrWhiteSpace(sourceExePath)) return sourceExePath.Trim();
            try {
                Assembly entry = Assembly.GetEntryAssembly();
                if (entry != null && !String.IsNullOrWhiteSpace(entry.Location)) return entry.Location;
            }
            catch (Exception) { }
            try {
                using (Process current = Process.GetCurrentProcess()) {
                    if (current.MainModule != null) return current.MainModule.FileName;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static bool IsCurrentProcessImage(string fullBinaryPath)
        {
            try {
                using (Process current = Process.GetCurrentProcess()) {
                    if (current.MainModule != null && !String.IsNullOrWhiteSpace(current.MainModule.FileName)) {
                        return String.Equals(Path.GetFullPath(current.MainModule.FileName), fullBinaryPath, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch (Exception) { }
            return false;
        }

        private static void SchedulePostExitBinaryDelete(string fullBinaryPath, string manifestPath)
        {
            try {
                int currentPid;
                using (Process current = Process.GetCurrentProcess()) {
                    currentPid = current.Id;
                }
                if (currentPid <= 0) return;
                string psScript =
                    "$ErrorActionPreference='SilentlyContinue'\n" +
                    "$targetPid=[int]$env:BMA_CLEANUP_PID\n" +
                    "$targetExe=$env:BMA_CLEANUP_EXE\n" +
                    "$manifest=$env:BMA_CLEANUP_MANIFEST\n" +
                    "if($targetPid -gt 0 -and -not [string]::IsNullOrWhiteSpace($targetExe)){\n" +
                    "  Wait-Process -Id $targetPid -Timeout 86400 -ErrorAction SilentlyContinue\n" +
                    "  if(-not [string]::IsNullOrWhiteSpace($manifest) -and (Test-Path -LiteralPath $manifest)){ exit 0 }\n" +
                    "  for($i=0;$i -lt 20;$i++){\n" +
                    "    if(-not [string]::IsNullOrWhiteSpace($manifest) -and (Test-Path -LiteralPath $manifest)){ break }\n" +
                    "    if(-not (Test-Path -LiteralPath $targetExe)){ break }\n" +
                    "    $it=Get-Item -LiteralPath $targetExe -Force -ErrorAction SilentlyContinue\n" +
                    "    if($null -ne $it -and -not ($it.Attributes -band [IO.FileAttributes]::ReparsePoint)){\n" +
                    "      Remove-Item -LiteralPath $targetExe -Force -ErrorAction SilentlyContinue\n" +
                    "    }\n" +
                    "    if(-not (Test-Path -LiteralPath $targetExe)){ break }\n" +
                    "    Start-Sleep -Milliseconds 150\n" +
                    "  }\n" +
                    "}\n";
                ProcessStartInfo psi = new ProcessStartInfo {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
                    Arguments = "-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript)),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System)
                };
                psi.EnvironmentVariables["BMA_CLEANUP_PID"] = currentPid.ToString(CultureInfo.InvariantCulture);
                psi.EnvironmentVariables["BMA_CLEANUP_EXE"] = fullBinaryPath;
                psi.EnvironmentVariables["BMA_CLEANUP_MANIFEST"] = manifestPath ?? "";
                Process helper = Process.Start(psi);
                if (helper != null) helper.Dispose();
            }
            catch (Exception) { }
        }

        private static void TryDeleteStalePreviousBinary(string root)
        {
            try {
                string oldBin = Path.Combine(root, PreviousBinaryName);
                if (!File.Exists(oldBin)) return;
                InstallerEngine.RejectLinks(oldBin);
                if (!IsCurrentProcessImage(oldBin)) {
                    File.Delete(oldBin);
                }
            }
            catch (Exception) { }
        }

        private static string ResolveInteractiveDesktopDirectory()
        {
            if (!String.IsNullOrWhiteSpace(DesktopOverrideForTest)) {
                return Path.GetFullPath(DesktopOverrideForTest.Trim());
            }
            string currentDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            try {
                string currentSid = null;
                using (WindowsIdentity currentId = WindowsIdentity.GetCurrent()) {
                    if (currentId != null && currentId.User != null) currentSid = currentId.User.Value;
                }
                int sessionId;
                using (Process currentProc = Process.GetCurrentProcess()) {
                    sessionId = currentProc.SessionId;
                }
                Process[] explorers = Process.GetProcessesByName("explorer");
                try {
                    for (int i = 0; i < explorers.Length; i++) {
                        Process exp = explorers[i];
                        if (exp.SessionId != sessionId) continue;
                        string expSid = TryGetProcessOwnerSid(exp);
                        if (String.IsNullOrWhiteSpace(expSid)) continue;
                        if (String.Equals(expSid, currentSid, StringComparison.OrdinalIgnoreCase)) {
                            return currentDesktop;
                        }
                        string shellDesktop = TryReadSidDesktopPath(expSid);
                        if (!String.IsNullOrWhiteSpace(shellDesktop)) {
                            return shellDesktop;
                        }
                    }
                }
                finally {
                    for (int i = 0; i < explorers.Length; i++) explorers[i].Dispose();
                }
            }
            catch (Exception) { }
            return currentDesktop;
        }

        private static string TryGetProcessOwnerSid(Process proc)
        {
            IntPtr token = IntPtr.Zero;
            try {
                if (!OpenProcessToken(proc.Handle, 0x0008u, out token) || token == IntPtr.Zero) return null;
                using (WindowsIdentity id = new WindowsIdentity(token)) {
                    return id.User != null ? id.User.Value : null;
                }
            }
            catch (Exception) {
                return null;
            }
            finally {
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        private static string TryReadSidDesktopPath(string sid)
        {
            try {
                using (RegistryKey usersRoot = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64))
                using (RegistryKey shellFolders = usersRoot.OpenSubKey(sid + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders", false)) {
                    if (shellFolders != null) {
                        string val = shellFolders.GetValue("Desktop") as string;
                        if (!String.IsNullOrWhiteSpace(val)) {
                            string full = Path.GetFullPath(val.Trim());
                            if (Directory.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0) {
                                return full;
                            }
                        }
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        private static bool IsOwnedOrMatchingShortcut(string linkPath, string expectedExePath, DeployRecord rec)
        {
            if (rec != null && rec.ShortcutOwned && !String.IsNullOrWhiteSpace(rec.ShortcutPath) &&
                String.Equals(Path.GetFullPath(rec.ShortcutPath), Path.GetFullPath(linkPath), StringComparison.OrdinalIgnoreCase)) {
                string existingForOwned = TryReadShortcutTarget(linkPath);
                if (String.IsNullOrWhiteSpace(existingForOwned)) return true;
                string ownedLeaf = Path.GetFileName(existingForOwned);
                if (String.Equals(ownedLeaf, WorkbenchBinaryName, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(ownedLeaf, PreviousBinaryName, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
                if (!String.IsNullOrWhiteSpace(expectedExePath) &&
                    String.Equals(Path.GetFullPath(existingForOwned), Path.GetFullPath(expectedExePath), StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
                return false;
            }

            string existingTarget = TryReadShortcutTarget(linkPath);
            if (String.IsNullOrWhiteSpace(existingTarget)) return false;
            string leaf = Path.GetFileName(existingTarget);
            if (String.Equals(leaf, WorkbenchBinaryName, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(leaf, PreviousBinaryName, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
            if (!String.IsNullOrWhiteSpace(expectedExePath) &&
                String.Equals(Path.GetFullPath(existingTarget), Path.GetFullPath(expectedExePath), StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
            return false;
        }

        private static string TryReadShortcutTarget(string linkPath)
        {
            try {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;
                object shell = Activator.CreateInstance(shellType);
                try {
                    object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
                    if (shortcut == null) return null;
                    try {
                        object raw = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null);
                        return raw as string;
                    }
                    finally {
                        if (Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
                    }
                }
                finally {
                    if (Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
                }
            }
            catch (Exception) {
                return null;
            }
        }

        private static bool WriteShortcutLink(string linkPath, string fullExe, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return false;
            object shell = Activator.CreateInstance(shellType);
            try {
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
                if (shortcut == null) return false;
                try {
                    Type scType = shortcut.GetType();
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { fullExe });
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(fullExe) ?? String.Empty });
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description ?? "ISTA 离线工作台" });
                    scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                    return File.Exists(linkPath);
                }
                finally {
                    if (Marshal.IsComObject(shortcut)) {
                        Marshal.ReleaseComObject(shortcut);
                    }
                }
            }
            finally {
                if (Marshal.IsComObject(shell)) {
                    Marshal.ReleaseComObject(shell);
                }
            }
        }

        private static string ComputeFileSha256(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (SHA256 sha = SHA256.Create()) {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            }
        }

        private static DeployRecord TryLoadDeployRecord(string root)
        {
            try {
                string manifestPath = Path.Combine(root, BackupFolderName, DeployManifestName);
                if (!File.Exists(manifestPath)) return null;
                InstallerEngine.RejectLinks(manifestPath);
                string raw = File.ReadAllText(manifestPath, Encoding.UTF8);
                if (String.IsNullOrWhiteSpace(raw)) return null;
                Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
                if (d == null) return null;
                DeployRecord rec = new DeployRecord();
                object val;
                rec.IstaRoot = d.TryGetValue("istaRoot", out val) ? val as string : root;
                rec.DeployedBinaryPath = d.TryGetValue("deployedBinaryPath", out val) ? val as string : null;
                rec.DeployedBinaryOwned = d.TryGetValue("deployedBinaryOwned", out val) && val is bool && (bool)val;
                rec.ShortcutPath = d.TryGetValue("shortcutPath", out val) ? val as string : null;
                rec.ShortcutOwned = d.TryGetValue("shortcutOwned", out val) && val is bool && (bool)val;
                return rec;
            }
            catch (Exception) {
                return null;
            }
        }

        private static void TrySaveDeployRecord(string root, DeployRecord rec)
        {
            string backupRoot = Path.Combine(root, BackupFolderName);
            InstallerEngine.RejectLinks(backupRoot);

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["schemaVersion"] = 1;
            payload["istaRoot"] = root;
            payload["deployedBinaryPath"] = rec.DeployedBinaryPath ?? "";
            payload["deployedBinaryOwned"] = rec.DeployedBinaryOwned;
            payload["shortcutPath"] = rec.ShortcutPath ?? "";
            payload["shortcutOwned"] = rec.ShortcutOwned;
            payload["updatedUtc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

            byte[] bytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(payload));
            string manifestPath = Path.Combine(backupRoot, DeployManifestName);

            if (WorkbenchStorage.IsAdministrator()) {
                using (PathGuard pg = new PathGuard()) {
                    if (!Directory.Exists(backupRoot)) {
                        pg.CreatePrivateTree(backupRoot);
                    } else {
                        pg.Pin(backupRoot);
                    }
                    string tempPath = Path.Combine(backupRoot, "workbench-deploy." + Guid.NewGuid().ToString("N") + ".tmp");
                    try {
                        using (FileStream fs = pg.WriteNew(tempPath)) {
                            fs.Write(bytes, 0, bytes.Length);
                            fs.Flush(true);
                        }
                        pg.Replace(tempPath, manifestPath);
                    }
                    finally {
                        try { if (File.Exists(tempPath)) pg.Delete(tempPath); } catch (Exception) { }
                    }
                }
            } else {
                if (!Directory.Exists(backupRoot)) Directory.CreateDirectory(backupRoot);
                WorkbenchStorage.WriteProtectedFileAtomic(backupRoot, manifestPath, bytes);
            }
        }

        private static void DeleteDeployRecord(string root)
        {
            try {
                string backupRoot = Path.Combine(root, BackupFolderName);
                string manifestPath = Path.Combine(backupRoot, DeployManifestName);
                if (!File.Exists(manifestPath)) return;
                InstallerEngine.RejectLinks(manifestPath);
                if (WorkbenchStorage.IsAdministrator()) {
                    using (PathGuard pg = new PathGuard()) {
                        pg.Pin(backupRoot);
                        pg.Delete(manifestPath);
                    }
                } else {
                    File.Delete(manifestPath);
                }
            }
            catch (Exception) { }
        }
    }
}
