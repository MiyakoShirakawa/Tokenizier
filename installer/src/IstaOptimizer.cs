using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Bridge.SfaPatch
{
    public enum OptimizationGroupId
    {
        EnetProgramming = 0,
        OfflineQuickActions = 1,
        DiagnosticEnhancements = 2,
        OfflineHygiene = 3,
        SingleModuleProgramming = 4,
        BenchLowVoltage = 5
    }

    public enum OptimizationGroupState
    {
        Disabled = 0,
        Partial = 1,
        Enabled = 2
    }

    public enum BackupHealth
    {
        None = 0,
        Valid = 1,
        Corrupt = 2
    }

    public sealed class BackupInspection
    {
        public BackupHealth Health { get; private set; }
        public int RecordCount { get; private set; }

        public BackupInspection(BackupHealth health, int recordCount)
        {
            Health = health;
            RecordCount = recordCount;
        }
    }

    internal sealed class OptimizationBackupCorruptException : IOException
    {
        internal OptimizationBackupCorruptException(string message)
            : base(message)
        {
        }

        internal OptimizationBackupCorruptException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }

    public sealed class OptimizationEntry
    {
        public OptimizationGroupId GroupId { get; private set; }
        public string KeyName { get; private set; }
        public string TargetValue { get; private set; }

        public OptimizationEntry(OptimizationGroupId groupId, string keyName, string targetValue)
        {
            GroupId = groupId;
            KeyName = keyName;
            TargetValue = targetValue;
        }
    }

    public sealed class OptimizationGroupStatus
    {
        public OptimizationGroupId GroupId { get; private set; }
        public OptimizationGroupState State { get; private set; }
        public int MatchedCount { get; private set; }
        public int TotalCount { get; private set; }

        public OptimizationGroupStatus(
            OptimizationGroupId groupId,
            OptimizationGroupState state,
            int matchedCount,
            int totalCount)
        {
            GroupId = groupId;
            State = state;
            MatchedCount = matchedCount;
            TotalCount = totalCount;
        }
    }

    public sealed class RegistryValueSnapshot
    {
        public bool Existed { get; set; }
        public RegistryValueKind ValueKind { get; set; }
        public object Value { get; set; }

        public static RegistryValueSnapshot Absent()
        {
            RegistryValueSnapshot snap = new RegistryValueSnapshot();
            snap.Existed = false;
            snap.ValueKind = RegistryValueKind.Unknown;
            snap.Value = null;
            return snap;
        }

        public static RegistryValueSnapshot Present(RegistryValueKind kind, object value)
        {
            RegistryValueSnapshot snap = new RegistryValueSnapshot();
            snap.Existed = true;
            snap.ValueKind = kind;
            snap.Value = value;
            return snap;
        }
    }

    public interface IRegistryStore
    {
        bool TryGetValue(string keyName, out RegistryValueSnapshot snapshot);
        void SetStringValue(string keyName, string value);
        void RestoreValue(string keyName, RegistryValueSnapshot snapshot);
    }

    public sealed class HklmRheingoldRegistryStore : IRegistryStore
    {
        public const string SubkeyPath = @"SOFTWARE\BMWGroup\ISPI\Rheingold";

        public bool TryGetValue(string keyName, out RegistryValueSnapshot snapshot)
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey sub = baseKey.OpenSubKey(SubkeyPath, false)) {
                if (sub == null) {
                    snapshot = RegistryValueSnapshot.Absent();
                    return false;
                }
                object raw = sub.GetValue(keyName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (raw == null) {
                    snapshot = RegistryValueSnapshot.Absent();
                    return false;
                }
                RegistryValueKind kind = sub.GetValueKind(keyName);
                snapshot = RegistryValueSnapshot.Present(kind, raw);
                return true;
            }
        }

        public void SetStringValue(string keyName, string value)
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey sub = baseKey.CreateSubKey(SubkeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree)) {
                if (sub == null) {
                    throw new IOException("Failed to open HKLM Rheingold registry key.");
                }
                sub.SetValue(keyName, value ?? string.Empty, RegistryValueKind.String);
            }
        }

        public void RestoreValue(string keyName, RegistryValueSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.Existed) {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey sub = baseKey.OpenSubKey(SubkeyPath, true)) {
                    if (sub != null) {
                        sub.DeleteValue(keyName, false);
                    }
                }
                return;
            }

            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey sub = baseKey.CreateSubKey(SubkeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree)) {
                if (sub == null) {
                    throw new IOException("Failed to open HKLM Rheingold registry key for restore.");
                }
                object val = snapshot.Value;
                if (val == null && (snapshot.ValueKind == RegistryValueKind.String || snapshot.ValueKind == RegistryValueKind.ExpandString)) {
                    val = string.Empty;
                }
                sub.SetValue(keyName, val, snapshot.ValueKind);
            }
        }
    }

    public sealed class IstaOptimizer
    {
        public static readonly OptimizationGroupId[] StandardVehicleGroups = new OptimizationGroupId[] {
            OptimizationGroupId.EnetProgramming,
            OptimizationGroupId.OfflineQuickActions,
            OptimizationGroupId.DiagnosticEnhancements,
            OptimizationGroupId.OfflineHygiene
        };

        public static readonly OptimizationEntry[] Entries = BuildCatalog();
        private static readonly HashSet<string> AllowedKeySet = BuildAllowedKeySet();

        private readonly IRegistryStore store;
        private readonly string backupPath;
        private readonly Func<bool> isIstaRunning;
        private readonly bool enforcePrivateTree;

        public IstaOptimizer()
            : this(new HklmRheingoldRegistryStore(), GetDefaultBackupPath(), DefaultIsIstaRunning, true)
        {
        }

        public IstaOptimizer(IRegistryStore store, string backupPath, Func<bool> isIstaRunning, bool enforcePrivateTree)
        {
            if (store == null) throw new ArgumentNullException("store");
            if (String.IsNullOrWhiteSpace(backupPath)) throw new ArgumentNullException("backupPath");
            this.store = store;
            this.backupPath = Path.GetFullPath(backupPath);
            this.isIstaRunning = isIstaRunning ?? DefaultIsIstaRunning;
            this.enforcePrivateTree = enforcePrivateTree;
        }

        public static string GetDefaultBackupPath()
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, "BridgeMobility", "IstaManualAuth", "registry-optimization-backup.json");
        }

        public static IList<OptimizationEntry> GetEntriesForGroup(OptimizationGroupId groupId)
        {
            List<OptimizationEntry> list = new List<OptimizationEntry>();
            for (int i = 0; i < Entries.Length; i++) {
                if (Entries[i].GroupId == groupId) list.Add(Entries[i]);
            }
            return list;
        }

        public OptimizationGroupStatus[] GetGroupStatuses()
        {
            OptimizationGroupId[] groups = (OptimizationGroupId[])Enum.GetValues(typeof(OptimizationGroupId));
            OptimizationGroupStatus[] result = new OptimizationGroupStatus[groups.Length];

            for (int g = 0; g < groups.Length; g++) {
                OptimizationGroupId gid = groups[g];
                IList<OptimizationEntry> entries = GetEntriesForGroup(gid);
                int matched = 0;
                for (int i = 0; i < entries.Count; i++) {
                    OptimizationEntry entry = entries[i];
                    RegistryValueSnapshot snap;
                    if (store.TryGetValue(entry.KeyName, out snap) && IsTargetMatched(snap, entry.TargetValue)) {
                        matched++;
                    }
                }

                OptimizationGroupState state;
                if (matched == 0) state = OptimizationGroupState.Disabled;
                else if (matched == entries.Count) state = OptimizationGroupState.Enabled;
                else state = OptimizationGroupState.Partial;

                result[g] = new OptimizationGroupStatus(gid, state, matched, entries.Count);
            }

            return result;
        }

        public BackupInspection InspectBackup()
        {
            if (!File.Exists(backupPath)) {
                return new BackupInspection(BackupHealth.None, 0);
            }
            try {
                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    Dictionary<string, BackupRecord> map = LoadBackupStrict(guard);
                    if (map.Count == 0) {
                        return new BackupInspection(BackupHealth.Corrupt, 0);
                    }
                    return new BackupInspection(BackupHealth.Valid, map.Count);
                }
            }
            catch (Exception) {
                return new BackupInspection(BackupHealth.Corrupt, 0);
            }
        }

        public int HasAnyBackup()
        {
            return InspectBackup().RecordCount;
        }

        public int ApplyGroups(IEnumerable<OptimizationGroupId> selectedGroups)
        {
            if (selectedGroups == null) return 0;
            EnsureIstaNotRunning();

            HashSet<OptimizationGroupId> targetGroups = new HashSet<OptimizationGroupId>(selectedGroups);
            if (targetGroups.Count == 0) return 0;

            List<OptimizationEntry> toApply = new List<OptimizationEntry>();
            for (int i = 0; i < Entries.Length; i++) {
                if (targetGroups.Contains(Entries[i].GroupId)) {
                    toApply.Add(Entries[i]);
                }
            }
            if (toApply.Count == 0) return 0;

            using (PathGuard guard = new PathGuard()) {
                EnsureBackupDirectorySafe(guard);

                Dictionary<string, BackupRecord> backup = LoadBackupStrict(guard);
                bool backupModified = false;

                for (int i = 0; i < toApply.Count; i++) {
                    OptimizationEntry entry = toApply[i];
                    if (!backup.ContainsKey(entry.KeyName)) {
                        RegistryValueSnapshot current;
                        store.TryGetValue(entry.KeyName, out current);
                        backup[entry.KeyName] = BackupRecord.FromSnapshot(entry.KeyName, current);
                        backupModified = true;
                    }
                }

                if (backupModified) {
                    SaveBackupAtomic(guard, backup);
                }
            }

            int written = 0;
            for (int i = 0; i < toApply.Count; i++) {
                OptimizationEntry entry = toApply[i];
                store.SetStringValue(entry.KeyName, entry.TargetValue);
                written++;
            }
            return written;
        }

        public int RestoreAll()
        {
            return RestoreAll(false);
        }

        public int RestoreAll(bool resetToDefaultsIfCorrupt)
        {
            EnsureIstaNotRunning();
            if (!File.Exists(backupPath)) return 0;

            using (PathGuard guard = new PathGuard()) {
                EnsureBackupDirectorySafe(guard);

                Dictionary<string, BackupRecord> backup = null;
                bool corrupt = false;
                try {
                    backup = LoadBackupStrict(guard);
                    if (backup.Count == 0) corrupt = true;
                }
                catch (OptimizationBackupCorruptException) {
                    if (!resetToDefaultsIfCorrupt) throw;
                    corrupt = true;
                }

                if (corrupt) {
                    if (!resetToDefaultsIfCorrupt) {
                        throw new OptimizationBackupCorruptException("Optimization backup JSON contains no records.");
                    }
                    for (int i = 0; i < Entries.Length; i++) {
                        store.RestoreValue(Entries[i].KeyName, RegistryValueSnapshot.Absent());
                    }
                    DeleteBackupFile(guard);
                    return Entries.Length;
                }

                int restored = 0;
                List<string> keys = new List<string>(backup.Keys);
                for (int i = 0; i < keys.Count; i++) {
                    string keyName = keys[i];
                    if (!AllowedKeySet.Contains(keyName)) continue;
                    BackupRecord record = backup[keyName];
                    store.RestoreValue(keyName, record.ToSnapshot());
                    restored++;
                }

                DeleteBackupFile(guard);
                return restored;
            }
        }

        private void EnsureIstaNotRunning()
        {
            if (isIstaRunning()) {
                throw new InvalidOperationException("ErrIstaRunning");
            }
        }

        private static bool DefaultIsIstaRunning()
        {
            return IsProcessRunning("ISTAGUI") || IsProcessRunning("IstaOperation");
        }

        private static bool IsProcessRunning(string processName)
        {
            Process[] procs = Process.GetProcessesByName(processName);
            try {
                return procs.Length > 0;
            }
            finally {
                for (int i = 0; i < procs.Length; i++) {
                    procs[i].Dispose();
                }
            }
        }

        private static bool IsTargetMatched(RegistryValueSnapshot snap, string targetValue)
        {
            if (snap == null || !snap.Existed || snap.Value == null) return false;
            if (snap.ValueKind != RegistryValueKind.String && snap.ValueKind != RegistryValueKind.ExpandString) {
                return false;
            }
            string str = snap.Value as string;
            return str != null && String.Equals(str, targetValue, StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureBackupDirectorySafe(PathGuard guard)
        {
            string dir = Path.GetDirectoryName(backupPath);
            EnsureAncestorDirectories(guard, dir);
            if (!Directory.Exists(dir)) {
                if (enforcePrivateTree) guard.CreatePrivateTree(dir);
                else guard.CreateDirectory(dir);
            } else {
                if (enforcePrivateTree) guard.VerifyPrivateTree(dir);
                else guard.Pin(dir);
            }
        }

        private void EnsureAncestorDirectories(PathGuard guard, string dir)
        {
            string parent = Path.GetDirectoryName(dir);
            if (String.IsNullOrEmpty(parent)) return;
            string root = Path.GetPathRoot(dir);
            if (String.Equals(parent, root, StringComparison.OrdinalIgnoreCase)) {
                guard.Pin(parent);
                return;
            }
            if (!Directory.Exists(parent)) {
                EnsureAncestorDirectories(guard, parent);
                guard.CreateDirectory(parent);
            } else {
                guard.Pin(parent);
            }
        }

        private Dictionary<string, BackupRecord> LoadBackupStrict(PathGuard guard)
        {
            Dictionary<string, BackupRecord> map = new Dictionary<string, BackupRecord>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(backupPath)) return map;

            string json = guard.ReadText(backupPath);
            if (String.IsNullOrWhiteSpace(json)) {
                throw new OptimizationBackupCorruptException("Optimization backup JSON is empty.");
            }

            try {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) throw new OptimizationBackupCorruptException("Invalid optimization backup JSON.");

                object recordsObj;
                if (!root.TryGetValue("records", out recordsObj)) {
                    throw new OptimizationBackupCorruptException("Optimization backup JSON is missing records.");
                }
                object[] arr = recordsObj as object[];
                if (arr == null) {
                    throw new OptimizationBackupCorruptException("Optimization backup records must be an array.");
                }

                for (int i = 0; i < arr.Length; i++) {
                    Dictionary<string, object> item = arr[i] as Dictionary<string, object>;
                    if (item == null) {
                        throw new OptimizationBackupCorruptException("Optimization backup record is malformed.");
                    }
                    BackupRecord rec = BackupRecord.FromDictionary(item);
                    if (String.IsNullOrEmpty(rec.KeyName)) {
                        throw new OptimizationBackupCorruptException("Optimization backup record lacks keyName.");
                    }
                    map[rec.KeyName] = rec;
                }
            }
            catch (OptimizationBackupCorruptException) {
                throw;
            }
            catch (Exception ex) {
                throw new OptimizationBackupCorruptException("Invalid optimization backup JSON.", ex);
            }
            return map;
        }

        private void SaveBackupAtomic(PathGuard guard, Dictionary<string, BackupRecord> map)
        {
            string dir = Path.GetDirectoryName(backupPath);
            string tempPath = Path.Combine(dir, "registry-optimization-backup." + Guid.NewGuid().ToString("N") + ".tmp");

            List<Dictionary<string, object>> records = new List<Dictionary<string, object>>(map.Count);
            foreach (KeyValuePair<string, BackupRecord> kv in map) {
                records.Add(kv.Value.ToDictionary());
            }

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["version"] = 1;
            root["subkey"] = HklmRheingoldRegistryStore.SubkeyPath;
            root["records"] = records;

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string payload = ser.Serialize(root);
            byte[] utf8 = new UTF8Encoding(false).GetBytes(payload);

            using (FileStream fs = guard.WriteNew(tempPath)) {
                fs.Write(utf8, 0, utf8.Length);
                fs.Flush(true);
            }
            guard.Replace(tempPath, backupPath);
        }

        private void DeleteBackupFile(PathGuard guard)
        {
            if (!File.Exists(backupPath)) return;
            guard.Delete(backupPath);
        }

        private sealed class BackupRecord
        {
            internal string KeyName;
            internal bool Existed;
            internal RegistryValueKind ValueKind;
            internal object Value;

            internal static BackupRecord FromSnapshot(string keyName, RegistryValueSnapshot snap)
            {
                BackupRecord rec = new BackupRecord();
                rec.KeyName = keyName;
                if (snap == null || !snap.Existed) {
                    rec.Existed = false;
                    rec.ValueKind = RegistryValueKind.Unknown;
                    rec.Value = null;
                } else {
                    rec.Existed = true;
                    rec.ValueKind = snap.ValueKind;
                    rec.Value = snap.Value;
                }
                return rec;
            }

            internal RegistryValueSnapshot ToSnapshot()
            {
                if (!Existed) return RegistryValueSnapshot.Absent();
                return RegistryValueSnapshot.Present(ValueKind, Value);
            }

            internal Dictionary<string, object> ToDictionary()
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["keyName"] = KeyName;
                d["existed"] = Existed;
                d["valueKind"] = ValueKind.ToString();
                if (!Existed || Value == null) {
                    d["value"] = null;
                } else if ((ValueKind == RegistryValueKind.Binary || ValueKind == RegistryValueKind.None) && Value is byte[]) {
                    d["value"] = Convert.ToBase64String((byte[])Value);
                } else {
                    d["value"] = Value;
                }
                return d;
            }

            internal static BackupRecord FromDictionary(Dictionary<string, object> d)
            {
                BackupRecord rec = new BackupRecord();
                object obj;
                rec.KeyName = d.TryGetValue("keyName", out obj) ? obj as string : null;
                rec.Existed = d.TryGetValue("existed", out obj) && obj is bool && (bool)obj;
                string kindStr = d.TryGetValue("valueKind", out obj) ? obj as string : null;
                RegistryValueKind kind = RegistryValueKind.Unknown;
                if (!String.IsNullOrEmpty(kindStr)) {
                    Enum.TryParse<RegistryValueKind>(kindStr, out kind);
                }
                rec.ValueKind = kind;

                object rawVal = d.TryGetValue("value", out obj) ? obj : null;
                if (!rec.Existed || rawVal == null) {
                    rec.Value = null;
                } else if (kind == RegistryValueKind.DWord) {
                    rec.Value = unchecked((int)Convert.ToInt64(rawVal, CultureInfo.InvariantCulture));
                } else if (kind == RegistryValueKind.QWord) {
                    rec.Value = Convert.ToInt64(rawVal, CultureInfo.InvariantCulture);
                } else if (kind == RegistryValueKind.Binary || kind == RegistryValueKind.None) {
                    string b64 = rawVal as string;
                    if (b64 != null) {
                        rec.Value = Convert.FromBase64String(b64);
                    } else if (rawVal is IEnumerable) {
                        List<byte> bytes = new List<byte>();
                        foreach (object item in (IEnumerable)rawVal) {
                            bytes.Add(Convert.ToByte(item, CultureInfo.InvariantCulture));
                        }
                        rec.Value = bytes.ToArray();
                    }
                } else if (kind == RegistryValueKind.MultiString) {
                    object[] arr = rawVal as object[];
                    if (arr != null) {
                        string[] strs = new string[arr.Length];
                        for (int i = 0; i < arr.Length; i++) {
                            strs[i] = Convert.ToString(arr[i], CultureInfo.InvariantCulture) ?? string.Empty;
                        }
                        rec.Value = strs;
                    } else if (rawVal is ArrayList) {
                        ArrayList al = (ArrayList)rawVal;
                        string[] strs = new string[al.Count];
                        for (int i = 0; i < al.Count; i++) {
                            strs[i] = Convert.ToString(al[i], CultureInfo.InvariantCulture) ?? string.Empty;
                        }
                        rec.Value = strs;
                    } else {
                        rec.Value = new string[0];
                    }
                } else {
                    rec.Value = Convert.ToString(rawVal, CultureInfo.InvariantCulture) ?? string.Empty;
                }
                return rec;
            }
        }

        private static OptimizationEntry[] BuildCatalog()
        {
            return new OptimizationEntry[] {
                new OptimizationEntry(OptimizationGroupId.EnetProgramming, "BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus", "True"),
                new OptimizationEntry(OptimizationGroupId.EnetProgramming, "BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibition", "True"),

                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionAutomaticActivation", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SC.DisplaySofortaktion", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SC.DisplaySofortaktionManualCalculation", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SC.DisplaySofortaktionAutomaticCalculation", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.SEM.DisplaySofortaktion", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.Management.DisplaySofortaktion", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.CertificateManagement.Enabled", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.CertificateManagement.DisplayCheckAndRenewECUValidationAutomatically", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.CertificateManagement.DisplayFachfunktionen", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.KDS.OfflineActivation.Enabled", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.Security.Allow.Lcs.Kds.TestWithoutServicePrograms.Enabled", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.HDDUpdate.LocalFSCLoad.Enabled", "True"),
                new OptimizationEntry(OptimizationGroupId.OfflineQuickActions, "BMW.Rheingold.Programming.NavFscManagement.Enabled", "True"),

                new OptimizationEntry(OptimizationGroupId.DiagnosticEnhancements, "BMW.Rheingold.ISTAGUI.ShowHiddenDiagnosticObjects", "True"),
                new OptimizationEntry(OptimizationGroupId.DiagnosticEnhancements, "TesterGUI.HideUnknownFaults", "False"),
                new OptimizationEntry(OptimizationGroupId.DiagnosticEnhancements, "BMW.Rheingold.Diagnostics.TestPlan.ShowFullDiagnosticPath", "True"),
                new OptimizationEntry(OptimizationGroupId.DiagnosticEnhancements, "BMW.Rheingold.NewFaultMemory.ExpertMode.Enabled", "True"),

                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "FASTAEnabled", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.Programming.FASTAEnabled", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.FastaData.Background.Enabled", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.RheingoldSessionController.Logic.TransferECUKomViaFASTA", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.Diagnostics.VehicleIdent.ReadFASTAData", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.OnlineMode", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.TRICZentralActive", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.PUKActive", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForAllServices", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForFBM", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForNOP", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForSWT", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForSWTV3", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForServiceHistory", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForTechnicalCampaigns", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.CoreFramework.UseTricZenctralForVPS", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.ISTAGUI.OBFCMFEATURESWITCHER", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.RheingoldSessionController.Logic.EnableSendingSpeedlinkData", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.NtpTimeServer.Enabled", "False"),
                new OptimizationEntry(OptimizationGroupId.OfflineHygiene, "BMW.Rheingold.Logging.HouseKeeping.Enabled", "True"),

                new OptimizationEntry(OptimizationGroupId.SingleModuleProgramming, "BMW.Rheingold.Programming.ExpertMode", "True"),

                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Warning.Pb", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Error.PbNew", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Warning.PbNew", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Error.Lfp", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Warning.Lfp", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Error.LfpNcar", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Clamp30.Voltage.Min.Warning.LfpNcar", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.ISTAGUI.Clamp15MinVoltage", "0.0"),
                new OptimizationEntry(OptimizationGroupId.BenchLowVoltage, "BMW.Rheingold.Diagnostics.VehicleIdent.DoClampCheck", "False")
            };
        }

        private static HashSet<string> BuildAllowedKeySet()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Entries.Length; i++) {
                set.Add(Entries[i].KeyName);
            }
            return set;
        }
    }
}
