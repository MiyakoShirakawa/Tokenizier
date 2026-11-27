using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Bridge.IstaManualAuth
{
    internal sealed class WorkbenchProcessStatus
    {
        internal int Pid;
        internal string Vin = String.Empty;
        internal int AutoFeedCount;
        internal string LastKind = String.Empty;
        internal string UpdatedUtc = String.Empty;
    }

    internal static class WorkbenchStorage
    {
        private const string CompanyDirName = "BridgeMobility";
        private const string WorkbenchDirName = "IstaWorkbench";
        private const string SharedReadSddl = "O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;AU)";
        private const string StatusWriteSddl = "O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1301ff;;;AU)";
        private const string HighIntegritySacl = "S:(ML;OICI;NW;;;HI)";
        private const string MediumIntegritySacl = "S:(ML;OICI;NW;;;ME)";

        internal static string OverrideRootForTest { get; set; }
        internal static bool EnforceAclsInTest { get; set; }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr descriptor, out uint size);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetSecurityDescriptorSacl(IntPtr descriptor, out bool present, out IntPtr sacl, out bool defaulted);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint SetNamedSecurityInfo(string path, int type, uint information, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        internal static string WorkbenchRoot
        {
            get
            {
                if (!String.IsNullOrWhiteSpace(OverrideRootForTest)) {
                    return Path.GetFullPath(OverrideRootForTest.Trim());
                }
                string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                return Path.Combine(programData, CompanyDirName, WorkbenchDirName);
            }
        }

        internal static string SettingsPath
        {
            get { return Path.Combine(WorkbenchRoot, "settings.json"); }
        }

        internal static string VehicleBagsRoot
        {
            get { return Path.Combine(WorkbenchRoot, "VehicleBags"); }
        }

        internal static string RuntimeStatusRoot
        {
            get { return Path.Combine(WorkbenchRoot, "Status"); }
        }

        internal static bool IsAdministrator()
        {
            try {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent()) {
                    if (id == null) return false;
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch (Exception) {
                return false;
            }
        }

        internal static void RejectReparseAncestors(string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            string root = Path.GetPathRoot(full);
            string cursor = full;
            while (!String.IsNullOrEmpty(cursor) && !String.Equals(cursor, root, StringComparison.OrdinalIgnoreCase)) {
                if (File.Exists(cursor) || Directory.Exists(cursor)) {
                    if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0) {
                        throw new IOException("Reparse points are not allowed in workbench paths: " + cursor);
                    }
                }
                string parent = Path.GetDirectoryName(cursor);
                if (String.Equals(parent, cursor, StringComparison.OrdinalIgnoreCase)) break;
                cursor = parent;
            }
        }

        internal static void EnsureChildPathSafe(string root, string candidate)
        {
            string cleanRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string cleanCandidate = Path.GetFullPath(candidate);
            if (!String.Equals(cleanRoot, cleanCandidate, StringComparison.OrdinalIgnoreCase) &&
                !cleanCandidate.StartsWith(cleanRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
                throw new IOException("Workbench path escaped root directory.");
            }
            RejectReparseAncestors(cleanCandidate);
        }

        internal static bool TryEnsureSharedProtectedRoot()
        {
            return EnsureProtectedLayout(false);
        }

        internal static void EnsureSharedProtectedRootForAdminWrite()
        {
            EnsureProtectedLayout(true);
        }

        private static bool EnsureProtectedLayout(bool throwOnError)
        {
            try {
                string root = WorkbenchRoot;
                string companyDir = Path.GetDirectoryName(root);
                bool protectAcls = IsAdministrator() && (String.IsNullOrWhiteSpace(OverrideRootForTest) || EnforceAclsInTest);
                if (!String.IsNullOrEmpty(companyDir)) {
                    RejectReparseAncestors(companyDir);
                    EnsureDirectoryWithOptionalSddl(companyDir, protectAcls ? SharedReadSddl : null, protectAcls ? HighIntegritySacl : null);
                }
                RejectReparseAncestors(root);

                EnsureDirectoryWithOptionalSddl(root, protectAcls ? SharedReadSddl : null, protectAcls ? HighIntegritySacl : null);
                EnsureDirectoryWithOptionalSddl(VehicleBagsRoot, protectAcls ? SharedReadSddl : null, protectAcls ? HighIntegritySacl : null);
                EnsureDirectoryWithOptionalSddl(RuntimeStatusRoot, protectAcls ? StatusWriteSddl : null, protectAcls ? MediumIntegritySacl : null);
                return true;
            }
            catch (Exception) {
                if (throwOnError) throw;
                return false;
            }
        }

        private static void EnsureDirectoryWithOptionalSddl(string dir, string sddl, string integritySacl)
        {
            RejectReparseAncestors(dir);
            if (!Directory.Exists(dir)) {
                if (!String.IsNullOrEmpty(sddl)) {
                    DirectorySecurity ds = new DirectorySecurity();
                    ds.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access);
                    Directory.CreateDirectory(dir, ds);
                } else {
                    Directory.CreateDirectory(dir);
                }
            } else if (!String.IsNullOrEmpty(sddl)) {
                DirectorySecurity ds = new DirectorySecurity();
                ds.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access);
                Directory.SetAccessControl(dir, ds);
            }
            RejectReparseAncestors(dir);
            if (!String.IsNullOrEmpty(integritySacl)) {
                ApplyIntegritySacl(dir, integritySacl);
            }
        }

        private static void ApplyIntegritySacl(string path, string saclSddl)
        {
            IntPtr descriptor;
            uint size;
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor(saclSddl, 1, out descriptor, out size)) {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            try {
                bool present, defaulted;
                IntPtr sacl;
                if (!GetSecurityDescriptorSacl(descriptor, out present, out sacl, out defaulted) || !present) {
                    throw new InvalidOperationException("Failed to extract integrity SACL.");
                }
                uint err = SetNamedSecurityInfo(path, 1, 0x10u, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl);
                if (err != 0) {
                    throw new Win32Exception((int)err);
                }
            }
            finally {
                LocalFree(descriptor);
            }
        }

        internal static void WriteProtectedFileAtomic(string rootDir, string targetPath, byte[] bytes)
        {
            EnsureChildPathSafe(rootDir, targetPath);
            string dir = Path.GetDirectoryName(targetPath);
            if (!String.IsNullOrEmpty(dir)) {
                RejectReparseAncestors(dir);
                Directory.CreateDirectory(dir);
            }
            string temp = Path.Combine(dir ?? rootDir, "." + Path.GetFileName(targetPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (FileStream fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                RejectReparseAncestors(targetPath);
                if (File.Exists(targetPath)) {
                    File.Replace(temp, targetPath, null, true);
                } else {
                    File.Move(temp, targetPath);
                }
            }
            finally {
                try {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch (Exception) { }
            }
        }
    }

    internal static class WorkbenchRuntimeStatus
    {
        private const int MaxCount = 10000;
        private static readonly object StatusGate = new object();

        internal static string GetStatusFilePath(int pid)
        {
            return Path.Combine(WorkbenchStorage.RuntimeStatusRoot, "ista-" + pid.ToString(CultureInfo.InvariantCulture) + ".json");
        }

        internal static void RecordAutoFeed(string vin, string kind)
        {
            try {
                int pid;
                using (Process current = Process.GetCurrentProcess()) {
                    pid = current.Id;
                }
                RecordAutoFeedForProcess(pid, vin, kind);
            }
            catch (Exception) { }
        }

        internal static void RecordAutoFeedForProcess(int pid, string vin, string kind)
        {
            if (pid <= 0) return;
            lock (StatusGate) {
                try {
                    WorkbenchStorage.TryEnsureSharedProtectedRoot();
                    WorkbenchProcessStatus prev = ReadForProcess(pid);
                    int nextCount = prev != null ? prev.AutoFeedCount + 1 : 1;
                    if (nextCount > MaxCount) nextCount = MaxCount;
                    string cleanVin = SanitizeVin(vin);
                    string cleanKind = SanitizeToken(kind, 40);

                    JsonObject obj = new JsonObject();
                    obj["pid"] = JsonValue.FromInt64(pid);
                    obj["vin"] = JsonValue.FromString(cleanVin);
                    obj["autoFeedCount"] = JsonValue.FromInt64(nextCount);
                    obj["lastKind"] = JsonValue.FromString(cleanKind);
                    obj["updatedUtc"] = JsonValue.FromString(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                    byte[] bytes = new UTF8Encoding(false).GetBytes(obj.ToCompactString());
                    WorkbenchStorage.WriteProtectedFileAtomic(WorkbenchStorage.RuntimeStatusRoot, GetStatusFilePath(pid), bytes);
                }
                catch (Exception) { }
            }
        }

        internal static WorkbenchProcessStatus ReadForProcess(int pid)
        {
            if (pid <= 0) return null;
            try {
                string path = GetStatusFilePath(pid);
                if (!File.Exists(path)) return null;
                WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.RuntimeStatusRoot, path);
                FileInfo info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0 || info.Length > 4096 || (info.Attributes & FileAttributes.ReparsePoint) != 0) {
                    return null;
                }
                string raw = File.ReadAllText(path, new UTF8Encoding(false, true));
                JsonObject obj = StrictJson.ParseObject(raw);
                JsonNode pidNode = obj["pid"];
                long? parsedPid = pidNode != null ? pidNode.AsInt64() : null;
                if (!parsedPid.HasValue || parsedPid.Value != pid) return null;

                JsonNode countNode = obj["autoFeedCount"];
                long? countVal = countNode != null ? countNode.AsInt64() : null;
                int count = 0;
                if (countVal.HasValue && countVal.Value >= 0) {
                    count = countVal.Value > MaxCount ? MaxCount : (int)countVal.Value;
                }

                JsonNode vinNode = obj["vin"];
                JsonNode kindNode = obj["lastKind"];
                JsonNode updatedNode = obj["updatedUtc"];

                return new WorkbenchProcessStatus {
                    Pid = pid,
                    Vin = SanitizeVin(vinNode != null ? vinNode.AsString() : null),
                    AutoFeedCount = count,
                    LastKind = SanitizeToken(kindNode != null ? kindNode.AsString() : null, 40),
                    UpdatedUtc = SanitizeToken(updatedNode != null ? updatedNode.AsString() : null, 40)
                };
            }
            catch (Exception) {
                return null;
            }
        }

        internal static void CleanupForProcess(int pid)
        {
            if (pid <= 0) return;
            try {
                string path = GetStatusFilePath(pid);
                if (!File.Exists(path)) return;
                WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.RuntimeStatusRoot, path);
                File.Delete(path);
            }
            catch (Exception) { }
        }

        private static string SanitizeVin(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            StringBuilder sb = new StringBuilder(17);
            string trimmed = raw.Trim().ToUpperInvariant();
            for (int i = 0; i < trimmed.Length && sb.Length < 17; i++) {
                char c = trimmed[i];
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) sb.Append(c);
            }
            return sb.ToString();
        }

        private static string SanitizeToken(string raw, int maxLen)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            StringBuilder sb = new StringBuilder(Math.Min(maxLen, raw.Length));
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++) {
                char c = raw[i];
                if (c >= 0x20 && c <= 0x7E) sb.Append(c);
            }
            return sb.ToString().Trim();
        }
    }
}
