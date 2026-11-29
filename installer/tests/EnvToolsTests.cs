using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml;
using Microsoft.Win32;
using Bridge.IstaManualAuth;
using Bridge.SfaPatch;

internal static class EnvToolsTests
{
    private static int checks;

    private sealed class MockRegistryStore : IRegistryStore
    {
        internal readonly Dictionary<string, RegistryValueSnapshot> Data =
            new Dictionary<string, RegistryValueSnapshot>(StringComparer.OrdinalIgnoreCase);

        public bool TryGetValue(string keyName, out RegistryValueSnapshot snapshot)
        {
            RegistryValueSnapshot found;
            if (Data.TryGetValue(keyName, out found) && found != null && found.Existed) {
                snapshot = RegistryValueSnapshot.Present(found.ValueKind, found.Value);
                return true;
            }
            snapshot = RegistryValueSnapshot.Absent();
            return false;
        }

        public void SetStringValue(string keyName, string value)
        {
            Data[keyName] = RegistryValueSnapshot.Present(RegistryValueKind.String, value);
        }

        public void RestoreValue(string keyName, RegistryValueSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.Existed) {
                Data.Remove(keyName);
                return;
            }
            Data[keyName] = RegistryValueSnapshot.Present(snapshot.ValueKind, snapshot.Value);
        }
    }

    private sealed class MockNetworkProbe : INetworkAdapterProbe
    {
        internal readonly List<EthernetAdapterInfo> Adapters = new List<EthernetAdapterInfo>();
        public IList<EthernetAdapterInfo> GetEthernetAdapters() { return Adapters; }
    }

    private sealed class MockSerialProbe : ISerialPortProbe
    {
        internal string[] Ports = new string[0];
        public string[] GetAvailableComPorts() { return Ports; }
    }

    private sealed class MockPassThruProbe : IPassThruProbe
    {
        internal readonly List<PassThruDeviceInfo> Devices = new List<PassThruDeviceInfo>();
        public IList<PassThruDeviceInfo> GetPassThruDevices() { return Devices; }
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        checks++;
        Console.WriteLine("PASS " + label);
    }

    private static void ExpectThrows<TException>(Action action, string label) where TException : Exception
    {
        try {
            action();
        }
        catch (TException) {
            checks++;
            Console.WriteLine("PASS " + label);
            return;
        }
        throw new Exception("FAIL (expected " + typeof(TException).Name + "): " + label);
    }

    private static bool BytesEqual(byte[] a, byte[] b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    private static bool TryCreateJunction(string junctionPath, string targetPath)
    {
        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = "cmd.exe";
        psi.Arguments = "/c mklink /J \"" + junctionPath + "\" \"" + targetPath + "\"";
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        using (Process p = Process.Start(psi)) {
            p.WaitForExit(5000);
            return p.ExitCode == 0 && Directory.Exists(junctionPath);
        }
    }

    private static void RemoveJunctionIfPresent(string junctionPath)
    {
        try {
            if (Directory.Exists(junctionPath)) {
                Directory.Delete(junctionPath, false);
            }
        }
        catch (Exception) { }
    }

    private static string CreateFakeIsta(string rootDir, bool withObdIni)
    {
        string binDir = Path.Combine(rootDir, @"Ediabas\BIN");
        string guiDir = Path.Combine(rootDir, @"TesterGUI\bin\Release");
        Directory.CreateDirectory(binDir);
        Directory.CreateDirectory(guiDir);
        File.WriteAllText(Path.Combine(guiDir, "ISTAGUI.exe"), "stub", new UTF8Encoding(false));

        Encoding latin1 = Encoding.GetEncoding(28591);
        string ediabasText =
            ";#################\r\n" +
            ";# EDIABAS 7.7.2 #\r\n" +
            ";#################\r\n" +
            "[Configuration]\r\n" +
            "LoadWin64        = 1\r\n" +
            "Interface        = ENET\r\n" +
            "Simulation       = 0\r\n" +
            "\r\n" +
            "[TCP]\r\n" +
            "RemoteHost             = LMUC123456\r\n" +
            "Port                   = 3000\r\n" +
            "\r\n" +
            ";## ausf\u00fchrliche Variante mit \u00c4nderung und \u00d6ffnung ##\r\n" +
            "; [Configuration]\r\n" +
            "; Interface = STD:OBD\r\n" +
            "; [TCP]\r\n" +
            "; Port = 9999\r\n";
        File.WriteAllBytes(Path.Combine(binDir, "EDIABAS.INI"), latin1.GetBytes(ediabasText));

        if (withObdIni) {
            string obdText =
                "[OBD]\r\n" +
                "Port=Com1\r\n" +
                "Hardware=OBD\r\n";
            File.WriteAllBytes(Path.Combine(binDir, "Obd.ini"), latin1.GetBytes(obdText));
        }

        return rootDir;
    }

    private static string CreateFakePsdzParent(string parentDir, bool includeFullSwes)
    {
        string psdz = Path.Combine(parentDir, "psdzdata");
        Directory.CreateDirectory(Path.Combine(psdz, "kiswb"));
        Directory.CreateDirectory(Path.Combine(psdz, "mainseries", "S18A", "S18A_26_03_550_V_004_000_000"));
        Directory.CreateDirectory(Path.Combine(psdz, "mainseries", "S18A", "S18A_26_07_530_V_004_000_000"));
        Directory.CreateDirectory(Path.Combine(psdz, "mainseries", "F010", "F010_26_03_550_V_004_000_000"));

        string swe = Path.Combine(psdz, "swe");
        Directory.CreateDirectory(Path.Combine(swe, "btld"));
        Directory.CreateDirectory(Path.Combine(swe, "swfl"));
        Directory.CreateDirectory(Path.Combine(swe, "cafd"));
        Directory.CreateDirectory(Path.Combine(swe, "fafp"));
        Directory.CreateDirectory(Path.Combine(swe, "ibad"));

        if (includeFullSwes) {
            File.WriteAllBytes(Path.Combine(swe, "btld", "btld_00001234.bin.001_002_003"), new byte[128]);
            File.WriteAllBytes(Path.Combine(swe, "btld", "btld_00001234.xml.001_002_003"), new byte[32]);
            File.WriteAllBytes(Path.Combine(swe, "swfl", "swfl_00005678.bin.002_010_000"), new byte[256]);
            File.WriteAllBytes(Path.Combine(swe, "swfl", "swfl_0000dead.xml.001_000_000"), new byte[40]);
            File.WriteAllBytes(Path.Combine(swe, "swfl", "swfl_0000cafe.bin.001_000_000.tmp"), new byte[10]);
            File.WriteAllBytes(Path.Combine(swe, "cafd", "cafd_0000aaaa.caf.001_001_001"), new byte[64]);
            File.WriteAllBytes(Path.Combine(swe, "fafp", "fafp_0000001a.fap.001_018_177"), new byte[48]);
            File.WriteAllBytes(Path.Combine(swe, "ibad", "ibad_00009999.bin.003_000_001"), new byte[96]);
        }

        return parentDir;
    }

    internal static int Run(string baseTempDir)
    {
        checks = 0;
        string tempRoot = Path.Combine(baseTempDir, "EnvToolsTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        List<string> junctionsToClean = new List<string>();

        try {
            VerifyVciEnvironmentInspection(tempRoot);
            VerifyVciSwitchingBackupAndLosslessRestore(tempRoot);
            VerifyVciSecurityAndValidation(tempRoot, junctionsToClean);
            VerifySdpMountValidationBackupAndRestore(tempRoot, junctionsToClean);
            VerifySdpDatabaseScan(tempRoot, junctionsToClean);
            VerifySdpMissingSweChecksAndReports(tempRoot, junctionsToClean);
            Console.WriteLine("Total EnvToolsTests checks passed: " + checks);
            return checks;
        }
        finally {
            for (int i = junctionsToClean.Count - 1; i >= 0; i--) {
                RemoveJunctionIfPresent(junctionsToClean[i]);
            }
            try {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
            catch (Exception) { }
        }
    }

    public static int Main()
    {
        string baseDir = Path.GetTempPath();
        try {
            Run(baseDir);
            return 0;
        }
        catch (Exception ex) {
            Console.WriteLine("EXCEPTION: " + ex.ToString());
            return 1;
        }
    }

    private static void VerifyVciEnvironmentInspection(string tempRoot)
    {
        string ista = CreateFakeIsta(Path.Combine(tempRoot, "ista-inspect"), true);
        MockRegistryStore reg = new MockRegistryStore();
        MockNetworkProbe net = new MockNetworkProbe();
        net.Adapters.Add(new EthernetAdapterInfo("Ethernet", "Realtek PCIe", true, new string[] { "169.254.42.10" }));
        net.Adapters.Add(new EthernetAdapterInfo("USB-LAN", "ASIX USB", true, new string[] { "192.168.10.22" }));
        net.Adapters.Add(new EthernetAdapterInfo("Disconnected", "Intel I225", false, new string[] { "169.254.1.2" }));
        net.Adapters.Add(new EthernetAdapterInfo("LoopOnly", "Dummy", true, new string[] { "127.0.0.1" }));

        MockSerialProbe serial = new MockSerialProbe();
        serial.Ports = new string[] { "COM10", "COM2", "COM1" };

        MockPassThruProbe pt = new MockPassThruProbe();
        pt.Devices.Add(new PassThruDeviceInfo("OpenPort 2.0", "Tactrix", @"C:\Windows\SysWOW64\op20pt32.dll", false));
        pt.Devices.Add(new PassThruDeviceInfo("Scanmatik SM2", "Scanmatik", @"C:\Program Files\SM2\smj2534_64.dll", true));

        string backup = Path.Combine(tempRoot, "b1", "vci-config-backup.json");
        VciConfigManager mgr = new VciConfigManager(reg, backup, delegate { return false; }, net, serial, pt, false);

        VciEnvironmentReport report = mgr.InspectEnvironment(ista);
        Check(report.ActiveMode == VciConnectionMode.Enet, "InspectEnvironment detects ENET from EDIABAS.INI");
        Check(String.Equals(report.EdiabasInterface, "ENET", StringComparison.OrdinalIgnoreCase), "EdiabasInterface is ENET");
        Check(report.TcpRemoteHost == "LMUC123456" && report.TcpPort == 3000, "InspectEnvironment reads [TCP] RemoteHost and Port");
        Check(report.ObdIniExists && String.Equals(report.ObdComPort, "Com1", StringComparison.OrdinalIgnoreCase), "InspectEnvironment reads Obd.ini COM port");
        Check(report.HasEnetReadyAdapter, "HasEnetReadyAdapter is true when APIPA/LAN adapter is Up");
        Check(report.EthernetAdapters[0].HasApipaAddress && report.EthernetAdapters[0].IsEnetReady, "APIPA 169.254.x.x adapter flagged ready");
        Check(report.EthernetAdapters[1].HasLanAddress && !report.EthernetAdapters[1].HasApipaAddress && report.EthernetAdapters[1].IsEnetReady, "LAN adapter flagged ready");
        Check(!report.EthernetAdapters[2].IsEnetReady, "Down adapter not flagged ENET ready");
        Check(!report.EthernetAdapters[3].IsEnetReady, "Loopback-only adapter not flagged ENET ready");
        Check(report.AvailableComPorts.Count == 3 && report.AvailableComPorts[0] == "COM1" && report.AvailableComPorts[1] == "COM2" && report.AvailableComPorts[2] == "COM10",
            "AvailableComPorts sorted naturally");
        Check(report.PassThruDevices.Count == 2 && !report.PassThruDevices[0].Is64Bit && report.PassThruDevices[1].Is64Bit,
            "PassThru devices report both 32-bit and 64-bit entries");
        Check(!report.HasBackup, "No backup reported initially");
    }

    private static void VerifyVciSwitchingBackupAndLosslessRestore(string tempRoot)
    {
        string ista = CreateFakeIsta(Path.Combine(tempRoot, "ista-switch"), true);
        string ediabasPath = Path.Combine(ista, @"Ediabas\BIN\EDIABAS.INI");
        string obdPath = Path.Combine(ista, @"Ediabas\BIN\Obd.ini");
        byte[] origEdiabas = File.ReadAllBytes(ediabasPath);
        byte[] origObd = File.ReadAllBytes(obdPath);

        MockRegistryStore reg = new MockRegistryStore();
        reg.Data[VciConfigManager.ShowVciConnectionLossDialogKey] = RegistryValueSnapshot.Present(RegistryValueKind.DWord, 1);

        string backup = Path.Combine(tempRoot, "b2", "vci-config-backup.json");
        VciConfigManager mgr = new VciConfigManager(reg, backup, delegate { return false; }, new MockNetworkProbe(), new MockSerialProbe(), new MockPassThruProbe(), false);

        VciSwitchOptions icom = new VciSwitchOptions();
        icom.Mode = VciConnectionMode.Icom;
        icom.IcomRemoteHost = "169.254.92.38";
        icom.IcomPort = 6801;
        mgr.ApplyMode(ista, icom);

        Check(File.Exists(backup) && mgr.InspectBackup().Health == BackupHealth.Valid, "First-touch backup created atomically");
        VciEnvironmentReport rIcom = mgr.InspectEnvironment(ista);
        Check(rIcom.ActiveMode == VciConnectionMode.Icom && rIcom.EdiabasInterface == "REMOTE" &&
              rIcom.TcpRemoteHost == "169.254.92.38" && rIcom.TcpPort == 6801,
            "ICOM mode updates Interface=REMOTE, RemoteHost, and Port");

        byte[] afterIcomBytes = File.ReadAllBytes(ediabasPath);
        Encoding latin1 = Encoding.GetEncoding(28591);
        string afterIcomText = latin1.GetString(afterIcomBytes);
        Check(afterIcomText.IndexOf("ausf\u00fchrliche", StringComparison.Ordinal) >= 0 &&
              afterIcomText.IndexOf("; Interface = STD:OBD", StringComparison.Ordinal) >= 0,
            "EDIABAS.INI preserves Latin-1 umlauts and commented lines verbatim");

        VciSwitchOptions dcan = new VciSwitchOptions();
        dcan.Mode = VciConnectionMode.Dcan;
        dcan.DcanComPort = "com4";
        mgr.ApplyMode(ista, dcan);

        VciEnvironmentReport rDcan = mgr.InspectEnvironment(ista);
        Check(rDcan.ActiveMode == VciConnectionMode.Dcan && rDcan.EdiabasInterface == "STD:OBD" && rDcan.ObdComPort == "COM4",
            "DCAN mode sets STD:OBD and normalizes Obd.ini COM4");

        VciSwitchOptions j2534 = new VciSwitchOptions();
        j2534.Mode = VciConnectionMode.J2534;
        j2534.SuppressConnectionLossPopup = true;
        mgr.ApplyMode(ista, j2534);

        VciEnvironmentReport rJ2534 = mgr.InspectEnvironment(ista);
        Check(rJ2534.ActiveMode == VciConnectionMode.J2534 && rJ2534.J2534Enabled && rJ2534.AvoidPttDoubleIdent && rJ2534.SuppressConnectionLossPopup,
            "J2534 mode enables ShowPTTSelection, AvoidPttDoubleIdent, and SuppressConnectionLossPopup");

        VciSwitchOptions enet = new VciSwitchOptions();
        enet.Mode = VciConnectionMode.Enet;
        mgr.ApplyMode(ista, enet);

        VciEnvironmentReport rEnet = mgr.InspectEnvironment(ista);
        Check(rEnet.ActiveMode == VciConnectionMode.Enet && !rEnet.J2534Enabled && !rEnet.AvoidPttDoubleIdent && rEnet.SuppressConnectionLossPopup,
            "Switching from J2534 back to ENET clears PTT flags while preserving independent popup suppression");

        mgr.SetSuppressConnectionLossPopup(false);
        Check(!mgr.InspectEnvironment(ista).SuppressConnectionLossPopup, "Independent toggle disables SuppressConnectionLossPopup");

        mgr.SetSuppressConnectionLossPopup(true);
        Check(mgr.InspectEnvironment(ista).SuppressConnectionLossPopup, "Independent toggle re-enables SuppressConnectionLossPopup");

        int restored = mgr.RestoreAll();
        Check(restored >= 4, "RestoreAll restores backed-up files and registry keys");
        Check(!File.Exists(backup) && mgr.InspectBackup().Health == BackupHealth.None, "Backup file deleted after RestoreAll");
        Check(BytesEqual(origEdiabas, File.ReadAllBytes(ediabasPath)), "EDIABAS.INI restored byte-for-byte after multi-mode switches");
        Check(BytesEqual(origObd, File.ReadAllBytes(obdPath)), "Obd.ini restored byte-for-byte after DCAN switch");
        Check(!reg.Data.ContainsKey(VciConfigManager.ShowPttSelectionKey) && !reg.Data.ContainsKey(VciConfigManager.AvoidPttDoubleIdentKey),
            "Previously absent J2534 registry keys removed on RestoreAll");
        Check(reg.Data.ContainsKey(VciConfigManager.ShowVciConnectionLossDialogKey) &&
              reg.Data[VciConfigManager.ShowVciConnectionLossDialogKey].ValueKind == RegistryValueKind.DWord &&
              object.Equals(reg.Data[VciConfigManager.ShowVciConnectionLossDialogKey].Value, 1),
            "Pre-existing DWord(1) ShowVCIConnectionLossDialog restored losslessly");

        string istaNoObd = CreateFakeIsta(Path.Combine(tempRoot, "ista-no-obd"), false);
        VciConfigManager mgrNoObd = new VciConfigManager(new MockRegistryStore(), Path.Combine(tempRoot, "b-noobd", "vci.json"), delegate { return false; }, new MockNetworkProbe(), new MockSerialProbe(), new MockPassThruProbe(), false);
        VciSwitchOptions dcanNoObd = new VciSwitchOptions();
        dcanNoObd.Mode = VciConnectionMode.Dcan;
        dcanNoObd.DcanComPort = "COM7";
        mgrNoObd.ApplyMode(istaNoObd, dcanNoObd);
        Check(!File.Exists(Path.Combine(istaNoObd, @"Ediabas\BIN\Obd.ini")), "DCAN mode does not fabricate Obd.ini when absent");
    }

    private static void VerifyVciSecurityAndValidation(string tempRoot, List<string> junctionsToClean)
    {
        string ista = CreateFakeIsta(Path.Combine(tempRoot, "ista-sec"), true);
        MockRegistryStore reg = new MockRegistryStore();
        string backup = Path.Combine(tempRoot, "b-sec", "vci-config-backup.json");

        bool running = true;
        VciConfigManager mgr = new VciConfigManager(reg, backup, delegate { return running; }, new MockNetworkProbe(), new MockSerialProbe(), new MockPassThruProbe(), false);

        VciSwitchOptions enet = new VciSwitchOptions();
        enet.Mode = VciConnectionMode.Enet;
        ExpectThrows<InvalidOperationException>(delegate { mgr.ApplyMode(ista, enet); }, "ApplyMode refuses write when ISTA is running");
        ExpectThrows<InvalidOperationException>(delegate { mgr.SetSuppressConnectionLossPopup(true); }, "SetSuppressConnectionLossPopup refuses write when ISTA is running");

        running = false;
        mgr.ApplyMode(ista, enet);
        running = true;
        ExpectThrows<InvalidOperationException>(delegate { mgr.RestoreAll(); }, "RestoreAll refuses write when ISTA is running");

        running = false;
        ExpectThrows<IOException>(delegate { mgr.ApplyMode(@"\\fileserver\share\ISTA", enet); }, "ApplyMode rejects UNC network path");

        VciSwitchOptions badHost = new VciSwitchOptions();
        badHost.Mode = VciConnectionMode.Icom;
        badHost.IcomRemoteHost = "127.0.0.1\r\n[Evil]";
        ExpectThrows<ArgumentException>(delegate { mgr.ApplyMode(ista, badHost); }, "ApplyMode rejects INI injection in IcomRemoteHost");

        VciSwitchOptions badPort = new VciSwitchOptions();
        badPort.Mode = VciConnectionMode.Icom;
        badPort.IcomPort = 70000;
        ExpectThrows<ArgumentOutOfRangeException>(delegate { mgr.ApplyMode(ista, badPort); }, "ApplyMode rejects out-of-range TCP port");

        VciSwitchOptions badCom = new VciSwitchOptions();
        badCom.Mode = VciConnectionMode.Dcan;
        badCom.DcanComPort = "COM0";
        ExpectThrows<ArgumentException>(delegate { mgr.ApplyMode(ista, badCom); }, "ApplyMode rejects invalid COM0 port");

        string junctionPath = Path.Combine(tempRoot, "ista-junction");
        if (TryCreateJunction(junctionPath, ista)) {
            junctionsToClean.Add(junctionPath);
            ExpectThrows<InvalidDataException>(delegate { mgr.ApplyMode(junctionPath, enet); }, "ApplyMode rejects NTFS junction ISTA root");
        }

        string corruptBackup = Path.Combine(tempRoot, "b-corrupt", "vci-config-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(corruptBackup));
        File.WriteAllText(corruptBackup, "{\"version\":1,\"version\":1,\"files\":[],\"registry\":[]}");
        VciConfigManager corruptMgr = new VciConfigManager(new MockRegistryStore(), corruptBackup, delegate { return false; }, new MockNetworkProbe(), new MockSerialProbe(), new MockPassThruProbe(), false);
        Check(corruptMgr.InspectBackup().Health == BackupHealth.Corrupt, "InspectBackup flags duplicate-key backup JSON as Corrupt");
        ExpectThrows<IOException>(delegate { corruptMgr.RestoreAll(); }, "RestoreAll fails closed on duplicate-key backup JSON");

        string rogueTarget = Path.Combine(tempRoot, "rogue-target.txt");
        File.WriteAllText(rogueTarget, "keep-me");
        string rogueBackup = Path.Combine(tempRoot, "b-rogue", "vci-config-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(rogueBackup));
        string rogueJson = "{\"version\":1,\"files\":[{\"path\":\"" + rogueTarget.Replace("\\", "\\\\") + "\",\"existed\":true,\"contentBase64\":\"cHduZWQ=\"}],\"registry\":[{\"keyName\":\"RogueKey\",\"existed\":true,\"valueKind\":\"String\",\"value\":\"pwned\"}]}";
        File.WriteAllText(rogueBackup, rogueJson);
        MockRegistryStore rogueReg = new MockRegistryStore();
        rogueReg.Data["RogueKey"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "safe");
        VciConfigManager rogueMgr = new VciConfigManager(rogueReg, rogueBackup, delegate { return false; }, new MockNetworkProbe(), new MockSerialProbe(), new MockPassThruProbe(), false);
        int rogueCount = rogueMgr.RestoreAll();
        Check(rogueCount == 0 && File.ReadAllText(rogueTarget) == "keep-me" && object.Equals(rogueReg.Data["RogueKey"].Value, "safe"),
            "RestoreAll ignores non-allowlisted files and non-allowlisted registry keys");
    }

    private static void VerifySdpMountValidationBackupAndRestore(string tempRoot, List<string> junctionsToClean)
    {
        string fakeIsta = CreateFakeIsta(Path.Combine(tempRoot, "ista-sdp"), false);
        CreateFakePsdzParent(Path.Combine(fakeIsta, @"PSdZ\data"), true);
        string ext1 = CreateFakePsdzParent(Path.Combine(tempRoot, "SharedSDP1"), true);
        string ext2 = CreateFakePsdzParent(Path.Combine(tempRoot, "SharedSDP2"), true);
        string badNoMarkers = Path.Combine(tempRoot, "NoMarkers");
        Directory.CreateDirectory(Path.Combine(badNoMarkers, "psdzdata", "swe"));

        MockRegistryStore reg = new MockRegistryStore();
        reg.Data[SdpDataManager.PsdzDataPathKey] = RegistryValueSnapshot.Present(RegistryValueKind.ExpandString, @"..\..\..\PSdZ\data");

        bool running = false;
        string backup = Path.Combine(tempRoot, "sdp-b1", "sdp-mount-backup.json");
        SdpDataManager mgr = new SdpDataManager(reg, backup, delegate { return running; }, false);

        string normParent;
        string resolvedPsdz;
        string errKey;

        Check(!mgr.TryValidateMountPath(@"\\nas\bmw\sdp", fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpNetworkPath",
            "Mount validation rejects UNC network paths");
        Check(!mgr.TryValidateMountPath(@"C:\", fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpDriveRoot",
            "Mount validation rejects drive root");
        Check(!mgr.TryValidateMountPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows), fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpSystemDir",
            "Mount validation rejects Windows system directory");
        Check(!mgr.TryValidateMountPath(Path.Combine(fakeIsta, @"PSdZ\data"), fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpInsideIsta",
            "Mount validation rejects ISTA internal PSdZ subdirectory");
        Check(!mgr.TryValidateMountPath(Path.Combine(fakeIsta, @"PSdZ\data"), null, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpInsideIsta",
            "Mount validation detects ISTA tree even when istaRoot argument is omitted");
        Check(!mgr.TryValidateMountPath(badNoMarkers, fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpMissingMarkers",
            "Mount validation rejects folder missing PSdZ markers");

        string sdpJunction = Path.Combine(tempRoot, "SharedSDP-Junction");
        if (TryCreateJunction(sdpJunction, ext1)) {
            junctionsToClean.Add(sdpJunction);
            Check(!mgr.TryValidateMountPath(sdpJunction, fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpReparse",
                "Mount validation rejects NTFS junction mount root");
        }

        string nestedJuncParent = Path.Combine(tempRoot, "NestedJuncSdp");
        Directory.CreateDirectory(nestedJuncParent);
        string nestedJuncPsdz = Path.Combine(nestedJuncParent, "psdzdata");
        if (TryCreateJunction(nestedJuncPsdz, Path.Combine(ext1, "psdzdata"))) {
            junctionsToClean.Add(nestedJuncPsdz);
            Check(!mgr.TryValidateMountPath(nestedJuncParent, fakeIsta, out normParent, out resolvedPsdz, out errKey) && errKey == "ErrSdpReparse",
                "Mount validation rejects NTFS junction on psdzdata child folder");
        }

        Check(mgr.TryValidateMountPath(Path.Combine(ext1, "psdzdata"), fakeIsta, out normParent, out resolvedPsdz, out errKey) &&
              String.Equals(normParent, ext1, StringComparison.OrdinalIgnoreCase) &&
              String.Equals(resolvedPsdz, Path.Combine(ext1, "psdzdata"), StringComparison.OrdinalIgnoreCase),
            "Passing psdzdata folder normalizes to parent directory matching ISTA 4.60 PsdzDataPath");

        running = true;
        ExpectThrows<InvalidOperationException>(delegate { mgr.MountExternalPsdzData(ext1, fakeIsta); }, "MountExternalPsdzData blocked while ISTA is running");

        running = false;
        string mounted1 = mgr.MountExternalPsdzData(Path.Combine(ext1, "psdzdata"), fakeIsta);
        Check(String.Equals(mounted1, ext1, StringComparison.OrdinalIgnoreCase) &&
              object.Equals(reg.Data[SdpDataManager.PsdzDataPathKey].Value, ext1),
            "MountExternalPsdzData writes parent path to HKLM PsdzDataPath");
        Check(File.Exists(backup) && mgr.InspectBackup().Health == BackupHealth.Valid, "SDP first-touch backup created");

        string mounted2 = mgr.MountExternalPsdzData(ext2, fakeIsta);
        Check(String.Equals(mounted2, ext2, StringComparison.OrdinalIgnoreCase) &&
              object.Equals(reg.Data[SdpDataManager.PsdzDataPathKey].Value, ext2),
            "Second mount updates registry without overwriting first-touch backup");

        running = true;
        ExpectThrows<InvalidOperationException>(delegate { mgr.RestoreMount(); }, "RestoreMount blocked while ISTA is running");

        running = false;
        Check(mgr.RestoreMount(), "RestoreMount succeeds");
        Check(!File.Exists(backup) && mgr.InspectBackup().Health == BackupHealth.None, "SDP backup file deleted after RestoreMount");
        Check(reg.Data[SdpDataManager.PsdzDataPathKey].ValueKind == RegistryValueKind.ExpandString &&
              object.Equals(reg.Data[SdpDataManager.PsdzDataPathKey].Value, @"..\..\..\PSdZ\data"),
            "Original ExpandString PsdzDataPath restored losslessly after two mounts");

        string corruptSdpBackup = Path.Combine(tempRoot, "sdp-corrupt", "sdp-mount-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(corruptSdpBackup));
        File.WriteAllText(corruptSdpBackup, "{\"version\":1,\"keyName\":\"BMW.Rheingold.Programming.PsdzDataPath\",\"existed\":false,\"valueKind\":\"Unknown\",\"value\":null} trailing");
        SdpDataManager corruptMgr = new SdpDataManager(new MockRegistryStore(), corruptSdpBackup, delegate { return false; }, false);
        Check(corruptMgr.InspectBackup().Health == BackupHealth.Corrupt, "SDP InspectBackup rejects trailing garbage in backup JSON");
        ExpectThrows<IOException>(delegate { corruptMgr.RestoreMount(); }, "SDP RestoreMount fails closed on corrupt backup");
    }

    private static void VerifySdpDatabaseScan(string tempRoot, List<string> junctionsToClean)
    {
        string istaDefault = CreateFakeIsta(Path.Combine(tempRoot, "ista-scan-default"), false);
        CreateFakePsdzParent(Path.Combine(istaDefault, @"PSdZ\data"), true);

        MockRegistryStore reg = new MockRegistryStore();
        SdpDataManager mgr = new SdpDataManager(reg, Path.Combine(tempRoot, "scan-b", "sdp.json"), delegate { return false; }, false);

        SdpDatabaseReport defReport = mgr.ScanDatabase(istaDefault);
        Check(!defReport.IsMountedExternal && defReport.Exists && defReport.SweDirectoryExists, "ScanDatabase resolves default ISTA 4.60 PSdZ\\data\\psdzdata");
        Check(defReport.TotalSweFiles == 7, "ScanDatabase counts 7 real SWE files and skips .tmp");
        Check(defReport.TotalSweBytes == (128 + 32 + 256 + 40 + 64 + 48 + 96), "ScanDatabase computes exact SWE byte total");
        Check(defReport.CategoryCounts["btld"] == 2 && defReport.CategoryCounts["swfl"] == 2 &&
              defReport.CategoryCounts["cafd"] == 1 && defReport.CategoryCounts["fafp"] == 1 &&
              defReport.CategoryCounts["ibad"] == 1,
            "ScanDatabase groups SWE counts by category");
        Check(defReport.MainSeries.Count == 2 && defReport.MainSeries[0].Series == "F010" && defReport.MainSeries[1].Series == "S18A" &&
              defReport.MainSeries[1].ILevelFolders.Count == 2,
            "ScanDatabase enumerates mainseries and I-Level folders sorted deterministically");

        string istaSwi = CreateFakeIsta(Path.Combine(tempRoot, "ista-scan-swi"), false);
        CreateFakePsdzParent(Path.Combine(istaSwi, @"PSdZ\data_swi"), true);
        SdpDatabaseReport swiReport = mgr.ScanDatabase(istaSwi);
        Check(swiReport.Exists && swiReport.EffectiveMountRoot.EndsWith(@"PSdZ\data_swi", StringComparison.OrdinalIgnoreCase),
            "ScanDatabase falls back to PSdZ\\data_swi\\psdzdata when PSdZ\\data is absent");

        string extMount = CreateFakePsdzParent(Path.Combine(tempRoot, "MountedExtSdp"), true);
        mgr.MountExternalPsdzData(extMount, istaDefault);
        SdpDatabaseReport extReport = mgr.ScanDatabase(istaDefault);
        Check(extReport.IsMountedExternal && String.Equals(extReport.EffectiveMountRoot, extMount, StringComparison.OrdinalIgnoreCase) && extReport.HasBackup,
            "ScanDatabase prefers mounted external PsdzDataPath over default ISTA directory");

        MockRegistryStore stockRelReg = new MockRegistryStore();
        stockRelReg.Data[SdpDataManager.PsdzDataPathKey] = RegistryValueSnapshot.Present(RegistryValueKind.String, @"..\..\..\PSdZ\data");
        SdpDataManager stockRelMgr = new SdpDataManager(stockRelReg, Path.Combine(tempRoot, "scan-rel", "sdp.json"), delegate { return false; }, false);
        SdpDatabaseReport stockRelRep = stockRelMgr.ScanDatabase(istaDefault);
        Check(!stockRelRep.IsMountedExternal && stockRelRep.Exists && stockRelRep.TotalSweFiles == 7,
            "ScanDatabase reports IsMountedExternal=false for stock relative in-tree PsdzDataPath");

        MockRegistryStore stockAbsReg = new MockRegistryStore();
        stockAbsReg.Data[SdpDataManager.PsdzDataPathKey] = RegistryValueSnapshot.Present(RegistryValueKind.String, Path.Combine(istaDefault, @"PSdZ\data"));
        SdpDataManager stockAbsMgr = new SdpDataManager(stockAbsReg, Path.Combine(tempRoot, "scan-abs", "sdp.json"), delegate { return false; }, false);
        SdpDatabaseReport stockAbsRep = stockAbsMgr.ScanDatabase(istaDefault);
        Check(!stockAbsRep.IsMountedExternal && stockAbsRep.Exists && stockAbsRep.TotalSweFiles == 7,
            "ScanDatabase reports IsMountedExternal=false for stock absolute in-tree PsdzDataPath");

        string extJuncTarget = CreateFakePsdzParent(Path.Combine(tempRoot, "SiblingJuncTarget"), true);
        string istaWithSiblingJunc = CreateFakeIsta(Path.Combine(tempRoot, "ista-sibling-junc"), false);
        CreateFakePsdzParent(Path.Combine(istaWithSiblingJunc, @"PSdZ\data"), true);
        string dataExternalDir = Path.Combine(istaWithSiblingJunc, @"PSdZ\data_external");
        Directory.CreateDirectory(dataExternalDir);
        string dataExternalPsdzJunc = Path.Combine(dataExternalDir, "psdzdata");
        if (TryCreateJunction(dataExternalPsdzJunc, Path.Combine(extJuncTarget, "psdzdata"))) {
            junctionsToClean.Add(dataExternalPsdzJunc);
            SdpDataManager unmountedMgr = new SdpDataManager(new MockRegistryStore(), Path.Combine(tempRoot, "scan-sib", "sdp.json"), delegate { return false; }, false);
            SdpDatabaseReport sibRep = unmountedMgr.ScanDatabase(istaWithSiblingJunc);
            Check(!sibRep.IsMountedExternal && sibRep.Exists && sibRep.TotalSweFiles == 7 &&
                  sibRep.EffectiveMountRoot.EndsWith(@"PSdZ\data", StringComparison.OrdinalIgnoreCase),
                "Unmounted ScanDatabase inspects valid PSdZ\\data\\psdzdata without throwing for unmounted sibling PSdZ\\data_external junction");

            MockRegistryStore mountedJuncReg = new MockRegistryStore();
            mountedJuncReg.Data[SdpDataManager.PsdzDataPathKey] = RegistryValueSnapshot.Present(RegistryValueKind.String, dataExternalDir);
            SdpDataManager mountedJuncMgr = new SdpDataManager(mountedJuncReg, Path.Combine(tempRoot, "scan-mjunc", "sdp.json"), delegate { return false; }, false);
            ExpectThrows<InvalidDataException>(delegate { mountedJuncMgr.ScanDatabase(istaWithSiblingJunc); },
                "ScanDatabase still strictly rejects reparse points on mounted HKLM PsdzDataPath");
        }

        string istaFallbackFromJunc = CreateFakeIsta(Path.Combine(tempRoot, "ista-fallback-junc"), false);
        CreateFakePsdzParent(Path.Combine(istaFallbackFromJunc, @"PSdZ\data_swi"), true);
        string juncDataDir = Path.Combine(istaFallbackFromJunc, @"PSdZ\data");
        Directory.CreateDirectory(juncDataDir);
        string juncDataPsdz = Path.Combine(juncDataDir, "psdzdata");
        if (TryCreateJunction(juncDataPsdz, Path.Combine(extJuncTarget, "psdzdata"))) {
            junctionsToClean.Add(juncDataPsdz);
            SdpDataManager fbMgr = new SdpDataManager(new MockRegistryStore(), Path.Combine(tempRoot, "scan-fb", "sdp.json"), delegate { return false; }, false);
            SdpDatabaseReport fbRep = fbMgr.ScanDatabase(istaFallbackFromJunc);
            Check(!fbRep.IsMountedExternal && fbRep.Exists && fbRep.TotalSweFiles == 7 &&
                  fbRep.EffectiveMountRoot.EndsWith(@"PSdZ\data_swi", StringComparison.OrdinalIgnoreCase),
                "Unmounted ScanDatabase skips junction PSdZ\\data\\psdzdata and falls back to non-reparse PSdZ\\data_swi\\psdzdata");
        }

        string istaOnlyJunc = CreateFakeIsta(Path.Combine(tempRoot, "ista-only-junc"), false);
        string onlyJuncData = Path.Combine(istaOnlyJunc, @"PSdZ\data");
        Directory.CreateDirectory(onlyJuncData);
        string onlyJuncPsdz = Path.Combine(onlyJuncData, "psdzdata");
        if (TryCreateJunction(onlyJuncPsdz, Path.Combine(extJuncTarget, "psdzdata"))) {
            junctionsToClean.Add(onlyJuncPsdz);
            SdpDataManager onlyJuncMgr = new SdpDataManager(new MockRegistryStore(), Path.Combine(tempRoot, "scan-onlyjunc", "sdp.json"), delegate { return false; }, false);
            ExpectThrows<InvalidDataException>(delegate { onlyJuncMgr.ScanDatabase(istaOnlyJunc); },
                "ScanDatabase strictly rejects reparse point when the only candidate PSdZ\\data\\psdzdata is a junction");
        }
    }

    private static void VerifySdpMissingSweChecksAndReports(string tempRoot, List<string> junctionsToClean)
    {
        string sdpParent = CreateFakePsdzParent(Path.Combine(tempRoot, "SdpCheckRoot"), true);
        SdpDataManager mgr = new SdpDataManager(new MockRegistryStore(), Path.Combine(tempRoot, "chk-b", "sdp.json"), delegate { return false; }, false);

        string talPath = Path.Combine(tempRoot, "measure-plan.xml");
        string talXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<tal xmlns=\"http://bmw.com/2005/psdz.data.tal\">\r\n" +
            "  <talLine id=\"tl_1\" diagAddress=\"10\">\r\n" +
            "    <blFlash status=\"Executable\">\r\n" +
            "      <blFlashTA status=\"Executable\">\r\n" +
            "        <sgbmid><processClass>BTLD</processClass><id>00001234</id><mainVersion>001</mainVersion><subVersion>002</subVersion><patchVersion>003</patchVersion></sgbmid>\r\n" +
            "        <sgbmid><processClass>BTLD</processClass><id>0000999A</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></sgbmid>\r\n" +
            "      </blFlashTA>\r\n" +
            "    </blFlash>\r\n" +
            "    <swDeploy status=\"Executable\">\r\n" +
            "      <swDeployTA status=\"Executable\">\r\n" +
            "        <sgbmid><processClass>SWFL</processClass><id>00005678</id><mainVersion>2</mainVersion><subVersion>10</subVersion><patchVersion>0</patchVersion></sgbmid>\r\n" +
            "        <sgbmid><processClass>SWFL</processClass><id>0000dead</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></sgbmid>\r\n" +
            "        <sgbmid><processClass>SWFL</processClass><id>0000cafe</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></sgbmid>\r\n" +
            "      </swDeployTA>\r\n" +
            "      <swDeployTA status=\"NotExecutable\">\r\n" +
            "        <sgbmid><processClass>SWFL</processClass><id>00007777</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></sgbmid>\r\n" +
            "      </swDeployTA>\r\n" +
            "    </swDeploy>\r\n" +
            "    <cdDeploy status=\"Executable\">\r\n" +
            "      <cdDeployTA status=\"Executable\">\r\n" +
            "        <sgbmid><processClass>CAFD</processClass><id>0000aaaa</id><mainVersion>001</mainVersion><subVersion>001</subVersion><patchVersion>001</patchVersion></sgbmid>\r\n" +
            "      </cdDeployTA>\r\n" +
            "    </cdDeploy>\r\n" +
            "    <ibaDeploy status=\"Executable\">\r\n" +
            "      <ibaDeployTA status=\"Executable\">\r\n" +
            "        <sgbmid><processClass>IBAD</processClass><id>00009999</id><mainVersion>003</mainVersion><subVersion>000</subVersion><patchVersion>001</patchVersion></sgbmid>\r\n" +
            "      </ibaDeployTA>\r\n" +
            "    </ibaDeploy>\r\n" +
            "    <hwInstall status=\"Executable\">\r\n" +
            "      <hwInstallTA status=\"Executable\">\r\n" +
            "        <sgbmid><processClass>HWEL</processClass><id>00001111</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></sgbmid>\r\n" +
            "      </hwInstallTA>\r\n" +
            "    </hwInstall>\r\n" +
            "  </talLine>\r\n" +
            "</tal>\r\n";
        File.WriteAllText(talPath, talXml, new UTF8Encoding(false));

        MissingSweReport talRep = mgr.CheckMissingSwes(sdpParent, talPath);
        Check(talRep.SourceKind == SdpPlanKind.TalXml && talRep.TotalRequired == 7 && talRep.PresentCount == 4 && talRep.MissingCount == 3 && !talRep.IsComplete,
            "TAL check counts 4 present, flags Lite xml-only & .tmp & absent SWEs as 3 missing, skips NotExecutable and HWEL");
        Check(talRep.MissingSwes[0].CanonicalId == "btld_0000999a_001_000_000" &&
              talRep.MissingSwes[1].CanonicalId == "swfl_0000cafe_001_000_000" &&
              talRep.MissingSwes[2].CanonicalId == "swfl_0000dead_001_000_000",
            "TAL missing SWEs sorted deterministically");

        string txtOut = SdpDataManager.FormatMissingReport(talRep, false);
        Check(txtOut.IndexOf("BTLD-0000999A-001.000.000", StringComparison.Ordinal) >= 0 &&
              txtOut.IndexOf("4/7 present, 3 missing", StringComparison.Ordinal) >= 0,
            "FormatMissingReport text output includes summary and sorted missing SGBMs");

        string jsonOut = SdpDataManager.FormatMissingReport(talRep, true);
        JsonObject parsedOut = StrictJson.ParseObject(jsonOut);
        Check(parsedOut["missingCount"].AsInt64() == 3 && parsedOut["complete"].AsBoolean() == false &&
              ((JsonArray)parsedOut["missing"]).Count == 3,
            "FormatMissingReport JSON output parses cleanly with StrictJson");

        string svtPath = Path.Combine(tempRoot, "svt-target.xml");
        string svtXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<svt xmlns=\"http://bmw.com/2005/psdz.data.svt\">\r\n" +
            "  <ecuList><ecu><standardSVK>\r\n" +
            "    <partIdentification><processClass>HWEL</processClass><id>00000001</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></partIdentification>\r\n" +
            "    <partIdentification><processClass>BTLD</processClass><id>00001234</id><mainVersion>001</mainVersion><subVersion>002</subVersion><patchVersion>003</patchVersion></partIdentification>\r\n" +
            "    <partIdentification><processClass>CAFD</processClass><id>0000bbbb</id><mainVersion>001</mainVersion><subVersion>001</subVersion><patchVersion>001</patchVersion></partIdentification>\r\n" +
            "  </standardSVK></ecu></ecuList>\r\n" +
            "</svt>\r\n";
        File.WriteAllText(svtPath, svtXml, new UTF8Encoding(false));
        MissingSweReport svtRep = mgr.CheckMissingSwes(Path.Combine(sdpParent, "psdzdata"), svtPath);
        Check(svtRep.SourceKind == SdpPlanKind.SvtXml && svtRep.TotalRequired == 2 && svtRep.PresentCount == 1 && svtRep.MissingCount == 1 &&
              svtRep.MissingSwes[0].CanonicalId == "cafd_0000bbbb_001_001_001",
            "SVT XML skips HWEL and identifies present BTLD and missing CAFD");

        string scPath = Path.Combine(tempRoot, "sc-request.json");
        string scJson = "{\"fa\":\"<fa/>\",\"calcEcuData\":{\"ecuData\":[{\"btld\":\"btld_00001234_001_002_003\",\"cafd\":[\"cafd_0000aaaa_001_001_001\",\"CAFD-0000CCCC-002.003.004\"]},{\"btld\":\"btld_00001234\",\"cafd\":[\"cafd_0000ffff\"]}]}}";
        File.WriteAllText(scPath, scJson, new UTF8Encoding(false));
        MissingSweReport scRep = mgr.CheckMissingSwes(sdpParent, scPath);
        Check(scRep.SourceKind == SdpPlanKind.SecureCodingJson && scRep.TotalRequired == 5 && scRep.PresentCount == 3 && scRep.MissingCount == 2 &&
              scRep.MissingSwes[0].CanonicalId == "cafd_0000cccc_002_003_004" &&
              scRep.MissingSwes[1].CanonicalId == "cafd_0000ffff",
            "SecureCoding calcEcuData JSON handles versioned and versionless BTLD/CAFD SGBMs");

        string xxePath = Path.Combine(tempRoot, "xxe.xml");
        string xxeXml = "<?xml version=\"1.0\"?><!DOCTYPE tal [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]><tal>&xxe;</tal>";
        File.WriteAllText(xxePath, xxeXml, new UTF8Encoding(false));
        ExpectThrows<XmlException>(delegate { mgr.CheckMissingSwes(sdpParent, xxePath); }, "CheckMissingSwes prohibits DTD/XXE in XML");

        string dupJsonPath = Path.Combine(tempRoot, "dup.json");
        File.WriteAllText(dupJsonPath, "{\"calcEcuData\":{},\"calcEcuData\":{}}", new UTF8Encoding(false));
        ExpectThrows<JsonFormatException>(delegate { mgr.CheckMissingSwes(sdpParent, dupJsonPath); }, "CheckMissingSwes rejects duplicate JSON keys via StrictJson");

        string trailJsonPath = Path.Combine(tempRoot, "trail.json");
        File.WriteAllText(trailJsonPath, "{\"calcEcuData\":{\"ecuData\":[]}} garbage", new UTF8Encoding(false));
        ExpectThrows<JsonFormatException>(delegate { mgr.CheckMissingSwes(sdpParent, trailJsonPath); }, "CheckMissingSwes rejects trailing garbage via StrictJson");

        string planJunc = Path.Combine(tempRoot, "sdp-check-junc");
        if (TryCreateJunction(planJunc, sdpParent)) {
            junctionsToClean.Add(planJunc);
            ExpectThrows<InvalidDataException>(delegate { mgr.CheckMissingSwes(planJunc, talPath); }, "CheckMissingSwes rejects reparse-point psdzRoot");
        }

        StringBuilder deepXml = new StringBuilder();
        deepXml.Append("<tal>");
        for (int i = 0; i < 120; i++) deepXml.Append("<n>");
        for (int i = 0; i < 120; i++) deepXml.Append("</n>");
        deepXml.Append("</tal>");
        string deepXmlPath = Path.Combine(tempRoot, "deep-nested.xml");
        File.WriteAllText(deepXmlPath, deepXml.ToString(), new UTF8Encoding(false));
        ExpectThrows<InvalidDataException>(delegate { mgr.CheckMissingSwes(sdpParent, deepXmlPath); }, "CheckMissingSwes rejects XML exceeding maximum nesting depth");

        string utf16LeTalPath = Path.Combine(tempRoot, "tal-utf16le.xml");
        File.WriteAllText(utf16LeTalPath, talXml, new UnicodeEncoding(false, true));
        MissingSweReport utf16LeTalRep = mgr.CheckMissingSwes(sdpParent, utf16LeTalPath);
        Check(utf16LeTalRep.SourceKind == SdpPlanKind.TalXml && utf16LeTalRep.PresentCount == 4 && utf16LeTalRep.MissingCount == 3,
            "CheckMissingSwes decodes UTF-16 LE BOM TAL XML cleanly");

        string utf16BeSvtPath = Path.Combine(tempRoot, "svt-utf16be.xml");
        File.WriteAllText(utf16BeSvtPath, svtXml, new UnicodeEncoding(true, true));
        MissingSweReport utf16BeSvtRep = mgr.CheckMissingSwes(sdpParent, utf16BeSvtPath);
        Check(utf16BeSvtRep.SourceKind == SdpPlanKind.SvtXml && utf16BeSvtRep.PresentCount == 1 && utf16BeSvtRep.MissingCount == 1,
            "CheckMissingSwes decodes UTF-16 BE BOM SVT XML cleanly");

        string utf16LeJsonPath = Path.Combine(tempRoot, "sc-utf16le.json");
        File.WriteAllText(utf16LeJsonPath, scJson, new UnicodeEncoding(false, true));
        MissingSweReport utf16LeJsonRep = mgr.CheckMissingSwes(sdpParent, utf16LeJsonPath);
        Check(utf16LeJsonRep.SourceKind == SdpPlanKind.SecureCodingJson && utf16LeJsonRep.PresentCount == 3 && utf16LeJsonRep.MissingCount == 2,
            "CheckMissingSwes decodes UTF-16 LE BOM SecureCoding JSON cleanly");
    }
}
