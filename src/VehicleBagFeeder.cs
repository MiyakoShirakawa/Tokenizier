using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Bridge.IstaManualAuth
{
    internal static class VehicleBagFeeder
    {
        private const int MaxSessionHistory = 512;
        private static readonly object SessionGate = new object();
        private static readonly HashSet<string> FedSessionEntries = new HashSet<string>(StringComparer.Ordinal);

        internal static void ResetSessionHistory()
        {
            lock (SessionGate) {
                FedSessionEntries.Clear();
            }
        }

        internal static bool TryAutoFeed(
            AuthRequest request,
            Func<string, PreparedReply> prepare,
            out string matchedRawPayload,
            out PreparedReply matchedReply)
        {
            matchedRawPayload = null;
            matchedReply = null;
            if (request == null || prepare == null) return false;
            if (!VehicleBagStore.IsValidVin17(request.Vin)) return false;

            string[] bagFiles = VehicleBagStore.ListBagFiles(request.Vin);
            if (bagFiles == null || bagFiles.Length == 0) return false;

            string[] orderedBagFiles = OrderNewestFirst(bagFiles);
            string scopeKey = BuildRequestScopeKey(request);

            List<string[]> batches = BuildBatches(orderedBagFiles, request);
            for (int b = 0; b < batches.Count; b++) {
                string[] batch = batches[b];
                string[] candidates;
                try {
                    candidates = ReplyFileLoader.LoadCandidatesForKind(batch, request.Kind);
                }
                catch (Exception) {
                    continue;
                }
                if (candidates == null || candidates.Length == 0) continue;

                for (int c = 0; c < candidates.Length; c++) {
                    string candidate = candidates[c];
                    if (String.IsNullOrWhiteSpace(candidate)) continue;
                    string candidateHash;
                    try {
                        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidate);
                        candidateHash = AuthRequest.Hash(candidateBytes);
                        if (!String.IsNullOrEmpty(request.RequestSha256) &&
                            candidateHash == request.RequestSha256) {
                            continue;
                        }
                    }
                    catch (Exception) {
                        continue;
                    }

                    string sessionEntryKey = scopeKey + "|" + candidateHash;
                    lock (SessionGate) {
                        if (FedSessionEntries.Contains(sessionEntryKey)) {
                            continue;
                        }
                    }

                    PreparedReply candidateReply = null;
                    try {
                        candidateReply = prepare(candidate);
                        if (candidateReply != null) {
                            lock (SessionGate) {
                                if (FedSessionEntries.Count >= MaxSessionHistory) {
                                    FedSessionEntries.Clear();
                                }
                                FedSessionEntries.Add(sessionEntryKey);
                            }
                            matchedRawPayload = candidate;
                            matchedReply = candidateReply;
                            return true;
                        }
                    }
                    catch (Exception) {
                        if (candidateReply != null && candidateReply.TokenBytes != null) {
                            Array.Clear(candidateReply.TokenBytes, 0, candidateReply.TokenBytes.Length);
                        }
                    }
                }
            }

            return false;
        }

        private static string BuildRequestScopeKey(AuthRequest request)
        {
            string vin = (request.Vin ?? String.Empty).Trim().ToUpperInvariant();
            string kind = request.Kind ?? String.Empty;
            string targets = String.Empty;
            try {
                RequestSummary summary = RequestSummaryHelper.Summarize(request);
                if (summary != null && !String.IsNullOrEmpty(summary.TargetsSummary)) {
                    targets = summary.TargetsSummary;
                }
            }
            catch (Exception) { }
            return vin + "|" + kind + "|" + targets;
        }

        private static string[] OrderNewestFirst(string[] bagFiles)
        {
            List<KeyValuePair<string, DateTime>> entries = new List<KeyValuePair<string, DateTime>>(bagFiles.Length);
            for (int i = 0; i < bagFiles.Length; i++) {
                DateTime writeUtc = DateTime.MinValue;
                try {
                    FileInfo fi = new FileInfo(bagFiles[i]);
                    if (fi.Exists) writeUtc = fi.LastWriteTimeUtc;
                }
                catch (Exception) { }
                entries.Add(new KeyValuePair<string, DateTime>(bagFiles[i], writeUtc));
            }
            entries.Sort(delegate(KeyValuePair<string, DateTime> a, KeyValuePair<string, DateTime> b) {
                int cmp = b.Value.CompareTo(a.Value);
                if (cmp != 0) return cmp;
                return String.Compare(Path.GetFileName(a.Key), Path.GetFileName(b.Key), StringComparison.OrdinalIgnoreCase);
            });
            string[] ordered = new string[entries.Count];
            for (int i = 0; i < entries.Count; i++) {
                ordered[i] = entries[i].Key;
            }
            return ordered;
        }

        private static List<string[]> BuildBatches(string[] bagFiles, AuthRequest request)
        {
            string kind = request.Kind;
            List<string[]> batches = new List<string[]>();
            if (kind == "FscActivate" || kind == "HddDownloadFsc") {
                List<string> fscs = new List<string>();
                List<string> certs = new List<string>();
                for (int i = 0; i < bagFiles.Length; i++) {
                    string ext = Path.GetExtension(bagFiles[i]).ToLowerInvariant();
                    if (ext == ".xml" || ext == ".zip") {
                        batches.Add(new[] { bagFiles[i] });
                    } else if (ext == ".fsc") {
                        fscs.Add(bagFiles[i]);
                    } else if (ext == ".der" || ext == ".cer" || ext == ".crt") {
                        certs.Add(bagFiles[i]);
                    }
                }
                if (fscs.Count > 0) {
                    List<string> fscGroup = new List<string>(fscs);
                    fscGroup.AddRange(certs);
                    batches.Add(fscGroup.ToArray());
                }
                return batches;
            }

            if (kind == "KdsOffline") {
                Dictionary<int, KeyValuePair<string, DateTime>> kdsById = new Dictionary<int, KeyValuePair<string, DateTime>>();
                for (int i = 0; i < bagFiles.Length; i++) {
                    string ext = Path.GetExtension(bagFiles[i]).ToLowerInvariant();
                    if (ext == ".zip") {
                        batches.Add(new[] { bagFiles[i] });
                    } else if (ext == ".json") {
                        try {
                            FileInfo fi = new FileInfo(bagFiles[i]);
                            if (!fi.Exists || fi.Length <= 0 || fi.Length > PackageInspector.MaxPayloadBytes) continue;
                            byte[] rawBytes = File.ReadAllBytes(fi.FullName);
                            if (!String.IsNullOrEmpty(request.RequestSha256) &&
                                AuthRequest.Hash(rawBytes) == request.RequestSha256) {
                                continue;
                            }
                            string entryName;
                            int kdsId;
                            byte[] validatedBytes;
                            if (!ReplyAdapter.TryValidateKdsJsonEntry(request, rawBytes, fi.Name, out entryName, out kdsId, out validatedBytes)) {
                                continue;
                            }
                            KeyValuePair<string, DateTime> prev;
                            if (!kdsById.TryGetValue(kdsId, out prev) || fi.LastWriteTimeUtc > prev.Value) {
                                kdsById[kdsId] = new KeyValuePair<string, DateTime>(fi.FullName, fi.LastWriteTimeUtc);
                            }
                        }
                        catch (Exception) { }
                    }
                }
                if (kdsById.Count > 0) {
                    List<string> jsons = new List<string>(kdsById.Count);
                    foreach (KeyValuePair<string, DateTime> entry in kdsById.Values) {
                        jsons.Add(entry.Key);
                    }
                    jsons.Sort(StringComparer.OrdinalIgnoreCase);
                    batches.Add(jsons.ToArray());
                }
                return batches;
            }

            if (kind == "VehicleOrder") {
                for (int i = 0; i < bagFiles.Length; i++) {
                    string ext = Path.GetExtension(bagFiles[i]).ToLowerInvariant();
                    if (ext == ".xml" || ext == ".json") {
                        batches.Add(new[] { bagFiles[i] });
                    }
                }
                return batches;
            }

            if (kind == "BlankGatewayRescue") {
                for (int i = 0; i < bagFiles.Length; i++) {
                    string ext = Path.GetExtension(bagFiles[i]).ToLowerInvariant();
                    if (ext == ".json") {
                        batches.Add(new[] { bagFiles[i] });
                    }
                }
                return batches;
            }

            for (int i = 0; i < bagFiles.Length; i++) {
                string ext = Path.GetExtension(bagFiles[i]).ToLowerInvariant();
                if (ext == ".zip" || ext == ".json") {
                    batches.Add(new[] { bagFiles[i] });
                }
            }
            return batches;
        }
    }
}
