using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Bridge.SfaPatch;

internal static class OptimizerTests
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

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        checks++;
        Console.WriteLine("PASS " + label);
    }

    internal static int Run(string baseTempDir)
    {
        checks = 0;
        string tempRoot = Path.Combine(
            baseTempDir,
            "OptimizerTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try {
            VerifyCatalogCounts();
            VerifyFirstTouchBackupIdempotentApplyAndLosslessRestore(tempRoot);
            VerifyPartialAndCaseInsensitiveStates(tempRoot);
            VerifyIstaRunningProcessGuard(tempRoot);
            VerifyReparsePointRejection(tempRoot);
            Console.WriteLine("Total OptimizerTests checks passed: " + checks);
            return checks;
        }
        finally {
            try {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
            catch (Exception) { }
        }
    }

    internal static int Main()
    {
        string baseDir = Directory.Exists("F:\\") ? "F:\\Temp" : Path.GetTempPath();
        try {
            Run(baseDir);
            return 0;
        }
        catch (Exception ex) {
            Console.WriteLine("EXCEPTION: " + ex.Message);
            return 1;
        }
    }

    private static void VerifyCatalogCounts()
    {
        Check(IstaOptimizer.Entries.Length == 52, "Catalog contains exact 52 active keys");
        Check(IstaOptimizer.GetEntriesForGroup(OptimizationGroupId.EnetProgramming).Count == 2, "Group 1 EnetProgramming has 2 keys");
        Check(IstaOptimizer.GetEntriesForGroup(OptimizationGroupId.OfflineQuickActions).Count == 15, "Group 2 OfflineQuickActions has 15 keys");
        Check(IstaOptimizer.GetEntriesForGroup(OptimizationGroupId.DiagnosticEnhancements).Count == 4, "Group 3 DiagnosticEnhancements has 4 keys");
        Check(IstaOptimizer.GetEntriesForGroup(OptimizationGroupId.OfflineHygiene).Count == 20, "Group 4 OfflineHygiene has 20 keys");
        Check(IstaOptimizer.GetEntriesForGroup(OptimizationGroupId.SingleModuleProgramming).Count == 1, "Group 5 SingleModuleProgramming has 1 key");
        Check(IstaOptimizer.GetEntriesForGroup(OptimizationGroupId.BenchLowVoltage).Count == 10, "Group 6 BenchLowVoltage has 10 keys");
        Check(IstaOptimizer.StandardVehicleGroups.Length == 4, "StandardVehicleGroups exposes 4 vehicle-safe groups");

        HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < IstaOptimizer.Entries.Length; i++) {
            unique.Add(IstaOptimizer.Entries[i].KeyName);
        }
        Check(unique.Count == 52, "All 52 catalog key names are unique");
    }

    private static void VerifyFirstTouchBackupIdempotentApplyAndLosslessRestore(string tempRoot)
    {
        MockRegistryStore store = new MockRegistryStore();
        store.Data["TesterGUI.HideUnknownFaults"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "true");
        store.Data["FASTAEnabled"] = RegistryValueSnapshot.Present(RegistryValueKind.DWord, 1);
        store.Data["BMW.Rheingold.Logging.HouseKeeping.Enabled"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "False");

        string backupPath = Path.Combine(tempRoot, "sub", "registry-optimization-backup.json");
        IstaOptimizer opt = new IstaOptimizer(store, backupPath, delegate { return false; }, false);

        int applied1 = opt.ApplyGroups(new OptimizationGroupId[] {
            OptimizationGroupId.EnetProgramming,
            OptimizationGroupId.DiagnosticEnhancements,
            OptimizationGroupId.OfflineHygiene
        });
        Check(applied1 == 26, "First apply sets 2 + 4 + 20 = 26 keys");
        Check(File.Exists(backupPath), "Backup JSON created cleanly");
        Check(store.Data.ContainsKey("BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus"),
            "Newly added ENET key written to mock registry");
        Check(object.Equals(store.Data["FASTAEnabled"].Value, "False"),
            "Target string value overwrites existing DWord in registry");

        int applied2 = opt.ApplyGroups(new OptimizationGroupId[] {
            OptimizationGroupId.OfflineHygiene
        });
        Check(applied2 == 20, "Idempotent second apply succeeds without overwriting initial backup");

        int restoredAll = opt.RestoreAll();
        Check(restoredAll == 26, "RestoreAll restores all 26 backed-up keys");
        Check(!File.Exists(backupPath), "Backup file deleted once empty after RestoreAll");
        Check(!store.Data.ContainsKey("BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus"),
            "Newly added key absent after full restore");
        Check(object.Equals(store.Data["TesterGUI.HideUnknownFaults"].Value, "true"),
            "Original pre-existing string value restored cleanly");
        Check(!store.Data.ContainsKey("BMW.Rheingold.ISTAGUI.ShowHiddenDiagnosticObjects"),
            "Previously absent DiagnosticEnhancements key deleted upon restore");
        Check(store.Data["FASTAEnabled"].ValueKind == RegistryValueKind.DWord && object.Equals(store.Data["FASTAEnabled"].Value, 1),
            "Original DWord(1) FASTAEnabled restored losslessly after idempotent re-apply");
        Check(object.Equals(store.Data["BMW.Rheingold.Logging.HouseKeeping.Enabled"].Value, "False"),
            "Original HouseKeeping=False restored losslessly");

        MockRegistryStore noneStore = new MockRegistryStore();
        byte[] noneBytes = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        noneStore.Data["FASTAEnabled"] = RegistryValueSnapshot.Present(RegistryValueKind.None, noneBytes);
        string noneBackup = Path.Combine(tempRoot, "none", "backup.json");
        IstaOptimizer noneOpt = new IstaOptimizer(noneStore, noneBackup, delegate { return false; }, false);
        noneOpt.ApplyGroups(new OptimizationGroupId[] { OptimizationGroupId.OfflineHygiene });
        Check(noneOpt.RestoreAll() == 20 && noneStore.Data["FASTAEnabled"].ValueKind == RegistryValueKind.None
            && ((byte[])noneStore.Data["FASTAEnabled"].Value).Length == 4
            && ((byte[])noneStore.Data["FASTAEnabled"].Value)[0] == 0xDE,
            "RegistryValueKind.None byte[] value round-trips through backup and RestoreAll");

        string rogueBackup = Path.Combine(tempRoot, "rogue", "backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(rogueBackup));
        File.WriteAllText(rogueBackup, "{\"version\":1,\"records\":[{\"keyName\":\"RogueArbitraryKey\",\"existed\":true,\"valueKind\":\"String\",\"value\":\"pwned\"},{\"keyName\":\"FASTAEnabled\",\"existed\":false,\"valueKind\":\"Unknown\",\"value\":null}]}");
        MockRegistryStore rogueStore = new MockRegistryStore();
        rogueStore.Data["RogueArbitraryKey"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "orig");
        IstaOptimizer rogueOpt = new IstaOptimizer(rogueStore, rogueBackup, delegate { return false; }, false);
        int rogueRestored = rogueOpt.RestoreAll();
        Check(rogueRestored == 1 && object.Equals(rogueStore.Data["RogueArbitraryKey"].Value, "orig"),
            "RestoreAll ignores non-catalog keys via AllowedKeySet");

        string existingFile = Path.Combine(tempRoot, "not-a-dir.txt");
        File.WriteAllText(existingFile, "x");
        string watchErr;
        Check(!InstallerSettings.ValidateWatchDirectory(existingFile, true, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "ValidateWatchDirectory rejects path pointing to an existing file");
    }

    private static void VerifyPartialAndCaseInsensitiveStates(string tempRoot)
    {
        MockRegistryStore store = new MockRegistryStore();
        store.Data["BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus"] =
            RegistryValueSnapshot.Present(RegistryValueKind.String, "true");

        string backupPath = Path.Combine(tempRoot, "partial", "backup.json");
        IstaOptimizer opt = new IstaOptimizer(store, backupPath, delegate { return false; }, false);
        OptimizationGroupStatus[] statuses = opt.GetGroupStatuses();

        Check(statuses[0].GroupId == OptimizationGroupId.EnetProgramming &&
              statuses[0].State == OptimizationGroupState.Partial &&
              statuses[0].MatchedCount == 1 &&
              statuses[0].TotalCount == 2,
            "1 of 2 lowercase-matching ENET keys yields Partial state");

        store.Data["BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibition"] =
            RegistryValueSnapshot.Present(RegistryValueKind.String, "TRUE");
        statuses = opt.GetGroupStatuses();
        Check(statuses[0].State == OptimizationGroupState.Enabled,
            "2 of 2 case-insensitive ENET keys yields Enabled state");
        Check(statuses[1].State == OptimizationGroupState.Disabled,
            "Unmodified OfflineQuickActions yields Disabled state");

        MockRegistryStore stage2Store = new MockRegistryStore();
        stage2Store.Data["BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb"] =
            RegistryValueSnapshot.Present(RegistryValueKind.String, "9.95");
        string stage2Backup = Path.Combine(tempRoot, "stage2", "backup.json");
        IstaOptimizer stage2Opt = new IstaOptimizer(stage2Store, stage2Backup, delegate { return false; }, false);
        int stdApplied = stage2Opt.ApplyGroups(IstaOptimizer.StandardVehicleGroups);
        Check(stdApplied == 41, "StandardVehicleGroups applies exactly 41 standard keys");
        int extraApplied = stage2Opt.ApplyGroups(new OptimizationGroupId[] {
            OptimizationGroupId.SingleModuleProgramming,
            OptimizationGroupId.BenchLowVoltage
        });
        Check(extraApplied == 11 && stage2Store.Data.Count == 52 &&
              object.Equals(stage2Store.Data["BMW.Rheingold.Programming.ExpertMode"].Value, "True") &&
              object.Equals(stage2Store.Data["BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb"].Value, "0.0") &&
              object.Equals(stage2Store.Data["BMW.Rheingold.Diagnostics.VehicleIdent.DoClampCheck"].Value, "False"),
            "SingleModuleProgramming and BenchLowVoltage write all 11 bench/programming keys");
        int stage2Restored = stage2Opt.RestoreAll();
        Check(stage2Restored == 52 && stage2Store.Data.Count == 1 &&
              object.Equals(stage2Store.Data["BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb"].Value, "9.95") &&
              !stage2Store.Data.ContainsKey("BMW.Rheingold.Programming.ExpertMode"),
            "RestoreAll losslessly restores Stage 2 bench voltage and removes new keys");
    }

    private static void VerifyIstaRunningProcessGuard(string tempRoot)
    {
        MockRegistryStore store = new MockRegistryStore();
        string backupPath = Path.Combine(tempRoot, "running", "backup.json");
        IstaOptimizer opt = new IstaOptimizer(store, backupPath, delegate { return true; }, false);

        bool applyBlocked = false;
        try {
            opt.ApplyGroups(new OptimizationGroupId[] { OptimizationGroupId.EnetProgramming });
        }
        catch (InvalidOperationException ex) {
            applyBlocked = String.Equals(ex.Message, "ErrIstaRunning", StringComparison.Ordinal);
        }
        Check(applyBlocked && store.Data.Count == 0 && !File.Exists(backupPath),
            "ApplyGroups throws ErrIstaRunning and performs zero writes when ISTA is running");

        bool restoreBlocked = false;
        try {
            opt.RestoreAll();
        }
        catch (InvalidOperationException ex) {
            restoreBlocked = String.Equals(ex.Message, "ErrIstaRunning", StringComparison.Ordinal);
        }
        Check(restoreBlocked, "RestoreAll throws ErrIstaRunning when ISTA is running");
    }

    private static void VerifyReparsePointRejection(string tempRoot)
    {
        string targetDir = Path.Combine(tempRoot, "real-dir");
        string junctionDir = Path.Combine(tempRoot, "junction-dir");
        Directory.CreateDirectory(targetDir);

        ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + junctionDir + "\" \"" + targetDir + "\"");
        psi.CreateNoWindow = true;
        psi.UseShellExecute = false;
        using (Process p = Process.Start(psi)) {
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception("Failed to create test directory junction.");
        }

        MockRegistryStore store = new MockRegistryStore();
        string backupViaJunction = Path.Combine(junctionDir, "registry-optimization-backup.json");
        IstaOptimizer opt = new IstaOptimizer(store, backupViaJunction, delegate { return false; }, false);

        bool blocked = false;
        try {
            opt.ApplyGroups(new OptimizationGroupId[] { OptimizationGroupId.EnetProgramming });
        }
        catch (IOException) {
            blocked = true;
        }
        Check(blocked && store.Data.Count == 0,
            "Reparse point (junction) in backup ancestor path is rejected before registry mutation");

        string realDir2 = Path.Combine(tempRoot, "real-restore");
        string juncRestore = Path.Combine(tempRoot, "junc-restore");
        Directory.CreateDirectory(realDir2);
        string realBackupFile = Path.Combine(realDir2, "backup.json");
        File.WriteAllText(realBackupFile, "{\"version\":1,\"records\":[{\"keyName\":\"FASTAEnabled\",\"existed\":false,\"valueKind\":\"Unknown\",\"value\":null}]}");
        ProcessStartInfo psi2 = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + juncRestore + "\" \"" + realDir2 + "\"");
        psi2.CreateNoWindow = true;
        psi2.UseShellExecute = false;
        using (Process p2 = Process.Start(psi2)) { p2.WaitForExit(); }
        IstaOptimizer optJuncRestore = new IstaOptimizer(store, Path.Combine(juncRestore, "backup.json"), delegate { return false; }, false);
        bool restoreJuncBlocked = false;
        try { optJuncRestore.RestoreAll(); }
        catch (IOException) { restoreJuncBlocked = true; }
        Check(restoreJuncBlocked, "RestoreAll invokes EnsureBackupDirectorySafe and rejects junction ancestor");

        MockRegistryStore privStore = new MockRegistryStore();
        privStore.Data["FASTAEnabled"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "true");
        string privBackup = Path.Combine(tempRoot, "priv-parent", "priv-leaf", "registry-optimization-backup.json");
        IstaOptimizer privOpt = new IstaOptimizer(privStore, privBackup, delegate { return false; }, true);
        int privApplied = privOpt.ApplyGroups(new OptimizationGroupId[] { OptimizationGroupId.EnetProgramming });
        Check(privApplied == 2 && File.Exists(privBackup),
            "enforcePrivateTree=true creates private tree and writes protected backup JSON");
        int privRestored = privOpt.RestoreAll();
        Check(privRestored == 2 && !File.Exists(privBackup) && !privStore.Data.ContainsKey("BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus"),
            "enforcePrivateTree=true verifies private tree on RestoreAll and removes backup cleanly");

        MockRegistryStore corruptStore = new MockRegistryStore();
        corruptStore.Data["FASTAEnabled"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "False");
        corruptStore.Data["BMW.Rheingold.OnlineMode"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "False");
        string corruptDir = Path.Combine(tempRoot, "corrupt-backup");
        Directory.CreateDirectory(corruptDir);
        string corruptPath = Path.Combine(corruptDir, "registry-optimization-backup.json");
        File.WriteAllText(corruptPath, "{corrupt json", new System.Text.UTF8Encoding(false));
        IstaOptimizer corruptOpt = new IstaOptimizer(corruptStore, corruptPath, delegate { return false; }, false);
        BackupInspection corruptInfo = corruptOpt.InspectBackup();
        Check(corruptInfo.Health == BackupHealth.Corrupt && corruptInfo.RecordCount == 0 && corruptOpt.HasAnyBackup() == 0,
            "InspectBackup reports Corrupt health when backup JSON is malformed");
        bool applyCorruptBlocked = false;
        try { corruptOpt.ApplyGroups(new OptimizationGroupId[] { OptimizationGroupId.EnetProgramming }); }
        catch (OptimizationBackupCorruptException) { applyCorruptBlocked = true; }
        Check(applyCorruptBlocked, "ApplyGroups throws OptimizationBackupCorruptException on malformed backup JSON");
        bool strictRestoreBlocked = false;
        try { corruptOpt.RestoreAll(false); }
        catch (OptimizationBackupCorruptException) { strictRestoreBlocked = true; }
        Check(strictRestoreBlocked && File.Exists(corruptPath), "RestoreAll(false) throws on corrupt backup without deleting file");
        int resetCount = corruptOpt.RestoreAll(true);
        Check(resetCount == IstaOptimizer.Entries.Length && !File.Exists(corruptPath) &&
              corruptStore.Data.Count == 0 && corruptOpt.InspectBackup().Health == BackupHealth.None,
            "RestoreAll(true) resets optimization keys to absent and clears corrupt backup JSON");
    }
}
