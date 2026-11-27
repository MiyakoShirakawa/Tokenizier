using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Bridge.IstaManualAuth
{
    internal static class VehicleBagFeeder
    {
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

            List<string[]> batches = BuildBatches(bagFiles, request.Kind);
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
                    try {
                        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidate);
                        if (!String.IsNullOrEmpty(request.RequestSha256) &&
                            AuthRequest.Hash(candidateBytes) == request.RequestSha256) {
                            continue;
                        }
                    }
                    catch (Exception) {
                        continue;
                    }

                    PreparedReply candidateReply = null;
                    try {
                        candidateReply = prepare(candidate);
                        if (candidateReply != null) {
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

        private static List<string[]> BuildBatches(string[] bagFiles, string kind)
        {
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
                List<string> jsons = new List<string>();
                for (int i = 0; i < bagFiles.Length; i++) {
                    string ext = Path.GetExtension(bagFiles[i]).ToLowerInvariant();
                    if (ext == ".zip") {
                        batches.Add(new[] { bagFiles[i] });
                    } else if (ext == ".json") {
                        jsons.Add(bagFiles[i]);
                    }
                }
                if (jsons.Count > 0) {
                    batches.Add(jsons.ToArray());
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
