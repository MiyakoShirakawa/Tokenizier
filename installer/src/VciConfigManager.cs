using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Bridge.IstaManualAuth;

namespace Bridge.SfaPatch
{
    public enum VciConnectionMode
    {
        Unknown = 0,
        Enet = 1,
        Icom = 2,
        Dcan = 3,
        J2534 = 4
    }

    public sealed class VciSwitchOptions
    {
        public VciConnectionMode Mode { get; set; }
        public string IcomRemoteHost { get; set; }
        public int? IcomPort { get; set; }
        public string DcanComPort { get; set; }
        public bool? SuppressConnectionLossPopup { get; set; }
    }

    public sealed class EthernetAdapterInfo
    {
        public string Name { get; private set; }
        public string Description { get; private set; }
        public bool IsUp { get; private set; }
        public string[] IPv4Addresses { get; private set; }
        public bool HasApipaAddress { get; private set; }
        public bool HasLanAddress { get; private set; }
        public bool IsEnetReady { get; private set; }

        public EthernetAdapterInfo(
            string name,
            string description,
            bool isUp,
            string[] ipv4Addresses)
        {
            Name = name ?? string.Empty;
            Description = description ?? string.Empty;
            IsUp = isUp;
            List<string> valid = new List<string>();
            bool apipa = false;
            bool lan = false;
            if (ipv4Addresses != null) {
                for (int i = 0; i < ipv4Addresses.Length; i++) {
                    string raw = ipv4Addresses[i];
                    if (String.IsNullOrWhiteSpace(raw)) continue;
                    IPAddress addr;
                    if (!IPAddress.TryParse(raw.Trim(), out addr)) continue;
                    if (addr.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] bytes = addr.GetAddressBytes();
                    if (bytes.Length != 4) continue;
                    string normalized = addr.ToString();
                    valid.Add(normalized);
                    if (bytes[0] == 169 && bytes[1] == 254) {
                        apipa = true;
                    } else if (bytes[0] != 127 && !(bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0)) {
                        lan = true;
                    }
                }
            }
            IPv4Addresses = valid.ToArray();
            HasApipaAddress = apipa;
            HasLanAddress = lan;
            IsEnetReady = isUp && (apipa || lan);
        }
    }

    public sealed class PassThruDeviceInfo
    {
        public string Name { get; private set; }
        public string Vendor { get; private set; }
        public string FunctionLibrary { get; private set; }
        public bool Is64Bit { get; private set; }

        public PassThruDeviceInfo(string name, string vendor, string functionLibrary, bool is64Bit)
        {
            Name = name ?? string.Empty;
            Vendor = vendor ?? string.Empty;
            FunctionLibrary = functionLibrary ?? string.Empty;
            Is64Bit = is64Bit;
        }
    }

    public sealed class VciEnvironmentReport
    {
        public VciConnectionMode ActiveMode { get; internal set; }
        public string EdiabasInterface { get; internal set; }
        public string TcpRemoteHost { get; internal set; }
        public int? TcpPort { get; internal set; }
        public string ObdComPort { get; internal set; }
        public string EdiabasIniPath { get; internal set; }
        public bool EdiabasIniExists { get; internal set; }
        public string ObdIniPath { get; internal set; }
        public bool ObdIniExists { get; internal set; }
        public bool J2534Enabled { get; internal set; }
        public bool AvoidPttDoubleIdent { get; internal set; }
        public bool SuppressConnectionLossPopup { get; internal set; }
        public bool HasBackup { get; internal set; }
        public IList<EthernetAdapterInfo> EthernetAdapters { get; private set; }
        public bool HasEnetReadyAdapter { get; internal set; }
        public IList<string> AvailableComPorts { get; private set; }
        public IList<PassThruDeviceInfo> PassThruDevices { get; private set; }

        public VciEnvironmentReport()
        {
            EdiabasInterface = string.Empty;
            TcpRemoteHost = string.Empty;
            ObdComPort = string.Empty;
            EdiabasIniPath = string.Empty;
            ObdIniPath = string.Empty;
            EthernetAdapters = new List<EthernetAdapterInfo>();
            AvailableComPorts = new List<string>();
            PassThruDevices = new List<PassThruDeviceInfo>();
        }
    }

    public interface INetworkAdapterProbe
    {
        IList<EthernetAdapterInfo> GetEthernetAdapters();
    }

    public interface ISerialPortProbe
    {
        string[] GetAvailableComPorts();
    }

    public interface IPassThruProbe
    {
        IList<PassThruDeviceInfo> GetPassThruDevices();
    }

    public sealed class SystemNetworkAdapterProbe : INetworkAdapterProbe
    {
        public IList<EthernetAdapterInfo> GetEthernetAdapters()
        {
            List<EthernetAdapterInfo> list = new List<EthernetAdapterInfo>();
            try {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++) {
                    NetworkInterface nic = nics[i];
                    if (!IsEthernetType(nic.NetworkInterfaceType)) continue;
                    List<string> ipv4s = new List<string>();
                    try {
                        IPInterfaceProperties props = nic.GetIPProperties();
                        if (props != null && props.UnicastAddresses != null) {
                            foreach (UnicastIPAddressInformation ua in props.UnicastAddresses) {
                                if (ua != null && ua.Address != null && ua.Address.AddressFamily == AddressFamily.InterNetwork) {
                                    ipv4s.Add(ua.Address.ToString());
                                }
                            }
                        }
                    }
                    catch (Exception) { }
                    list.Add(new EthernetAdapterInfo(
                        nic.Name,
                        nic.Description,
                        nic.OperationalStatus == OperationalStatus.Up,
                        ipv4s.ToArray()));
                }
            }
            catch (Exception) { }
            return list;
        }

