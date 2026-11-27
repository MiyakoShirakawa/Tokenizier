using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Bridge.IstaManualAuth
{
    public sealed class VehicleBagItem
    {
        public string FileName { get; set; }
        public InspectedPackageKind Kind { get; set; }
        public int ItemCount { get; set; }
        public CertValidityState CertValidity { get; set; }
        public DateTime NotAfterUtc { get; set; }
        internal DateTime FileWriteUtc { get; set; }
    }

    public sealed class VehicleBagSummary
    {
        public string Vin { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public IList<VehicleBagItem> Items { get; private set; }

        public VehicleBagSummary()
        {
            Vin = String.Empty;
            Items = new List<VehicleBagItem>();
        }

        public bool HasExpiredCert
        {
            get
            {
                for (int i = 0; i < Items.Count; i++) {
                    if (Items[i].CertValidity == CertValidityState.Expired ||
                        Items[i].CertValidity == CertValidityState.Invalid ||
                        Items[i].CertValidity == CertValidityState.NotYetValid) {
                        return true;
                    }
                }
                return false;
            }
        }

        public bool HasExpiringSoonCert
        {
            get
            {
                for (int i = 0; i < Items.Count; i++) {
                    if (Items[i].CertValidity == CertValidityState.ExpiringSoon) return true;
                }
                return false;
            }
        }
    }

    public sealed class VehicleBagImportResult
    {
        public bool Ok { get; set; }
        public string Vin { get; set; }
        public int AddedCount { get; set; }
        public string ErrorCode { get; set; }
        public string[] ErrorArgs { get; set; }
        public VehicleBagSummary Summary { get; set; }

        public VehicleBagImportResult()
        {
            Vin = String.Empty;
            ErrorCode = String.Empty;
            ErrorArgs = new string[0];
        }
    }

    public static class VehicleBagStore
    {
        private const string ManifestName = "bag.json";
        private const int MaxImportEntries = 64;
        private const int MaxPayloadBytes = PackageInspector.MaxPayloadBytes;

        private sealed class StagedEntry
        {
            internal string SafeName;
            internal byte[] Bytes;
            internal InspectedPackageKind Kind;
            internal int ItemCount;
            internal CertValidityState CertValidity;
            internal DateTime NotAfterUtc;
        }

        public static VehicleBagImportResult ImportFiles(string[] filePaths, string expectedVin)
        {
            return ImportFiles(filePaths, expectedVin, DateTime.UtcNow);
        }

        public static VehicleBagImportResult ImportFiles(string[] filePaths, string expectedVin, DateTime utcNow)
        {
            return ImportFilesToRoot(filePaths, expectedVin, utcNow, true);
        }

        internal static bool TrySaveVerifiedReply(string vin, string kind, string rawReply)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin) || String.IsNullOrWhiteSpace(rawReply)) return false;

            string tempDir = Path.Combine(Path.GetTempPath(), "bma-bag-" + Guid.NewGuid().ToString("N"));
            try {
                Directory.CreateDirectory(tempDir);
                List<string> tempFiles = new List<string>();
                string trimmed = rawReply.TrimStart();
                if (trimmed.StartsWith("{\"__bridgeBundle\":", StringComparison.Ordinal)) {
                    JsonObject obj = StrictJson.ParseObject(rawReply);
                    JsonArray filesArr = obj["files"] as JsonArray;
                    if (filesArr != null && filesArr.Count > 0) {
                        for (int i = 0; i < filesArr.Count && i < MaxImportEntries; i++) {
                            JsonObject item = filesArr[i] as JsonObject;
                            if (item == null) continue;
                            string name = item["name"] != null ? SanitizeFileName(item["name"].AsString()) : null;
                            string b64 = item["b64"] != null ? item["b64"].AsString() : null;
                            if (String.IsNullOrEmpty(name) || String.IsNullOrEmpty(b64)) continue;
                            byte[] raw = Convert.FromBase64String(b64);
                            if (raw.Length == 0 || raw.Length > MaxPayloadBytes) continue;
                            string dest = Path.Combine(tempDir, name);
                            File.WriteAllBytes(dest, raw);
                            tempFiles.Add(dest);
                        }
                    } else {
                        string b64 = obj["b64"] != null ? obj["b64"].AsString() : null;
                        string bundleKind = obj["__bridgeBundle"] != null ? obj["__bridgeBundle"].AsString() : String.Empty;
                        string name = obj["name"] != null ? SanitizeFileName(obj["name"].AsString()) : null;
                        if (!String.IsNullOrEmpty(b64)) {
                            byte[] raw = Convert.FromBase64String(b64);
                            if (raw.Length > 0 && raw.Length <= MaxPayloadBytes) {
                                if (String.IsNullOrEmpty(name)) {
                                    name = String.Equals(bundleKind, "kdsjson", StringComparison.Ordinal)
                                        ? "KdsReply_" + cleanVin + "_" + ComputeShortSha256Hex(raw) + ".json"
                                        : "ReplyArchive_" + cleanVin + "_" + ComputeShortSha256Hex(raw) + ".zip";
                                }
                                string dest = Path.Combine(tempDir, name);
                                File.WriteAllBytes(dest, raw);
                                tempFiles.Add(dest);
                            }
                        }
                    }
                } else {
                    string safeKind = SanitizeFileName(String.IsNullOrEmpty(kind) ? "Reply" : kind);
                    if (String.IsNullOrEmpty(safeKind)) safeKind = "Reply";
                    string ext = trimmed.StartsWith("<", StringComparison.Ordinal) ? ".xml" : ".json";
                    byte[] rawBytes = new UTF8Encoding(false).GetBytes(rawReply);
                    string dest = Path.Combine(tempDir, safeKind + "_" + cleanVin + "_" + ComputeShortSha256Hex(rawBytes) + ext);
                    File.WriteAllBytes(dest, rawBytes);
                    tempFiles.Add(dest);
                }
                if (tempFiles.Count == 0) return false;
                bool useShared = WorkbenchStorage.IsAdministrator() ||
                    (!WorkbenchStorage.EnforceAclsInTest && !String.IsNullOrWhiteSpace(WorkbenchStorage.OverrideRootForTest));
                VehicleBagImportResult res = ImportFilesToRoot(tempFiles.ToArray(), cleanVin, DateTime.UtcNow, useShared);
                return res != null && res.Ok;
            }
            catch (Exception) {
                return false;
            }
            finally {
                try {
                    if (Directory.Exists(tempDir)) DeleteDirectoryFilesOnly(tempDir);
                }
                catch (Exception) { }
            }
        }

        private static VehicleBagImportResult ImportFilesToRoot(string[] filePaths, string expectedVin, DateTime utcNow, bool useSharedRoot)
        {
            if (filePaths == null || filePaths.Length == 0) {
                return Fail("ErrPkgEmpty");
            }
            if (filePaths.Length > MaxImportEntries) {
                return Fail("ErrPkgZipTooMany", MaxImportEntries.ToString(CultureInfo.InvariantCulture));
            }

            string cleanExpected = NormalizeVin(expectedVin);
            if (!String.IsNullOrEmpty(expectedVin) && !IsValidVin17(cleanExpected)) {
                return Fail("ErrBagVinInvalid");
            }

            List<StagedEntry> staged = new List<StagedEntry>();
            List<KeyValuePair<string, byte[]>> pendingFscs = new List<KeyValuePair<string, byte[]>>();
            List<KeyValuePair<string, byte[]>> pendingCerts = new List<KeyValuePair<string, byte[]>>();
            string resolvedVin = cleanExpected;
            long totalBytes = 0;

            for (int i = 0; i < filePaths.Length; i++) {
                string rawPath = filePaths[i];
                if (String.IsNullOrWhiteSpace(rawPath)) {
                    return Fail("ErrPkgPathEmpty");
                }
                string fullPath;
                try {
                    fullPath = Path.GetFullPath(rawPath.Trim());
                    if (!File.Exists(fullPath)) return Fail("ErrPkgNotFound", Path.GetFileName(rawPath));
                    WorkbenchStorage.RejectReparseAncestors(fullPath);
                }
                catch (IOException) {
                    return Fail("ErrPkgReparse");
                }
                catch (Exception) {
                    return Fail("ErrPkgPathInvalid");
                }

                byte[] bytes;
                try {
                    FileInfo fi = new FileInfo(fullPath);
                    if (!fi.Exists || fi.Length <= 0) return Fail("ErrPkgEmpty");
                    if (fi.Length > MaxPayloadBytes || totalBytes + fi.Length > MaxPayloadBytes) {
                        return Fail("ErrPkgTooLarge");
                    }
                    bytes = File.ReadAllBytes(fullPath);
                    totalBytes += bytes.Length;
                }
                catch (Exception) {
                    return Fail("ErrPkgReadFail");
                }

                string leaf = SanitizeFileName(Path.GetFileName(fullPath));
                if (String.IsNullOrEmpty(leaf)) return Fail("ErrPkgPathInvalid");

                if (LooksLikeZip(bytes)) {
                    VehicleBagImportResult zipRes = ProcessZipInput(bytes, leaf, cleanExpected, utcNow, ref resolvedVin, staged, pendingFscs, pendingCerts);
                    if (zipRes != null) return zipRes;
                } else {
                    VehicleBagImportResult itemRes = ProcessSinglePayload(bytes, leaf, cleanExpected, utcNow, ref resolvedVin, staged, pendingFscs, pendingCerts);
                    if (itemRes != null) return itemRes;
                }
            }

            if (pendingFscs.Count > 0) {
                VehicleBagImportResult fscRes = VerifyPairedFscs(pendingFscs, pendingCerts, cleanExpected, ref resolvedVin, utcNow, staged);
                if (fscRes != null) return fscRes;
            } else if (pendingCerts.Count > 0) {
                for (int i = 0; i < pendingCerts.Count; i++) {
                    InspectedPackageReport certRep = PackageInspector.InspectBytes(pendingCerts[i].Value, pendingCerts[i].Key, String.Empty, utcNow);
                    if (!certRep.IsValid) return FailFromReport(certRep);
                    AddOrReplaceStaged(staged, BuildStagedEntry(pendingCerts[i].Key, pendingCerts[i].Value, certRep));
                }
            }

            if (staged.Count == 0) {
                return Fail("ErrPkgZipNoFiles");
            }
            if (!IsValidVin17(resolvedVin)) {
                return Fail("ErrBagNeedVin");
            }

            string bagsRoot = useSharedRoot ? WorkbenchStorage.VehicleBagsRoot : WorkbenchStorage.UserVehicleBagsRoot;
            try {
                if (useSharedRoot) {
                    if (WorkbenchStorage.IsAdministrator()) {
                        WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
                    } else if (!WorkbenchStorage.TryEnsureSharedProtectedRoot()) {
                        return Fail("ErrPkgReadFail");
                    }
                } else {
                    WorkbenchStorage.RejectReparseAncestors(bagsRoot);
                    if (!Directory.Exists(bagsRoot)) Directory.CreateDirectory(bagsRoot);
                }
            }
            catch (Exception) {
                return Fail("ErrPkgReadFail");
            }
            string bagDir = Path.Combine(bagsRoot, resolvedVin);
            try {
                WorkbenchStorage.EnsureChildPathSafe(bagsRoot, bagDir);
                if (!Directory.Exists(bagDir)) {
                    Directory.CreateDirectory(bagDir);
                }
            }
            catch (Exception) {
                return Fail("ErrPkgReadFail");
            }

            VehicleBagSummary existing = LoadSummaryInternal(bagDir, resolvedVin);
            Dictionary<string, VehicleBagItem> itemMap = new Dictionary<string, VehicleBagItem>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < existing.Items.Count; i++) {
                string fn = existing.Items[i].FileName;
                if (!String.IsNullOrEmpty(fn) && File.Exists(Path.Combine(bagDir, fn))) {
                    itemMap[fn] = existing.Items[i];
                }
            }

            try {
                Dictionary<string, string> renamedStems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                List<string> writtenNames = new List<string>(staged.Count);
                for (int i = 0; i < staged.Count; i++) {
                    StagedEntry entry = staged[i];
                    string finalName = ResolveBagDestinationName(bagDir, entry, renamedStems);
                    string target = Path.Combine(bagDir, finalName);
                    WorkbenchStorage.WriteProtectedFileAtomic(bagDir, target, entry.Bytes);
                    DateTime writeUtc = File.GetLastWriteTimeUtc(target);
                    writtenNames.Add(finalName);
                    itemMap[finalName] = new VehicleBagItem {
                        FileName = finalName,
                        Kind = entry.Kind,
                        ItemCount = entry.ItemCount,
                        CertValidity = entry.CertValidity,
                        NotAfterUtc = entry.NotAfterUtc,
                        FileWriteUtc = writeUtc
                    };
                }
                if (useSharedRoot && !WorkbenchStorage.EnforceAclsInTest) {
                    RemoveShadowedUserBagEntries(resolvedVin, writtenNames, utcNow);
                }
            }
            catch (Exception) {
                return Fail("ErrPkgReadFail");
            }

            VehicleBagSummary updated = new VehicleBagSummary {
                Vin = resolvedVin,
                UpdatedUtc = utcNow
            };
            List<string> sortedNames = new List<string>(itemMap.Keys);
            sortedNames.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sortedNames.Count; i++) {
                updated.Items.Add(itemMap[sortedNames[i]]);
            }

            try {
                SaveSummaryAtomic(bagDir, updated);
            }
            catch (Exception) {
                return Fail("ErrPkgReadFail");
            }

            return new VehicleBagImportResult {
                Ok = true,
                Vin = resolvedVin,
                AddedCount = staged.Count,
                Summary = updated
            };
        }

        public static IList<VehicleBagSummary> ListBags()
        {
            Dictionary<string, VehicleBagSummary> merged = new Dictionary<string, VehicleBagSummary>(StringComparer.OrdinalIgnoreCase);
            CollectBagsFromRoot(WorkbenchStorage.VehicleBagsRoot, merged);
            if (!WorkbenchStorage.EnforceAclsInTest) {
                CollectBagsFromRoot(WorkbenchStorage.UserVehicleBagsRoot, merged);
            }
            List<VehicleBagSummary> list = new List<VehicleBagSummary>(merged.Values);
            list.Sort(delegate(VehicleBagSummary a, VehicleBagSummary b) {
                int cmp = b.UpdatedUtc.CompareTo(a.UpdatedUtc);
                if (cmp != 0) return cmp;
                return String.Compare(a.Vin, b.Vin, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static void CollectBagsFromRoot(string bagsRoot, Dictionary<string, VehicleBagSummary> merged)
        {
            if (String.IsNullOrEmpty(bagsRoot) || !Directory.Exists(bagsRoot)) return;
            try {
                WorkbenchStorage.RejectReparseAncestors(bagsRoot);
                string[] dirs = Directory.GetDirectories(bagsRoot);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length; i++) {
                    string vin = Path.GetFileName(dirs[i]);
                    if (!IsValidVin17(vin)) continue;
                    if ((File.GetAttributes(dirs[i]) & FileAttributes.ReparsePoint) != 0) continue;
                    VehicleBagSummary summary = LoadSummaryInternal(dirs[i], vin);
                    if (summary.Items.Count == 0) continue;
                    VehicleBagSummary existing;
                    if (!merged.TryGetValue(vin, out existing)) {
                        merged[vin] = summary;
                    } else {
                        MergeSummaryInto(existing, summary);
                    }
                }
            }
            catch (Exception) { }
        }

        private static void MergeSummaryInto(VehicleBagSummary target, VehicleBagSummary incoming)
        {
            if (incoming.UpdatedUtc > target.UpdatedUtc) target.UpdatedUtc = incoming.UpdatedUtc;
            Dictionary<string, int> byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < target.Items.Count; i++) {
                byName[target.Items[i].FileName] = i;
            }
            for (int i = 0; i < incoming.Items.Count; i++) {
                VehicleBagItem item = incoming.Items[i];
                int idx;
                if (byName.TryGetValue(item.FileName, out idx)) {
                    if (item.FileWriteUtc >= target.Items[idx].FileWriteUtc) {
                        target.Items[idx] = item;
                    }
                } else {
                    byName[item.FileName] = target.Items.Count;
                    target.Items.Add(item);
                }
            }
        }

        private static void RemoveShadowedUserBagEntries(string vin, List<string> writtenNames, DateTime utcNow)
        {
            try {
                string userRoot = WorkbenchStorage.UserVehicleBagsRoot;
                if (String.IsNullOrEmpty(userRoot) || !Directory.Exists(userRoot)) return;
                string userBagDir = Path.Combine(userRoot, vin);
                if (!Directory.Exists(userBagDir)) return;
                WorkbenchStorage.EnsureChildPathSafe(userRoot, userBagDir);

                bool removedAny = false;
                for (int i = 0; i < writtenNames.Count; i++) {
                    string shadowed = Path.Combine(userBagDir, writtenNames[i]);
                    if (File.Exists(shadowed)) {
                        if (WorkbenchStorage.DeleteFileSafe(userBagDir, shadowed)) {
                            removedAny = true;
                        }
                    }
                }
                if (!removedAny) return;

                VehicleBagSummary remaining = LoadSummaryInternal(userBagDir, vin);
                if (remaining.Items.Count == 0) {
                    string[] leftFiles = Directory.GetFiles(userBagDir);
                    bool onlyManifest = true;
                    for (int i = 0; i < leftFiles.Length; i++) {
                        if (!String.Equals(Path.GetFileName(leftFiles[i]), ManifestName, StringComparison.OrdinalIgnoreCase)) {
                            onlyManifest = false;
                            break;
                        }
                    }
                    if (onlyManifest && Directory.GetDirectories(userBagDir).Length == 0) {
                        WorkbenchStorage.DeleteDirectoryTreeSafe(userRoot, userBagDir);
                        return;
                    }
                }
                remaining.UpdatedUtc = utcNow;
                SaveSummaryAtomic(userBagDir, remaining);
            }
            catch (Exception) { }
        }

        public static VehicleBagSummary GetBag(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return null;
            VehicleBagSummary combined = null;
            foreach (string bagsRoot in GetReadableRoots()) {
                string bagDir = Path.Combine(bagsRoot, cleanVin);
                if (!Directory.Exists(bagDir)) continue;
                try {
                    WorkbenchStorage.EnsureChildPathSafe(bagsRoot, bagDir);
                    VehicleBagSummary s = LoadSummaryInternal(bagDir, cleanVin);
                    if (s.Items.Count == 0) continue;
                    if (combined == null) combined = s;
                    else MergeSummaryInto(combined, s);
                }
                catch (Exception) { }
            }
            return combined;
        }

        public static string[] ListBagFiles(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return new string[0];
            Dictionary<string, KeyValuePair<string, DateTime>> byName = new Dictionary<string, KeyValuePair<string, DateTime>>(StringComparer.OrdinalIgnoreCase);
            foreach (string bagsRoot in GetReadableRoots()) {
                string bagDir = Path.Combine(bagsRoot, cleanVin);
                if (!Directory.Exists(bagDir)) continue;
                try {
                    WorkbenchStorage.EnsureChildPathSafe(bagsRoot, bagDir);
                    string[] files = Directory.GetFiles(bagDir);
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < files.Length; i++) {
                        string name = Path.GetFileName(files[i]);
                        if (String.Equals(name, ManifestName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.StartsWith(".", StringComparison.Ordinal)) continue;
                        FileInfo fi = new FileInfo(files[i]);
                        if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxPayloadBytes || (fi.Attributes & FileAttributes.ReparsePoint) != 0) {
                            continue;
                        }
                        KeyValuePair<string, DateTime> prev;
                        if (!byName.TryGetValue(name, out prev) || fi.LastWriteTimeUtc >= prev.Value) {
                            byName[name] = new KeyValuePair<string, DateTime>(fi.FullName, fi.LastWriteTimeUtc);
                        }
                    }
                }
                catch (Exception) { }
            }
            List<string> results = new List<string>(byName.Count);
            foreach (KeyValuePair<string, DateTime> kv in byName.Values) {
                results.Add(kv.Key);
            }
            results.Sort(StringComparer.OrdinalIgnoreCase);
            return results.ToArray();
        }

        internal static string[] GetExistingBagDirectories(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return new string[0];
            List<string> dirs = new List<string>();
            foreach (string bagsRoot in GetReadableRoots()) {
                string bagDir = Path.Combine(bagsRoot, cleanVin);
                if (!Directory.Exists(bagDir)) continue;
                try {
                    WorkbenchStorage.EnsureChildPathSafe(bagsRoot, bagDir);
                    dirs.Add(bagDir);
                }
                catch (Exception) { }
            }
            return dirs.ToArray();
        }

        private static IList<string> GetReadableRoots()
        {
            List<string> roots = new List<string>();
            roots.Add(WorkbenchStorage.VehicleBagsRoot);
            if (!WorkbenchStorage.EnforceAclsInTest) {
                roots.Add(WorkbenchStorage.UserVehicleBagsRoot);
            }
            return roots;
        }

        public static bool ClearBag(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return false;
            bool clearedAny = false;
            foreach (string bagsRoot in GetReadableRoots()) {
                string bagDir = Path.Combine(bagsRoot, cleanVin);
                if (!Directory.Exists(bagDir)) continue;
                try {
                    WorkbenchStorage.DeleteDirectoryTreeSafe(bagsRoot, bagDir);
                    clearedAny = true;
                }
                catch (Exception) { }
            }
            return clearedAny;
        }

        public static int ClearAllBags()
        {
            HashSet<string> vins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string bagsRoot in GetReadableRoots()) {
                if (String.IsNullOrEmpty(bagsRoot) || !Directory.Exists(bagsRoot)) continue;
                try {
                    WorkbenchStorage.RejectReparseAncestors(bagsRoot);
                    string[] dirs = Directory.GetDirectories(bagsRoot);
                    for (int i = 0; i < dirs.Length; i++) {
                        string vin = Path.GetFileName(dirs[i]);
                        if (IsValidVin17(vin)) vins.Add(vin);
                    }
                }
                catch (Exception) { }
            }
            int removed = 0;
            foreach (string vin in vins) {
                if (ClearBag(vin)) removed++;
            }
            return removed;
        }

        public static int ExportBagArchive(string vin, string destinationZipPath)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin) || String.IsNullOrWhiteSpace(destinationZipPath)) return 0;
            string[] files = ListBagFiles(cleanVin);
            if (files.Length == 0) return 0;

            string fullDest = Path.GetFullPath(destinationZipPath.Trim());
            WorkbenchStorage.RejectReparseAncestors(fullDest);
            string destDir = Path.GetDirectoryName(fullDest);
            if (!String.IsNullOrEmpty(destDir) && !Directory.Exists(destDir)) {
                Directory.CreateDirectory(destDir);
            }
            string tempZip = Path.Combine(destDir ?? Path.GetPathRoot(fullDest), "." + Path.GetFileName(fullDest) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (FileStream fs = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create, false)) {
                    HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < files.Length; i++) {
                        string entryName = SanitizeFileName(Path.GetFileName(files[i]));
                        if (String.IsNullOrEmpty(entryName)) continue;
                        if (!usedNames.Add(entryName)) {
                            string stem = Path.GetFileNameWithoutExtension(entryName);
                            string ext = Path.GetExtension(entryName);
                            for (int n = 2; n <= 999; n++) {
                                string alt = stem + "_" + n.ToString(CultureInfo.InvariantCulture) + ext;
                                if (usedNames.Add(alt)) {
                                    entryName = alt;
                                    break;
                                }
                            }
                        }
                        byte[] raw = WorkbenchStorage.ReadFileBytesSafe(Path.GetDirectoryName(files[i]), files[i], MaxPayloadBytes);
                        ZipArchiveEntry entry = za.CreateEntry(entryName);
                        using (Stream es = entry.Open()) {
                            es.Write(raw, 0, raw.Length);
                        }
                    }
                }
                WorkbenchStorage.RejectReparseAncestors(fullDest);
                if (File.Exists(fullDest)) {
                    File.Replace(tempZip, fullDest, null, true);
                } else {
                    File.Move(tempZip, fullDest);
                }
                return files.Length;
            }
            finally {
                try {
                    if (File.Exists(tempZip)) File.Delete(tempZip);
                }
                catch (Exception) { }
            }
        }

        private static VehicleBagImportResult ProcessZipInput(
            byte[] zipBytes,
            string zipName,
            string cleanExpected,
            DateTime utcNow,
            ref string resolvedVin,
            List<StagedEntry> staged,
            List<KeyValuePair<string, byte[]>> pendingFscs,
            List<KeyValuePair<string, byte[]>> pendingCerts)
        {
            InspectedPackageReport whole = PackageInspector.InspectBytes(zipBytes, zipName, cleanExpected, utcNow);
            if (whole.IsValid) {
                VehicleBagImportResult vinErr = MergeVin(ref resolvedVin, whole.Vin, cleanExpected);
                if (vinErr != null) return vinErr;
                AddOrReplaceStaged(staged, BuildStagedEntry(zipName, zipBytes, whole));
                return null;
            }

            if (HasFatalArchiveError(whole)) {
                return FailFromReport(whole);
            }

            MemoryStream ms = new MemoryStream(zipBytes, false);
            try {
                using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Read, false)) {
                    if (archive.Entries.Count == 0) return Fail("ErrPkgZipEmpty");
                    if (archive.Entries.Count > MaxImportEntries) {
                        return Fail("ErrPkgZipTooMany", MaxImportEntries.ToString(CultureInfo.InvariantCulture));
                    }

                    bool archiveHasNcd = false;
                    bool archiveHasFscLike = false;
                    bool archiveHasJson = false;
                    for (int i = 0; i < archive.Entries.Count; i++) {
                        string prePath = archive.Entries[i].FullName ?? String.Empty;
                        if (prePath.EndsWith(".ncd", StringComparison.OrdinalIgnoreCase)) archiveHasNcd = true;
                        else if (prePath.EndsWith(".fsc", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".der", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".cer", StringComparison.OrdinalIgnoreCase) ||
                                 prePath.EndsWith(".crt", StringComparison.OrdinalIgnoreCase)) archiveHasFscLike = true;
                        else if (prePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) archiveHasJson = true;
                    }
                    long maxZipTotalBytes = (archiveHasNcd || (archiveHasFscLike && !archiveHasJson))
                        ? (long)PackageInspector.MaxZipTotalNcdFscBytes
                        : (long)MaxPayloadBytes;
                    string maxZipTotalMbArg = ((int)(maxZipTotalBytes / (1024L * 1024L))).ToString(CultureInfo.InvariantCulture);

                    long unpackedTotal = 0;
                    int processedCount = 0;
                    for (int i = 0; i < archive.Entries.Count; i++) {
                        ZipArchiveEntry entry = archive.Entries[i];
                        string entryPath = entry.FullName ?? String.Empty;
                        if (!IsSafeArchivePath(entryPath)) {
                            return Fail("ErrPkgZipEntryPath", Path.GetFileName(entryPath));
                        }
                        if (entryPath.EndsWith("/", StringComparison.Ordinal) || entryPath.EndsWith("\\", StringComparison.Ordinal)) {
                            continue;
                        }
                        if (entry.Length == 0) continue;
                        if (entry.Length < 0 || entry.Length > MaxPayloadBytes) {
                            return Fail("ErrPkgZipEntryTooLarge", Path.GetFileName(entryPath));
                        }
                        if (unpackedTotal + entry.Length > maxZipTotalBytes) {
                            return Fail("ErrPkgZipTotalTooLarge", maxZipTotalMbArg);
                        }

                        long remaining = maxZipTotalBytes - unpackedTotal;
                        byte[] entryData = ReadBoundedArchiveEntry(entry, (int)Math.Min(MaxPayloadBytes, remaining));
                        if (entryData == null) {
                            if (remaining < MaxPayloadBytes) return Fail("ErrPkgZipTotalTooLarge", maxZipTotalMbArg);
                            return Fail("ErrPkgZipEntryTooLarge", Path.GetFileName(entryPath));
                        }
                        unpackedTotal += entryData.Length;
                        if (entryData.Length == 0) continue;

                        string pathVin = ExtractVin17FromArchivePath(entryPath);
                        if (!String.IsNullOrEmpty(pathVin)) {
                            VehicleBagImportResult pathErr = MergeVin(ref resolvedVin, pathVin, cleanExpected);
                            if (pathErr != null) return pathErr;
                        }

                        string entryLeaf = ResolveArchiveEntryLeaf(entryPath, staged, pendingFscs, pendingCerts);
                        if (String.IsNullOrEmpty(entryLeaf)) return Fail("ErrPkgZipEntryPath", entryPath);

                        if (LooksLikeZip(entryData)) {
                            InspectedPackageReport inner = PackageInspector.InspectBytes(entryData, entryLeaf, cleanExpected, utcNow);
                            if (inner.Kind == InspectedPackageKind.IbacActivationCode) return Fail("ErrPkgUnknownFormat");
                            if (!inner.IsValid) return FailFromReport(inner);
                            VehicleBagImportResult innerVinErr = MergeVin(ref resolvedVin, inner.Vin, cleanExpected);
                            if (innerVinErr != null) return innerVinErr;
                            AddOrReplaceStaged(staged, BuildStagedEntry(entryLeaf, entryData, inner));
                            processedCount++;
                        } else {
                            VehicleBagImportResult itemErr = ProcessSinglePayload(entryData, entryLeaf, cleanExpected, utcNow, ref resolvedVin, staged, pendingFscs, pendingCerts);
                            if (itemErr != null) return itemErr;
                            processedCount++;
                        }
                    }

                    if (processedCount == 0) return Fail("ErrPkgZipNoFiles");
                }
            }
            catch (InvalidDataException) {
                return Fail("ErrPkgZipInvalid");
            }
            finally {
                ms.Dispose();
            }

            return null;
        }

        private static VehicleBagImportResult ProcessSinglePayload(
            byte[] bytes,
            string leaf,
            string cleanExpected,
            DateTime utcNow,
            ref string resolvedVin,
            List<StagedEntry> staged,
            List<KeyValuePair<string, byte[]>> pendingFscs,
            List<KeyValuePair<string, byte[]>> pendingCerts)
        {
            string ext = Path.GetExtension(leaf).ToLowerInvariant();
            if (ext == ".fsc") {
                pendingFscs.Add(new KeyValuePair<string, byte[]>(leaf, bytes));
                return null;
            }
            if (ext == ".cer" || ext == ".der" || ext == ".crt") {
                pendingCerts.Add(new KeyValuePair<string, byte[]>(leaf, bytes));
                return null;
            }

            InspectedPackageReport rep = PackageInspector.InspectBytes(bytes, leaf, cleanExpected, utcNow);
            if (rep.Kind == InspectedPackageKind.IbacActivationCode) return Fail("ErrPkgUnknownFormat");
            if (!rep.IsValid) return FailFromReport(rep);
            VehicleBagImportResult vinErr = MergeVin(ref resolvedVin, rep.Vin, cleanExpected);
            if (vinErr != null) return vinErr;

            AddOrReplaceStaged(staged, BuildStagedEntry(leaf, bytes, rep));
            return null;
        }

        private static VehicleBagImportResult VerifyPairedFscs(
            List<KeyValuePair<string, byte[]>> fscs,
            List<KeyValuePair<string, byte[]>> certs,
            string cleanExpected,
            ref string resolvedVin,
            DateTime utcNow,
            List<StagedEntry> staged)
        {
            if (certs.Count == 0) return Fail("ErrPkgFscNeedCert");

            byte[] bundleBytes;
            using (MemoryStream ms = new MemoryStream()) {
                using (ZipArchive za = new ZipArchive(ms, ZipArchiveMode.Create, true)) {
                    for (int i = 0; i < fscs.Count; i++) {
                        ZipArchiveEntry e = za.CreateEntry(fscs[i].Key);
                        using (Stream s = e.Open()) { s.Write(fscs[i].Value, 0, fscs[i].Value.Length); }
                    }
                    for (int i = 0; i < certs.Count; i++) {
                        ZipArchiveEntry e = za.CreateEntry(certs[i].Key);
                        using (Stream s = e.Open()) { s.Write(certs[i].Value, 0, certs[i].Value.Length); }
                    }
                }
                bundleBytes = ms.ToArray();
            }

            InspectedPackageReport check = PackageInspector.InspectBytes(bundleBytes, "fsc.zip", resolvedVin, utcNow);
            if (!check.IsValid) return FailFromReport(check);
            VehicleBagImportResult vinErr = MergeVin(ref resolvedVin, check.Vin, cleanExpected);
            if (vinErr != null) return vinErr;

            for (int i = 0; i < fscs.Count; i++) {
                AddOrReplaceStaged(staged, new StagedEntry {
                    SafeName = fscs[i].Key,
                    Bytes = fscs[i].Value,
                    Kind = InspectedPackageKind.FscSwt,
                    ItemCount = 1,
                    CertValidity = check.CertValidity,
                    NotAfterUtc = FindEarliestExpiry(check)
                });
            }
            for (int i = 0; i < certs.Count; i++) {
                InspectedPackageReport certRep = PackageInspector.InspectBytes(certs[i].Value, certs[i].Key, String.Empty, utcNow);
                AddOrReplaceStaged(staged, BuildStagedEntry(certs[i].Key, certs[i].Value, certRep));
            }
            return null;
        }

        private static VehicleBagImportResult MergeVin(ref string resolvedVin, string candidateVin, string cleanExpected)
        {
            string clean = NormalizeVin(candidateVin);
            if (String.IsNullOrEmpty(clean)) return null;
            if (!String.IsNullOrEmpty(cleanExpected) && !VinMatches(cleanExpected, clean)) {
                return Fail("ErrPkgVinMismatch", cleanExpected, clean);
            }
            if (IsValidVin17(clean)) {
                if (String.IsNullOrEmpty(resolvedVin)) {
                    resolvedVin = clean;
                } else if (!String.Equals(resolvedVin, clean, StringComparison.OrdinalIgnoreCase)) {
                    return Fail("ErrPkgVinConflict", resolvedVin, clean);
                }
            } else if (!String.IsNullOrEmpty(resolvedVin) && !VinMatches(resolvedVin, clean)) {
                return Fail("ErrPkgVinConflict", resolvedVin, clean);
            }
            return null;
        }

        private static bool HasFatalArchiveError(InspectedPackageReport report)
        {
            for (int i = 0; i < report.ErrorItems.Count; i++) {
                string code = report.ErrorItems[i].Code;
                if (code == "ErrPkgZipEmpty" ||
                    code == "ErrPkgZipTooMany" ||
                    code == "ErrPkgZipEntryPath" ||
                    code == "ErrPkgZipEntryTooLarge" ||
                    code == "ErrPkgZipTotalTooLarge" ||
                    code == "ErrPkgZipInvalid" ||
                    code == "ErrPkgZipBadUtf8" ||
                    code == "ErrPkgIsRequest" ||
                    code == "ErrPkgVinMismatch" ||
                    code == "ErrPkgVinConflict" ||
                    code == "ErrPkgCertExpired" ||
                    code == "ErrPkgCertNotYetValid" ||
                    code == "ErrPkgCertInvalid") {
                    return true;
                }
            }
            return false;
        }

        private static StagedEntry BuildStagedEntry(string fileName, byte[] bytes, InspectedPackageReport rep)
        {
            return new StagedEntry {
                SafeName = fileName,
                Bytes = bytes,
                Kind = rep.Kind,
                ItemCount = rep.ItemCount > 0 ? rep.ItemCount : 1,
                CertValidity = rep.CertValidity,
                NotAfterUtc = FindEarliestExpiry(rep)
            };
        }

        private static DateTime FindEarliestExpiry(InspectedPackageReport rep)
        {
            DateTime earliest = DateTime.MaxValue;
            for (int i = 0; i < rep.Certificates.Count; i++) {
                if (rep.Certificates[i].NotAfterUtc < earliest) {
                    earliest = rep.Certificates[i].NotAfterUtc;
                }
            }
            return earliest == DateTime.MaxValue ? DateTime.MinValue : earliest;
        }

        private static void AddOrReplaceStaged(List<StagedEntry> staged, StagedEntry incoming)
        {
            for (int i = 0; i < staged.Count; i++) {
                if (String.Equals(staged[i].SafeName, incoming.SafeName, StringComparison.OrdinalIgnoreCase)) {
                    staged[i] = incoming;
                    return;
                }
            }
            staged.Add(incoming);
        }

        private static VehicleBagSummary LoadSummaryInternal(string bagDir, string vin)
        {
            VehicleBagSummary summary = new VehicleBagSummary { Vin = vin };
            string manifestPath = Path.Combine(bagDir, ManifestName);
            if (!File.Exists(manifestPath)) return summary;
            try {
                byte[] rawBytes = WorkbenchStorage.ReadFileBytesSafe(bagDir, manifestPath, 262144);
                string raw = new UTF8Encoding(false, true).GetString(rawBytes);
                JsonObject obj = StrictJson.ParseObject(raw);
                JsonNode updatedNode = obj["updatedUtc"];
                DateTime parsedUpdated;
                if (updatedNode != null && updatedNode.AsString() != null &&
                    DateTime.TryParse(updatedNode.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out parsedUpdated)) {
                    summary.UpdatedUtc = parsedUpdated;
                }
                JsonArray arr = obj["items"] as JsonArray;
                if (arr != null) {
                    for (int i = 0; i < arr.Count; i++) {
                        JsonObject itemObj = arr[i] as JsonObject;
                        if (itemObj == null) continue;
                        string fn = itemObj["fileName"] != null ? itemObj["fileName"].AsString() : null;
                        string safeFn = SanitizeFileName(fn);
                        string itemPath = String.IsNullOrEmpty(safeFn) ? null : Path.Combine(bagDir, safeFn);
                        if (String.IsNullOrEmpty(itemPath) || !File.Exists(itemPath)) continue;
                        FileInfo itemFi = new FileInfo(itemPath);
                        if (!itemFi.Exists || itemFi.Length <= 0 || itemFi.Length > MaxPayloadBytes || (itemFi.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                        InspectedPackageKind kind = InspectedPackageKind.Unknown;
                        JsonNode kindNode = itemObj["kind"];
                        if (kindNode != null && kindNode.AsString() != null) {
                            try { kind = (InspectedPackageKind)Enum.Parse(typeof(InspectedPackageKind), kindNode.AsString(), true); }
                            catch (Exception) { kind = InspectedPackageKind.Unknown; }
                        }

                        long? countLong = itemObj["itemCount"] != null ? itemObj["itemCount"].AsInt64() : null;
                        int count = countLong.HasValue && countLong.Value > 0 ? (int)countLong.Value : 1;

                        CertValidityState certState = CertValidityState.NotApplicable;
                        JsonNode certNode = itemObj["certValidity"];
                        if (certNode != null && certNode.AsString() != null) {
                            try { certState = (CertValidityState)Enum.Parse(typeof(CertValidityState), certNode.AsString(), true); }
                            catch (Exception) { certState = CertValidityState.NotApplicable; }
                        }

                        DateTime notAfter = DateTime.MinValue;
                        JsonNode expNode = itemObj["notAfterUtc"];
                        DateTime parsedExp;
                        if (expNode != null && expNode.AsString() != null &&
                            DateTime.TryParse(expNode.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out parsedExp)) {
                            notAfter = parsedExp;
                        }

                        summary.Items.Add(new VehicleBagItem {
                            FileName = safeFn,
                            Kind = kind,
                            ItemCount = count,
                            CertValidity = certState,
                            NotAfterUtc = notAfter,
                            FileWriteUtc = itemFi.LastWriteTimeUtc
                        });
                    }
                }
            }
            catch (Exception) { }
            return summary;
        }

        private static void SaveSummaryAtomic(string bagDir, VehicleBagSummary summary)
        {
            JsonObject root = new JsonObject();
            root["schemaVersion"] = JsonValue.FromInt64(1);
            root["vin"] = JsonValue.FromString(summary.Vin);
            root["updatedUtc"] = JsonValue.FromString(summary.UpdatedUtc.ToString("o", CultureInfo.InvariantCulture));
            JsonArray arr = new JsonArray();
            for (int i = 0; i < summary.Items.Count; i++) {
                VehicleBagItem item = summary.Items[i];
                JsonObject obj = new JsonObject();
                obj["fileName"] = JsonValue.FromString(item.FileName);
                obj["kind"] = JsonValue.FromString(item.Kind.ToString());
                obj["itemCount"] = JsonValue.FromInt64(item.ItemCount);
                obj["certValidity"] = JsonValue.FromString(item.CertValidity.ToString());
                obj["notAfterUtc"] = JsonValue.FromString(item.NotAfterUtc == DateTime.MinValue
                    ? String.Empty
                    : item.NotAfterUtc.ToString("o", CultureInfo.InvariantCulture));
                arr.Add(obj);
            }
            root["items"] = arr;
            byte[] bytes = new UTF8Encoding(false).GetBytes(root.ToIndentedString());
            WorkbenchStorage.WriteProtectedFileAtomic(bagDir, Path.Combine(bagDir, ManifestName), bytes);
        }

        private static void DeleteDirectoryFilesOnly(string dir)
        {
            string parent = Path.GetDirectoryName(Path.GetFullPath(dir));
            WorkbenchStorage.DeleteDirectoryTreeSafe(String.IsNullOrEmpty(parent) ? dir : parent, dir);
        }

        private static byte[] ReadBoundedArchiveEntry(ZipArchiveEntry entry, int maxBytes)
        {
            using (Stream s = entry.Open())
            using (MemoryStream ms = new MemoryStream()) {
                byte[] buf = new byte[8192];
                int read;
                while ((read = s.Read(buf, 0, buf.Length)) > 0) {
                    if (ms.Length + read > maxBytes) return null;
                    ms.Write(buf, 0, read);
                }
                return ms.ToArray();
            }
        }

        private static bool IsSafeArchivePath(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return false;
            if (path.StartsWith("/", StringComparison.Ordinal) || path.StartsWith("\\", StringComparison.Ordinal)) return false;
            for (int i = 0; i < path.Length; i++) {
                char c = path[i];
                if (c < 0x20 || c == ':' || c == '<' || c == '>' || c == '"' || c == '|' || c == '?' || c == '*') return false;
            }
            if (path.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        private static string ExtractVin17FromArchivePath(string entryPath)
        {
            string[] segs = entryPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++) {
                string clean = NormalizeVin(segs[i]);
                if (IsValidVin17(clean)) return clean;
            }
            return String.Empty;
        }

        private static string ResolveArchiveEntryLeaf(
            string entryPath,
            List<StagedEntry> staged,
            List<KeyValuePair<string, byte[]>> pendingFscs,
            List<KeyValuePair<string, byte[]>> pendingCerts)
        {
            string trimmed = (entryPath ?? String.Empty).Trim().Replace('\\', '/').Trim('/');
            if (String.IsNullOrEmpty(trimmed)) return String.Empty;
            string leaf = trimmed.IndexOf('/') >= 0
                ? SanitizeFileName(trimmed.Replace('/', '_'))
                : SanitizeFileName(trimmed);
            if (String.IsNullOrEmpty(leaf)) return String.Empty;
            if (!HasArchiveNameCollision(leaf, staged, pendingFscs, pendingCerts)) {
                return leaf;
            }
            string stem = Path.GetFileNameWithoutExtension(leaf);
            string ext = Path.GetExtension(leaf);
            for (int n = 2; n <= 999; n++) {
                string candidate = SanitizeFileName(stem + "_" + n.ToString(CultureInfo.InvariantCulture) + ext);
                if (!String.IsNullOrEmpty(candidate) && !HasArchiveNameCollision(candidate, staged, pendingFscs, pendingCerts)) {
                    return candidate;
                }
            }
            return leaf;
        }

        private static bool HasArchiveNameCollision(
            string name,
            List<StagedEntry> staged,
            List<KeyValuePair<string, byte[]>> pendingFscs,
            List<KeyValuePair<string, byte[]>> pendingCerts)
        {
            for (int i = 0; i < staged.Count; i++) {
                if (String.Equals(staged[i].SafeName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            for (int i = 0; i < pendingFscs.Count; i++) {
                if (String.Equals(pendingFscs[i].Key, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            for (int i = 0; i < pendingCerts.Count; i++) {
                if (String.Equals(pendingCerts[i].Key, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string ResolveBagDestinationName(string bagDir, StagedEntry entry, Dictionary<string, string> renamedStems)
        {
            string safeName = entry.SafeName;
            string stem = Path.GetFileNameWithoutExtension(safeName);
            string ext = Path.GetExtension(safeName);
            bool isStemPaired = String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase) ||
                                String.Equals(ext, ".der", StringComparison.OrdinalIgnoreCase) ||
                                String.Equals(ext, ".cer", StringComparison.OrdinalIgnoreCase) ||
                                String.Equals(ext, ".crt", StringComparison.OrdinalIgnoreCase);

            string mappedStem;
            if (isStemPaired && !String.IsNullOrEmpty(stem) && renamedStems.TryGetValue(stem, out mappedStem)) {
                string pairedName = SanitizeFileName(mappedStem + ext);
                if (!String.IsNullOrEmpty(pairedName)) return pairedName;
            }

            if (String.Equals(ext, ".ncd", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(safeName, "fp.xml", StringComparison.OrdinalIgnoreCase)) {
                return safeName;
            }

            string candidatePath = Path.Combine(bagDir, safeName);
            if (!File.Exists(candidatePath)) {
                return safeName;
            }

            try {
                byte[] existing = WorkbenchStorage.ReadFileBytesSafe(bagDir, candidatePath, MaxPayloadBytes);
                if (AreBytesEqual(existing, entry.Bytes)) {
                    return safeName;
                }
            }
            catch (Exception) { }

            string hashedName = AppendHashToFileName(safeName, entry.Bytes);
            if (!String.IsNullOrEmpty(hashedName)) {
                if (isStemPaired && !String.IsNullOrEmpty(stem)) {
                    renamedStems[stem] = Path.GetFileNameWithoutExtension(hashedName);
                }
                return hashedName;
            }
            return safeName;
        }

        private static bool AreBytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private static string ComputeShortSha256Hex(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) {
                byte[] hash = sha.ComputeHash(bytes ?? new byte[0]);
                StringBuilder sb = new StringBuilder(12);
                for (int i = 0; i < 6 && i < hash.Length; i++) {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        private static string AppendHashToFileName(string fileName, byte[] bytes)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            if (String.IsNullOrEmpty(stem)) stem = "Reply";
            return SanitizeFileName(stem + "_" + ComputeShortSha256Hex(bytes) + ext);
        }

        private static string SanitizeFileName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return String.Empty;
            string leaf = Path.GetFileName(name.Trim());
            if (String.IsNullOrWhiteSpace(leaf) || leaf == "." || leaf == "..") return String.Empty;
            if (String.Equals(leaf, ManifestName, StringComparison.OrdinalIgnoreCase)) return String.Empty;
            if (leaf.StartsWith(".", StringComparison.Ordinal)) return String.Empty;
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

        private static string NormalizeVin(string raw)
        {
            return String.IsNullOrWhiteSpace(raw) ? String.Empty : raw.Trim().ToUpperInvariant();
        }

        internal static bool IsValidVin17(string vin)
        {
            if (String.IsNullOrEmpty(vin) || vin.Length != 17) return false;
            for (int i = 0; i < vin.Length; i++) {
                char c = vin[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                if (!ok) return false;
            }
            return true;
        }

        private static bool VinMatches(string a, string b)
        {
            if (String.IsNullOrEmpty(a) || String.IsNullOrEmpty(b)) return false;
            if (String.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            if (a.Length == 7 && b.Length == 17) return b.EndsWith(a, StringComparison.OrdinalIgnoreCase);
            if (b.Length == 7 && a.Length == 17) return a.EndsWith(b, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private static bool LooksLikeZip(byte[] bytes)
        {
            return bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B &&
                   ((bytes[2] == 0x03 && bytes[3] == 0x04) || (bytes[2] == 0x05 && bytes[3] == 0x06));
        }

        private static VehicleBagImportResult Fail(string code, params string[] args)
        {
            return new VehicleBagImportResult {
                Ok = false,
                ErrorCode = code,
                ErrorArgs = args ?? new string[0]
            };
        }

        private static VehicleBagImportResult FailFromReport(InspectedPackageReport rep)
        {
            if (rep != null && rep.ErrorItems.Count > 0) {
                InspectedNotice first = rep.ErrorItems[0];
                return new VehicleBagImportResult {
                    Ok = false,
                    ErrorCode = first.Code,
                    ErrorArgs = first.Args ?? new string[0]
                };
            }
            return Fail("ErrPkgReadFail");
        }
    }
}
