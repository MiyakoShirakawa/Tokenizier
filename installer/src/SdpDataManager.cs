using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using Microsoft.Win32;
using Bridge.IstaManualAuth;

namespace Bridge.SfaPatch
{
    public enum SdpPlanKind
    {
        Unknown = 0,
        TalXml = 1,
        SvtXml = 2,
        SecureCodingJson = 3
    }

    public sealed class MainSeriesInfo
    {
        public string Series { get; private set; }
        public IList<string> ILevelFolders { get; private set; }

        public MainSeriesInfo(string series, IList<string> iLevelFolders)
        {
            Series = series ?? string.Empty;
            ILevelFolders = iLevelFolders ?? new List<string>();
        }
    }

    public sealed class SdpDatabaseReport
    {
        public bool IsMountedExternal { get; internal set; }
        public string ConfiguredRegistryPath { get; internal set; }
        public string EffectiveMountRoot { get; internal set; }
        public string EffectivePsdzDataPath { get; internal set; }
        public bool Exists { get; internal set; }
        public bool SweDirectoryExists { get; internal set; }
        public int TotalSweFiles { get; internal set; }
        public long TotalSweBytes { get; internal set; }
        public IDictionary<string, int> CategoryCounts { get; private set; }
        public IDictionary<string, long> CategoryBytes { get; private set; }
        public IList<MainSeriesInfo> MainSeries { get; private set; }
        public bool HasBackup { get; internal set; }

        public SdpDatabaseReport()
        {
            ConfiguredRegistryPath = string.Empty;
            EffectiveMountRoot = string.Empty;
            EffectivePsdzDataPath = string.Empty;
            CategoryCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            CategoryBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            MainSeries = new List<MainSeriesInfo>();
        }
    }

    public sealed class SgbmIdEntry : IComparable<SgbmIdEntry>
    {
        public string ProcessClass { get; private set; }
        public string IdHex { get; private set; }
        public int? MainVersion { get; private set; }
        public int? SubVersion { get; private set; }
        public int? PatchVersion { get; private set; }
        public string SourceContext { get; private set; }

        public bool HasVersion
        {
            get { return MainVersion.HasValue && SubVersion.HasValue && PatchVersion.HasValue; }
        }

