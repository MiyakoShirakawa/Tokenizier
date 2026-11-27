using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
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
            VerifySyncGroupsSelectiveUncheckAndExpertModeToggle(tempRoot);
            VerifyBenchLowVoltageStandaloneAndLegacyKeyRestore(tempRoot);
            VerifyProcessNamesAndMutexSerialization(tempRoot);
            VerifyShortcutCreatorOwnedDeployAndCleanup(tempRoot);
            Console.WriteLine("Total OptimizerTests checks passed: " + checks);
            return checks;
        }
        finally {
            ShortcutCreator.DesktopOverrideForTest = null;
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

        bool syncBlocked = false;
        try {
            opt.SyncGroups(new OptimizationGroupId[] { OptimizationGroupId.EnetProgramming });
        }
        catch (InvalidOperationException ex) {
            syncBlocked = String.Equals(ex.Message, "ErrIstaRunning", StringComparison.Ordinal);
        }
        Check(syncBlocked && store.Data.Count == 0 && !File.Exists(backupPath),
            "SyncGroups throws ErrIstaRunning and performs zero writes when ISTA is running");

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
        File.WriteAllText(corruptPath, "{corrupt json", new UTF8Encoding(false));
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

    private static void VerifySyncGroupsSelectiveUncheckAndExpertModeToggle(string tempRoot)
    {
        MockRegistryStore store = new MockRegistryStore();
        store.Data["BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "10.5");
        string backupPath = Path.Combine(tempRoot, "sync-uncheck", "backup.json");
        IstaOptimizer opt = new IstaOptimizer(store, backupPath, delegate { return false; }, false);

        Check(!opt.HasPendingSyncChanges(new OptimizationGroupId[0]),
            "HasPendingSyncChanges returns false when nothing is selected and no backup or ExpertMode=True exists");

        OptimizationGroupId[] allSix = new OptimizationGroupId[] {
            OptimizationGroupId.EnetProgramming,
            OptimizationGroupId.OfflineQuickActions,
            OptimizationGroupId.DiagnosticEnhancements,
            OptimizationGroupId.OfflineHygiene,
            OptimizationGroupId.SingleModuleProgramming,
            OptimizationGroupId.BenchLowVoltage
        };
        Check(opt.HasPendingSyncChanges(allSix), "HasPendingSyncChanges detects unselected->all-six pending work");
        int syncedAll = opt.SyncGroups(allSix);
        Check(syncedAll == 52 && store.Data.Count == 52 && opt.InspectBackup().RecordCount == 52,
            "SyncGroups with all 6 groups writes 52 keys and snapshots 52 backup records");
        Check(!opt.HasPendingSyncChanges(allSix), "HasPendingSyncChanges is false immediately after SyncGroups(allSix)");

        OptimizationGroupId[] withoutBench = new OptimizationGroupId[] {
            OptimizationGroupId.EnetProgramming,
            OptimizationGroupId.OfflineQuickActions,
            OptimizationGroupId.DiagnosticEnhancements,
            OptimizationGroupId.OfflineHygiene,
            OptimizationGroupId.SingleModuleProgramming
        };
        Check(opt.HasPendingSyncChanges(withoutBench), "Unchecking BenchLowVoltage flags pending sync changes");
        int syncedNoBench = opt.SyncGroups(withoutBench);
        Check(syncedNoBench == 42 && store.Data.Count == 43 &&
              object.Equals(store.Data["BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb"].Value, "10.5") &&
              !store.Data.ContainsKey("BMW.Rheingold.ISTAGUI.Clamp15MinVoltage") &&
              object.Equals(store.Data["BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibition"].Value, "True") &&
              opt.InspectBackup().RecordCount == 42,
            "Unchecking BenchLowVoltage restores its 10 keys and shrinks backup to 42 records while keeping ENET active");

        int syncedNone = opt.SyncGroups(new OptimizationGroupId[0]);
        Check(syncedNone == 42 && store.Data.Count == 1 &&
              object.Equals(store.Data["BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb"].Value, "10.5") &&
              !File.Exists(backupPath),
            "Unchecking all remaining groups restores store to factory state and deletes empty backup file");

        MockRegistryStore factoryExpertStore = new MockRegistryStore();
        factoryExpertStore.Data["BMW.Rheingold.Programming.ExpertMode"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "True");
        string factoryBackup = Path.Combine(tempRoot, "factory-expert", "backup.json");
        IstaOptimizer factoryOpt = new IstaOptimizer(factoryExpertStore, factoryBackup, delegate { return false; }, false);

        Check(!factoryOpt.HasPendingSyncChanges(new OptimizationGroupId[] { OptimizationGroupId.SingleModuleProgramming }),
            "Pre-existing ExpertMode=True reports no pending sync when SingleModuleProgramming stays checked");
        Check(factoryOpt.HasPendingSyncChanges(new OptimizationGroupId[0]),
            "Unchecking SingleModuleProgramming on pre-existing ExpertMode=True flags pending sync change");

        int disabledExpert = factoryOpt.SyncGroups(new OptimizationGroupId[0]);
        Check(disabledExpert == 1 &&
              object.Equals(factoryExpertStore.Data["BMW.Rheingold.Programming.ExpertMode"].Value, "False") &&
              File.Exists(factoryBackup) &&
              factoryOpt.InspectBackup().RecordCount == 1,
            "Unchecking SingleModuleProgramming snapshots original True into backup and writes False");
        Check(!factoryOpt.HasPendingSyncChanges(new OptimizationGroupId[0]),
            "Subsequent check with SingleModuleProgramming still unchecked reports zero pending changes");

        factoryOpt.SyncGroups(new OptimizationGroupId[] { OptimizationGroupId.DiagnosticEnhancements });
        Check(object.Equals(factoryExpertStore.Data["BMW.Rheingold.Programming.ExpertMode"].Value, "False") &&
              factoryOpt.InspectBackup().RecordCount == 5,
            "Applying another group while SingleModuleProgramming remains unchecked preserves ExpertMode=False and backup=True");

        factoryOpt.SyncGroups(new OptimizationGroupId[] { OptimizationGroupId.SingleModuleProgramming });
        Check(object.Equals(factoryExpertStore.Data["BMW.Rheingold.Programming.ExpertMode"].Value, "True") &&
              factoryExpertStore.Data.Count == 1 &&
              !File.Exists(factoryBackup),
            "Re-checking SingleModuleProgramming restores factory ExpertMode=True and removes empty backup file");

        factoryOpt.SyncGroups(new OptimizationGroupId[0]);
        Check(object.Equals(factoryExpertStore.Data["BMW.Rheingold.Programming.ExpertMode"].Value, "False") && File.Exists(factoryBackup),
            "Second uncheck again switches ExpertMode to False");
        int fullFactoryRestore = factoryOpt.RestoreAll();
        Check(fullFactoryRestore == 1 &&
              object.Equals(factoryExpertStore.Data["BMW.Rheingold.Programming.ExpertMode"].Value, "True") &&
              !File.Exists(factoryBackup),
            "RestoreAll restores pre-existing factory ExpertMode=True losslessly");
    }

    private static void VerifyBenchLowVoltageStandaloneAndLegacyKeyRestore(string tempRoot)
    {
        MockRegistryStore benchStore = new MockRegistryStore();
        string benchBackup = Path.Combine(tempRoot, "bench-only", "backup.json");
        IstaOptimizer benchOpt = new IstaOptimizer(benchStore, benchBackup, delegate { return false; }, false);

        int benchSynced = benchOpt.SyncGroups(new OptimizationGroupId[] { OptimizationGroupId.BenchLowVoltage });
        Check(benchSynced == 12 && benchStore.Data.Count == 12 &&
              object.Equals(benchStore.Data["BMW.Rheingold.ISTAGUI.Clamp15MinVoltage"].Value, "0.0") &&
              object.Equals(benchStore.Data["BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibition"].Value, "True") &&
              object.Equals(benchStore.Data["BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus"].Value, "True"),
            "Standalone BenchLowVoltage co-applies CircumventProgramingProhibition* so bench programming succeeds without ENET group");
        Check(!benchOpt.HasPendingSyncChanges(new OptimizationGroupId[] { OptimizationGroupId.BenchLowVoltage }),
            "HasPendingSyncChanges is false after standalone BenchLowVoltage sync");
        benchOpt.SyncGroups(new OptimizationGroupId[0]);
        Check(benchStore.Data.Count == 0 && !File.Exists(benchBackup),
            "Unchecking standalone BenchLowVoltage reverts all 12 keys including co-applied Circumvent* keys");

        int benchApplied = benchOpt.ApplyGroups(new OptimizationGroupId[] { OptimizationGroupId.BenchLowVoltage });
        Check(benchApplied == 12 && benchStore.Data.Count == 12,
            "ApplyGroups with standalone BenchLowVoltage writes all 12 required keys");
        Check(benchOpt.RestoreAll() == 12 && benchStore.Data.Count == 0 && !File.Exists(benchBackup),
            "RestoreAll reverts standalone BenchLowVoltage 12 keys cleanly");

        string legacyBackup = Path.Combine(tempRoot, "legacy-keys", "backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyBackup));
        File.WriteAllText(
            legacyBackup,
            "{\"version\":1,\"records\":[" +
            "{\"keyName\":\"BMW.Rheingold.ISTAGUI.enableENETprogramming\",\"existed\":false,\"valueKind\":\"Unknown\",\"value\":null}," +
            "{\"keyName\":\"BMW.Rheingold.Printing.Type\",\"existed\":true,\"valueKind\":\"String\",\"value\":\"PDF\"}," +
            "{\"keyName\":\"FASTATransferMode\",\"existed\":false,\"valueKind\":\"Unknown\",\"value\":null}," +
            "{\"keyName\":\"RogueArbitraryKey\",\"existed\":false,\"valueKind\":\"Unknown\",\"value\":null}]}",
            new UTF8Encoding(false));
        MockRegistryStore legacyStore = new MockRegistryStore();
        legacyStore.Data["BMW.Rheingold.ISTAGUI.enableENETprogramming"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "True");
        legacyStore.Data["BMW.Rheingold.Printing.Type"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "DIALOG");
        legacyStore.Data["FASTATransferMode"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "None");
        legacyStore.Data["RogueArbitraryKey"] = RegistryValueSnapshot.Present(RegistryValueKind.String, "KeepMe");
        IstaOptimizer legacyOpt = new IstaOptimizer(legacyStore, legacyBackup, delegate { return false; }, false);
        int legacyRestored = legacyOpt.RestoreAll();
        Check(legacyRestored == 3 &&
              !legacyStore.Data.ContainsKey("BMW.Rheingold.ISTAGUI.enableENETprogramming") &&
              !legacyStore.Data.ContainsKey("FASTATransferMode") &&
              object.Equals(legacyStore.Data["BMW.Rheingold.Printing.Type"].Value, "PDF") &&
              object.Equals(legacyStore.Data["RogueArbitraryKey"].Value, "KeepMe"),
            "RestoreAll restores historical LegacyRestoreKeys while still rejecting unapproved arbitrary keys");
    }

    private static void VerifyProcessNamesAndMutexSerialization(string tempRoot)
    {
        Check(IstaOptimizer.IsGuardedIstaProcessName("ISTAGUI") &&
              IstaOptimizer.IsGuardedIstaProcessName("IstaOperation") &&
              IstaOptimizer.IsGuardedIstaProcessName("ISTAResizeHost") &&
              IstaOptimizer.IsGuardedIstaProcessName("IstaServicesHost") &&
              !IstaOptimizer.IsGuardedIstaProcessName("explorer"),
            "Default ISTA process guard covers ISTAGUI, IstaOperation, ISTAResizeHost, and IstaServicesHost");

        MockRegistryStore store = new MockRegistryStore();
        string backupPath = Path.Combine(tempRoot, "mutex-test", "backup.json");
        IstaOptimizer opt = new IstaOptimizer(store, backupPath, delegate { return false; }, false);

        ManualResetEvent acquiredEvt = new ManualResetEvent(false);
        Exception threadErr = null;
        Thread holder = new Thread(delegate() {
            try {
                using (Mutex m = new Mutex(false, IstaOptimizer.OptimizerMutexName)) {
                    m.WaitOne();
                    try {
                        acquiredEvt.Set();
                        Thread.Sleep(150);
                    }
                    finally {
                        m.ReleaseMutex();
                    }
                }
            }
            catch (Exception ex) {
                threadErr = ex;
                acquiredEvt.Set();
            }
        });
        holder.IsBackground = true;
        holder.Start();
        acquiredEvt.WaitOne(5000);
        int countAfterWait = opt.SyncGroups(new OptimizationGroupId[] { OptimizationGroupId.EnetProgramming });
        holder.Join(5000);
        acquiredEvt.Dispose();
        Check(threadErr == null && countAfterWait == 2 && store.Data.Count == 2,
            "SyncGroups serializes cleanly behind Global\\BridgeMobility.IstaOptimizer mutex");
    }

    private static void VerifyShortcutCreatorOwnedDeployAndCleanup(string tempRoot)
    {
        string fakeIsta = Path.Combine(tempRoot, "fake-ista");
        string fakeDesktop = Path.Combine(tempRoot, "fake-desktop");
        string sourceDir = Path.Combine(tempRoot, "source-bin");
        Directory.CreateDirectory(Path.Combine(fakeIsta, @"TesterGUI\bin\Release"));
        Directory.CreateDirectory(fakeDesktop);
        Directory.CreateDirectory(sourceDir);

        string sourceExe = Path.Combine(sourceDir, "ISTA离线工作台.exe");
        File.WriteAllText(sourceExe, "workbench-binary-payload", new UTF8Encoding(false));
        string staleOldExe = Path.Combine(fakeIsta, "SFA安全认证补丁.exe");
        File.WriteAllText(staleOldExe, "old-binary", new UTF8Encoding(false));

        ShortcutCreator.DesktopOverrideForTest = fakeDesktop;
        Check(!ShortcutCreator.HasOwnedArtifacts(fakeIsta) && !ShortcutCreator.HasWorkbenchShortcut(fakeIsta),
            "Clean ISTA root reports zero owned artifacts and no workbench shortcut");

        bool created = ShortcutCreator.TryCreateOwnedWorkbenchShortcut(fakeIsta, sourceExe, "ISTA 离线工作台");
        string deployedExe = Path.Combine(fakeIsta, "ISTA离线工作台.exe");
        string lnkPath = Path.Combine(fakeDesktop, "ISTA 离线工作台.lnk");
        string deployJson = Path.Combine(fakeIsta, @"_manual-auth-backup\workbench-deploy.json");
        Check(created && File.Exists(deployedExe) && !File.Exists(staleOldExe) && File.Exists(lnkPath) && File.Exists(deployJson),
            "TryCreateOwnedWorkbenchShortcut deploys binary, deletes stale old binary, creates .lnk, and writes workbench-deploy.json");
        Check(ShortcutCreator.HasOwnedArtifacts(fakeIsta) && ShortcutCreator.HasWorkbenchShortcut(fakeIsta),
            "HasOwnedArtifacts and HasWorkbenchShortcut return true after owned deployment");

        using (PathGuard pg = new PathGuard()) {
            pg.VerifyPrivateTree(Path.Combine(fakeIsta, "_manual-auth-backup"));
        }
        Check(true, "_manual-auth-backup created by ShortcutCreator satisfies PathGuard.VerifyPrivateTree");

        File.Delete(deployedExe);
        Check(!ShortcutCreator.HasWorkbenchShortcut(fakeIsta),
            "HasWorkbenchShortcut returns false when .lnk target binary is missing so 1-click shortcut repair activates");
        File.WriteAllText(deployedExe, "workbench-binary-payload", new UTF8Encoding(false));
        Check(ShortcutCreator.HasWorkbenchShortcut(fakeIsta),
            "HasWorkbenchShortcut returns true again once target binary exists");

        ShortcutCreator.CleanupOwnedArtifacts(fakeIsta);
        Check(!File.Exists(deployedExe) && !File.Exists(lnkPath) && !File.Exists(deployJson) &&
              !ShortcutCreator.HasOwnedArtifacts(fakeIsta) && !ShortcutCreator.HasWorkbenchShortcut(fakeIsta),
            "CleanupOwnedArtifacts deletes owned .lnk, deployed binary, and workbench-deploy.json cleanly");

        File.WriteAllText(deployJson, "{corrupt", new UTF8Encoding(false));
        Check(ShortcutCreator.HasOwnedArtifacts(fakeIsta),
            "HasOwnedArtifacts returns true when workbench-deploy.json is corrupt so cleanup stays enabled");
        ShortcutCreator.CleanupOwnedArtifacts(fakeIsta);
        Check(!File.Exists(deployJson) && !ShortcutCreator.HasOwnedArtifacts(fakeIsta),
            "CleanupOwnedArtifacts deletes corrupt workbench-deploy.json cleanly");

        string istaForWatch = Path.Combine(tempRoot, "ista-watch-reject");
        Directory.CreateDirectory(Path.Combine(istaForWatch, @"TesterGUI\bin\Release"));
        File.WriteAllText(Path.Combine(istaForWatch, @"TesterGUI\bin\Release\ISTAGUI.exe"), "gui");
        string istaWatchErr;
        Check(!InstallerSettings.ValidateWatchDirectory(istaForWatch, true, out istaWatchErr) && istaWatchErr == "ErrWatchDirIsta",
            "InstallerSettings.ValidateWatchDirectory returns ErrWatchDirIsta for ISTA directory");

        string settingsRoot = Path.Combine(tempRoot, "installer-settings-sync");
        string validWatchDir = Path.Combine(tempRoot, "sync-watch-folder");
        Directory.CreateDirectory(validWatchDir);
        string prevOverride = Bridge.IstaManualAuth.WorkbenchStorage.OverrideRootForTest;
        bool prevEnforce = Bridge.IstaManualAuth.WorkbenchStorage.EnforceAclsInTest;
        bool? prevForceAdmin = Bridge.IstaManualAuth.WorkbenchStorage.ForceAdminForTest;
        try {
            Bridge.IstaManualAuth.WorkbenchStorage.OverrideRootForTest = settingsRoot;
            Bridge.IstaManualAuth.WorkbenchStorage.EnforceAclsInTest = false;
            Bridge.IstaManualAuth.WorkbenchStorage.ForceAdminForTest = true;
            InstallerSettings.SaveFields("zh-CN", @"E:\ISTA");
            Bridge.IstaManualAuth.WorkbenchStorage.ForceAdminForTest = false;
            string userPath = Bridge.IstaManualAuth.WorkbenchStorage.UserSettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(userPath));
            File.WriteAllText(
                userPath,
                "{\"language\":\"en-US\",\"watchEnabled\":true,\"watchDirectory\":\"" + validWatchDir.Replace("\\", "\\\\") + "\",\"autoExportToWatch\":true,\"timeoutSeconds\":900,\"lastIstaPath\":\"C:\\\\Untrusted\"}",
                new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(userPath, DateTime.UtcNow.AddSeconds(5));

            Bridge.IstaManualAuth.WorkbenchStorage.ForceAdminForTest = true;
            InstallerSettings mergedLoad = InstallerSettings.Load();
            Check(mergedLoad.Language == "en-US" && mergedLoad.WatchEnabled &&
                  String.Equals(mergedLoad.WatchDirectory, validWatchDir, StringComparison.OrdinalIgnoreCase) &&
                  mergedLoad.AutoExportToWatch && mergedLoad.TimeoutSeconds == 900 &&
                  mergedLoad.LastIstaPath == @"E:\ISTA",
                "InstallerSettings.Load overlays validated user watch/language settings while protecting LastIstaPath");

            InstallerSettings.SaveFields("ja-JP", null);
            InstallerSettings afterAdminSave = InstallerSettings.Load();
            Check(afterAdminSave.Language == "ja-JP" && afterAdminSave.WatchEnabled &&
                  String.Equals(afterAdminSave.WatchDirectory, validWatchDir, StringComparison.OrdinalIgnoreCase) &&
                  afterAdminSave.LastIstaPath == @"E:\ISTA" &&
                  !File.Exists(userPath),
                "Admin InstallerSettings.SaveFields preserves user watch folder into shared settings and deletes stale user overlay");
        }
        finally {
            Bridge.IstaManualAuth.WorkbenchStorage.ForceAdminForTest = prevForceAdmin;
            Bridge.IstaManualAuth.WorkbenchStorage.EnforceAclsInTest = prevEnforce;
            Bridge.IstaManualAuth.WorkbenchStorage.OverrideRootForTest = prevOverride;
        }

        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType != null) {
            object shell = Activator.CreateInstance(shellType);
            try {
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                try {
                    string cmdExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
                    sc.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { cmdExe });
                    sc.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                }
                finally {
                    if (System.Runtime.InteropServices.Marshal.IsComObject(sc)) System.Runtime.InteropServices.Marshal.ReleaseComObject(sc);
                }
            }
            finally {
                if (System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
            Check(!ShortcutCreator.HasWorkbenchShortcut(fakeIsta),
                "HasWorkbenchShortcut returns false when desktop .lnk targets an unrelated executable");
            bool overwriteAttempt = ShortcutCreator.TryCreateOwnedWorkbenchShortcut(fakeIsta, sourceExe, "ISTA 离线工作台");
            Check(!overwriteAttempt && File.Exists(lnkPath),
                "TryCreateOwnedWorkbenchShortcut refuses to overwrite unrelated user shortcut");
            ShortcutCreator.CleanupOwnedArtifacts(fakeIsta);
            Check(File.Exists(lnkPath),
                "CleanupOwnedArtifacts preserves unrelated user shortcut on desktop");
        }
    }
}
