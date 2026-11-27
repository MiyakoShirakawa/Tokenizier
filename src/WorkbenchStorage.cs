using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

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
        internal static bool? ForceAdminForTest { get; set; }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr descriptor, out uint size);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetSecurityDescriptorSacl(IntPtr descriptor, out bool present, out IntPtr sacl, out bool defaulted);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint SetNamedSecurityInfo(string path, int type, uint information, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILE_DISPOSITION_INFO
        {
            public byte DeleteFile;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out BY_HANDLE_FILE_INFORMATION lpFileInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(
            SafeFileHandle hFile,
            int FileInformationClass,
            ref FILE_DISPOSITION_INFO lpFileInformation,
            uint dwBufferSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle hFile,
            StringBuilder lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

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

        internal static string RecentRequestsRoot
        {
            get { return Path.Combine(WorkbenchRoot, "RecentRequests"); }
        }

        internal static string UserVehicleBagsRoot
        {
            get
            {
                if (!String.IsNullOrWhiteSpace(OverrideRootForTest)) {
                    return Path.Combine(WorkbenchRoot, "UserVehicleBags");
                }
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(localAppData, CompanyDirName, WorkbenchDirName, "UserVehicleBags");
            }
        }

        internal static string UserSettingsPath
        {
            get
            {
                if (!String.IsNullOrWhiteSpace(OverrideRootForTest)) {
                    return Path.Combine(WorkbenchRoot, "UserSettings", "user-settings.json");
                }
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(localAppData, CompanyDirName, WorkbenchDirName, "user-settings.json");
            }
        }

        internal static bool IsAdministrator()
        {
            if (ForceAdminForTest.HasValue) {
                return ForceAdminForTest.Value;
            }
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

        internal static bool TryValidateWatchDirectory(string candidate, out string normalizedPath, out string errorKey)
        {
            normalizedPath = String.Empty;
            errorKey = null;
            if (String.IsNullOrWhiteSpace(candidate)) {
                errorKey = "ErrWatchDirRequired";
                return false;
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
            string normRoot = String.IsNullOrEmpty(root) ? String.Empty : root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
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

            if (IsDisallowedSystemWatchDirectory(normFull)) {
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
                    string parent = Path.GetDirectoryName(check);
                    if (String.Equals(parent, check, StringComparison.OrdinalIgnoreCase)) break;
                    check = parent;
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

            if (IsIstaWatchDirectory(normFull, root)) {
                errorKey = "ErrWatchDirIsta";
                return false;
            }

            normalizedPath = normFull;
            return true;
        }

        private static bool IsDisallowedSystemWatchDirectory(string normFull)
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string pfDir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string pf86Dir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string pdDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string wbDir = WorkbenchRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (IsSameOrInsideDirectory(normFull, winDir)) return true;
            if (IsSameOrInsideDirectory(normFull, sysDir)) return true;
            if (IsSameOrInsideDirectory(normFull, pfDir)) return true;
            if (IsSameOrInsideDirectory(normFull, pf86Dir)) return true;
            if (IsSameOrInsideDirectory(normFull, wbDir)) return true;
            if (!String.IsNullOrEmpty(pdDir) && String.Equals(normFull, pdDir, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsIstaWatchDirectory(string normFull, string root)
        {
            try {
                string cursor = normFull;
                while (!String.IsNullOrEmpty(cursor) && !String.Equals(cursor, root, StringComparison.OrdinalIgnoreCase)) {
                    if (File.Exists(Path.Combine(cursor, @"TesterGUI\bin\Release\ISTAGUI.exe")) ||
                        File.Exists(Path.Combine(cursor, "ISTAGUI.exe"))) {
                        return true;
                    }
                    string parent = Path.GetDirectoryName(cursor);
                    if (String.Equals(parent, cursor, StringComparison.OrdinalIgnoreCase)) break;
                    cursor = parent;
                }
            }
            catch (Exception) { }

            return false;
        }

        internal static void DeleteUserSettingsOverlay()
        {
            try {
                string userPath = UserSettingsPath;
                if (String.IsNullOrEmpty(userPath) || !File.Exists(userPath)) return;
                string userDir = Path.GetDirectoryName(userPath);
                if (String.IsNullOrEmpty(userDir)) return;
                DeleteFileSafe(userDir, userPath);
            }
            catch (Exception) { }
        }

        private static bool IsSameOrInsideDirectory(string candidate, string rootDir)
        {
            if (String.IsNullOrEmpty(rootDir)) return false;
            if (String.Equals(candidate, rootDir, StringComparison.OrdinalIgnoreCase)) return true;
            return candidate.StartsWith(rootDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        internal static void SweepStaleRuntimeStatuses()
        {
            WorkbenchRuntimeStatus.SweepStale();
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
                bool protectAcls = IsAdministrator() && !ForceAdminForTest.HasValue && (String.IsNullOrWhiteSpace(OverrideRootForTest) || EnforceAclsInTest);
                if (!String.IsNullOrEmpty(companyDir)) {
                    RejectReparseAncestors(companyDir);
                    EnsureDirectoryWithOptionalSddl(companyDir, protectAcls ? SharedReadSddl : null, protectAcls ? HighIntegritySacl : null);
                }
                RejectReparseAncestors(root);

                EnsureDirectoryWithOptionalSddl(root, protectAcls ? SharedReadSddl : null, protectAcls ? HighIntegritySacl : null);
                EnsureDirectoryWithOptionalSddl(VehicleBagsRoot, protectAcls ? SharedReadSddl : null, protectAcls ? HighIntegritySacl : null);
                EnsureDirectoryWithOptionalSddl(RuntimeStatusRoot, protectAcls ? StatusWriteSddl : null, protectAcls ? MediumIntegritySacl : null);
                EnsureDirectoryWithOptionalSddl(RecentRequestsRoot, protectAcls ? StatusWriteSddl : null, protectAcls ? MediumIntegritySacl : null);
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

        internal static SafeFileHandle PinNoReparseDirectory(string dirPath)
        {
            RejectReparseAncestors(dirPath);
            SafeFileHandle handle = CreateFileW(dirPath, 0x00100081u, 3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero);
            if (handle.IsInvalid) {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(err);
            }
            BY_HANDLE_FILE_INFORMATION info;
            if (!GetFileInformationByHandle(handle, out info)) {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(err);
            }
            if ((info.FileAttributes & 0x400u) != 0 || (info.FileAttributes & 0x10u) == 0) {
                handle.Dispose();
                throw new IOException("Target directory is invalid or a reparse point.");
            }
            return handle;
        }

        internal static string GetFinalPathStrict(SafeFileHandle handle)
        {
            StringBuilder sb = new StringBuilder(1024);
            uint len = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0u);
            if (len == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (len >= sb.Capacity) {
                sb = new StringBuilder((int)len + 16);
                len = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0u);
                if (len == 0 || len >= sb.Capacity) throw new IOException("Final path resolution failed.");
            }
            return sb.ToString();
        }

        internal static void VerifyHandleInsideRoot(SafeFileHandle rootHandle, SafeFileHandle childHandle)
        {
            string rootFinal = GetFinalPathStrict(rootHandle).TrimEnd(Path.DirectorySeparatorChar);
            string childFinal = GetFinalPathStrict(childHandle);
            if (!String.Equals(rootFinal, childFinal, StringComparison.OrdinalIgnoreCase) &&
                !childFinal.StartsWith(rootFinal + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
                throw new IOException("Resolved handle escaped protected root directory.");
            }
        }

        internal static byte[] ReadFileBytesSafe(string rootDir, string filePath, int maxBytes)
        {
            EnsureChildPathSafe(rootDir, filePath);
            using (SafeFileHandle rootPin = PinNoReparseDirectory(rootDir))
            using (SafeFileHandle fileHandle = CreateFileW(filePath, 0x80000000u, 1u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero)) {
                if (fileHandle.IsInvalid) {
                    int err = Marshal.GetLastWin32Error();
                    throw new Win32Exception(err);
                }
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(fileHandle, out info)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                if ((info.FileAttributes & 0x400u) != 0 || (info.FileAttributes & 0x10u) != 0) {
                    throw new IOException("Target file is a directory or reparse point.");
                }
                VerifyHandleInsideRoot(rootPin, fileHandle);
                ulong size = ((ulong)info.FileSizeHigh << 32) | info.FileSizeLow;
                if (size == 0 || size > (ulong)maxBytes) {
                    throw new IOException("File size exceeds allowed bounds.");
                }
                using (FileStream fs = new FileStream(fileHandle, FileAccess.Read, 8192, false))
                using (MemoryStream ms = new MemoryStream((int)size)) {
                    byte[] buf = new byte[8192];
                    int read;
                    while ((read = fs.Read(buf, 0, buf.Length)) > 0) {
                        if (ms.Length + read > maxBytes) throw new IOException("File exceeded bound during read.");
                        ms.Write(buf, 0, read);
                    }
                    return ms.ToArray();
                }
            }
        }

        internal static bool DeleteFileSafe(string rootDir, string filePath)
        {
            EnsureChildPathSafe(rootDir, filePath);
            using (SafeFileHandle rootPin = PinNoReparseDirectory(rootDir))
            using (SafeFileHandle fileHandle = CreateFileW(filePath, 0x00010080u, 7u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero)) {
                if (fileHandle.IsInvalid) {
                    int err = Marshal.GetLastWin32Error();
                    if (err == 2 || err == 3) return false;
                    throw new Win32Exception(err);
                }
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(fileHandle, out info)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                if ((info.FileAttributes & 0x400u) != 0 || (info.FileAttributes & 0x10u) != 0) {
                    throw new IOException("Refusing to unlink reparse point or directory.");
                }
                VerifyHandleInsideRoot(rootPin, fileHandle);
                FILE_DISPOSITION_INFO disp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
                if (!SetFileInformationByHandle(fileHandle, 4, ref disp, 1u)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return true;
            }
        }

        internal static void DeleteDirectoryTreeSafe(string rootDir, string dirPath)
        {
            EnsureChildPathSafe(rootDir, dirPath);
            using (SafeFileHandle rootPin = PinNoReparseDirectory(rootDir)) {
                DeleteDirectoryUnderPinnedParent(rootPin, dirPath);
            }
        }

        private static void DeleteDirectoryUnderPinnedParent(SafeFileHandle parentPin, string dirPath)
        {
            string[] subDirs;
            using (SafeFileHandle dirPin = CreateFileW(dirPath, 0x00100081u, 3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero)) {
                if (dirPin.IsInvalid) {
                    int err = Marshal.GetLastWin32Error();
                    if (err == 2 || err == 3) return;
                    throw new Win32Exception(err);
                }
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(dirPin, out info)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                if ((info.FileAttributes & 0x400u) != 0 || (info.FileAttributes & 0x10u) == 0) {
                    throw new IOException("Target directory is not a valid physical directory.");
                }
                VerifyHandleInsideRoot(parentPin, dirPin);
                string[] files = Directory.GetFiles(dirPath);
                for (int i = 0; i < files.Length; i++) {
                    EnsureChildPathSafe(dirPath, files[i]);
                    using (SafeFileHandle childHandle = CreateFileW(files[i], 0x00010080u, 7u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero)) {
                        if (childHandle.IsInvalid) {
                            int cerr = Marshal.GetLastWin32Error();
                            if (cerr == 2 || cerr == 3) continue;
                            throw new Win32Exception(cerr);
                        }
                        BY_HANDLE_FILE_INFORMATION cinfo;
                        if (!GetFileInformationByHandle(childHandle, out cinfo)) {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                        if ((cinfo.FileAttributes & 0x400u) != 0 || (cinfo.FileAttributes & 0x10u) != 0) {
                            throw new IOException("Child entry is a reparse point or directory.");
                        }
                        VerifyHandleInsideRoot(dirPin, childHandle);
                        FILE_DISPOSITION_INFO cdisp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
                        if (!SetFileInformationByHandle(childHandle, 4, ref cdisp, 1u)) {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                    }
                }
                subDirs = Directory.GetDirectories(dirPath);
                for (int i = 0; i < subDirs.Length; i++) {
                    EnsureChildPathSafe(dirPath, subDirs[i]);
                    DeleteDirectoryUnderPinnedParent(dirPin, subDirs[i]);
                }
            }
            using (SafeFileHandle delDirHandle = CreateFileW(dirPath, 0x00010080u, 7u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero)) {
                if (delDirHandle.IsInvalid) {
                    int derr = Marshal.GetLastWin32Error();
                    if (derr == 2 || derr == 3) return;
                    throw new Win32Exception(derr);
                }
                BY_HANDLE_FILE_INFORMATION dinfo;
                if (!GetFileInformationByHandle(delDirHandle, out dinfo)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                if ((dinfo.FileAttributes & 0x400u) != 0 || (dinfo.FileAttributes & 0x10u) == 0) {
                    throw new IOException("Target directory became a reparse point.");
                }
                VerifyHandleInsideRoot(parentPin, delDirHandle);
                FILE_DISPOSITION_INFO ddisp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
                if (!SetFileInformationByHandle(delDirHandle, 4, ref ddisp, 1u)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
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
            lock (StatusGate) {
                try {
                    string root = WorkbenchStorage.RuntimeStatusRoot;
                    if (!Directory.Exists(root)) return;
                    string path = GetStatusFilePath(pid);
                    if (!File.Exists(path)) return;
                    WorkbenchStorage.DeleteFileSafe(root, path);
                }
                catch (Exception) { }
            }
        }

        internal static void SweepStale()
        {
            lock (StatusGate) {
                try {
                    string root = WorkbenchStorage.RuntimeStatusRoot;
                    if (!Directory.Exists(root)) return;
                    WorkbenchStorage.RejectReparseAncestors(root);
                    string[] files = Directory.GetFiles(root, "ista-*.json");
                    for (int i = 0; i < files.Length; i++) {
                        string file = files[i];
                        string name = Path.GetFileName(file);
                        if (String.IsNullOrEmpty(name) ||
                            !name.StartsWith("ista-", StringComparison.OrdinalIgnoreCase) ||
                            !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
                            continue;
                        }
                        string numPart = name.Substring(5, name.Length - 10);
                        int pid;
                        if (!Int32.TryParse(numPart, NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid <= 0) {
                            continue;
                        }
                        if (!IsProcessAlive(pid)) {
                            try {
                                WorkbenchStorage.DeleteFileSafe(root, file);
                            }
                            catch (Exception) { }
                        }
                    }
                }
                catch (Exception) { }
            }
        }

        private static bool IsProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            try {
                using (Process proc = Process.GetProcessById(pid)) {
                    try {
                        return !proc.HasExited;
                    }
                    catch (Win32Exception) {
                        return true;
                    }
                    catch (InvalidOperationException) {
                        return false;
                    }
                }
            }
            catch (ArgumentException) {
                return false;
            }
            catch (Exception) {
                return false;
            }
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

    internal sealed class RecentRequestEntry
    {
        internal string Id = String.Empty;
        internal string Vin = String.Empty;
        internal string Kind = String.Empty;
        internal string DefaultFileName = String.Empty;
        internal string TargetsSummary = String.Empty;
        internal string Sha256 = String.Empty;
        internal DateTime CreatedUtc = DateTime.MinValue;
        internal int ByteCount;
    }

    internal static class RequestHistoryStore
    {
        private const int MaxEntries = 20;
        private const int MaxPayloadBytes = 2 * 1024 * 1024;
        private static readonly object HistoryGate = new object();

        internal static void Record(string vin, string kind, string defaultFileName, string targetsSummary, byte[] payloadBytes)
        {
            if (payloadBytes == null || payloadBytes.Length == 0 || payloadBytes.Length > MaxPayloadBytes) return;
            lock (HistoryGate) {
                try {
                    if (!WorkbenchStorage.TryEnsureSharedProtectedRoot()) {
                        if (!WorkbenchStorage.IsAdministrator()) {
                            string dir = WorkbenchStorage.RecentRequestsRoot;
                            WorkbenchStorage.RejectReparseAncestors(dir);
                            if (!Directory.Exists(dir)) return;
                        } else {
                            return;
                        }
                    }
                    string root = WorkbenchStorage.RecentRequestsRoot;
                    WorkbenchStorage.RejectReparseAncestors(root);
                    if (!Directory.Exists(root)) Directory.CreateDirectory(root);

                    string sha = ComputeSha256(payloadBytes);
                    string cleanKind = SanitizeShort(kind, 40);
                    string cleanVin = SanitizeVin(vin);
                    string cleanFile = SanitizeFileName(defaultFileName);
                    if (String.IsNullOrEmpty(cleanFile)) cleanFile = "request.json";
                    string cleanTargets = SanitizeShort(targetsSummary, 160);

                    IList<RecentRequestEntry> existing = ListRecentInternal(root);
                    for (int i = 0; i < existing.Count; i++) {
                        if (String.Equals(existing[i].Sha256, sha, StringComparison.OrdinalIgnoreCase) &&
                            String.Equals(existing[i].Kind, cleanKind, StringComparison.OrdinalIgnoreCase)) {
                            DeleteEntryFiles(root, existing[i].Id);
                        }
                    }

                    DateTime now = DateTime.UtcNow;
                    string id = now.Ticks.ToString("D20", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    string reqPath = Path.Combine(root, id + ".req");
                    string metaPath = Path.Combine(root, id + ".meta.json");

                    JsonObject meta = new JsonObject();
                    meta["schemaVersion"] = JsonValue.FromInt64(1);
                    meta["id"] = JsonValue.FromString(id);
                    meta["vin"] = JsonValue.FromString(cleanVin);
                    meta["kind"] = JsonValue.FromString(cleanKind);
                    meta["defaultFileName"] = JsonValue.FromString(cleanFile);
                    meta["targetsSummary"] = JsonValue.FromString(cleanTargets);
                    meta["sha256"] = JsonValue.FromString(sha);
                    meta["createdUtc"] = JsonValue.FromString(now.ToString("o", CultureInfo.InvariantCulture));
                    meta["byteCount"] = JsonValue.FromInt64(payloadBytes.Length);

                    WorkbenchStorage.WriteProtectedFileAtomic(root, reqPath, payloadBytes);
                    WorkbenchStorage.WriteProtectedFileAtomic(root, metaPath, new UTF8Encoding(false).GetBytes(meta.ToCompactString()));

                    TrimOldEntries(root);
                }
                catch (Exception) { }
            }
        }

        internal static IList<RecentRequestEntry> ListRecent()
        {
            lock (HistoryGate) {
                string root = WorkbenchStorage.RecentRequestsRoot;
                if (!Directory.Exists(root)) return new List<RecentRequestEntry>();
                try {
                    WorkbenchStorage.RejectReparseAncestors(root);
                    return ListRecentInternal(root);
                }
                catch (Exception) {
                    return new List<RecentRequestEntry>();
                }
            }
        }

        internal static bool ExportEntry(string id, string destinationPath)
        {
            if (!IsValidId(id) || String.IsNullOrWhiteSpace(destinationPath)) return false;
            lock (HistoryGate) {
                try {
                    string root = WorkbenchStorage.RecentRequestsRoot;
                    string reqPath = Path.Combine(root, id + ".req");
                    byte[] bytes = WorkbenchStorage.ReadFileBytesSafe(root, reqPath, MaxPayloadBytes);
                    string fullDest = Path.GetFullPath(destinationPath.Trim());
                    WorkbenchStorage.RejectReparseAncestors(fullDest);
                    string parent = Path.GetDirectoryName(fullDest);
                    if (!String.IsNullOrEmpty(parent) && !Directory.Exists(parent)) {
                        Directory.CreateDirectory(parent);
                    }
                    WorkbenchStorage.WriteProtectedFileAtomic(parent ?? Path.GetPathRoot(fullDest), fullDest, bytes);
                    return true;
                }
                catch (Exception) {
                    return false;
                }
            }
        }

        internal static string ReadPayloadText(string id)
        {
            if (!IsValidId(id)) return null;
            lock (HistoryGate) {
                try {
                    string root = WorkbenchStorage.RecentRequestsRoot;
                    string reqPath = Path.Combine(root, id + ".req");
                    byte[] bytes = WorkbenchStorage.ReadFileBytesSafe(root, reqPath, MaxPayloadBytes);
                    return new UTF8Encoding(false, true).GetString(bytes);
                }
                catch (Exception) {
                    return null;
                }
            }
        }

        internal static void ClearAll()
        {
            lock (HistoryGate) {
                string root = WorkbenchStorage.RecentRequestsRoot;
                if (!Directory.Exists(root)) return;
                try {
                    using (WorkbenchStorage.PinNoReparseDirectory(root)) {
                        string[] files = Directory.GetFiles(root);
                        for (int i = 0; i < files.Length; i++) {
                            try {
                                WorkbenchStorage.DeleteFileSafe(root, files[i]);
                            }
                            catch (Exception) { }
                        }
                    }
                }
                catch (Exception) { }
            }
        }

        private static IList<RecentRequestEntry> ListRecentInternal(string root)
        {
            List<RecentRequestEntry> items = new List<RecentRequestEntry>();
            using (WorkbenchStorage.PinNoReparseDirectory(root)) {
                string[] metas = Directory.GetFiles(root, "*.meta.json");
                for (int i = 0; i < metas.Length; i++) {
                    try {
                        byte[] metaBytes = WorkbenchStorage.ReadFileBytesSafe(root, metas[i], 16384);
                        JsonObject obj = StrictJson.ParseObject(new UTF8Encoding(false, true).GetString(metaBytes));
                        string id = obj["id"] != null ? obj["id"].AsString() : null;
                        if (!IsValidId(id)) continue;
                        string reqPath = Path.Combine(root, id + ".req");
                        WorkbenchStorage.EnsureChildPathSafe(root, reqPath);
                        FileInfo rfi = new FileInfo(reqPath);
                        if (!rfi.Exists || rfi.Length <= 0 || rfi.Length > MaxPayloadBytes || (rfi.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                    DateTime created = DateTime.MinValue;
                    string createdStr = obj["createdUtc"] != null ? obj["createdUtc"].AsString() : null;
                    if (!String.IsNullOrEmpty(createdStr)) {
                        DateTime.TryParse(createdStr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out created);
                    }
                    long? byteLen = obj["byteCount"] != null ? obj["byteCount"].AsInt64() : null;

                    items.Add(new RecentRequestEntry {
                        Id = id,
                        Vin = SanitizeVin(obj["vin"] != null ? obj["vin"].AsString() : null),
                        Kind = SanitizeShort(obj["kind"] != null ? obj["kind"].AsString() : null, 40),
                        DefaultFileName = SanitizeFileName(obj["defaultFileName"] != null ? obj["defaultFileName"].AsString() : null),
                        TargetsSummary = SanitizeShort(obj["targetsSummary"] != null ? obj["targetsSummary"].AsString() : null, 160),
                        Sha256 = SanitizeShort(obj["sha256"] != null ? obj["sha256"].AsString() : null, 64),
                        CreatedUtc = created,
                        ByteCount = byteLen.HasValue ? (int)byteLen.Value : (int)rfi.Length
                    });
                    }
                    catch (Exception) { }
                }
            }
            items.Sort(delegate(RecentRequestEntry a, RecentRequestEntry b) {
                int cmp = b.CreatedUtc.CompareTo(a.CreatedUtc);
                if (cmp != 0) return cmp;
                return String.Compare(b.Id, a.Id, StringComparison.Ordinal);
            });
            return items;
        }

        private static void TrimOldEntries(string root)
        {
            IList<RecentRequestEntry> all = ListRecentInternal(root);
            for (int i = MaxEntries; i < all.Count; i++) {
                DeleteEntryFiles(root, all[i].Id);
            }
        }

        private static void DeleteEntryFiles(string root, string id)
        {
            if (!IsValidId(id)) return;
            foreach (string suffix in new[] { ".req", ".meta.json" }) {
                string p = Path.Combine(root, id + suffix);
                try {
                    if (File.Exists(p)) {
                        WorkbenchStorage.DeleteFileSafe(root, p);
                    }
                }
                catch (Exception) { }
            }
        }

        private static bool IsValidId(string id)
        {
            if (String.IsNullOrEmpty(id) || id.Length < 10 || id.Length > 40) return false;
            for (int i = 0; i < id.Length; i++) {
                char c = id[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create()) {
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }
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

        private static string SanitizeShort(string raw, int maxLen)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            StringBuilder sb = new StringBuilder(Math.Min(maxLen, raw.Length));
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++) {
                char c = raw[i];
                if (c >= 0x20) sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static string SanitizeFileName(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            string leaf = Path.GetFileName(raw.Trim());
            if (String.IsNullOrEmpty(leaf)) return String.Empty;
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(leaf.Length);
            for (int i = 0; i < leaf.Length; i++) {
                char c = leaf[i];
                bool bad = c < 0x20 || c == ':' || c == '/' || c == '\\';
                for (int j = 0; j < invalid.Length && !bad; j++) {
                    if (c == invalid[j]) bad = true;
                }
                sb.Append(bad ? '_' : c);
            }
            return sb.ToString();
        }
    }
}