        public string CanonicalId
        {
            get
            {
                string prefix = ProcessClass.ToLowerInvariant() + "_" + IdHex;
                if (!HasVersion) return prefix;
                return String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}_{1:000}_{2:000}_{3:000}",
                    prefix,
                    MainVersion.Value,
                    SubVersion.Value,
                    PatchVersion.Value);
            }
        }

        public string DisplayId
        {
            get
            {
                string prefix = ProcessClass.ToUpperInvariant() + "-" + IdHex.ToUpperInvariant();
                if (!HasVersion) return prefix;
                return String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}-{1:000}.{2:000}.{3:000}",
                    prefix,
                    MainVersion.Value,
                    SubVersion.Value,
                    PatchVersion.Value);
            }
        }

        public SgbmIdEntry(
            string processClass,
            string idHex,
            int? mainVersion,
            int? subVersion,
            int? patchVersion,
            string sourceContext)
        {
            if (String.IsNullOrWhiteSpace(processClass)) throw new ArgumentNullException("processClass");
            if (String.IsNullOrWhiteSpace(idHex)) throw new ArgumentNullException("idHex");
            ProcessClass = processClass.Trim().ToUpperInvariant();
            IdHex = idHex.Trim().ToLowerInvariant().PadLeft(8, '0');
            MainVersion = mainVersion;
            SubVersion = subVersion;
            PatchVersion = patchVersion;
            SourceContext = sourceContext ?? string.Empty;
        }

        public int CompareTo(SgbmIdEntry other)
        {
            if (other == null) return 1;
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(ProcessClass, other.ProcessClass);
            if (cmp != 0) return cmp;
            cmp = StringComparer.OrdinalIgnoreCase.Compare(IdHex, other.IdHex);
            if (cmp != 0) return cmp;
            cmp = CompareNullableInt(MainVersion, other.MainVersion);
            if (cmp != 0) return cmp;
            cmp = CompareNullableInt(SubVersion, other.SubVersion);
            if (cmp != 0) return cmp;
            return CompareNullableInt(PatchVersion, other.PatchVersion);
        }

        private static int CompareNullableInt(int? a, int? b)
        {
            if (!a.HasValue && !b.HasValue) return 0;
            if (!a.HasValue) return -1;
            if (!b.HasValue) return 1;
            return a.Value.CompareTo(b.Value);
        }
    }

    public sealed class MissingSweReport
    {
        public SdpPlanKind SourceKind { get; internal set; }
        public string SourceFile { get; internal set; }
        public string ResolvedSweRoot { get; internal set; }
        public int TotalRequired { get; internal set; }
        public int PresentCount { get; internal set; }
        public int MissingCount { get; internal set; }
        public bool IsComplete { get { return MissingCount == 0; } }
        public IList<SgbmIdEntry> PresentSwes { get; private set; }
        public IList<SgbmIdEntry> MissingSwes { get; private set; }

        public MissingSweReport()
        {
            SourceFile = string.Empty;
            ResolvedSweRoot = string.Empty;
            PresentSwes = new List<SgbmIdEntry>();
            MissingSwes = new List<SgbmIdEntry>();
        }
    }

    public sealed class SdpDataManager
    {
        internal const string SdpMutexName = @"Global\BridgeMobility.SdpDataManager";
        public const string PsdzDataPathKey = "BMW.Rheingold.Programming.PsdzDataPath";
        private const int MaxPlanFileBytes = 32 * 1024 * 1024;
        private const int MaxXmlDepth = 64;

        private static readonly string[] ActiveIstaProcessNames = new string[] {
            "ISTAGUI",
            "IstaOperation",
            "ISTAResizeHost",
            "IstaServicesHost"
        };

        private static readonly string[] PsdzMarkerFolders = new string[] {
            "mainseries",
            "swe",
            "kiswb"
        };

        private static readonly HashSet<string> HardwareOnlyClasses = new HashSet<string>(
            new string[] { "HWEL", "HWAP", "HWFR" },
            StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> BinaryPayloadClasses = new HashSet<string>(
            new string[] { "BTLD", "SWFL", "SWFK", "IBAD", "FLSL", "BLUP", "ENTD", "NAVD" },
            StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> TalSweContainers = new HashSet<string>(
            new string[] {
                "blFlash", "blFlashTA",
                "swDeploy", "swDeployTA",
                "cdDeploy", "cdDeployTA",
                "ibaDeploy", "ibaDeployTA",
                "fscDeploy", "fscDeployTA",
                "hddUpdate", "hddUpdateTA"
            },
            StringComparer.OrdinalIgnoreCase);

        private static readonly Regex SweDottedFileRegex = new Regex(
            @"^([a-z0-9]{3,5})_([0-9a-f]{8})\.([a-z0-9]+)\.(\d{1,3})_(\d{1,3})_(\d{1,3})$",
            RegexOptions.IgnoreCase);

        private static readonly Regex SweUnderscoreFileRegex = new Regex(
            @"^([a-z0-9]{3,5})_([0-9a-f]{8})_(\d{1,3})_(\d{1,3})_(\d{1,3})(?:\.([a-z0-9]+))?$",
            RegexOptions.IgnoreCase);

        private static readonly Regex SgbmFullUnderscoreRegex = new Regex(
            @"^([a-z0-9]{3,5})_([0-9a-f]{1,8})_(\d{1,3})_(\d{1,3})_(\d{1,3})$",
            RegexOptions.IgnoreCase);

        private static readonly Regex SgbmHyphenDotRegex = new Regex(
            @"^([a-z0-9]{3,5})-([0-9a-f]{1,8})-(\d{1,3})\.(\d{1,3})\.(\d{1,3})$",
            RegexOptions.IgnoreCase);

        private static readonly Regex SgbmVersionlessRegex = new Regex(
            @"^([a-z0-9]{3,5})[_-]([0-9a-f]{1,8})$",
            RegexOptions.IgnoreCase);

        private static readonly Regex HexIdRegex = new Regex(@"^(?:0x)?([0-9a-f]{1,8})$", RegexOptions.IgnoreCase);

        private readonly IRegistryStore registryStore;
        private readonly string backupPath;
        private readonly Func<bool> isIstaRunning;
        private readonly bool enforcePrivateTree;

        public SdpDataManager()
            : this(new HklmRheingoldRegistryStore(), GetDefaultBackupPath(), DefaultIsIstaRunning, true)
        {
        }

        public SdpDataManager(
            IRegistryStore registryStore,
            string backupPath,
            Func<bool> isIstaRunning,
            bool enforcePrivateTree)
        {
            if (registryStore == null) throw new ArgumentNullException("registryStore");
            if (String.IsNullOrWhiteSpace(backupPath)) throw new ArgumentNullException("backupPath");
            this.registryStore = registryStore;
            this.backupPath = Path.GetFullPath(backupPath);
            this.isIstaRunning = isIstaRunning ?? DefaultIsIstaRunning;
            this.enforcePrivateTree = enforcePrivateTree;
        }

        public static string GetDefaultBackupPath()
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, "BridgeMobility", "IstaManualAuth", "sdp-mount-backup.json");
        }

        public BackupInspection InspectBackup()
        {
            if (!File.Exists(backupPath)) {
                return new BackupInspection(BackupHealth.None, 0);
            }
            try {
                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    LoadBackupStrict(guard);
                    return new BackupInspection(BackupHealth.Valid, 1);
                }
            }
            catch (Exception) {
                return new BackupInspection(BackupHealth.Corrupt, 0);
            }
        }

        public bool TryValidateMountPath(
            string candidatePath,
            string istaRoot,
            out string normalizedMountParent,
            out string resolvedPsdzDataDir,
            out string errorKey)
        {
            normalizedMountParent = string.Empty;
            resolvedPsdzDataDir = string.Empty;
            errorKey = null;

            if (String.IsNullOrWhiteSpace(candidatePath)) {
                errorKey = "ErrSdpPathEmpty";
                return false;
            }

            string trimmed = candidatePath.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)) {
                errorKey = "ErrSdpNetworkPath";
                return false;
            }
            if (trimmed.Length < 3 || !Char.IsLetter(trimmed[0]) || trimmed[1] != ':' || (trimmed[2] != '\\' && trimmed[2] != '/')) {
                errorKey = "ErrSdpPathInvalid";
                return false;
            }

            string full;
            string root;
            try {
                full = Path.GetFullPath(trimmed);
                root = Path.GetPathRoot(full);
            }
            catch (Exception) {
                errorKey = "ErrSdpPathInvalid";
                return false;
            }

            if (String.IsNullOrEmpty(root) || full.StartsWith(@"\\", StringComparison.Ordinal)) {
                errorKey = "ErrSdpNetworkPath";
                return false;
            }

            try {
                if (new DriveInfo(root).DriveType == DriveType.Network) {
                    errorKey = "ErrSdpNetworkPath";
                    return false;
                }
            }
            catch (Exception) {
                errorKey = "ErrSdpPathInvalid";
                return false;
            }

            string normCandidate = TrimTrailingSlash(full, root);
            if (IsDriveRoot(normCandidate, root)) {
                errorKey = "ErrSdpDriveRoot";
                return false;
            }

            if (File.Exists(normCandidate) || !Directory.Exists(normCandidate)) {
                errorKey = "ErrSdpNotFound";
                return false;
            }

            try {
                InstallerEngine.RejectLinks(normCandidate);
            }
            catch (Exception) {
                errorKey = "ErrSdpReparse";
                return false;
            }

            if (IsDisallowedSystemDirectory(normCandidate)) {
                errorKey = "ErrSdpSystemDir";
                return false;
            }

            if (IsCircularOrInsideIsta(normCandidate, istaRoot)) {
                errorKey = "ErrSdpInsideIsta";
                return false;
            }

            string mountParent;
            string psdzDir;
            string childPsdz = Path.Combine(normCandidate, "psdzdata");
            if (Directory.Exists(childPsdz)) {
                mountParent = normCandidate;
                psdzDir = childPsdz;
            } else if (String.Equals(Path.GetFileName(normCandidate), "psdzdata", StringComparison.OrdinalIgnoreCase)) {
                string parent = Path.GetDirectoryName(normCandidate);
                if (String.IsNullOrEmpty(parent)) {
                    errorKey = "ErrSdpDriveRoot";
                    return false;
                }
                mountParent = TrimTrailingSlash(parent, root);
                psdzDir = normCandidate;
            } else {
                errorKey = "ErrSdpMissingMarkers";
                return false;
            }

            if (IsDriveRoot(mountParent, root)) {
                errorKey = "ErrSdpDriveRoot";
                return false;
            }

            if (IsDisallowedSystemDirectory(mountParent) || IsDisallowedSystemDirectory(psdzDir)) {
                errorKey = "ErrSdpSystemDir";
                return false;
            }

            if (IsCircularOrInsideIsta(mountParent, istaRoot) || IsCircularOrInsideIsta(psdzDir, istaRoot)) {
                errorKey = "ErrSdpInsideIsta";
                return false;
            }

            try {
                InstallerEngine.RejectLinks(mountParent);
                InstallerEngine.RejectLinks(psdzDir);
                using (PathGuard guard = new PathGuard()) {
                    guard.Pin(mountParent);
                    guard.Pin(psdzDir);
                    int markers = CountValidPsdzMarkers(guard, psdzDir);
                    if (markers < 2) {
                        errorKey = "ErrSdpMissingMarkers";
                        return false;
                    }
                }
            }
            catch (IOException ex) {
                if (ex.Message != null && ex.Message.IndexOf("reparse", StringComparison.OrdinalIgnoreCase) >= 0) {
                    errorKey = "ErrSdpReparse";
                } else {
                    errorKey = "ErrSdpPathInvalid";
                }
                return false;
            }
            catch (InvalidDataException) {
                errorKey = "ErrSdpReparse";
                return false;
            }
            catch (Exception) {
                errorKey = "ErrSdpPathInvalid";
                return false;
            }

            normalizedMountParent = mountParent;
            resolvedPsdzDataDir = psdzDir;
            return true;
        }

        public string MountExternalPsdzData(string externalPath, string istaRoot)
        {
            string mountParent;
            string psdzDir;
            string errorKey;
            if (!TryValidateMountPath(externalPath, istaRoot, out mountParent, out psdzDir, out errorKey)) {
                InvalidDataException ex = new InvalidDataException("Invalid external PSdZData mount path (" + (errorKey ?? "ErrSdpPathInvalid") + ").");
                ex.Data["ErrorKey"] = errorKey ?? "ErrSdpPathInvalid";
                throw ex;
            }

            return WithMutex(delegate {
                EnsureIstaNotRunning();

                string recheckedParent;
                string recheckedPsdz;
                string recheckedErr;
                if (!TryValidateMountPath(mountParent, istaRoot, out recheckedParent, out recheckedPsdz, out recheckedErr)) {
                    InvalidDataException ex = new InvalidDataException("External PSdZData path failed verification (" + (recheckedErr ?? "ErrSdpPathInvalid") + ").");
                    ex.Data["ErrorKey"] = recheckedErr ?? "ErrSdpPathInvalid";
                    throw ex;
                }

                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    if (File.Exists(backupPath)) {
                        LoadBackupStrict(guard);
                    } else {
                        RegistryValueSnapshot origSnap;
                        registryStore.TryGetValue(PsdzDataPathKey, out origSnap);
                        bool? subkeyExisted = ResolveSubkeyExisted();
                        SdpMountBackupRecord rec = SdpMountBackupRecord.FromSnapshot(origSnap, subkeyExisted);
                        SaveBackupAtomic(guard, rec);
                    }
                }

                registryStore.SetStringValue(PsdzDataPathKey, recheckedParent);
                return recheckedParent;
            });
        }

        public bool RestoreMount()
        {
            return WithMutex(delegate {
                EnsureIstaNotRunning();
                if (!File.Exists(backupPath)) return false;

                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    SdpMountBackupRecord rec = LoadBackupStrict(guard);
                    registryStore.RestoreValue(PsdzDataPathKey, rec.ToSnapshot());
                    if (File.Exists(backupPath)) {
                        guard.Delete(backupPath);
                    }
                    HklmRheingoldRegistryStore hklm = registryStore as HklmRheingoldRegistryStore;
                    if (hklm != null && rec.SubkeyExisted.HasValue && !rec.SubkeyExisted.Value) {
                        hklm.DeleteSubkeyIfEmpty();
                    }
                    return true;
                }
            });
        }

        public SdpDatabaseReport ScanDatabase(string istaRoot)
        {
            SdpDatabaseReport report = new SdpDatabaseReport();
            report.HasBackup = InspectBackup().Health == BackupHealth.Valid;

            string effectiveMount = string.Empty;
            string effectivePsdz = string.Empty;

            RegistryValueSnapshot regSnap;
            string configured = null;
            if (registryStore.TryGetValue(PsdzDataPathKey, out regSnap) &&
                regSnap != null && regSnap.Existed && regSnap.Value is string) {
                string rawVal = ((string)regSnap.Value).Trim();
                if (rawVal.Length > 0) {
                    configured = rawVal;
                }
            }

            if (configured != null) {
                report.ConfiguredRegistryPath = configured;
                string resolvedBase = ResolveConfiguredPath(configured, istaRoot);
                ValidateLocalDirectoryPathForRead(resolvedBase);
                report.IsMountedExternal = !IsCircularOrInsideIsta(resolvedBase, istaRoot);
                effectiveMount = resolvedBase;
                string childPsdz = Path.Combine(resolvedBase, "psdzdata");
                if (Directory.Exists(childPsdz)) {
                    ValidateLocalDirectoryPathForRead(childPsdz);
                    effectivePsdz = childPsdz;
                } else if (HasAnyPsdzMarkerUnchecked(resolvedBase)) {
                    effectivePsdz = resolvedBase;
                } else {
                    effectivePsdz = childPsdz;
                }
            } else if (!String.IsNullOrWhiteSpace(istaRoot)) {
                string cleanIsta = ValidateLocalDirectoryPathForRead(istaRoot);
                ResolveDefaultIstaPsdzPaths(cleanIsta, out effectiveMount, out effectivePsdz);
            }

            report.EffectiveMountRoot = effectiveMount;
            report.EffectivePsdzDataPath = effectivePsdz;

            if (String.IsNullOrEmpty(effectivePsdz) || !Directory.Exists(effectivePsdz)) {
                report.Exists = false;
                return report;
            }

            ValidateLocalDirectoryPathForRead(effectivePsdz);
            report.Exists = true;

            string sweDir = Path.Combine(effectivePsdz, "swe");
            if (Directory.Exists(sweDir) && !IsReparsePoint(sweDir)) {
                report.SweDirectoryExists = true;
                ScanSweDirectory(sweDir, report);
            }

            string mainseriesDir = Path.Combine(effectivePsdz, "mainseries");
            if (Directory.Exists(mainseriesDir) && !IsReparsePoint(mainseriesDir)) {
                ScanMainSeriesDirectory(mainseriesDir, report);
            }

            return report;
        }

        public MissingSweReport CheckMissingSwes(string psdzRoot, string planOrRequestFilePath)
        {
            if (String.IsNullOrWhiteSpace(psdzRoot)) throw new ArgumentNullException("psdzRoot");
            if (String.IsNullOrWhiteSpace(planOrRequestFilePath)) throw new ArgumentNullException("planOrRequestFilePath");

            string cleanPsdzRoot = ValidateLocalDirectoryPathForRead(psdzRoot);
            if (!Directory.Exists(cleanPsdzRoot)) {
                throw new DirectoryNotFoundException("PSdZ root directory not found: " + cleanPsdzRoot);
            }

            string cleanPlanFile = ValidateLocalFilePathForRead(planOrRequestFilePath);
            if (!File.Exists(cleanPlanFile)) {
                throw new FileNotFoundException("Plan or request file not found.", cleanPlanFile);
            }

            string sweRoot = ResolveSweRootForCheck(cleanPsdzRoot);

            byte[] planBytes;
            using (PathGuard guard = new PathGuard()) {
                planBytes = ReadBoundedBytesGuarded(guard, cleanPlanFile, MaxPlanFileBytes);
            }
            if (planBytes.Length == 0) {
                throw new InvalidDataException("Plan or request file is empty.");
            }

            string text = DecodeUtf8OrLatin1(planBytes);
            string trimmed = text.TrimStart('\ufeff', ' ', '\t', '\r', '\n');
            if (trimmed.Length == 0) {
                throw new InvalidDataException("Plan or request file is empty.");
            }

            SdpPlanKind kind;
            List<SgbmIdEntry> required;
            if (trimmed[0] == '<') {
                required = ParsePlanXml(trimmed, out kind);
            } else if (trimmed[0] == '{') {
                kind = SdpPlanKind.SecureCodingJson;
                required = ParseSecureCodingRequestJson(trimmed);
            } else {
                throw new InvalidDataException("Unsupported plan or request format. Expected TAL/SVT XML or SecureCoding JSON.");
            }

            List<SgbmIdEntry> uniqueRequired = DeduplicateAndSort(required);
            SweInventory inventory = BuildSweInventory(sweRoot);

            MissingSweReport report = new MissingSweReport();
            report.SourceKind = kind;
            report.SourceFile = Path.GetFileName(cleanPlanFile);
            report.ResolvedSweRoot = sweRoot;
            report.TotalRequired = uniqueRequired.Count;

            for (int i = 0; i < uniqueRequired.Count; i++) {
                SgbmIdEntry entry = uniqueRequired[i];
                if (inventory.Contains(entry)) {
                    report.PresentSwes.Add(entry);
                } else {
                    report.MissingSwes.Add(entry);
                }
            }
            report.PresentCount = report.PresentSwes.Count;
            report.MissingCount = report.MissingSwes.Count;
            return report;
        }

        public static string FormatMissingReport(MissingSweReport report, bool asJson)
        {
            if (report == null) throw new ArgumentNullException("report");
            return asJson ? FormatMissingReportJson(report) : FormatMissingReportText(report);
        }

        public static string FormatMissingReportText(MissingSweReport report)
        {
            if (report == null) throw new ArgumentNullException("report");
            StringBuilder sb = new StringBuilder();
            sb.Append("Source: ").AppendLine(report.SourceFile);
            sb.Append("Type: ").AppendLine(report.SourceKind.ToString());
            sb.Append("SweRoot: ").AppendLine(report.ResolvedSweRoot);
            sb.Append("Summary: ").Append(report.PresentCount.ToString(CultureInfo.InvariantCulture))
              .Append('/').Append(report.TotalRequired.ToString(CultureInfo.InvariantCulture))
              .Append(" present, ").Append(report.MissingCount.ToString(CultureInfo.InvariantCulture))
              .AppendLine(" missing");
            if (report.MissingSwes.Count == 0) {
                sb.AppendLine("Missing: none");
            } else {
                sb.AppendLine("Missing SWEs:");
                for (int i = 0; i < report.MissingSwes.Count; i++) {
                    SgbmIdEntry entry = report.MissingSwes[i];
                    sb.Append("  - ").Append(entry.DisplayId).Append(" (").Append(entry.CanonicalId).AppendLine(")");
                }
            }
            return sb.ToString();
        }

        public static string FormatMissingReportJson(MissingSweReport report)
        {
            if (report == null) throw new ArgumentNullException("report");
            JsonObject root = new JsonObject();
            root["sourceFile"] = JsonValue.FromString(report.SourceFile);
            root["sourceKind"] = JsonValue.FromString(report.SourceKind.ToString());
            root["sweRoot"] = JsonValue.FromString(report.ResolvedSweRoot);
            root["totalRequired"] = JsonValue.FromInt64(report.TotalRequired);
            root["presentCount"] = JsonValue.FromInt64(report.PresentCount);
            root["missingCount"] = JsonValue.FromInt64(report.MissingCount);
            root["complete"] = JsonValue.FromBoolean(report.IsComplete);

            JsonArray missingArr = new JsonArray();
            for (int i = 0; i < report.MissingSwes.Count; i++) {
                SgbmIdEntry e = report.MissingSwes[i];
                JsonObject item = new JsonObject();
                item["displayId"] = JsonValue.FromString(e.DisplayId);
                item["canonicalId"] = JsonValue.FromString(e.CanonicalId);
                item["processClass"] = JsonValue.FromString(e.ProcessClass);
                item["id"] = JsonValue.FromString(e.IdHex);
                item["mainVersion"] = e.MainVersion.HasValue ? (JsonNode)JsonValue.FromInt64(e.MainVersion.Value) : JsonValue.Null;
                item["subVersion"] = e.SubVersion.HasValue ? (JsonNode)JsonValue.FromInt64(e.SubVersion.Value) : JsonValue.Null;
                item["patchVersion"] = e.PatchVersion.HasValue ? (JsonNode)JsonValue.FromInt64(e.PatchVersion.Value) : JsonValue.Null;
                if (!String.IsNullOrEmpty(e.SourceContext)) {
                    item["context"] = JsonValue.FromString(e.SourceContext);
                }
                missingArr.Add(item);
            }
            root["missing"] = missingArr;
            return root.ToIndentedString();
        }

        private static List<SgbmIdEntry> ParsePlanXml(string xmlText, out SdpPlanKind kind)
        {
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.IgnoreComments = true;
            settings.IgnoreProcessingInstructions = true;
            settings.MaxCharactersFromEntities = 0;
            settings.MaxCharactersInDocument = 64L * 1024L * 1024L;

            using (StringReader depthSr = new StringReader(xmlText))
            using (XmlReader depthXr = XmlReader.Create(depthSr, settings)) {
                while (depthXr.Read()) {
                    if (depthXr.Depth > MaxXmlDepth) {
                        throw new InvalidDataException("XML nesting exceeds maximum allowed depth.");
                    }
                }
            }

            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            using (StringReader sr = new StringReader(xmlText))
            using (XmlReader xr = XmlReader.Create(sr, settings)) {
                doc.Load(xr);
            }

            XmlElement root = doc.DocumentElement;
            if (root == null) {
                throw new InvalidDataException("XML document has no root element.");
            }

            List<SgbmIdEntry> entries = new List<SgbmIdEntry>();
            if (String.Equals(root.LocalName, "tal", StringComparison.OrdinalIgnoreCase)) {
                kind = SdpPlanKind.TalXml;
                CollectTalSgbms(root, null, false, 0, entries);
                return entries;
            }
            if (String.Equals(root.LocalName, "svt", StringComparison.OrdinalIgnoreCase)) {
                kind = SdpPlanKind.SvtXml;
                CollectSvtSgbms(root, 0, entries);
                return entries;
            }
            throw new InvalidDataException("Unsupported XML root element '" + root.LocalName + "'. Expected 'tal' or 'svt'.");
        }

        private static void CollectTalSgbms(XmlElement element, string activeAction, bool insideSweAction, int depth, List<SgbmIdEntry> output)
        {
            if (depth > MaxXmlDepth) {
                throw new InvalidDataException("XML nesting exceeds maximum allowed depth.");
            }
            string status = element.GetAttribute("status");
            if (String.Equals(status, "NotExecutable", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(status, "Finished", StringComparison.OrdinalIgnoreCase)) {
                return;
            }

            string local = element.LocalName;
            bool nextInside = insideSweAction;
            string nextAction = activeAction;

            if (TalSweContainers.Contains(local)) {
                nextInside = true;
                nextAction = local;
            } else if (String.Equals(local, "hwInstall", StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(local, "hwDeinstall", StringComparison.OrdinalIgnoreCase)) {
                return;
            }

            if (nextInside && (String.Equals(local, "sgbmid", StringComparison.OrdinalIgnoreCase) ||
                               String.Equals(local, "partIdentification", StringComparison.OrdinalIgnoreCase))) {
                SgbmIdEntry parsed = TryParseXmlSgbmElement(element, nextAction ?? "tal");
                if (parsed != null && !HardwareOnlyClasses.Contains(parsed.ProcessClass)) {
                    output.Add(parsed);
                }
                return;
            }

            for (XmlNode child = element.FirstChild; child != null; child = child.NextSibling) {
                XmlElement childEl = child as XmlElement;
                if (childEl != null) {
                    CollectTalSgbms(childEl, nextAction, nextInside, depth + 1, output);
                }
            }
        }

        private static void CollectSvtSgbms(XmlElement element, int depth, List<SgbmIdEntry> output)
        {
            if (depth > MaxXmlDepth) {
                throw new InvalidDataException("XML nesting exceeds maximum allowed depth.");
            }
            string local = element.LocalName;
            if (String.Equals(local, "partIdentification", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(local, "sgbmid", StringComparison.OrdinalIgnoreCase)) {
                SgbmIdEntry parsed = TryParseXmlSgbmElement(element, "svt");
                if (parsed != null && !HardwareOnlyClasses.Contains(parsed.ProcessClass)) {
                    output.Add(parsed);
                }
                return;
            }

            for (XmlNode child = element.FirstChild; child != null; child = child.NextSibling) {
                XmlElement childEl = child as XmlElement;
                if (childEl != null) {
                    CollectSvtSgbms(childEl, depth + 1, output);
                }
            }
        }

        private static SgbmIdEntry TryParseXmlSgbmElement(XmlElement element, string context)
        {
            string proc = GetChildOrAttr(element, "processClass");
            string idRaw = GetChildOrAttr(element, "id");
            if (String.IsNullOrWhiteSpace(proc) || String.IsNullOrWhiteSpace(idRaw)) {
                return null;
            }

            Match idMatch = HexIdRegex.Match(idRaw.Trim());
            if (!idMatch.Success) return null;
            string idHex = idMatch.Groups[1].Value.ToLowerInvariant().PadLeft(8, '0');

            int? mainVer = TryParseVersionNumber(GetChildOrAttr(element, "mainVersion"));
            int? subVer = TryParseVersionNumber(GetChildOrAttr(element, "subVersion"));
            int? patchVer = TryParseVersionNumber(GetChildOrAttr(element, "patchVersion"));

            if (mainVer.HasValue && subVer.HasValue && patchVer.HasValue) {
                return new SgbmIdEntry(proc, idHex, mainVer, subVer, patchVer, context);
            }
            if (!mainVer.HasValue && !subVer.HasValue && !patchVer.HasValue) {
                return new SgbmIdEntry(proc, idHex, null, null, null, context);
            }
            return null;
        }

        private static string GetChildOrAttr(XmlElement element, string localName)
        {
            for (XmlNode child = element.FirstChild; child != null; child = child.NextSibling) {
                XmlElement childEl = child as XmlElement;
                if (childEl != null && String.Equals(childEl.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                    return childEl.InnerText == null ? null : childEl.InnerText.Trim();
                }
            }
            if (element.HasAttributes) {
                for (int i = 0; i < element.Attributes.Count; i++) {
                    XmlAttribute attr = element.Attributes[i];
                    if (String.Equals(attr.LocalName, localName, StringComparison.OrdinalIgnoreCase)) {
                        return attr.Value == null ? null : attr.Value.Trim();
                    }
                }
            }
            return null;
        }

        private static List<SgbmIdEntry> ParseSecureCodingRequestJson(string jsonText)
        {
            JsonObject root = StrictJson.ParseObject(jsonText);
            JsonNode calcNode = FindPropertyIgnoreCase(root, "calcEcuData");
            JsonArray ecuArray = null;

            if (calcNode is JsonObject) {
                ecuArray = FindPropertyIgnoreCase((JsonObject)calcNode, "ecuData") as JsonArray;
            } else if (calcNode is JsonArray) {
                ecuArray = (JsonArray)calcNode;
            } else {
                ecuArray = FindPropertyIgnoreCase(root, "ecuData") as JsonArray;
            }

            if (ecuArray == null) {
                throw new InvalidDataException("JSON payload does not contain a valid calcEcuData/ecuData array.");
            }

            List<SgbmIdEntry> entries = new List<SgbmIdEntry>();
            for (int i = 0; i < ecuArray.Count; i++) {
                JsonObject ecu = ecuArray[i] as JsonObject;
                if (ecu == null) continue;
                ExtractJsonSgbmField(ecu, "btld", "BTLD", entries);
                ExtractJsonSgbmField(ecu, "BTLD-SGBM-NO", "BTLD", entries);
                ExtractJsonSgbmField(ecu, "cafd", "CAFD", entries);
                ExtractJsonSgbmField(ecu, "cafds", "CAFD", entries);
                ExtractJsonSgbmField(ecu, "CAFD-SGBM-ID", "CAFD", entries);
                ExtractJsonSgbmField(ecu, "swfl", "SWFL", entries);
                ExtractJsonSgbmField(ecu, "swfls", "SWFL", entries);
                ExtractJsonSgbmField(ecu, "ibad", "IBAD", entries);
                ExtractJsonSgbmField(ecu, "ibads", "IBAD", entries);
            }
            return entries;
        }

        private static void ExtractJsonSgbmField(JsonObject obj, string keyName, string defaultClass, List<SgbmIdEntry> output)
        {
            JsonNode node = FindPropertyIgnoreCase(obj, keyName);
            if (node == null || node.Kind == JsonKind.Null) return;
            if (node.Kind == JsonKind.String) {
                SgbmIdEntry entry = TryParseSgbmString(node.AsString(), defaultClass, "calcEcuData");
                if (entry != null && !HardwareOnlyClasses.Contains(entry.ProcessClass)) {
                    output.Add(entry);
                }
                return;
            }
            JsonArray arr = node as JsonArray;
            if (arr != null) {
                for (int i = 0; i < arr.Count; i++) {
                    JsonNode item = arr[i];
                    if (item != null && item.Kind == JsonKind.String) {
                        SgbmIdEntry entry = TryParseSgbmString(item.AsString(), defaultClass, "calcEcuData");
                        if (entry != null && !HardwareOnlyClasses.Contains(entry.ProcessClass)) {
                            output.Add(entry);
                        }
                    }
                }
            }
        }

        private static JsonNode FindPropertyIgnoreCase(JsonObject obj, string name)
        {
            if (obj == null) return null;
            IList<JsonPropertyEntry> props = obj.Properties();
            for (int i = 0; i < props.Count; i++) {
                if (String.Equals(props[i].Name, name, StringComparison.OrdinalIgnoreCase)) {
                    return props[i].Value;
                }
            }
            return null;
        }

        internal static SgbmIdEntry TryParseSgbmString(string raw, string defaultClass, string context)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();

            Match m = SgbmFullUnderscoreRegex.Match(s);
            if (m.Success) {
                return BuildEntryFromGroups(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value, context);
            }

            m = SgbmHyphenDotRegex.Match(s);
            if (m.Success) {
                return BuildEntryFromGroups(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value, context);
            }

            m = SweDottedFileRegex.Match(s);
            if (m.Success) {
                return BuildEntryFromGroups(m.Groups[1].Value, m.Groups[2].Value, m.Groups[4].Value, m.Groups[5].Value, m.Groups[6].Value, context);
            }

            m = SweUnderscoreFileRegex.Match(s);
            if (m.Success) {
                return BuildEntryFromGroups(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value, context);
            }

            m = SgbmVersionlessRegex.Match(s);
            if (m.Success) {
                return new SgbmIdEntry(m.Groups[1].Value, m.Groups[2].Value, null, null, null, context);
            }

            if (!String.IsNullOrWhiteSpace(defaultClass)) {
                Match hm = HexIdRegex.Match(s);
                if (hm.Success) {
                    return new SgbmIdEntry(defaultClass, hm.Groups[1].Value, null, null, null, context);
                }
            }
            return null;
        }

        private static SgbmIdEntry BuildEntryFromGroups(string proc, string hex, string mainStr, string subStr, string patchStr, string context)
        {
            int? mainVer = TryParseVersionNumber(mainStr);
            int? subVer = TryParseVersionNumber(subStr);
            int? patchVer = TryParseVersionNumber(patchStr);
            if (!mainVer.HasValue || !subVer.HasValue || !patchVer.HasValue) return null;
            return new SgbmIdEntry(proc, hex, mainVer, subVer, patchVer, context);
        }

        private static int? TryParseVersionNumber(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            int value;
            if (!Int32.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value)) {
                return null;
            }
            if (value < 0 || value > 999) return null;
            return value;
        }

        private static List<SgbmIdEntry> DeduplicateAndSort(List<SgbmIdEntry> raw)
        {
            Dictionary<string, SgbmIdEntry> map = new Dictionary<string, SgbmIdEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < raw.Count; i++) {
                SgbmIdEntry entry = raw[i];
                if (!map.ContainsKey(entry.CanonicalId)) {
                    map[entry.CanonicalId] = entry;
                }
            }
            List<SgbmIdEntry> list = new List<SgbmIdEntry>(map.Values);
            list.Sort();
            return list;
        }

        private sealed class SweInventory
        {
            private readonly HashSet<string> exactKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> baseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            internal void Add(string procClass, string idHex, int mainVer, int subVer, int patchVer)
            {
                string proc = procClass.ToLowerInvariant();
                string id = idHex.ToLowerInvariant().PadLeft(8, '0');
                baseKeys.Add(proc + "_" + id);
                exactKeys.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}_{1}_{2:000}_{3:000}_{4:000}",
                    proc,
                    id,
                    mainVer,
                    subVer,
                    patchVer));
            }

            internal bool Contains(SgbmIdEntry entry)
            {
                if (entry.HasVersion) {
                    return exactKeys.Contains(entry.CanonicalId);
                }
                return baseKeys.Contains(entry.ProcessClass.ToLowerInvariant() + "_" + entry.IdHex);
            }
        }

        private static SweInventory BuildSweInventory(string sweRoot)
        {
            SweInventory inv = new SweInventory();
            if (String.IsNullOrEmpty(sweRoot) || !Directory.Exists(sweRoot) || IsReparsePoint(sweRoot)) {
                return inv;
            }

            IndexSweFilesInDir(sweRoot, inv);
            string[] subDirs = Directory.GetDirectories(sweRoot);
            for (int i = 0; i < subDirs.Length; i++) {
                string sub = subDirs[i];
                if (IsReparsePoint(sub)) continue;
                IndexSweFilesInDir(sub, inv);
            }
            return inv;
        }

        private static void IndexSweFilesInDir(string dir, SweInventory inv)
        {
            string[] files = Directory.GetFiles(dir);
            for (int i = 0; i < files.Length; i++) {
                string file = files[i];
                if (IsReparsePoint(file)) continue;
                string name = Path.GetFileName(file);
                if (String.IsNullOrEmpty(name)) continue;
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;

                string proc;
                string idHex;
                string ext;
                int mainVer;
                int subVer;
                int patchVer;
                if (!TryParseSweFileName(name, out proc, out idHex, out ext, out mainVer, out subVer, out patchVer)) {
                    continue;
                }
                if (BinaryPayloadClasses.Contains(proc) &&
                    String.Equals(ext, "xml", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }
                inv.Add(proc, idHex, mainVer, subVer, patchVer);
            }
        }

        private static bool TryParseSweFileName(
            string fileName,
            out string procClass,
            out string idHex,
            out string ext,
            out int mainVer,
            out int subVer,
            out int patchVer)
        {
            procClass = null;
            idHex = null;
            ext = string.Empty;
            mainVer = 0;
            subVer = 0;
            patchVer = 0;

            Match m = SweDottedFileRegex.Match(fileName);
            if (m.Success) {
                procClass = m.Groups[1].Value;
                idHex = m.Groups[2].Value;
                ext = m.Groups[3].Value;
                return Int32.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out mainVer) &&
                       Int32.TryParse(m.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out subVer) &&
                       Int32.TryParse(m.Groups[6].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patchVer);
            }

            m = SweUnderscoreFileRegex.Match(fileName);
            if (m.Success) {
                procClass = m.Groups[1].Value;
                idHex = m.Groups[2].Value;
                ext = m.Groups[6].Success ? m.Groups[6].Value : string.Empty;
                return Int32.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out mainVer) &&
                       Int32.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out subVer) &&
                       Int32.TryParse(m.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patchVer);
            }

            return false;
        }

        private static void ScanSweDirectory(string sweDir, SdpDatabaseReport report)
        {
            string[] rootFiles = Directory.GetFiles(sweDir);
            for (int i = 0; i < rootFiles.Length; i++) {
                RecordSweFile(rootFiles[i], null, report);
            }

            string[] subDirs = Directory.GetDirectories(sweDir);
            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < subDirs.Length; i++) {
                string sub = subDirs[i];
                if (IsReparsePoint(sub)) continue;
                string category = Path.GetFileName(sub);
                if (String.IsNullOrEmpty(category)) continue;
                string[] files = Directory.GetFiles(sub);
                for (int j = 0; j < files.Length; j++) {
                    RecordSweFile(files[j], category, report);
                }
            }
        }

        private static void RecordSweFile(string filePath, string folderCategory, SdpDatabaseReport report)
        {
            if (IsReparsePoint(filePath)) return;
            string name = Path.GetFileName(filePath);
            if (String.IsNullOrEmpty(name) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;

            string category = folderCategory;
            if (String.IsNullOrEmpty(category)) {
                int us = name.IndexOf('_');
                category = us > 0 ? name.Substring(0, us) : "other";
            }
            category = category.ToLowerInvariant();

            long size = 0;
            try {
                FileInfo fi = new FileInfo(filePath);
                if (!fi.Exists) return;
                size = fi.Length;
            }
            catch (Exception) {
                return;
            }

            report.TotalSweFiles++;
            report.TotalSweBytes += size;

            int count;
            report.CategoryCounts.TryGetValue(category, out count);
            report.CategoryCounts[category] = count + 1;

            long catBytes;
            report.CategoryBytes.TryGetValue(category, out catBytes);
            report.CategoryBytes[category] = catBytes + size;
        }

        private static void ScanMainSeriesDirectory(string mainseriesDir, SdpDatabaseReport report)
        {
            string[] seriesDirs = Directory.GetDirectories(mainseriesDir);
            Array.Sort(seriesDirs, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < seriesDirs.Length; i++) {
                string sDir = seriesDirs[i];
                if (IsReparsePoint(sDir)) continue;
                string seriesName = Path.GetFileName(sDir);
                if (String.IsNullOrEmpty(seriesName)) continue;

                List<string> iLevels = new List<string>();
                string[] subDirs = Directory.GetDirectories(sDir);
                Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                for (int j = 0; j < subDirs.Length; j++) {
                    if (IsReparsePoint(subDirs[j])) continue;
                    string leaf = Path.GetFileName(subDirs[j]);
                    if (!String.IsNullOrEmpty(leaf)) {
                        iLevels.Add(leaf);
                    }
                }
                report.MainSeries.Add(new MainSeriesInfo(seriesName, iLevels));
            }
        }

        private static void ResolveDefaultIstaPsdzPaths(string istaRoot, out string mountRoot, out string psdzDir)
        {
            string dataRoot = Path.Combine(istaRoot, @"PSdZ\data");
            string dataPsdz = Path.Combine(dataRoot, "psdzdata");
            if (IsSafeNonReparseDirectory(dataPsdz) && HasAnyPsdzMarkerUnchecked(dataPsdz)) {
                mountRoot = dataRoot;
                psdzDir = dataPsdz;
                return;
            }

            string swiRoot = Path.Combine(istaRoot, @"PSdZ\data_swi");
            string swiPsdz = Path.Combine(swiRoot, "psdzdata");
            if (IsSafeNonReparseDirectory(swiPsdz) && HasAnyPsdzMarkerUnchecked(swiPsdz)) {
                mountRoot = swiRoot;
                psdzDir = swiPsdz;
                return;
            }

            if (IsSafeNonReparseDirectory(dataRoot) && HasAnyPsdzMarkerUnchecked(dataRoot)) {
                mountRoot = dataRoot;
                psdzDir = dataRoot;
                return;
            }

            if (IsSafeNonReparseDirectory(swiRoot) && HasAnyPsdzMarkerUnchecked(swiRoot)) {
                mountRoot = swiRoot;
                psdzDir = swiRoot;
                return;
            }

            mountRoot = dataRoot;
            psdzDir = dataPsdz;
        }

        private static bool IsSafeNonReparseDirectory(string dirPath)
        {
            if (String.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) {
                return false;
            }
            try {
                InstallerEngine.RejectLinks(dirPath);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        private static string ResolveConfiguredPath(string configured, string istaRoot)
        {
            if (configured.StartsWith(@"\\", StringComparison.Ordinal)) {
                throw new IOException("Network UNC paths are not supported for PsdzDataPath.");
            }
            if (Path.IsPathRooted(configured)) {
                return Path.GetFullPath(configured);
            }
            if (!String.IsNullOrWhiteSpace(istaRoot)) {
                string releaseDir = Path.Combine(Path.GetFullPath(istaRoot.Trim()), @"TesterGUI\bin\Release");
                return Path.GetFullPath(Path.Combine(releaseDir, configured));
            }
            return Path.GetFullPath(configured);
        }

        private static string ResolveSweRootForCheck(string cleanPsdzRoot)
        {
            string nestedPsdz = Path.Combine(cleanPsdzRoot, "psdzdata");
            if (Directory.Exists(nestedPsdz)) {
                ValidateLocalDirectoryPathForRead(nestedPsdz);
                string nestedSwe = Path.Combine(nestedPsdz, "swe");
                if (Directory.Exists(nestedSwe)) ValidateLocalDirectoryPathForRead(nestedSwe);
                return nestedSwe;
            }
            string directSwe = Path.Combine(cleanPsdzRoot, "swe");
            if (Directory.Exists(directSwe)) {
                ValidateLocalDirectoryPathForRead(directSwe);
                return directSwe;
            }
            if (String.Equals(Path.GetFileName(cleanPsdzRoot), "swe", StringComparison.OrdinalIgnoreCase)) {
                return cleanPsdzRoot;
            }
            return directSwe;
        }

        private static int CountValidPsdzMarkers(PathGuard guard, string psdzDir)
        {
            int count = 0;
            for (int i = 0; i < PsdzMarkerFolders.Length; i++) {
                string markerPath = Path.Combine(psdzDir, PsdzMarkerFolders[i]);
                if (Directory.Exists(markerPath)) {
                    InstallerEngine.RejectLinks(markerPath);
                    guard.Pin(markerPath);
                    count++;
                }
            }
            return count;
        }

        private static bool HasAnyPsdzMarkerUnchecked(string dir)
        {
            for (int i = 0; i < PsdzMarkerFolders.Length; i++) {
                string markerPath = Path.Combine(dir, PsdzMarkerFolders[i]);
                if (Directory.Exists(markerPath) && !IsReparsePoint(markerPath)) {
                    return true;
                }
            }
            return false;
        }

        private static bool IsReparsePoint(string path)
        {
            try {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception) {
                return true;
            }
        }

        private static string ValidateLocalDirectoryPathForRead(string path)
        {
            string trimmed = path == null ? string.Empty : path.Trim();
            if (trimmed.Length == 0) throw new ArgumentException("Directory path is empty.", "path");
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)) {
                throw new IOException("Network UNC paths are not supported.");
            }
            string full = Path.GetFullPath(trimmed);
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) {
                throw new IOException("Network UNC paths are not supported.");
            }
            string root = Path.GetPathRoot(full);
            if (String.IsNullOrEmpty(root) || new DriveInfo(root).DriveType == DriveType.Network) {
                throw new IOException("Network drives are not supported.");
            }
            InstallerEngine.RejectLinks(full);
            return TrimTrailingSlash(full, root);
        }

        private static string ValidateLocalFilePathForRead(string path)
        {
            string trimmed = path == null ? string.Empty : path.Trim();
            if (trimmed.Length == 0) throw new ArgumentException("File path is empty.", "path");
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)) {
                throw new IOException("Network UNC paths are not supported.");
            }
            string full = Path.GetFullPath(trimmed);
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) {
                throw new IOException("Network UNC paths are not supported.");
            }
            string root = Path.GetPathRoot(full);
            if (String.IsNullOrEmpty(root) || new DriveInfo(root).DriveType == DriveType.Network) {
                throw new IOException("Network drives are not supported.");
            }
            InstallerEngine.RejectLinks(full);
            return full;
        }

        private static byte[] ReadBoundedBytesGuarded(PathGuard guard, string filePath, int maxBytes)
        {
            using (FileStream fs = guard.Read(filePath))
            using (MemoryStream ms = new MemoryStream()) {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = fs.Read(buffer, 0, buffer.Length)) > 0) {
                    if (ms.Length + read > maxBytes) {
                        throw new IOException("Input file exceeds maximum allowed size.");
                    }
                    ms.Write(buffer, 0, read);
                }
                return ms.ToArray();
            }
        }

        private static string DecodeUtf8OrLatin1(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) {
                try {
                    return new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
                }
                catch (DecoderFallbackException ex) {
                    throw new InvalidDataException("Invalid UTF-8 BOM payload.", ex);
                }
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE &&
                !(bytes.Length >= 4 && bytes[2] == 0x00 && bytes[3] == 0x00)) {
                try {
                    return new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2);
                }
                catch (DecoderFallbackException ex) {
                    throw new InvalidDataException("Invalid UTF-16 LE payload.", ex);
                }
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) {
                try {
                    return new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2);
                }
                catch (DecoderFallbackException ex) {
                    throw new InvalidDataException("Invalid UTF-16 BE payload.", ex);
                }
            }
            try {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException) {
                return Encoding.GetEncoding(28591).GetString(bytes);
            }
        }

        private static string TrimTrailingSlash(string full, string root)
        {
            if (String.IsNullOrEmpty(full)) return string.Empty;
            if (!String.IsNullOrEmpty(root) && String.Equals(full, root, StringComparison.OrdinalIgnoreCase)) {
                return full;
            }
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsDriveRoot(string normPath, string root)
        {
            string normRoot = String.IsNullOrEmpty(root)
                ? string.Empty
                : root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normVal = String.IsNullOrEmpty(normPath)
                ? string.Empty
                : normPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return String.IsNullOrEmpty(normRoot) || String.Equals(normVal, normRoot, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDisallowedSystemDirectory(string normPath)
        {
            string winDir = TrimDir(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            string sysDir = TrimDir(Environment.GetFolderPath(Environment.SpecialFolder.System));
            string pfDir = TrimDir(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            string pf86Dir = TrimDir(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            string pdDir = TrimDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            string bridgeDir = String.IsNullOrEmpty(pdDir) ? string.Empty : Path.Combine(pdDir, "BridgeMobility");

            if (IsSameOrInsideDirectory(normPath, winDir)) return true;
            if (IsSameOrInsideDirectory(normPath, sysDir)) return true;
            if (IsSameOrInsideDirectory(normPath, pfDir)) return true;
            if (IsSameOrInsideDirectory(normPath, pf86Dir)) return true;
            if (IsSameOrInsideDirectory(normPath, bridgeDir)) return true;
            if (!String.IsNullOrEmpty(pdDir) && String.Equals(normPath, pdDir, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsCircularOrInsideIsta(string normPath, string istaRoot)
        {
            if (!String.IsNullOrWhiteSpace(istaRoot)) {
                try {
                    string fullIsta = Path.GetFullPath(istaRoot.Trim());
                    string normIsta = TrimTrailingSlash(fullIsta, Path.GetPathRoot(fullIsta));
                    if (IsSameOrInsideDirectory(normPath, normIsta) || IsSameOrInsideDirectory(normIsta, normPath)) {
                        return true;
                    }
                }
                catch (Exception) { }
            }

            try {
                string root = Path.GetPathRoot(normPath);
                string cursor = normPath;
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

        private static string TrimDir(string path)
        {
            return String.IsNullOrEmpty(path) ? string.Empty : path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsSameOrInsideDirectory(string candidate, string rootDir)
        {
            if (String.IsNullOrEmpty(rootDir) || String.IsNullOrEmpty(candidate)) return false;
            if (String.Equals(candidate, rootDir, StringComparison.OrdinalIgnoreCase)) return true;
            return candidate.StartsWith(rootDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureIstaNotRunning()
        {
            if (isIstaRunning()) {
                throw new InvalidOperationException("ErrIstaRunning");
            }
        }

        private static bool DefaultIsIstaRunning()
        {
            for (int i = 0; i < ActiveIstaProcessNames.Length; i++) {
                Process[] procs = Process.GetProcessesByName(ActiveIstaProcessNames[i]);
                try {
                    if (procs.Length > 0) return true;
                }
                finally {
                    for (int j = 0; j < procs.Length; j++) {
                        procs[j].Dispose();
                    }
                }
            }
            return false;
        }

        private static T WithMutex<T>(Func<T> action)
        {
            using (Mutex gate = new Mutex(false, SdpMutexName)) {
                bool acquired = false;
                try {
                    try {
                        acquired = gate.WaitOne(10000);
                    }
                    catch (AbandonedMutexException) {
                        acquired = true;
                    }
                    if (!acquired) {
                        throw new IOException("Another SDP mount operation is already in progress.");
                    }
                    return action();
                }
                finally {
                    if (acquired) {
                        gate.ReleaseMutex();
                    }
                }
            }
        }

        private bool? ResolveSubkeyExisted()
        {
            HklmRheingoldRegistryStore hklm = registryStore as HklmRheingoldRegistryStore;
            if (hklm != null) return hklm.SubkeyExists();
            return null;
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

        private static void EnsureAncestorDirectories(PathGuard guard, string dir)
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

        private SdpMountBackupRecord LoadBackupStrict(PathGuard guard)
        {
            string raw = guard.ReadText(backupPath);
            if (String.IsNullOrWhiteSpace(raw)) {
                throw new IOException("SDP mount backup JSON is empty.");
            }
            JsonObject root;
            try {
                root = StrictJson.ParseObject(raw);
            }
            catch (Exception ex) {
                throw new IOException("SDP mount backup JSON is corrupt.", ex);
            }
            return SdpMountBackupRecord.FromJson(root);
        }

        private void SaveBackupAtomic(PathGuard guard, SdpMountBackupRecord rec)
        {
            byte[] utf8 = new UTF8Encoding(false).GetBytes(rec.ToJson().ToCompactString());
            string dir = Path.GetDirectoryName(backupPath);
            string tempPath = Path.Combine(dir, "sdp-mount-backup." + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (FileStream fs = guard.WriteNew(tempPath)) {
                    fs.Write(utf8, 0, utf8.Length);
                    fs.Flush(true);
                }
                guard.Replace(tempPath, backupPath);
            }
            catch {
                try {
                    if (File.Exists(tempPath)) guard.Delete(tempPath);
                }
                catch (Exception) { }
                throw;
            }
        }

        private sealed class SdpMountBackupRecord
        {
            internal bool Existed;
            internal RegistryValueKind ValueKind;
            internal object Value;
            internal bool? SubkeyExisted;

            internal static SdpMountBackupRecord FromSnapshot(RegistryValueSnapshot snap, bool? subkeyExisted)
            {
                SdpMountBackupRecord rec = new SdpMountBackupRecord();
                rec.SubkeyExisted = subkeyExisted;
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

            internal JsonObject ToJson()
            {
                JsonObject obj = new JsonObject();
                obj["version"] = JsonValue.FromInt64(1);
                obj["subkey"] = JsonValue.FromString(HklmRheingoldRegistryStore.SubkeyPath);
                obj["keyName"] = JsonValue.FromString(PsdzDataPathKey);
                if (SubkeyExisted.HasValue) {
                    obj["subkeyExisted"] = JsonValue.FromBoolean(SubkeyExisted.Value);
                }
                obj["existed"] = JsonValue.FromBoolean(Existed);
                obj["valueKind"] = JsonValue.FromString(ValueKind.ToString());
                if (!Existed || Value == null) {
                    obj["value"] = JsonValue.Null;
                } else if (ValueKind == RegistryValueKind.DWord || ValueKind == RegistryValueKind.QWord) {
                    obj["value"] = JsonValue.FromInt64(Convert.ToInt64(Value, CultureInfo.InvariantCulture));
                } else if ((ValueKind == RegistryValueKind.Binary || ValueKind == RegistryValueKind.None) && Value is byte[]) {
                    obj["value"] = JsonValue.FromString(Convert.ToBase64String((byte[])Value));
                } else if (ValueKind == RegistryValueKind.MultiString && Value is string[]) {
                    JsonArray arr = new JsonArray();
                    string[] strs = (string[])Value;
                    for (int i = 0; i < strs.Length; i++) {
                        arr.Add(JsonValue.FromString(strs[i] ?? string.Empty));
                    }
                    obj["value"] = arr;
                } else {
                    obj["value"] = JsonValue.FromString(Convert.ToString(Value, CultureInfo.InvariantCulture) ?? string.Empty);
                }
                return obj;
            }

            internal static SdpMountBackupRecord FromJson(JsonObject obj)
            {
                JsonNode verNode = obj["version"];
                long? ver = verNode != null ? verNode.AsInt64() : null;
                if (!ver.HasValue || ver.Value != 1) {
                    throw new IOException("Unsupported SDP mount backup version.");
                }
                JsonNode keyNode = obj["keyName"];
                string keyName = keyNode != null ? keyNode.AsString() : null;
                if (!String.Equals(keyName, PsdzDataPathKey, StringComparison.OrdinalIgnoreCase)) {
                    throw new IOException("Unexpected keyName in SDP mount backup.");
                }
                JsonNode existedNode = obj["existed"];
                JsonNode kindNode = obj["valueKind"];
                bool? existed = existedNode != null ? existedNode.AsBoolean() : null;
                string kindStr = kindNode != null ? kindNode.AsString() : null;
                if (!existed.HasValue || String.IsNullOrWhiteSpace(kindStr)) {
                    throw new IOException("Incomplete SDP mount backup.");
                }
                RegistryValueKind kind;
                if (!Enum.TryParse<RegistryValueKind>(kindStr, out kind)) {
                    throw new IOException("Invalid valueKind in SDP mount backup.");
                }

                SdpMountBackupRecord rec = new SdpMountBackupRecord();
                rec.Existed = existed.Value;
                rec.ValueKind = kind;
                JsonNode subNode = obj["subkeyExisted"];
                rec.SubkeyExisted = subNode != null ? subNode.AsBoolean() : null;

                JsonNode valNode = obj["value"];
                if (!rec.Existed || valNode == null || valNode.Kind == JsonKind.Null) {
                    rec.Value = null;
                } else if (kind == RegistryValueKind.DWord) {
                    long? v = valNode.AsInt64();
                    if (!v.HasValue) throw new IOException("Invalid DWord value in SDP mount backup.");
                    rec.Value = unchecked((int)v.Value);
                } else if (kind == RegistryValueKind.QWord) {
                    long? v = valNode.AsInt64();
                    if (!v.HasValue) throw new IOException("Invalid QWord value in SDP mount backup.");
                    rec.Value = v.Value;
                } else if (kind == RegistryValueKind.Binary || kind == RegistryValueKind.None) {
                    string b64 = valNode.AsString();
                    if (b64 == null) throw new IOException("Invalid Binary value in SDP mount backup.");
                    rec.Value = Convert.FromBase64String(b64);
                } else if (kind == RegistryValueKind.MultiString) {
                    JsonArray arr = valNode as JsonArray;
                    if (arr == null) throw new IOException("Invalid MultiString value in SDP mount backup.");
                    string[] strs = new string[arr.Count];
                    for (int i = 0; i < arr.Count; i++) {
                        strs[i] = arr[i].AsString() ?? string.Empty;
                    }
                    rec.Value = strs;
                } else {
                    string s = valNode.AsString();
                    if (s == null) throw new IOException("Invalid String value in SDP mount backup.");
                    rec.Value = s;
                }
                return rec;
            }
        }
    }
}
