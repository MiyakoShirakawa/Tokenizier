using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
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

            try {
                if (WorkbenchStorage.IsAdministrator()) {
                    WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
                } else if (!WorkbenchStorage.TryEnsureSharedProtectedRoot()) {
                    return Fail("ErrPkgReadFail");
                }
            }
            catch (Exception) {
                return Fail("ErrPkgReadFail");
            }
            string bagDir = Path.Combine(WorkbenchStorage.VehicleBagsRoot, resolvedVin);
            try {
                WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.VehicleBagsRoot, bagDir);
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
                for (int i = 0; i < staged.Count; i++) {
                    StagedEntry entry = staged[i];
                    string target = Path.Combine(bagDir, entry.SafeName);
                    WorkbenchStorage.WriteProtectedFileAtomic(bagDir, target, entry.Bytes);
                    itemMap[entry.SafeName] = new VehicleBagItem {
                        FileName = entry.SafeName,
                        Kind = entry.Kind,
                        ItemCount = entry.ItemCount,
                        CertValidity = entry.CertValidity,
                        NotAfterUtc = entry.NotAfterUtc
                    };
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
            List<VehicleBagSummary> list = new List<VehicleBagSummary>();
            string bagsRoot = WorkbenchStorage.VehicleBagsRoot;
            if (!Directory.Exists(bagsRoot)) return list;
            try {
                WorkbenchStorage.RejectReparseAncestors(bagsRoot);
                string[] dirs = Directory.GetDirectories(bagsRoot);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length; i++) {
                    string vin = Path.GetFileName(dirs[i]);
                    if (!IsValidVin17(vin)) continue;
                    if ((File.GetAttributes(dirs[i]) & FileAttributes.ReparsePoint) != 0) continue;
                    VehicleBagSummary summary = LoadSummaryInternal(dirs[i], vin);
                    if (summary.Items.Count > 0) {
                        list.Add(summary);
                    }
                }
            }
            catch (Exception) { }
            return list;
        }

        public static VehicleBagSummary GetBag(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return null;
            string bagDir = Path.Combine(WorkbenchStorage.VehicleBagsRoot, cleanVin);
            if (!Directory.Exists(bagDir)) return null;
            try {
                WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.VehicleBagsRoot, bagDir);
                VehicleBagSummary s = LoadSummaryInternal(bagDir, cleanVin);
                return s.Items.Count > 0 ? s : null;
            }
            catch (Exception) {
                return null;
            }
        }

        public static string[] ListBagFiles(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return new string[0];
            string bagDir = Path.Combine(WorkbenchStorage.VehicleBagsRoot, cleanVin);
            if (!Directory.Exists(bagDir)) return new string[0];
            List<string> results = new List<string>();
            try {
                WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.VehicleBagsRoot, bagDir);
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
                    results.Add(fi.FullName);
                }
            }
            catch (Exception) {
                return new string[0];
            }
            return results.ToArray();
        }

        public static bool ClearBag(string vin)
        {
            string cleanVin = NormalizeVin(vin);
            if (!IsValidVin17(cleanVin)) return false;
            string bagDir = Path.Combine(WorkbenchStorage.VehicleBagsRoot, cleanVin);
            if (!Directory.Exists(bagDir)) return false;
            try {
                WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.VehicleBagsRoot, bagDir);
                DeleteDirectoryFilesOnly(bagDir);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        public static int ClearAllBags()
        {
            string bagsRoot = WorkbenchStorage.VehicleBagsRoot;
            if (!Directory.Exists(bagsRoot)) return 0;
            int removed = 0;
            try {
                WorkbenchStorage.RejectReparseAncestors(bagsRoot);
                string[] dirs = Directory.GetDirectories(bagsRoot);
                for (int i = 0; i < dirs.Length; i++) {
                    string vin = Path.GetFileName(dirs[i]);
                    if (ClearBag(vin)) removed++;
                }
            }
            catch (Exception) { }
            return removed;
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
                WorkbenchStorage.EnsureChildPathSafe(bagDir, manifestPath);
                string raw = File.ReadAllText(manifestPath, new UTF8Encoding(false, true));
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
                        if (String.IsNullOrEmpty(safeFn) || !File.Exists(Path.Combine(bagDir, safeFn))) continue;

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
                            NotAfterUtc = notAfter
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
            string[] files = Directory.GetFiles(dir);
            for (int i = 0; i < files.Length; i++) {
                WorkbenchStorage.EnsureChildPathSafe(dir, files[i]);
                File.Delete(files[i]);
            }
            string[] subs = Directory.GetDirectories(dir);
            for (int i = 0; i < subs.Length; i++) {
                WorkbenchStorage.EnsureChildPathSafe(dir, subs[i]);
                DeleteDirectoryFilesOnly(subs[i]);
            }
            Directory.Delete(dir, false);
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
