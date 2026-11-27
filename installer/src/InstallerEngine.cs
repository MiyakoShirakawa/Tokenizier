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
            try {
                string path = SettingsPath;
                InstallerEngine.RejectLinks(path);
                if (!File.Exists(path)) return s;
                Dictionary<string, object> dict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                if (dict != null) {
                    object val;
                    if (dict.TryGetValue("language", out val) && val is string) s.Language = (string)val;
                    if (dict.TryGetValue("lastIstaPath", out val) && val is string) s.LastIstaPath = (string)val;
                    if (dict.TryGetValue("watchEnabled", out val) && val is bool) s.WatchEnabled = (bool)val;
                    if (dict.TryGetValue("watchDirectory", out val) && val is string) s.WatchDirectory = (string)val;
                    if (dict.TryGetValue("autoExportToWatch", out val) && val is bool) s.AutoExportToWatch = (bool)val;
                    if (dict.TryGetValue("timeoutSeconds", out val) && (val is int || val is long || val is decimal)) {
                        s.TimeoutSeconds = ClampTimeout(Convert.ToInt32(val, System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
            }
            catch (Exception) { }
            return s;
        }

        internal static void SaveFields(string language, string lastIstaPath)
        {
            try {
                Dictionary<string, object> dict = LoadRawDictionary();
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
                Dictionary<string, object> dict = LoadRawDictionary();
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

            string trimmed = candidate.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }
            if (trimmed.Length < 3 || !Char.IsLetter(trimmed[0]) || trimmed[1] != ':' || (trimmed[2] != '\\' && trimmed[2] != '/')) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            string full;
            string root;
            try {
                full = Path.GetFullPath(trimmed);
                root = Path.GetPathRoot(full);
            }
            catch (Exception) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            string normFull = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normRoot = String.IsNullOrEmpty(root) ? "" : root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (String.IsNullOrEmpty(root) || String.Equals(normFull, normRoot, StringComparison.OrdinalIgnoreCase)) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            try {
                if (new DriveInfo(root).DriveType == DriveType.Network) {
                    errorKey = "ErrWatchDirInvalid";
                    return false;
                }
            }
            catch (Exception) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            if (IsSystemDirectory(normFull)) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            try {
                string check = full;
                while (!String.IsNullOrEmpty(check) && !String.Equals(check, root, StringComparison.OrdinalIgnoreCase)) {
                    if (Directory.Exists(check) || File.Exists(check)) {
                        if ((File.GetAttributes(check) & FileAttributes.ReparsePoint) != 0) {
                            errorKey = "ErrWatchDirReparse";
                            return false;
                        }
                    }
                    check = Path.GetDirectoryName(check);
                }
            }
            catch (Exception) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            if (File.Exists(full)) {
                errorKey = "ErrWatchDirInvalid";
                return false;
            }

            if (watchEnabled && !Directory.Exists(full)) {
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

        private static bool IsSystemDirectory(string normFull)
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar);
            string pfDir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd(Path.DirectorySeparatorChar);
            string pf86Dir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd(Path.DirectorySeparatorChar);
            string pdDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd(Path.DirectorySeparatorChar);

            if (IsSameOrInside(normFull, winDir)) return true;
            if (IsSameOrInside(normFull, pfDir)) return true;
            if (!String.IsNullOrEmpty(pf86Dir) && IsSameOrInside(normFull, pf86Dir)) return true;
            if (!String.IsNullOrEmpty(pdDir) && String.Equals(normFull, pdDir, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsSameOrInside(string candidate, string systemRoot)
        {
            if (String.IsNullOrEmpty(systemRoot)) return false;
            if (String.Equals(candidate, systemRoot, StringComparison.OrdinalIgnoreCase)) return true;
            return candidate.StartsWith(systemRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static Dictionary<string, object> LoadRawDictionary()
        {
            string path = SettingsPath;
            InstallerEngine.RejectLinks(path);
            if (File.Exists(path)) {
                try {
                    Dictionary<string, object> existing = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                    if (existing != null) return existing;
                }
                catch (Exception) { }
            }
            return new Dictionary<string, object>();
        }

        private static void WriteRawDictionary(Dictionary<string, object> dict)
        {
            WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
            string path = SettingsPath;
            InstallerEngine.RejectLinks(path);
            byte[] bytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(dict));
            WorkbenchStorage.WriteProtectedFileAtomic(WorkbenchStorage.WorkbenchRoot, path, bytes);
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

    internal static class ShortcutCreator
    {
        internal static string DesktopOverrideForTest { get; set; }

        internal static bool TryCreateWorkbenchShortcut(string targetExePath, string description)
        {
            try {
                if (String.IsNullOrWhiteSpace(targetExePath) || !File.Exists(targetExePath)) return false;
                string fullExe = Path.GetFullPath(targetExePath);
                InstallerEngine.RejectLinks(fullExe);
                string desktop = !String.IsNullOrWhiteSpace(DesktopOverrideForTest)
                    ? Path.GetFullPath(DesktopOverrideForTest.Trim())
                    : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (String.IsNullOrWhiteSpace(desktop)) return false;
                if (!Directory.Exists(desktop)) Directory.CreateDirectory(desktop);
                InstallerEngine.RejectLinks(desktop);
                string linkPath = Path.Combine(desktop, "ISTA 离线工作台.lnk");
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
                        if (System.Runtime.InteropServices.Marshal.IsComObject(shortcut)) {
                            System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);
                        }
                    }
                }
                finally {
                    if (System.Runtime.InteropServices.Marshal.IsComObject(shell)) {
                        System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
                    }
                }
            }
            catch (Exception) {
                return false;
            }
        }
    }
}