        private static bool IsEthernetType(NetworkInterfaceType kind)
        {
            return kind == NetworkInterfaceType.Ethernet ||
                   kind == NetworkInterfaceType.GigabitEthernet ||
                   kind == NetworkInterfaceType.FastEthernetT ||
                   kind == NetworkInterfaceType.FastEthernetFx ||
                   kind == NetworkInterfaceType.Ethernet3Megabit;
        }
    }

    public sealed class SystemSerialPortProbe : ISerialPortProbe
    {
        public string[] GetAvailableComPorts()
        {
            try {
                string[] ports = SerialPort.GetPortNames();
                if (ports == null || ports.Length == 0) return new string[0];
                Array.Sort(ports, CompareComPorts);
                return ports;
            }
            catch (Exception) {
                return new string[0];
            }
        }

        internal static int CompareComPorts(string a, string b)
        {
            int numA = ExtractComNumber(a);
            int numB = ExtractComNumber(b);
            if (numA > 0 && numB > 0 && numA != numB) return numA.CompareTo(numB);
            return StringComparer.OrdinalIgnoreCase.Compare(a ?? string.Empty, b ?? string.Empty);
        }

        private static int ExtractComNumber(string port)
        {
            if (String.IsNullOrWhiteSpace(port)) return -1;
            string trimmed = port.Trim();
            if (trimmed.Length < 4 || !trimmed.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) return -1;
            int n;
            return Int32.TryParse(trimmed.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : -1;
        }
    }

    public sealed class HklmPassThruProbe : IPassThruProbe
    {
        private const string PassThruSubkey = @"SOFTWARE\PassThruSupport.04.04";

        public IList<PassThruDeviceInfo> GetPassThruDevices()
        {
            List<PassThruDeviceInfo> results = new List<PassThruDeviceInfo>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectFromView(RegistryView.Registry32, false, results, seen);
            CollectFromView(RegistryView.Registry64, true, results, seen);
            return results;
        }

        private static void CollectFromView(
            RegistryView view,
            bool is64Bit,
            List<PassThruDeviceInfo> results,
            HashSet<string> seen)
        {
            try {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (RegistryKey root = baseKey.OpenSubKey(PassThruSubkey, false)) {
                    if (root == null) return;
                    string[] subNames = root.GetSubKeyNames();
                    Array.Sort(subNames, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < subNames.Length; i++) {
                        string subName = subNames[i];
                        try {
                            using (RegistryKey dev = root.OpenSubKey(subName, false)) {
                                if (dev == null) continue;
                                string name = dev.GetValue("Name") as string;
                                if (String.IsNullOrWhiteSpace(name)) name = subName;
                                string vendor = dev.GetValue("Vendor") as string ?? string.Empty;
                                string lib = dev.GetValue("FunctionLibrary") as string ?? string.Empty;
                                string dedupKey = (is64Bit ? "64|" : "32|") + name.Trim() + "|" + lib.Trim();
                                if (seen.Add(dedupKey)) {
                                    results.Add(new PassThruDeviceInfo(name.Trim(), vendor.Trim(), lib.Trim(), is64Bit));
                                }
                            }
                        }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
        }
    }

    public sealed class VciConfigManager
    {
        internal const string VciMutexName = @"Global\BridgeMobility.VciConfigManager";
        public const string ShowPttSelectionKey = "BMW.Rheingold.ISTAGUI.Dialogs.AdministrationDialog.ShowPTTSelection";
        public const string AvoidPttDoubleIdentKey = "BMW.Rheingold.Diagnostics.AvoidPttDoubleIdent";
        public const string ShowVciConnectionLossDialogKey = "BMW.Rheingold.ISTAGUI.Window1.ShowVCIConnectionLossDialog";

        private static readonly string[] ActiveIstaProcessNames = new string[] {
            "ISTAGUI",
            "IstaOperation",
            "ISTAResizeHost",
            "IstaServicesHost"
        };

        private static readonly HashSet<string> AllowedRegistryKeys = new HashSet<string>(
            new string[] {
                ShowPttSelectionKey,
                AvoidPttDoubleIdentKey,
                ShowVciConnectionLossDialogKey
            },
            StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> AllowedIniFileNames = new HashSet<string>(
            new string[] {
                "EDIABAS.INI",
                "Obd.ini"
            },
            StringComparer.OrdinalIgnoreCase);

        private static readonly Regex ComPortRegex = new Regex(@"^COM([1-9][0-9]{0,2})$", RegexOptions.IgnoreCase);
        private static readonly Regex RemoteHostRegex = new Regex(@"^[A-Za-z0-9._:\-]+$");

        private readonly IRegistryStore registryStore;
        private readonly string backupPath;
        private readonly Func<bool> isIstaRunning;
        private readonly INetworkAdapterProbe networkProbe;
        private readonly ISerialPortProbe serialProbe;
        private readonly IPassThruProbe passThruProbe;
        private readonly bool enforcePrivateTree;

        public VciConfigManager()
            : this(
                new HklmRheingoldRegistryStore(),
                GetDefaultBackupPath(),
                DefaultIsIstaRunning,
                new SystemNetworkAdapterProbe(),
                new SystemSerialPortProbe(),
                new HklmPassThruProbe(),
                true)
        {
        }

        public VciConfigManager(
            IRegistryStore registryStore,
            string backupPath,
            Func<bool> isIstaRunning,
            INetworkAdapterProbe networkProbe,
            ISerialPortProbe serialProbe,
            IPassThruProbe passThruProbe,
            bool enforcePrivateTree)
        {
            if (registryStore == null) throw new ArgumentNullException("registryStore");
            if (String.IsNullOrWhiteSpace(backupPath)) throw new ArgumentNullException("backupPath");
            this.registryStore = registryStore;
            this.backupPath = Path.GetFullPath(backupPath);
            this.isIstaRunning = isIstaRunning ?? DefaultIsIstaRunning;
            this.networkProbe = networkProbe ?? new SystemNetworkAdapterProbe();
            this.serialProbe = serialProbe ?? new SystemSerialPortProbe();
            this.passThruProbe = passThruProbe ?? new HklmPassThruProbe();
            this.enforcePrivateTree = enforcePrivateTree;
        }

        public static string GetDefaultBackupPath()
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, "BridgeMobility", "IstaManualAuth", "vci-config-backup.json");
        }

        public BackupInspection InspectBackup()
        {
            if (!File.Exists(backupPath)) {
                return new BackupInspection(BackupHealth.None, 0);
            }
            try {
                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    VciBackupState state = LoadBackupStateStrict(guard);
                    int count = state.Files.Count + state.Registry.Count;
                    if (count == 0) {
                        return new BackupInspection(BackupHealth.Corrupt, 0);
                    }
                    return new BackupInspection(BackupHealth.Valid, count);
                }
            }
            catch (Exception) {
                return new BackupInspection(BackupHealth.Corrupt, 0);
            }
        }

        public VciEnvironmentReport InspectEnvironment(string istaRoot)
        {
            VciEnvironmentReport report = new VciEnvironmentReport();

            RegistryValueSnapshot pttSnap;
            bool pttEnabled = registryStore.TryGetValue(ShowPttSelectionKey, out pttSnap) && IsStringEqual(pttSnap, "True");
            RegistryValueSnapshot avoidSnap;
            bool avoidDouble = registryStore.TryGetValue(AvoidPttDoubleIdentKey, out avoidSnap) && IsStringEqual(avoidSnap, "True");
            RegistryValueSnapshot lossSnap;
            bool suppressLoss = registryStore.TryGetValue(ShowVciConnectionLossDialogKey, out lossSnap) && IsStringEqual(lossSnap, "False");

            report.J2534Enabled = pttEnabled;
            report.AvoidPttDoubleIdent = avoidDouble;
            report.SuppressConnectionLossPopup = suppressLoss;
            report.HasBackup = InspectBackup().Health == BackupHealth.Valid;

            if (!String.IsNullOrWhiteSpace(istaRoot)) {
                string cleanRoot = ValidateLocalNonReparsePath(istaRoot, false);
                string ediabasPath = Path.Combine(cleanRoot, @"Ediabas\BIN\EDIABAS.INI");
                string obdPath = Path.Combine(cleanRoot, @"Ediabas\BIN\Obd.ini");
                report.EdiabasIniPath = ediabasPath;
                report.ObdIniPath = obdPath;

                if (File.Exists(ediabasPath)) {
                    ValidateLocalNonReparsePath(ediabasPath, true);
                    report.EdiabasIniExists = true;
                    using (PathGuard guard = new PathGuard()) {
                        byte[] raw = ReadAllBytesGuarded(guard, ediabasPath);
                        IniDocument ini = IniDocument.Parse(raw);
                        report.EdiabasInterface = ini.GetValue("Configuration", "Interface") ?? string.Empty;
                        report.TcpRemoteHost = ini.GetValue("TCP", "RemoteHost") ?? string.Empty;
                        string portRaw = ini.GetValue("TCP", "Port");
                        int parsedPort;
                        if (!String.IsNullOrWhiteSpace(portRaw) &&
                            Int32.TryParse(portRaw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsedPort) &&
                            parsedPort >= 1 && parsedPort <= 65535) {
                            report.TcpPort = parsedPort;
                        }
                    }
                }

                if (File.Exists(obdPath)) {
                    ValidateLocalNonReparsePath(obdPath, true);
                    report.ObdIniExists = true;
                    using (PathGuard guard = new PathGuard()) {
                        byte[] raw = ReadAllBytesGuarded(guard, obdPath);
                        IniDocument obdIni = IniDocument.Parse(raw);
                        report.ObdComPort = obdIni.GetValue("OBD", "Port") ?? string.Empty;
                    }
                }
            }

            if (pttEnabled) {
                report.ActiveMode = VciConnectionMode.J2534;
            } else {
                report.ActiveMode = ClassifyInterface(report.EdiabasInterface);
            }

            IList<EthernetAdapterInfo> adapters = networkProbe.GetEthernetAdapters();
            if (adapters != null) {
                for (int i = 0; i < adapters.Count; i++) {
                    EthernetAdapterInfo adapter = adapters[i];
                    if (adapter == null) continue;
                    report.EthernetAdapters.Add(adapter);
                    if (adapter.IsEnetReady) {
                        report.HasEnetReadyAdapter = true;
                    }
                }
            }

            string[] comPorts = serialProbe.GetAvailableComPorts();
            if (comPorts != null) {
                List<string> sorted = new List<string>();
                for (int i = 0; i < comPorts.Length; i++) {
                    if (!String.IsNullOrWhiteSpace(comPorts[i])) {
                        sorted.Add(comPorts[i].Trim().ToUpperInvariant());
                    }
                }
                sorted.Sort(SystemSerialPortProbe.CompareComPorts);
                for (int i = 0; i < sorted.Count; i++) {
                    report.AvailableComPorts.Add(sorted[i]);
                }
            }

            IList<PassThruDeviceInfo> ptDevices = passThruProbe.GetPassThruDevices();
            if (ptDevices != null) {
                for (int i = 0; i < ptDevices.Count; i++) {
                    if (ptDevices[i] != null) {
                        report.PassThruDevices.Add(ptDevices[i]);
                    }
                }
            }

            return report;
        }

        public void ApplyMode(string istaRoot, VciSwitchOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            if (options.Mode == VciConnectionMode.Unknown) {
                throw new ArgumentException("A valid VCI connection mode is required.", "options");
            }

            string validatedHost = null;
            if (options.Mode == VciConnectionMode.Icom) {
                if (!String.IsNullOrWhiteSpace(options.IcomRemoteHost)) {
                    validatedHost = ValidateRemoteHost(options.IcomRemoteHost);
                }
                if (options.IcomPort.HasValue && (options.IcomPort.Value < 1 || options.IcomPort.Value > 65535)) {
                    throw new ArgumentOutOfRangeException("options", "TCP port must be between 1 and 65535.");
                }
            }

            string validatedComPort = null;
            if (options.Mode == VciConnectionMode.Dcan && !String.IsNullOrWhiteSpace(options.DcanComPort)) {
                validatedComPort = ValidateComPort(options.DcanComPort);
            }

            WithMutex(delegate {
                EnsureIstaNotRunning();

                string ediabasPath = null;
                string obdPath = null;
                bool needsEdiabas = options.Mode == VciConnectionMode.Enet ||
                                    options.Mode == VciConnectionMode.Icom ||
                                    options.Mode == VciConnectionMode.Dcan;

                if (needsEdiabas) {
                    if (String.IsNullOrWhiteSpace(istaRoot)) {
                        throw new ArgumentException("ISTA root directory is required for EDIABAS modes.", "istaRoot");
                    }
                    string cleanRoot = ValidateLocalNonReparsePath(istaRoot, false);
                    ediabasPath = Path.Combine(cleanRoot, @"Ediabas\BIN\EDIABAS.INI");
                    ValidateLocalNonReparsePath(ediabasPath, true);
                    if (!File.Exists(ediabasPath)) {
                        throw new FileNotFoundException("EDIABAS.INI not found.", ediabasPath);
                    }
                    obdPath = Path.Combine(cleanRoot, @"Ediabas\BIN\Obd.ini");
                    if (options.Mode == VciConnectionMode.Dcan && !String.IsNullOrEmpty(validatedComPort) && File.Exists(obdPath)) {
                        ValidateLocalNonReparsePath(obdPath, true);
                    } else {
                        obdPath = null;
                    }
                }

                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    VciBackupState backup = LoadBackupStateStrict(guard);
                    bool? subkeyExisted = ResolveSubkeyExisted(backup.SubkeyExisted);
                    bool backupDirty = false;

                    byte[] updatedEdiabasBytes = null;
                    if (needsEdiabas) {
                        byte[] originalEdiabas = ReadAllBytesGuarded(guard, ediabasPath);
                        if (!backup.Files.ContainsKey(ediabasPath)) {
                            backup.Files[ediabasPath] = FileBackupRecord.Present(ediabasPath, originalEdiabas);
                            backupDirty = true;
                        }
                        IniDocument ini = IniDocument.Parse(originalEdiabas);
                        if (options.Mode == VciConnectionMode.Enet) {
                            ini.SetValue("Configuration", "Interface", "ENET");
                        } else if (options.Mode == VciConnectionMode.Icom) {
                            ini.SetValue("Configuration", "Interface", "REMOTE");
                            if (!String.IsNullOrEmpty(validatedHost)) {
                                ini.SetValue("TCP", "RemoteHost", validatedHost);
                            }
                            if (options.IcomPort.HasValue) {
                                ini.SetValue("TCP", "Port", options.IcomPort.Value.ToString(CultureInfo.InvariantCulture));
                            }
                        } else if (options.Mode == VciConnectionMode.Dcan) {
                            ini.SetValue("Configuration", "Interface", "STD:OBD");
                        }
                        updatedEdiabasBytes = ini.ToBytes();
                    }

                    byte[] updatedObdBytes = null;
                    if (obdPath != null && !String.IsNullOrEmpty(validatedComPort)) {
                        byte[] originalObd = ReadAllBytesGuarded(guard, obdPath);
                        if (!backup.Files.ContainsKey(obdPath)) {
                            backup.Files[obdPath] = FileBackupRecord.Present(obdPath, originalObd);
                            backupDirty = true;
                        }
                        IniDocument obdIni = IniDocument.Parse(originalObd);
                        obdIni.SetValue("OBD", "Port", validatedComPort);
                        updatedObdBytes = obdIni.ToBytes();
                    }

                    List<RegistryMutation> regMutations = new List<RegistryMutation>();
                    if (options.Mode == VciConnectionMode.J2534) {
                        QueueRegistryStringWrite(backup, ShowPttSelectionKey, "True", regMutations, ref backupDirty);
                        QueueRegistryStringWrite(backup, AvoidPttDoubleIdentKey, "True", regMutations, ref backupDirty);
                    } else {
                        QueueRegistryDisableIfNeeded(backup, ShowPttSelectionKey, "True", "False", regMutations, ref backupDirty);
                        QueueRegistryDisableIfNeeded(backup, AvoidPttDoubleIdentKey, "True", "False", regMutations, ref backupDirty);
                    }

                    if (options.SuppressConnectionLossPopup.HasValue) {
                        if (options.SuppressConnectionLossPopup.Value) {
                            QueueRegistryStringWrite(backup, ShowVciConnectionLossDialogKey, "False", regMutations, ref backupDirty);
                        } else {
                            QueueRegistryDisableIfNeeded(backup, ShowVciConnectionLossDialogKey, "False", "True", regMutations, ref backupDirty);
                        }
                    }

                    if (backupDirty) {
                        SaveBackupAtomic(guard, backup, subkeyExisted);
                    }

                    if (updatedEdiabasBytes != null) {
                        WriteFileAtomicGuarded(guard, ediabasPath, updatedEdiabasBytes);
                    }
                    if (updatedObdBytes != null) {
                        WriteFileAtomicGuarded(guard, obdPath, updatedObdBytes);
                    }
                    for (int i = 0; i < regMutations.Count; i++) {
                        ApplyRegistryMutation(regMutations[i]);
                    }
                }
                return 0;
            });
        }

        public void SetSuppressConnectionLossPopup(bool suppress)
        {
            WithMutex(delegate {
                EnsureIstaNotRunning();
                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    VciBackupState backup = LoadBackupStateStrict(guard);
                    bool? subkeyExisted = ResolveSubkeyExisted(backup.SubkeyExisted);
                    bool backupDirty = false;
                    List<RegistryMutation> regMutations = new List<RegistryMutation>();

                    if (suppress) {
                        QueueRegistryStringWrite(backup, ShowVciConnectionLossDialogKey, "False", regMutations, ref backupDirty);
                    } else {
                        QueueRegistryDisableIfNeeded(backup, ShowVciConnectionLossDialogKey, "False", "True", regMutations, ref backupDirty);
                    }

                    if (backupDirty) {
                        SaveBackupAtomic(guard, backup, subkeyExisted);
                    }
                    for (int i = 0; i < regMutations.Count; i++) {
                        ApplyRegistryMutation(regMutations[i]);
                    }
                }
                return 0;
            });
        }

        public int RestoreAll()
        {
            return WithMutex(delegate {
                EnsureIstaNotRunning();
                if (!File.Exists(backupPath)) return 0;

                using (PathGuard guard = new PathGuard()) {
                    EnsureBackupDirectorySafe(guard);
                    VciBackupState state = LoadBackupStateStrict(guard);
                    if (state.Files.Count == 0 && state.Registry.Count == 0) {
                        throw new IOException("VCI backup JSON contains no records.");
                    }

                    int restored = 0;
                    foreach (KeyValuePair<string, FileBackupRecord> kv in state.Files) {
                        FileBackupRecord rec = kv.Value;
                        if (rec == null || String.IsNullOrWhiteSpace(rec.FilePath)) continue;
                        string fileName = Path.GetFileName(rec.FilePath);
                        if (!AllowedIniFileNames.Contains(fileName)) continue;

                        string safePath = ValidateLocalNonReparsePath(rec.FilePath, true);
                        if (!IsEdiabasBinFilePath(safePath)) continue;
                        if (!rec.Existed) {
                            if (File.Exists(safePath)) {
                                guard.Pin(Path.GetDirectoryName(safePath));
                                guard.Delete(safePath);
                            }
                            restored++;
                        } else {
                            string parentDir = Path.GetDirectoryName(safePath);
                            if (String.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir)) {
                                throw new DirectoryNotFoundException("Target directory for restore does not exist: " + safePath);
                            }
                            WriteFileAtomicGuarded(guard, safePath, rec.ContentBytes ?? new byte[0]);
                            restored++;
                        }
                    }

                    foreach (KeyValuePair<string, RegistryBackupRecord> kv in state.Registry) {
                        RegistryBackupRecord rec = kv.Value;
                        if (rec == null || !AllowedRegistryKeys.Contains(rec.KeyName)) continue;
                        registryStore.RestoreValue(rec.KeyName, rec.ToSnapshot());
                        restored++;
                    }

                    if (File.Exists(backupPath)) {
                        guard.Delete(backupPath);
                    }
                    HklmRheingoldRegistryStore hklm = registryStore as HklmRheingoldRegistryStore;
                    if (hklm != null && state.SubkeyExisted.HasValue && !state.SubkeyExisted.Value) {
                        hklm.DeleteSubkeyIfEmpty();
                    }
                    return restored;
                }
            });
        }

        private void QueueRegistryStringWrite(
            VciBackupState backup,
            string keyName,
            string targetValue,
            List<RegistryMutation> mutations,
            ref bool backupDirty)
        {
            if (!backup.Registry.ContainsKey(keyName)) {
                RegistryValueSnapshot current;
                registryStore.TryGetValue(keyName, out current);
                backup.Registry[keyName] = RegistryBackupRecord.FromSnapshot(keyName, current);
                backupDirty = true;
            }
            mutations.Add(RegistryMutation.WriteString(keyName, targetValue));
        }

        private void QueueRegistryDisableIfNeeded(
            VciBackupState backup,
            string keyName,
            string activeValue,
            string inactiveValue,
            List<RegistryMutation> mutations,
            ref bool backupDirty)
        {
            RegistryValueSnapshot current;
            bool hasCurrent = registryStore.TryGetValue(keyName, out current);
            bool currentlyActive = hasCurrent && IsStringEqual(current, activeValue);

            RegistryBackupRecord orig;
            if (backup.Registry.TryGetValue(keyName, out orig)) {
                RegistryValueSnapshot origSnap = orig.ToSnapshot();
                if (IsStringEqual(origSnap, activeValue)) {
                    if (currentlyActive) {
                        mutations.Add(RegistryMutation.WriteString(keyName, inactiveValue));
                    }
                } else {
                    mutations.Add(RegistryMutation.Restore(keyName, origSnap));
                }
                return;
            }

            if (currentlyActive) {
                backup.Registry[keyName] = RegistryBackupRecord.FromSnapshot(keyName, current);
                backupDirty = true;
                mutations.Add(RegistryMutation.WriteString(keyName, inactiveValue));
            }
        }

        private void ApplyRegistryMutation(RegistryMutation mutation)
        {
            if (mutation.IsRestore) {
                registryStore.RestoreValue(mutation.KeyName, mutation.RestoreSnapshot);
            } else {
                registryStore.SetStringValue(mutation.KeyName, mutation.StringValue);
            }
        }

        private static VciConnectionMode ClassifyInterface(string iface)
        {
            if (String.IsNullOrWhiteSpace(iface)) return VciConnectionMode.Unknown;
            string trimmed = iface.Trim();
            if (String.Equals(trimmed, "ENET", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(trimmed, "STD:ENET", StringComparison.OrdinalIgnoreCase)) {
                return VciConnectionMode.Enet;
            }
            if (String.Equals(trimmed, "REMOTE", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("RPLUS:", StringComparison.OrdinalIgnoreCase)) {
                return VciConnectionMode.Icom;
            }
            if (String.Equals(trimmed, "STD:OBD", StringComparison.OrdinalIgnoreCase)) {
                return VciConnectionMode.Dcan;
            }
            return VciConnectionMode.Unknown;
        }

        private static string ValidateRemoteHost(string raw)
        {
            string trimmed = raw == null ? string.Empty : raw.Trim();
            if (trimmed.Length == 0 || trimmed.Length > 253 || !RemoteHostRegex.IsMatch(trimmed)) {
                throw new ArgumentException("Invalid ICOM remote host.", "options");
            }
            return trimmed;
        }

        private static string ValidateComPort(string raw)
        {
            string trimmed = raw == null ? string.Empty : raw.Trim();
            Match m = ComPortRegex.Match(trimmed);
            if (!m.Success) {
                throw new ArgumentException("Invalid COM port name (expected COM1..COM999).", "options");
            }
            return "COM" + m.Groups[1].Value;
        }

        private static bool IsEdiabasBinFilePath(string fullPath)
        {
            string binDir = Path.GetDirectoryName(fullPath);
            if (String.IsNullOrEmpty(binDir)) return false;
            if (!String.Equals(Path.GetFileName(binDir), "BIN", StringComparison.OrdinalIgnoreCase)) return false;
            string ediabasDir = Path.GetDirectoryName(binDir);
            if (String.IsNullOrEmpty(ediabasDir)) return false;
            return String.Equals(Path.GetFileName(ediabasDir), "Ediabas", StringComparison.OrdinalIgnoreCase);
        }

        private static string ValidateLocalNonReparsePath(string path, bool allowFile)
        {
            if (String.IsNullOrWhiteSpace(path)) {
                throw new ArgumentException("Path cannot be empty.", "path");
            }
            string trimmed = path.Trim();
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
            if (!allowFile && File.Exists(full)) {
                throw new IOException("Expected a directory path, not a file.");
            }
            return full == root ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static byte[] ReadAllBytesGuarded(PathGuard guard, string path)
        {
            using (FileStream fs = guard.Read(path))
            using (MemoryStream ms = new MemoryStream()) {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = fs.Read(buffer, 0, buffer.Length)) > 0) {
                    if (ms.Length + read > 4 * 1024 * 1024) {
                        throw new IOException("Configuration file exceeds maximum size.");
                    }
                    ms.Write(buffer, 0, read);
                }
                return ms.ToArray();
            }
        }

        private static void WriteFileAtomicGuarded(PathGuard guard, string targetPath, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(targetPath);
            string fileName = Path.GetFileName(targetPath);
            guard.Pin(dir);
            string tempPath = Path.Combine(dir, "." + fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (FileStream fs = guard.WriteNew(tempPath)) {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                guard.Replace(tempPath, targetPath);
            }
            catch {
                try {
                    if (File.Exists(tempPath)) guard.Delete(tempPath);
                }
                catch (Exception) { }
                throw;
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
            using (Mutex gate = new Mutex(false, VciMutexName)) {
                bool acquired = false;
                try {
                    try {
                        acquired = gate.WaitOne(10000);
                    }
                    catch (AbandonedMutexException) {
                        acquired = true;
                    }
                    if (!acquired) {
                        throw new IOException("Another VCI configuration operation is already in progress.");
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

        private bool? ResolveSubkeyExisted(bool? existing)
        {
            if (existing.HasValue) return existing;
            HklmRheingoldRegistryStore hklm = registryStore as HklmRheingoldRegistryStore;
            if (hklm != null) return hklm.SubkeyExists();
            return null;
        }

        private static bool IsStringEqual(RegistryValueSnapshot snap, string expected)
        {
            if (snap == null || !snap.Existed || snap.Value == null) return false;
            if (snap.ValueKind != RegistryValueKind.String && snap.ValueKind != RegistryValueKind.ExpandString) return false;
            string s = snap.Value as string;
            return s != null && String.Equals(s.Trim(), expected, StringComparison.OrdinalIgnoreCase);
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

        private VciBackupState LoadBackupStateStrict(PathGuard guard)
        {
            VciBackupState empty = new VciBackupState(null);
            if (!File.Exists(backupPath)) return empty;

            string raw = guard.ReadText(backupPath);
            if (String.IsNullOrWhiteSpace(raw)) {
                throw new IOException("VCI backup JSON is empty.");
            }

            JsonObject root;
            try {
                root = StrictJson.ParseObject(raw);
            }
            catch (Exception ex) {
                throw new IOException("VCI backup JSON is corrupt.", ex);
            }

            JsonNode verNode = root["version"];
            long? ver = verNode != null ? verNode.AsInt64() : null;
            if (!ver.HasValue || ver.Value != 1) {
                throw new IOException("Unsupported VCI backup version.");
            }

            JsonNode subNode = root["subkeyExisted"];
            bool? subkeyExisted = subNode != null ? subNode.AsBoolean() : null;
            VciBackupState state = new VciBackupState(subkeyExisted);

            JsonArray filesArr = root["files"] as JsonArray;
            if (filesArr == null) {
                throw new IOException("VCI backup JSON is missing files array.");
            }
            for (int i = 0; i < filesArr.Count; i++) {
                JsonObject item = filesArr[i] as JsonObject;
                if (item == null) throw new IOException("Malformed file record in VCI backup.");
                FileBackupRecord rec = FileBackupRecord.FromJson(item);
                state.Files[rec.FilePath] = rec;
            }

            JsonArray regArr = root["registry"] as JsonArray;
            if (regArr == null) {
                throw new IOException("VCI backup JSON is missing registry array.");
            }
            for (int i = 0; i < regArr.Count; i++) {
                JsonObject item = regArr[i] as JsonObject;
                if (item == null) throw new IOException("Malformed registry record in VCI backup.");
                RegistryBackupRecord rec = RegistryBackupRecord.FromJson(item);
                state.Registry[rec.KeyName] = rec;
            }

            return state;
        }

        private void SaveBackupAtomic(PathGuard guard, VciBackupState state, bool? subkeyExisted)
        {
            JsonObject root = new JsonObject();
            root["version"] = JsonValue.FromInt64(1);
            root["subkey"] = JsonValue.FromString(HklmRheingoldRegistryStore.SubkeyPath);
            if (subkeyExisted.HasValue) {
                root["subkeyExisted"] = JsonValue.FromBoolean(subkeyExisted.Value);
            }

            JsonArray filesArr = new JsonArray();
            foreach (KeyValuePair<string, FileBackupRecord> kv in state.Files) {
                filesArr.Add(kv.Value.ToJson());
            }
            root["files"] = filesArr;

            JsonArray regArr = new JsonArray();
            foreach (KeyValuePair<string, RegistryBackupRecord> kv in state.Registry) {
                regArr.Add(kv.Value.ToJson());
            }
            root["registry"] = regArr;

            byte[] utf8 = new UTF8Encoding(false).GetBytes(root.ToCompactString());
            string dir = Path.GetDirectoryName(backupPath);
            string tempPath = Path.Combine(dir, "vci-config-backup." + Guid.NewGuid().ToString("N") + ".tmp");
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

        private sealed class RegistryMutation
        {
            internal readonly string KeyName;
            internal readonly bool IsRestore;
            internal readonly string StringValue;
            internal readonly RegistryValueSnapshot RestoreSnapshot;

            private RegistryMutation(string keyName, bool isRestore, string stringValue, RegistryValueSnapshot restoreSnapshot)
            {
                KeyName = keyName;
                IsRestore = isRestore;
                StringValue = stringValue;
                RestoreSnapshot = restoreSnapshot;
            }

            internal static RegistryMutation WriteString(string keyName, string value)
            {
                return new RegistryMutation(keyName, false, value, null);
            }

            internal static RegistryMutation Restore(string keyName, RegistryValueSnapshot snapshot)
            {
                return new RegistryMutation(keyName, true, null, snapshot);
            }
        }

        private sealed class VciBackupState
        {
            internal readonly Dictionary<string, FileBackupRecord> Files =
                new Dictionary<string, FileBackupRecord>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string, RegistryBackupRecord> Registry =
                new Dictionary<string, RegistryBackupRecord>(StringComparer.OrdinalIgnoreCase);
            internal readonly bool? SubkeyExisted;

            internal VciBackupState(bool? subkeyExisted)
            {
                SubkeyExisted = subkeyExisted;
            }
        }

        private sealed class FileBackupRecord
        {
            internal string FilePath;
            internal bool Existed;
            internal byte[] ContentBytes;

            internal static FileBackupRecord Present(string filePath, byte[] bytes)
            {
                FileBackupRecord rec = new FileBackupRecord();
                rec.FilePath = filePath;
                rec.Existed = true;
                rec.ContentBytes = bytes ?? new byte[0];
                return rec;
            }

            internal JsonObject ToJson()
            {
                JsonObject obj = new JsonObject();
                obj["path"] = JsonValue.FromString(FilePath);
                obj["existed"] = JsonValue.FromBoolean(Existed);
                obj["contentBase64"] = Existed
                    ? JsonValue.FromString(Convert.ToBase64String(ContentBytes ?? new byte[0]))
                    : JsonValue.Null;
                return obj;
            }

            internal static FileBackupRecord FromJson(JsonObject obj)
            {
                JsonNode pathNode = obj["path"];
                JsonNode existedNode = obj["existed"];
                string path = pathNode != null ? pathNode.AsString() : null;
                bool? existed = existedNode != null ? existedNode.AsBoolean() : null;
                if (String.IsNullOrWhiteSpace(path) || !existed.HasValue) {
                    throw new IOException("File backup record lacks path or existed flag.");
                }
                FileBackupRecord rec = new FileBackupRecord();
                rec.FilePath = path;
                rec.Existed = existed.Value;
                if (rec.Existed) {
                    JsonNode b64Node = obj["contentBase64"];
                    string b64 = b64Node != null ? b64Node.AsString() : null;
                    if (b64 == null) {
                        throw new IOException("File backup record lacks contentBase64.");
                    }
                    try {
                        rec.ContentBytes = Convert.FromBase64String(b64);
                    }
                    catch (FormatException ex) {
                        throw new IOException("Invalid base64 in VCI file backup.", ex);
                    }
                }
                return rec;
            }
        }

        private sealed class RegistryBackupRecord
        {
            internal string KeyName;
            internal bool Existed;
            internal RegistryValueKind ValueKind;
            internal object Value;

            internal static RegistryBackupRecord FromSnapshot(string keyName, RegistryValueSnapshot snap)
            {
                RegistryBackupRecord rec = new RegistryBackupRecord();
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

            internal JsonObject ToJson()
            {
                JsonObject obj = new JsonObject();
                obj["keyName"] = JsonValue.FromString(KeyName);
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

            internal static RegistryBackupRecord FromJson(JsonObject obj)
            {
                JsonNode keyNode = obj["keyName"];
                JsonNode existedNode = obj["existed"];
                JsonNode kindNode = obj["valueKind"];
                string keyName = keyNode != null ? keyNode.AsString() : null;
                bool? existed = existedNode != null ? existedNode.AsBoolean() : null;
                string kindStr = kindNode != null ? kindNode.AsString() : null;
                if (String.IsNullOrWhiteSpace(keyName) || !existed.HasValue || String.IsNullOrWhiteSpace(kindStr)) {
                    throw new IOException("Registry backup record is incomplete.");
                }
                RegistryValueKind kind;
                if (!Enum.TryParse<RegistryValueKind>(kindStr, out kind)) {
                    throw new IOException("Invalid registry valueKind in backup.");
                }

                RegistryBackupRecord rec = new RegistryBackupRecord();
                rec.KeyName = keyName;
                rec.Existed = existed.Value;
                rec.ValueKind = kind;

                JsonNode valNode = obj["value"];
                if (!rec.Existed || valNode == null || valNode.Kind == JsonKind.Null) {
                    rec.Value = null;
                } else if (kind == RegistryValueKind.DWord) {
                    long? v = valNode.AsInt64();
                    if (!v.HasValue) throw new IOException("Invalid DWord value in backup.");
                    rec.Value = unchecked((int)v.Value);
                } else if (kind == RegistryValueKind.QWord) {
                    long? v = valNode.AsInt64();
                    if (!v.HasValue) throw new IOException("Invalid QWord value in backup.");
                    rec.Value = v.Value;
                } else if (kind == RegistryValueKind.Binary || kind == RegistryValueKind.None) {
                    string b64 = valNode.AsString();
                    if (b64 == null) throw new IOException("Invalid Binary value in backup.");
                    rec.Value = Convert.FromBase64String(b64);
                } else if (kind == RegistryValueKind.MultiString) {
                    JsonArray arr = valNode as JsonArray;
                    if (arr == null) throw new IOException("Invalid MultiString value in backup.");
                    string[] strs = new string[arr.Count];
                    for (int i = 0; i < arr.Count; i++) {
                        strs[i] = arr[i].AsString() ?? string.Empty;
                    }
                    rec.Value = strs;
                } else {
                    string s = valNode.AsString();
                    if (s == null) throw new IOException("Invalid String value in backup.");
                    rec.Value = s;
                }
                return rec;
            }
        }

        private sealed class IniDocument
        {
            private readonly Encoding encoding;
            private readonly byte[] bom;
            private readonly string newline;
            private readonly bool trailingNewline;
            private readonly List<string> lines;

            private IniDocument(Encoding encoding, byte[] bom, string newline, bool trailingNewline, List<string> lines)
            {
                this.encoding = encoding;
                this.bom = bom;
                this.newline = newline;
                this.trailingNewline = trailingNewline;
                this.lines = lines;
            }

            internal static IniDocument Parse(byte[] rawBytes)
            {
                byte[] bytes = rawBytes ?? new byte[0];
                Encoding enc;
                byte[] bom;
                int offset;
                DetectEncoding(bytes, out enc, out bom, out offset);

                string text = enc.GetString(bytes, offset, bytes.Length - offset);
                string nl = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                bool hasTrailingNl = text.EndsWith("\n", StringComparison.Ordinal);

                List<string> parsedLines = new List<string>();
                int pos = 0;
                while (pos < text.Length) {
                    int idx = text.IndexOf('\n', pos);
                    if (idx < 0) {
                        parsedLines.Add(text.Substring(pos));
                        break;
                    }
                    int lineEnd = (idx > pos && text[idx - 1] == '\r') ? idx - 1 : idx;
                    parsedLines.Add(text.Substring(pos, lineEnd - pos));
                    pos = idx + 1;
                }

                return new IniDocument(enc, bom, nl, hasTrailingNl, parsedLines);
            }

            internal string GetValue(string sectionName, string keyName)
            {
                string currentSection = string.Empty;
                for (int i = 0; i < lines.Count; i++) {
                    string line = lines[i];
                    string sec;
                    if (TryParseSectionHeader(line, out sec)) {
                        currentSection = sec;
                        continue;
                    }
                    if (!String.Equals(currentSection, sectionName, StringComparison.OrdinalIgnoreCase)) continue;
                    string k, v;
                    if (TryParseKeyValue(line, out k, out v) &&
                        String.Equals(k, keyName, StringComparison.OrdinalIgnoreCase)) {
                        return v;
                    }
                }
                return null;
            }

            internal void SetValue(string sectionName, string keyName, string newValue)
            {
                string currentSection = string.Empty;
                int sectionStart = -1;
                int sectionLastActiveLine = -1;

                for (int i = 0; i < lines.Count; i++) {
                    string line = lines[i];
                    string sec;
                    if (TryParseSectionHeader(line, out sec)) {
                        if (sectionStart >= 0) {
                            int insertIdx = sectionLastActiveLine >= 0 ? sectionLastActiveLine + 1 : sectionStart + 1;
                            lines.Insert(insertIdx, keyName + " = " + newValue);
                            return;
                        }
                        currentSection = sec;
                        if (String.Equals(currentSection, sectionName, StringComparison.OrdinalIgnoreCase)) {
                            sectionStart = i;
                        }
                        continue;
                    }
                    if (sectionStart < 0) continue;

                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed[0] == ';' || trimmed[0] == '#') continue;

                    int eq = line.IndexOf('=');
                    if (eq > 0) {
                        string left = line.Substring(0, eq);
                        if (String.Equals(left.Trim(), keyName, StringComparison.OrdinalIgnoreCase)) {
                            string right = line.Substring(eq + 1);
                            string eqPad = GetLeadingWhitespace(right);
                            if (eqPad.Length == 0) eqPad = " ";
                            lines[i] = left + "=" + eqPad + newValue;
                            return;
                        }
                        sectionLastActiveLine = i;
                    }
                }

                if (sectionStart >= 0) {
                    int insertIdx = sectionLastActiveLine >= 0 ? sectionLastActiveLine + 1 : sectionStart + 1;
                    lines.Insert(insertIdx, keyName + " = " + newValue);
                    return;
                }

                if (lines.Count > 0 && lines[lines.Count - 1].Length > 0) {
                    lines.Add(string.Empty);
                }
                lines.Add("[" + sectionName + "]");
                lines.Add(keyName + " = " + newValue);
            }

            internal byte[] ToBytes()
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < lines.Count; i++) {
                    if (i > 0) sb.Append(newline);
                    sb.Append(lines[i]);
                }
                if (trailingNewline && lines.Count > 0) {
                    sb.Append(newline);
                }
                byte[] body = encoding.GetBytes(sb.ToString());
                if (bom == null || bom.Length == 0) return body;
                byte[] combined = new byte[bom.Length + body.Length];
                Buffer.BlockCopy(bom, 0, combined, 0, bom.Length);
                Buffer.BlockCopy(body, 0, combined, bom.Length, body.Length);
                return combined;
            }

            private static void DetectEncoding(byte[] bytes, out Encoding enc, out byte[] bom, out int offset)
            {
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) {
                    enc = new UTF8Encoding(false);
                    bom = new byte[] { 0xEF, 0xBB, 0xBF };
                    offset = 3;
                    return;
                }
                if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) {
                    enc = new UnicodeEncoding(false, false);
                    bom = new byte[] { 0xFF, 0xFE };
                    offset = 2;
                    return;
                }
                if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) {
                    enc = new UnicodeEncoding(true, false);
                    bom = new byte[] { 0xFE, 0xFF };
                    offset = 2;
                    return;
                }
                enc = Encoding.GetEncoding(28591);
                bom = new byte[0];
                offset = 0;
            }

            private static bool TryParseSectionHeader(string line, out string sectionName)
            {
                sectionName = null;
                if (String.IsNullOrEmpty(line)) return false;
                string trimmed = line.Trim();
                if (trimmed.Length < 3 || trimmed[0] != '[') return false;
                int close = trimmed.IndexOf(']');
                if (close <= 1) return false;
                string rest = trimmed.Substring(close + 1).Trim();
                if (rest.Length > 0 && rest[0] != ';' && rest[0] != '#') return false;
                sectionName = trimmed.Substring(1, close - 1).Trim();
                return sectionName.Length > 0;
            }

            private static bool TryParseKeyValue(string line, out string key, out string val)
            {
                key = null;
                val = null;
                if (String.IsNullOrEmpty(line)) return false;
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed[0] == ';' || trimmed[0] == '#') return false;
                int eq = trimmed.IndexOf('=');
                if (eq <= 0) return false;
                key = trimmed.Substring(0, eq).Trim();
                string rawVal = trimmed.Substring(eq + 1);
                int semi = rawVal.IndexOf(';');
                if (semi >= 0) rawVal = rawVal.Substring(0, semi);
                val = rawVal.Trim();
                return key.Length > 0;
            }

            private static string GetLeadingWhitespace(string text)
            {
                int i = 0;
                while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
                return i == 0 ? string.Empty : text.Substring(0, i);
            }
        }
    }
}
