using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Bridge.IstaManualAuth
{
    internal sealed class Sec4DiagReplyPayload
    {
        internal string Vin17;
        internal string Certificate;
        internal string[] CertificateChain;
    }

    internal sealed class PreparedReply
    {
        internal Sec4DiagReplyPayload CertificatePayload;
        internal object CertificateResponse;
        internal byte[] TokenBytes;
        internal byte[] KdsOfflineZipBytes;
        internal SecureCodingReplyPayload SecureCodingPayload;
        internal string EcuValidationJsonText;
        internal FscImportReplyItem[] FscItems;
        internal OfflineVehicleOrderData VehicleOrderData;
        internal BlankRescueProfile BlankRescueData;
    }

    internal sealed class SecureCodingReplyPayload
    {
        internal bool IsPrecomputedZip;
        internal string ResponseJsonText;
        internal Dictionary<string, byte[]> NcdFiles;
        internal string FpBase64;
        internal string VpcResponse;
        internal string Vin17;
    }

    internal sealed class FscImportReplyItem
    {
        internal string ApplicationNoHex;
        internal string UpgradeIndexHex;
        internal int ApplicationNumber;
        internal int UpgradeIndex;
        internal string VinShort;
        internal string VinFull;
        internal string DiagnoseAddr;
        internal string FscBase64;
        internal byte[] FscBytes;
        internal string CertBase64;
        internal byte[] CertBytes;
        internal string SourceLabel;
    }

    internal sealed class RequestSummary
    {
        internal string KindLabel;
        internal string TargetsSummary;
        internal string SizeLabel;
    }

    internal static class RequestSummaryHelper
    {
        internal static RequestSummary Summarize(AuthRequest request)
        {
            RequestSummary summary = new RequestSummary();
            summary.KindLabel = KindDisplay(request.Kind);
            summary.SizeLabel = FormatSize(request.PayloadBytes == null ? 0 : request.PayloadBytes.Length);
            summary.TargetsSummary = ExtractTargets(request);
            return summary;
        }

        private static string KindDisplay(string kind)
        {
            if (kind == "Sec4Diag") return Strings.Get("KindSec4Diag");
            if (kind == "ProgrammingProtection") return Strings.Get("KindProtection");
            if (kind == "SfaPackage") return Strings.Get("KindSfaPackage");
            if (kind == "SfaNewFeature") return Strings.Get("KindSfaNewFeature");
            if (kind == "KdsToken") return Strings.Get("KindKds");
            if (kind == "KdsOffline") return Strings.Get("BadgeKdsOffline");
            if (kind == "SecureCoding") return Strings.Get("KindSecureCoding");
            if (kind == "EcuValidation") return Strings.Get("KindEcuValidation");
            if (kind == "FscActivate") return Strings.Get("KindFscActivate");
            if (kind == "VehicleOrder") return Strings.Get("KindVehicleOrder");
            if (kind == "BlankGatewayRescue") return Strings.Get("KindBlankRescue");
            return Strings.Get("KindSecureToken");
        }

        private static string FormatSize(int bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024.0) return kb.ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (kb / 1024.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        }

        private static string ExtractTargets(AuthRequest request)
        {
            try {
                JsonObject obj = StrictJson.ParseObject(request.Payload);
                if (request.Kind == "Sec4Diag") {
                    string profile = obj["certReqProfile"] != null ? obj["certReqProfile"].AsString() : null;
                    return String.IsNullOrEmpty(profile) ? "Sec4Diag" : profile;
                }
                if (request.Kind == "SecureCoding") return ExtractSecureCodingTargets(obj);
                if (request.Kind == "EcuValidation") return ExtractEcuValidationTargets(obj);
                if (request.Kind == "FscActivate") return ExtractFscTargets(obj);
                if (request.Kind == "KdsOffline") return String.IsNullOrEmpty(request.Vin) ? Strings.Get("BadgeKdsOffline") : request.Vin;
                if (request.Kind == "VehicleOrder") return String.IsNullOrEmpty(request.Vin) ? Strings.Get("KindVehicleOrder") : request.Vin;
                if (request.Kind == "BlankGatewayRescue") return String.IsNullOrEmpty(request.Vin) ? Strings.Get("KindBlankRescue") : request.Vin;
                JsonArray groups = obj["TokenRequests"] as JsonArray;
                if (groups == null || groups.Count == 0) return Strings.Get("TargetsNone");
                List<string> items = new List<string>();
                for (int i = 0; i < groups.Count; i++) {
                    JsonObject g = groups[i] as JsonObject;
                    if (g == null) continue;
                    JsonArray features = g["Features"] as JsonArray;
                    if (features == null) continue;
                    for (int j = 0; j < features.Count; j++) {
                        JsonObject f = features[j] as JsonObject;
                        if (f == null) continue;
                        string feat = f["Feature"] != null ? f["Feature"].AsString() : null;
                        string addr = f["DiagnosisAddress"] != null ? f["DiagnosisAddress"].AsString() : null;
                        if (String.IsNullOrEmpty(feat)) continue;
                        string label = String.IsNullOrEmpty(addr) ? feat : (addr + ":" + feat);
                        items.Add(label);
                        if (items.Count >= 4) break;
                    }
                    if (items.Count >= 4) break;
                }
                if (items.Count == 0) return Strings.Get("TargetsNone");
                int total = CountFeatures(groups);
                string joined = String.Join(", ", items.ToArray());
                if (total > items.Count) joined += " (+" + (total - items.Count).ToString(CultureInfo.InvariantCulture) + ")";
                return joined;
            }
            catch (Exception) {
                return Strings.Get("TargetsNone");
            }
        }

        private static int CountFeatures(JsonArray groups)
        {
            int count = 0;
            for (int i = 0; i < groups.Count; i++) {
                JsonObject g = groups[i] as JsonObject;
                if (g == null) continue;
                JsonArray features = g["Features"] as JsonArray;
                if (features != null) count += features.Count;
            }
            return count;
        }

        private static string ExtractSecureCodingTargets(JsonObject obj)
        {
            JsonObject calcObj = GetValueIgnoreCase(obj, "calcEcuData") as JsonObject;
            JsonArray ecuData = calcObj != null ? (GetValueIgnoreCase(calcObj, "ecuData") as JsonArray) : null;
            if (ecuData == null || ecuData.Count == 0) return Strings.Get("TargetsNone");
            List<string> items = new List<string>();
            int totalCafd = 0;
            for (int i = 0; i < ecuData.Count; i++) {
                JsonObject ecu = ecuData[i] as JsonObject;
                if (ecu == null) continue;
                string btld = GetStringIgnoreCase(ecu, "BTLD-SGBM-NO") ?? GetStringIgnoreCase(ecu, "btld");
                JsonArray cafds = (GetValueIgnoreCase(ecu, "CAFD-SGBM-ID") ?? GetValueIgnoreCase(ecu, "cafd")) as JsonArray;
                int cCount = cafds != null ? cafds.Count : 0;
                totalCafd += cCount;
                if (items.Count < 4) {
                    string label = String.IsNullOrEmpty(btld) ? ("ECU#" + (i + 1).ToString(CultureInfo.InvariantCulture)) : btld;
                    if (cCount > 0) label += " (" + cCount.ToString(CultureInfo.InvariantCulture) + " CAFD)";
                    items.Add(label);
                }
            }
            if (items.Count == 0) return Strings.Get("TargetsNone");
            string joined = String.Join(", ", items.ToArray());
            if (ecuData.Count > items.Count)
                joined += " (+" + (ecuData.Count - items.Count).ToString(CultureInfo.InvariantCulture) + ")";
            else if (totalCafd > 0 && ecuData.Count == items.Count)
                joined += " [" + totalCafd.ToString(CultureInfo.InvariantCulture) + " CAFD]";
            return joined;
        }

        private static string ExtractEcuValidationTargets(JsonObject obj)
        {
            JsonArray reqs = GetValueIgnoreCase(obj, "ecuValidationRequest") as JsonArray;
            if (reqs == null) reqs = GetValueIgnoreCase(obj, "ecus") as JsonArray;
            if (reqs != null && reqs.Count > 0)
                return reqs.Count.ToString(CultureInfo.InvariantCulture) + " ECU";
            string vin = RequestSummaryHelper.FindVinIgnoreCase(obj);
            return String.IsNullOrEmpty(vin) ? Strings.Get("KindEcuValidation") : vin;
        }

        private static string ExtractFscTargets(JsonObject obj)
        {
            JsonArray needed = GetValueIgnoreCase(obj, "needed") as JsonArray;
            if (needed == null || needed.Count == 0) return Strings.Get("KindFscActivate");
            List<string> items = new List<string>();
            for (int i = 0; i < needed.Count; i++) {
                JsonObject item = needed[i] as JsonObject;
                if (item == null) continue;
                string appNo = GetStringIgnoreCase(item, "appNo");
                string upg = GetStringIgnoreCase(item, "upgradeIndex");
                if (String.IsNullOrEmpty(appNo)) continue;
                string id = (appNo + (upg ?? "0000")).ToUpperInvariant();
                if (items.Count < 4) items.Add(id);
            }
            if (items.Count == 0) return Strings.Get("KindFscActivate");
            string joined = String.Join(", ", items.ToArray());
            if (needed.Count > items.Count)
                joined += " (+" + (needed.Count - items.Count).ToString(CultureInfo.InvariantCulture) + ")";
            return joined;
        }

        internal static JsonNode GetValueIgnoreCase(JsonObject obj, string key)
        {
            if (obj == null || String.IsNullOrEmpty(key)) return null;
            JsonNode direct = obj[key];
            if (direct != null) return direct;
            if (key.Length > 1) {
                string pascal = char.ToUpperInvariant(key[0]) + key.Substring(1);
                JsonNode pVal = obj[pascal];
                if (pVal != null) return pVal;
                string camel = char.ToLowerInvariant(key[0]) + key.Substring(1);
                JsonNode cVal = obj[camel];
                if (cVal != null) return cVal;
            }
            JsonNode lower = obj[key.ToLowerInvariant()];
            if (lower != null) return lower;
            JsonNode upper = obj[key.ToUpperInvariant()];
            return upper;
        }

        internal static string GetStringIgnoreCase(JsonObject obj, string key)
        {
            JsonNode val = GetValueIgnoreCase(obj, key);
            return val != null ? val.AsString() : null;
        }

        internal static string FindVinIgnoreCase(JsonObject obj)
        {
            if (obj == null) return null;
            string[] keys = { "vin17", "vin", "vehicleVin", "vehicleId" };
            for (int i = 0; i < keys.Length; i++) {
                string v = GetStringIgnoreCase(obj, keys[i]);
                if (!String.IsNullOrEmpty(v)) return v.Trim();
            }
            return null;
        }
    }

    internal static class ReplyAdapter
    {
        private static readonly System.Text.RegularExpressions.Regex KdsFileNameRegex =
            new System.Text.RegularExpressions.Regex(@"KdsId_0x(?<KdsId>\d+)_", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static OfflineVehicleOrderData ParseVehicleOrder(AuthRequest request, string text, out BlankRescueProfile accompanyingRescue)
        {
            accompanyingRescue = null;
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            string trimmed = text.Trim().TrimStart('\ufeff').Trim();
            string expectedVin = request != null ? (request.Vin ?? String.Empty).Trim().ToUpperInvariant() : String.Empty;

            if (trimmed.StartsWith("{", StringComparison.Ordinal)) {
                BlankRescueProfile profile = ParseBlankRescue(request, trimmed);
                if (String.IsNullOrWhiteSpace(profile.FaXml))
                    throw new InvalidOperationException(Strings.Get("ErrVoInvalid"));
                OfflineVehicleOrderData embeddedVo;
                string embErrCode;
                string embErrMsg;
                if (!OfflineVehicleOrderParser.TryParseXml(profile.FaXml, out embeddedVo, out embErrCode, out embErrMsg))
                    throw new InvalidOperationException(Strings.Get("ErrVoInvalid"));
                if (!String.IsNullOrEmpty(expectedVin) && !String.IsNullOrEmpty(embeddedVo.Vin17) &&
                    !String.Equals(embeddedVo.Vin17, expectedVin, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
                accompanyingRescue = profile;
                return embeddedVo;
            }

            if (!trimmed.StartsWith("<", StringComparison.Ordinal))
                throw new InvalidOperationException(Strings.Get("ErrVoInvalid"));

            OfflineVehicleOrderData vo;
            string errCode;
            string errMsg;
            if (!OfflineVehicleOrderParser.TryParseXml(trimmed, out vo, out errCode, out errMsg))
                throw new InvalidOperationException(Strings.Get("ErrVoInvalid"));
            if (!String.IsNullOrEmpty(expectedVin) && !String.IsNullOrEmpty(vo.Vin17) &&
                !String.Equals(vo.Vin17, expectedVin, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
            return vo;
        }

        internal static BlankRescueProfile ParseBlankRescue(AuthRequest request, string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            string trimmed = text.Trim().TrimStart('\ufeff').Trim();
            BlankRescueProfile profile;
            string errCode;
            string errMsg;
            if (!BlankRescueProfile.TryParse(trimmed, out profile, out errCode, out errMsg))
                throw new InvalidOperationException(Strings.Get("ErrRescueInvalid"));
            string expectedVin = request != null ? (request.Vin ?? String.Empty).Trim().ToUpperInvariant() : String.Empty;
            if (!String.IsNullOrEmpty(expectedVin) &&
                !String.Equals(profile.Vin17, expectedVin, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
            return profile;
        }

        internal static byte[] ParseKdsOfflineArchive(AuthRequest request, byte[] rawBytes, string sourceFileName)
        {
            if (request == null || request.Kind != "KdsOffline")
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            if (String.IsNullOrWhiteSpace(request.Vin))
                throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
            if (rawBytes == null || rawBytes.Length == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            if (rawBytes.Length > WatchFolderMonitorMaxPayloadBytes())
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));

            bool isZip = (sourceFileName != null && sourceFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) || LooksLikeZip(rawBytes);
            if (isZip)
                return ParseAndRepackKdsZip(request, rawBytes);

            string jsonText;
            try { jsonText = DecodeUtf8Strict(rawBytes); }
            catch (DecoderFallbackException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
            catch (ArgumentException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
            return ParseKdsOfflineArchive(request, jsonText, sourceFileName);
        }

        internal static byte[] ParseKdsOfflineArchive(AuthRequest request, string text, string sourceFileName = null)
        {
            if (request == null || request.Kind != "KdsOffline")
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            if (String.IsNullOrWhiteSpace(request.Vin))
                throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));

            JsonObject obj = ReadObject(text);
            string bundleType = GetStringIgnoreCase(obj, "__bridgeBundle");
            if (String.Equals(bundleType, "kdszip", StringComparison.Ordinal)) {
                string zipB64 = RequireString(obj, "b64");
                byte[] zipBytes;
                try { zipBytes = Convert.FromBase64String(zipB64); }
                catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
                return ParseAndRepackKdsZip(request, zipBytes);
            }
            if (String.Equals(bundleType, "kdsjson", StringComparison.Ordinal)) {
                string jsonB64 = RequireString(obj, "b64");
                byte[] jsonBytes;
                try { jsonBytes = Convert.FromBase64String(jsonB64); }
                catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
                return ParseKdsSingleJsonToZip(request, jsonBytes, GetStringIgnoreCase(obj, "name"));
            }
            if (String.Equals(bundleType, "kdsfiles", StringComparison.Ordinal)) {
                JsonArray arr = RequestSummaryHelper.GetValueIgnoreCase(obj, "files") as JsonArray;
                if (arr == null || arr.Count == 0)
                    throw new InvalidOperationException(Strings.Get("ErrZipNoJson"));
                if (arr.Count > 64)
                    throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                Dictionary<string, byte[]> cleanEntries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                HashSet<int> seenKdsIds = new HashSet<int>();
                long total = 0;
                for (int i = 0; i < arr.Count; i++) {
                    JsonObject item = arr[i] as JsonObject;
                    if (item == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                    string rawName = RequireString(item, "name");
                    string b64 = RequireString(item, "b64");
                    byte[] raw;
                    try { raw = Convert.FromBase64String(b64); }
                    catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
                    if (raw.Length == 0)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    total += raw.Length;
                    if (raw.Length > WatchFolderMonitorMaxPayloadBytes() || total > WatchFolderMonitorMaxPayloadBytes())
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    JsonObject parsed;
                    byte[] validated = ValidateKdsJsonEntryBytes(request, raw, out parsed);
                    int entryKdsId;
                    string entryName = ResolveKdsEntryName(rawName, parsed, out entryKdsId);
                    if (!seenKdsIds.Add(entryKdsId) || cleanEntries.ContainsKey(entryName))
                        throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                    cleanEntries[entryName] = validated;
                }
                return PackFlatJsonZip(cleanEntries);
            }

            ValidateKdsResponseObject(obj, request.Vin);
            int unusedKdsId;
            string leafName = ResolveKdsEntryName(sourceFileName, obj, out unusedKdsId);
            byte[] utf8 = new UTF8Encoding(false, true).GetBytes(text);
            if (utf8.Length > WatchFolderMonitorMaxPayloadBytes())
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
            Dictionary<string, byte[]> single = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            single[leafName] = utf8;
            return PackFlatJsonZip(single);
        }

        internal static bool TryValidateKdsJsonEntry(AuthRequest request, byte[] rawBytes, string sourceFileName,
            out string entryName, out int kdsId, out byte[] validatedBytes)
        {
            entryName = null;
            kdsId = -1;
            validatedBytes = null;
            try {
                if (request == null || rawBytes == null || rawBytes.Length == 0 || rawBytes.Length > WatchFolderMonitorMaxPayloadBytes())
                    return false;
                JsonObject parsed;
                validatedBytes = ValidateKdsJsonEntryBytes(request, rawBytes, out parsed);
                entryName = ResolveKdsEntryName(sourceFileName, parsed, out kdsId);
                return true;
            }
            catch (Exception) {
                entryName = null;
                kdsId = -1;
                validatedBytes = null;
                return false;
            }
        }

        internal static byte[] PackKdsJsonEntriesZip(Dictionary<string, byte[]> cleanEntries)
        {
            return PackFlatJsonZip(cleanEntries);
        }

        private static bool LooksLikeZip(byte[] rawBytes)
        {
            return rawBytes != null && rawBytes.Length >= 4 && rawBytes[0] == 0x50 && rawBytes[1] == 0x4B
                && (rawBytes[2] == 0x03 || rawBytes[2] == 0x05);
        }

        private static string ResolveKdsLeafJsonName(string sourceName)
        {
            string trimmed = (sourceName ?? string.Empty).Trim();
            if (trimmed.Contains("..") || trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf(':') >= 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            string safe = SanitizeFlatFileName(System.IO.Path.GetFileName(trimmed));
            if (String.IsNullOrEmpty(safe) || !safe.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            return safe;
        }

        private static string ResolveKdsEntryName(string candidateFileName, JsonObject obj, out int kdsId)
        {
            kdsId = -1;
            if (!String.IsNullOrWhiteSpace(candidateFileName)) {
                string safe = ResolveKdsLeafJsonName(candidateFileName);
                System.Text.RegularExpressions.Match match = KdsFileNameRegex.Match(safe);
                if (match.Success) {
                    if (!Int32.TryParse(match.Groups["KdsId"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kdsId))
                        throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                    return safe;
                }
            }
            if (obj != null) {
                string[] idKeys = { "KdsId", "kdsId", "EcuId", "DiagnosisAddress", "DiagAddr" };
                for (int i = 0; i < idKeys.Length; i++) {
                    JsonNode node = RequestSummaryHelper.GetValueIgnoreCase(obj, idKeys[i]);
                    if (node == null) continue;
                    long? num = node.AsInt64();
                    if (num.HasValue && num.Value >= 0 && num.Value <= 0xFFFF) {
                        string hex = num.Value.ToString("X2", CultureInfo.InvariantCulture);
                        if (!IsAsciiDigits(hex) || !Int32.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kdsId))
                            throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                        return "KdsId_0x" + hex + "_response.json";
                    }
                    string raw = node.AsString();
                    if (String.IsNullOrWhiteSpace(raw)) continue;
                    string s = raw.Trim();
                    if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
                    if (IsAsciiDigits(s) && Int32.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kdsId))
                        return "KdsId_0x" + s + "_response.json";
                }
            }
            throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
        }

        private static bool IsAsciiDigits(string value)
        {
            if (String.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++) {
                if (value[i] < '0' || value[i] > '9') return false;
            }
            return true;
        }

        private static byte[] ParseKdsSingleJsonToZip(AuthRequest request, byte[] rawBytes, string candidateFileName)
        {
            if (rawBytes.Length == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            if (rawBytes.Length > WatchFolderMonitorMaxPayloadBytes())
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
            JsonObject parsed;
            byte[] validated = ValidateKdsJsonEntryBytes(request, rawBytes, out parsed);
            int unusedKdsId;
            string leafName = ResolveKdsEntryName(candidateFileName, parsed, out unusedKdsId);
            Dictionary<string, byte[]> single = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            single[leafName] = validated;
            return PackFlatJsonZip(single);
        }

        private static byte[] ValidateKdsJsonEntryBytes(AuthRequest request, byte[] rawBytes, out JsonObject parsed)
        {
            string entryText;
            try { entryText = DecodeUtf8Strict(rawBytes); }
            catch (DecoderFallbackException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
            catch (ArgumentException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
            parsed = ReadObject(entryText);
            ValidateKdsResponseObject(parsed, request.Vin);
            return new UTF8Encoding(false, true).GetBytes(entryText);
        }

        private static void ValidateKdsResponseObject(JsonObject obj, string expectedVin)
        {
            if (obj == null)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            if (String.Equals(GetStringIgnoreCase(obj, "flow"), "KdsOffline", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            string[] reqOnlyKeys = { "TokenRequests", "calculateNcd", "ncdRequest", "certReqProfile" };
            for (int i = 0; i < reqOnlyKeys.Length; i++) {
                if (RequestSummaryHelper.GetValueIgnoreCase(obj, reqOnlyKeys[i]) != null)
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }
            RequireKdsVin17(obj, expectedVin);
            string[] responseKeys = {
                "TokenPackage", "Token", "Tokens", "MessageFormatVersion", "Status",
                "SecureToken", "SignedToken", "TokenRaw", "KdsResponse", "SfaPackage", "Response", "Data"
            };
            bool hasResponseField = false;
            for (int i = 0; i < responseKeys.Length; i++) {
                if (RequestSummaryHelper.GetValueIgnoreCase(obj, responseKeys[i]) != null) {
                    hasResponseField = true;
                    break;
                }
            }
            if (!hasResponseField)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
        }

        private static void RequireKdsVin17(JsonObject obj, string expectedVin)
        {
            string vin = GetStringIgnoreCase(obj, "VIN17");
            if (String.IsNullOrWhiteSpace(vin))
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            if (String.IsNullOrWhiteSpace(expectedVin) || !String.Equals(vin, expectedVin.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
        }

        private static byte[] ParseAndRepackKdsZip(AuthRequest request, byte[] zipBytes)
        {
            if (zipBytes == null || zipBytes.Length == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            if (zipBytes.Length > WatchFolderMonitorMaxPayloadBytes())
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));

            Dictionary<string, byte[]> cleanEntries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            HashSet<int> seenKdsIds = new HashSet<int>();
            long maxTotal = WatchFolderMonitorMaxPayloadBytes();
            long totalUncompressed = 0;

            try {
                using (System.IO.MemoryStream msZip = new System.IO.MemoryStream(zipBytes, false))
                using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(msZip, System.IO.Compression.ZipArchiveMode.Read)) {
                    if (archive.Entries.Count > 64)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    foreach (System.IO.Compression.ZipArchiveEntry entry in archive.Entries) {
                        ValidateSafeZipEntryPath(entry.FullName);
                        if (String.IsNullOrEmpty(entry.Name)) continue;
                        string safeName = SanitizeFlatFileName(entry.Name);
                        if (String.IsNullOrEmpty(safeName))
                            throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                        ValidateZipPathVin(entry.FullName, request.Vin);
                        if (!safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            continue;
                        byte[] data = ReadZipEntryBounded(entry, ref totalUncompressed);
                        if (totalUncompressed > maxTotal)
                            throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                        JsonObject parsed;
                        byte[] validated = ValidateKdsJsonEntryBytes(request, data, out parsed);
                        int resolvedKdsId;
                        string resolvedName = ResolveKdsEntryName(safeName, parsed, out resolvedKdsId);
                        if (!seenKdsIds.Add(resolvedKdsId) || cleanEntries.ContainsKey(resolvedName))
                            throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                        cleanEntries[resolvedName] = validated;
                    }
                }
            }
            catch (System.IO.InvalidDataException) {
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }

            if (cleanEntries.Count == 0)
                throw new InvalidOperationException(Strings.Get("ErrZipNoJson"));

            return PackFlatJsonZip(cleanEntries);
        }

        private static byte[] PackFlatJsonZip(Dictionary<string, byte[]> entries)
        {
            using (System.IO.MemoryStream msOut = new System.IO.MemoryStream()) {
                using (System.IO.Compression.ZipArchive outZip = new System.IO.Compression.ZipArchive(msOut, System.IO.Compression.ZipArchiveMode.Create, true)) {
                    foreach (KeyValuePair<string, byte[]> kv in entries) {
                        System.IO.Compression.ZipArchiveEntry entry = outZip.CreateEntry(kv.Key, System.IO.Compression.CompressionLevel.Optimal);
                        using (System.IO.Stream s = entry.Open())
                            s.Write(kv.Value, 0, kv.Value.Length);
                    }
                }
                return msOut.ToArray();
            }
        }

        internal static SecureCodingReplyPayload ParseSecureCoding(AuthRequest request, string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));

            JsonObject obj = ReadObject(text);
            string bundleType = GetStringIgnoreCase(obj, "__bridgeBundle");
            if (String.Equals(bundleType, "ncdzip", StringComparison.Ordinal)) {
                string zipB64 = RequireString(obj, "b64");
                byte[] zipBytes;
                try { zipBytes = Convert.FromBase64String(zipB64); }
                catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
                return ParseSecureCodingZip(request, zipBytes);
            }

            string vin = RequestSummaryHelper.FindVinIgnoreCase(obj);
            if (String.IsNullOrEmpty(vin))
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            if (!String.IsNullOrEmpty(request.Vin) && !String.Equals(vin, request.Vin, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));

            JsonObject status = RequestSummaryHelper.GetValueIgnoreCase(obj, "status") as JsonObject;
            string code = status != null ? RequestSummaryHelper.GetStringIgnoreCase(status, "code") : null;
            if (!String.Equals(code, "0200", StringComparison.Ordinal))
                throw new InvalidOperationException(Strings.Get("ErrScStatus"));

            JsonArray ncds = RequestSummaryHelper.GetValueIgnoreCase(obj, "signedNcd") as JsonArray;
            if (ncds == null || ncds.Count == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));

            JsonObject canonical = new JsonObject();
            canonical["vin17"] = JsonValue.FromString(vin.ToUpperInvariant());
            JsonObject canonicalStatus = new JsonObject();
            canonicalStatus["code"] = JsonValue.FromString("0200");
            string stErr = RequestSummaryHelper.GetStringIgnoreCase(status, "errorMessage") ?? string.Empty;
            string stAppErr = RequestSummaryHelper.GetStringIgnoreCase(status, "appErrorId") ?? string.Empty;
            canonicalStatus["errorMessage"] = JsonValue.FromString(stErr);
            canonicalStatus["appErrorId"] = JsonValue.FromString(stAppErr);
            canonical["status"] = canonicalStatus;

            JsonArray canonicalNcds = new JsonArray();
            List<KeyValuePair<string, string>> providedPairs = new List<KeyValuePair<string, string>>(ncds.Count);
            for (int i = 0; i < ncds.Count; i++) {
                JsonObject item = ncds[i] as JsonObject;
                if (item == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                string btld = RequestSummaryHelper.GetStringIgnoreCase(item, "BTLD-SGBM-NO") ?? RequestSummaryHelper.GetStringIgnoreCase(item, "btld");
                string cafd = RequestSummaryHelper.GetStringIgnoreCase(item, "CAFD-SGBM-ID") ?? RequestSummaryHelper.GetStringIgnoreCase(item, "cafd");
                string ncd = RequestSummaryHelper.GetStringIgnoreCase(item, "ncd");
                if (String.IsNullOrWhiteSpace(btld) || String.IsNullOrWhiteSpace(cafd) || String.IsNullOrWhiteSpace(ncd))
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                string cleanBtld = SanitizeFlatFileName(btld);
                string cleanCafd = SanitizeFlatFileName(cafd);
                if (String.IsNullOrEmpty(cleanBtld) || String.IsNullOrEmpty(cleanCafd) ||
                    !String.Equals(cleanBtld, btld.Trim(), StringComparison.Ordinal) ||
                    !String.Equals(cleanCafd, cafd.Trim(), StringComparison.Ordinal))
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                CheckBase64Bounded(ncd, WatchFolderMonitorMaxPayloadBytes());
                providedPairs.Add(new KeyValuePair<string, string>(cleanBtld, cleanCafd));

                JsonObject canonItem = new JsonObject();
                canonItem["BTLD-SGBM-NO"] = JsonValue.FromString(cleanBtld);
                canonItem["CAFD-SGBM-ID"] = JsonValue.FromString(cleanCafd);
                canonItem["ncd"] = JsonValue.FromString(ncd);
                canonicalNcds.Add(canonItem);
            }
            VerifySignedNcdsMatchRequest(request, providedPairs);
            canonical["signedNcd"] = canonicalNcds;

            string fp = RequestSummaryHelper.GetStringIgnoreCase(obj, "fp");
            if (!String.IsNullOrWhiteSpace(fp)) {
                CheckBase64Bounded(fp, WatchFolderMonitorMaxPayloadBytes());
                canonical["fp"] = JsonValue.FromString(fp);
            }
            string vpc = RequestSummaryHelper.GetStringIgnoreCase(obj, "vpcResponse");
            if (!String.IsNullOrWhiteSpace(vpc)) {
                ValidateVpcText(vpc);
                canonical["vpcResponse"] = JsonValue.FromString(vpc.Trim());
            }

            return new SecureCodingReplyPayload {
                IsPrecomputedZip = false,
                ResponseJsonText = canonical.ToCompactString(),
                Vin17 = vin.ToUpperInvariant()
            };
        }

        internal static SecureCodingReplyPayload ParseSecureCodingZip(AuthRequest request, byte[] zipBytes)
        {
            if (zipBytes == null || zipBytes.Length == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            if (zipBytes.Length > WatchFolderMonitorMaxPayloadBytes())
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));

            Dictionary<string, byte[]> ncdFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            string jsonText = null;
            string fpBase64 = null;
            string vpcText = null;

            using (System.IO.MemoryStream msZip = new System.IO.MemoryStream(zipBytes, false))
            using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(msZip, System.IO.Compression.ZipArchiveMode.Read)) {
                if (archive.Entries.Count > 512)
                    throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));

                long totalUncompressed = 0;
                foreach (System.IO.Compression.ZipArchiveEntry entry in archive.Entries) {
                    ValidateSafeZipEntryPath(entry.FullName);
                    if (String.IsNullOrEmpty(entry.Name)) continue;
                    string safeName = SanitizeFlatFileName(entry.Name);
                    if (String.IsNullOrEmpty(safeName))
                        throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));

                    byte[] data = ReadZipEntryBounded(entry, ref totalUncompressed);
                    if (request != null && !String.IsNullOrEmpty(request.Vin)) ValidateZipPathVin(entry.FullName, request.Vin);

                    if (safeName.EndsWith(".ncd", StringComparison.OrdinalIgnoreCase)) {
                        string lowerName = safeName.ToLowerInvariant();
                        if (ncdFiles.ContainsKey(lowerName))
                            throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                        ncdFiles[lowerName] = data;
                    }
                    else if (safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
                        if (jsonText != null)
                            throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                        jsonText = DecodeUtf8Strict(data);
                    }
                    else if (safeName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                             && safeName.IndexOf("fp", StringComparison.OrdinalIgnoreCase) >= 0) {
                        ValidateXmlWithoutDtd(DecodeUtf8Strict(data));
                        fpBase64 = Convert.ToBase64String(data);
                    }
                    else if (safeName.IndexOf("vpc", StringComparison.OrdinalIgnoreCase) >= 0) {
                        vpcText = DecodeUtf8Strict(data).Trim();
                        ValidateVpcText(vpcText);
                    }
                    else {
                        throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                    }
                }
            }

            if (ncdFiles.Count > 0) {
                if (!String.IsNullOrEmpty(jsonText)) {
                    SecureCodingReplyPayload checkJson = ParseSecureCoding(request, jsonText);
                    if (!String.IsNullOrEmpty(checkJson.ResponseJsonText)) {
                        JsonObject jo = ReadObject(checkJson.ResponseJsonText);
                        if (String.IsNullOrEmpty(fpBase64))
                            fpBase64 = RequestSummaryHelper.GetStringIgnoreCase(jo, "fp");
                        if (String.IsNullOrEmpty(vpcText))
                            vpcText = RequestSummaryHelper.GetStringIgnoreCase(jo, "vpcResponse");
                    }
                }
                VerifyRequiredCafdsPresent(request, ncdFiles);
                return new SecureCodingReplyPayload {
                    IsPrecomputedZip = true,
                    NcdFiles = ncdFiles,
                    FpBase64 = fpBase64,
                    VpcResponse = vpcText,
                    Vin17 = request == null || String.IsNullOrEmpty(request.Vin) ? string.Empty : request.Vin.ToUpperInvariant()
                };
            }

            if (!String.IsNullOrEmpty(jsonText))
                return ParseSecureCoding(request, jsonText);

            throw new InvalidOperationException(Strings.Get("ErrZipNoNcd"));
        }

        private static void ValidateVpcText(string vpc)
        {
            if (vpc.Length > 4096)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            for (int i = 0; i < vpc.Length; i++) {
                if (vpc[i] < 0x20)
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }
        }

        private sealed class RequestedCodingEcu
        {
            internal string BtldBase;
            internal List<string> CafdBases = new List<string>();
        }

        private static void VerifySignedNcdsMatchRequest(AuthRequest request, List<KeyValuePair<string, string>> providedPairs)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return;
            List<RequestedCodingEcu> requestedEcus = ExtractRequestedCodingEcus(request.Payload);
            if (requestedEcus.Count == 0) return;

            bool[] ecuCovered = new bool[requestedEcus.Count];
            for (int p = 0; p < providedPairs.Count; p++) {
                string provBtld = NormalizeSgbmBase(providedPairs[p].Key, "btld");
                string provCafd = NormalizeSgbmBase(providedPairs[p].Value, "cafd");
                bool matchedAnyEcu = false;
                for (int e = 0; e < requestedEcus.Count; e++) {
                    RequestedCodingEcu ecu = requestedEcus[e];
                    bool btldOk = String.IsNullOrEmpty(ecu.BtldBase) ||
                        String.Equals(ecu.BtldBase, provBtld, StringComparison.OrdinalIgnoreCase);
                    if (!btldOk) continue;
                    bool cafdOk = ecu.CafdBases.Count == 0;
                    for (int c = 0; c < ecu.CafdBases.Count && !cafdOk; c++) {
                        if (String.Equals(ecu.CafdBases[c], provCafd, StringComparison.OrdinalIgnoreCase)) {
                            cafdOk = true;
                        }
                    }
                    if (cafdOk) {
                        matchedAnyEcu = true;
                        ecuCovered[e] = true;
                    }
                }
                if (!matchedAnyEcu) {
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                }
            }

            for (int e = 0; e < ecuCovered.Length; e++) {
                if (!ecuCovered[e]) {
                    throw new InvalidOperationException(Strings.Get("ErrMissingTargets"));
                }
            }
        }

        private static List<RequestedCodingEcu> ExtractRequestedCodingEcus(string payload)
        {
            List<RequestedCodingEcu> list = new List<RequestedCodingEcu>();
            try {
                JsonObject obj = StrictJson.ParseObject(payload);
                JsonObject calc = RequestSummaryHelper.GetValueIgnoreCase(obj, "calcEcuData") as JsonObject;
                JsonArray ecuData = calc != null ? RequestSummaryHelper.GetValueIgnoreCase(calc, "ecuData") as JsonArray : null;
                if (ecuData == null) ecuData = RequestSummaryHelper.GetValueIgnoreCase(obj, "ecuData") as JsonArray;
                if (ecuData == null) return list;
                for (int i = 0; i < ecuData.Count; i++) {
                    JsonObject ecuObj = ecuData[i] as JsonObject;
                    if (ecuObj == null) continue;
                    string btld = RequestSummaryHelper.GetStringIgnoreCase(ecuObj, "BTLD-SGBM-NO") ??
                        RequestSummaryHelper.GetStringIgnoreCase(ecuObj, "btld");
                    RequestedCodingEcu entry = new RequestedCodingEcu {
                        BtldBase = NormalizeSgbmBase(btld, "btld")
                    };
                    JsonNode cafdNode = RequestSummaryHelper.GetValueIgnoreCase(ecuObj, "CAFD-SGBM-ID") ??
                        RequestSummaryHelper.GetValueIgnoreCase(ecuObj, "cafd");
                    if (cafdNode is JsonArray) {
                        JsonArray ca = (JsonArray)cafdNode;
                        for (int j = 0; j < ca.Count; j++) {
                            string s = ca[j] != null ? ca[j].AsString() : null;
                            string norm = NormalizeSgbmBase(s, "cafd");
                            if (!String.IsNullOrEmpty(norm)) entry.CafdBases.Add(norm);
                        }
                    } else if (cafdNode != null) {
                        string norm = NormalizeSgbmBase(cafdNode.AsString(), "cafd");
                        if (!String.IsNullOrEmpty(norm)) entry.CafdBases.Add(norm);
                    }
                    if (!String.IsNullOrEmpty(entry.BtldBase) || entry.CafdBases.Count > 0) {
                        list.Add(entry);
                    }
                }
            }
            catch (Exception) { }
            return list;
        }

        private static string NormalizeSgbmBase(string raw, string prefix)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            string s = raw.Trim();
            if (s.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase)) {
                s = s.Substring(prefix.Length + 1);
            }
            int sep = s.IndexOfAny(new[] { '_', '-', '.' });
            if (sep > 0) {
                s = s.Substring(0, sep);
            }
            return s.ToLowerInvariant();
        }

        private static void VerifyRequiredCafdsPresent(AuthRequest request, Dictionary<string, byte[]> ncdFiles)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return;
            List<string> requiredCafds = ExtractRequestedCafds(request.Payload);
            if (requiredCafds.Count == 0) return;

            for (int i = 0; i < requiredCafds.Count; i++) {
                string reqCafd = requiredCafds[i];
                bool matched = false;
                foreach (string fileName in ncdFiles.Keys) {
                    if (fileName.IndexOf(reqCafd, StringComparison.OrdinalIgnoreCase) >= 0) {
                        matched = true;
                        break;
                    }
                    string reqShort = reqCafd.StartsWith("cafd_", StringComparison.OrdinalIgnoreCase) ? reqCafd.Substring(5) : reqCafd;
                    if (!String.IsNullOrEmpty(reqShort) && fileName.IndexOf(reqShort, StringComparison.OrdinalIgnoreCase) >= 0) {
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                    throw new InvalidOperationException(Strings.Get("ErrMissingTargets"));
            }
        }

        private static List<string> ExtractRequestedCafds(string payload)
        {
            List<string> list = new List<string>();
            try {
                JsonObject obj = StrictJson.ParseObject(payload);
                JsonObject calc = RequestSummaryHelper.GetValueIgnoreCase(obj, "calcEcuData") as JsonObject;
                JsonArray ecuData = calc != null ? RequestSummaryHelper.GetValueIgnoreCase(calc, "ecuData") as JsonArray : null;
                if (ecuData == null) ecuData = RequestSummaryHelper.GetValueIgnoreCase(obj, "ecuData") as JsonArray;
                if (ecuData == null) return list;
                for (int i = 0; i < ecuData.Count; i++) {
                    JsonObject ecu = ecuData[i] as JsonObject;
                    if (ecu == null) continue;
                    JsonNode cafdNode = RequestSummaryHelper.GetValueIgnoreCase(ecu, "CAFD-SGBM-ID");
                    if (cafdNode == null) cafdNode = RequestSummaryHelper.GetValueIgnoreCase(ecu, "cafd");
                    if (cafdNode is JsonArray) {
                        JsonArray ca = (JsonArray)cafdNode;
                        for (int j = 0; j < ca.Count; j++) {
                            string s = ca[j] != null ? ca[j].AsString() : null;
                            if (!String.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
                        }
                    } else if (cafdNode != null) {
                        string s = cafdNode.AsString();
                        if (!String.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
                    }
                }
            }
            catch (Exception) { }
            return list;
        }

        internal static string ParseEcuValidation(AuthRequest request, string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));

            JsonObject obj = ReadObject(text);
            string trimmed = text.Trim();
            if (trimmed.Length <= 2 || trimmed.Substring(1, trimmed.Length - 2).Trim().Length == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));

            if (!HasRecognizedEcuValidationKeys(obj))
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));

            string vin = FindVinRecursive(obj);
            if (request != null && !String.IsNullOrEmpty(request.Vin)) {
                if (String.IsNullOrWhiteSpace(vin))
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                if (!String.Equals(vin, request.Vin, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
            }

            ValidateEcuValidationStatus(obj);
            ValidateEcuValidationCertificates(obj);
            return text;
        }

        private static void ValidateEcuValidationCertificates(JsonObject root)
        {
            string[] containers = {
                "bindings", "certificates", "ecuCertificates", "certificateBindings",
                "ecuBindings", "certList", "validationResults", "ecuValidation", "keypacks"
            };
            ValidateEcuValidationCertContainer(root, containers);
            JsonObject nested = RequestSummaryHelper.GetValueIgnoreCase(root, "ecuValidationResponse") as JsonObject;
            if (nested != null) ValidateEcuValidationCertContainer(nested, containers);
            JsonObject nestedAlt = RequestSummaryHelper.GetValueIgnoreCase(root, "ecuValidation") as JsonObject;
            if (nestedAlt != null) ValidateEcuValidationCertContainer(nestedAlt, containers);
        }

        private static void ValidateEcuValidationCertContainer(JsonObject obj, string[] arrayKeys)
        {
            string[] certKeys = { "certificate", "cert", "x509", "certificateData" };
            for (int k = 0; k < arrayKeys.Length; k++) {
                JsonArray arr = RequestSummaryHelper.GetValueIgnoreCase(obj, arrayKeys[k]) as JsonArray;
                if (arr == null) continue;
                for (int i = 0; i < arr.Count; i++) {
                    JsonObject item = arr[i] as JsonObject;
                    if (item == null) continue;
                    for (int c = 0; c < certKeys.Length; c++) {
                        string b64 = RequestSummaryHelper.GetStringIgnoreCase(item, certKeys[c]);
                        if (String.IsNullOrWhiteSpace(b64)) continue;
                        byte[] raw;
                        try { raw = Convert.FromBase64String(b64.Trim()); }
                        catch (FormatException) { continue; }
                        if (raw.Length >= 4 && raw[0] == 0x30) {
                            ValidateDerX509TimeWindow(raw);
                        }
                        break;
                    }
                }
            }
        }

        private static bool HasRecognizedEcuValidationKeys(JsonObject obj)
        {
            string[] recognized = {
                "bindings", "certificates", "ecuCertificates", "certificateBindings",
                "ecuBindings", "certList", "validationResults", "ecuValidation",
                "ecuValidationResponse", "keypacks"
            };
            for (int i = 0; i < recognized.Length; i++) {
                if (RequestSummaryHelper.GetValueIgnoreCase(obj, recognized[i]) != null)
                    return true;
            }
            bool hasStatus = RequestSummaryHelper.GetValueIgnoreCase(obj, "status") != null ||
                             RequestSummaryHelper.GetValueIgnoreCase(obj, "errorCode") != null ||
                             RequestSummaryHelper.GetValueIgnoreCase(obj, "errorMessage") != null;
            return hasStatus && !String.IsNullOrEmpty(FindVinRecursive(obj));
        }

        internal static FscImportReplyItem[] ParseFscImport(AuthRequest request, string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));

            string expectedVin = request != null ? request.Vin : null;
            bool allowHigherUpgrade = IsSingleUpgradeMinFlow(request);
            bool requireAllCerts = IsTopLevelRequireCert(request);
            HashSet<string> requireCertIds;
            HashSet<string> allNeededIds = ExtractNeededFscIds(request, out requireCertIds);
            HashSet<string> neededIds = allowHigherUpgrade ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : allNeededIds;
            HashSet<int> requireCertAppNos = null;
            List<KeyValuePair<int, int>> neededPairs = allowHigherUpgrade ? ExtractNeededFscPairs(request, out requireCertAppNos) : null;
            List<KeyValuePair<string, byte[]>> files = new List<KeyValuePair<string, byte[]>>();
            Exception firstIsolatedError = null;
            bool isolatePerFile = false;

            string trimmed = text.TrimStart();
            if (trimmed.StartsWith("<", StringComparison.Ordinal)) {
                files.Add(new KeyValuePair<string, byte[]>("reply.xml", Encoding.UTF8.GetBytes(text)));
            }
            else {
                JsonObject obj = ReadObject(text);
                if (!String.Equals(GetStringIgnoreCase(obj, "__bridgeBundle"), "fsc", StringComparison.Ordinal))
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                JsonArray arr = RequestSummaryHelper.GetValueIgnoreCase(obj, "files") as JsonArray;
                if (arr == null || arr.Count == 0 || arr.Count > 256)
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                isolatePerFile = arr.Count > 1;
                long total = 0;
                for (int i = 0; i < arr.Count; i++) {
                    JsonObject item = arr[i] as JsonObject;
                    if (item == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                    string name = RequireString(item, "name");
                    string b64 = RequireString(item, "b64");
                    byte[] raw;
                    try { raw = Convert.FromBase64String(b64); }
                    catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
                    if (raw.Length == 0)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    if (raw.Length > WatchFolderMonitorMaxPayloadBytes())
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    total += raw.Length;
                    if (total > WatchFolderMonitorMaxPayloadBytes() * 2L)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    if (isolatePerFile) {
                        try {
                            ExpandFscInputFile(name, raw, files, expectedVin);
                        }
                        catch (Exception ex) {
                            if (IsSecurityFatalException(ex)) throw;
                            if (firstIsolatedError == null) firstIsolatedError = ex;
                        }
                    } else {
                        ExpandFscInputFile(name, raw, files, expectedVin);
                    }
                }
            }

            List<FscImportReplyItem> candidates = new List<FscImportReplyItem>();
            List<KeyValuePair<string, byte[]>> rawFscs = new List<KeyValuePair<string, byte[]>>();
            List<KeyValuePair<string, byte[]>> rawCerts = new List<KeyValuePair<string, byte[]>>();

            for (int i = 0; i < files.Count; i++) {
                string name = files[i].Key;
                byte[] bytes = files[i].Value;
                if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
                    if (isolatePerFile) {
                        try {
                            ParseFscXml(DecodeUtf8Strict(bytes), expectedVin, candidates);
                        }
                        catch (Exception ex) {
                            if (IsSecurityFatalException(ex)) throw;
                            if (firstIsolatedError == null) firstIsolatedError = ex;
                        }
                    } else {
                        ParseFscXml(DecodeUtf8Strict(bytes), expectedVin, candidates);
                    }
                }
                else if (name.EndsWith(".fsc", StringComparison.OrdinalIgnoreCase)) {
                    rawFscs.Add(files[i]);
                }
                else if (IsCertExtension(name)) {
                    rawCerts.Add(files[i]);
                }
            }

            if (rawFscs.Count > 0) {
                if (rawCerts.Count == 0) {
                    InvalidOperationException certErr = new InvalidOperationException(Strings.Get("ErrFscNeedCert"));
                    if (!isolatePerFile || candidates.Count == 0) throw firstIsolatedError ?? certErr;
                } else {
                    for (int i = 0; i < rawFscs.Count; i++) {
                        if (isolatePerFile) {
                            try {
                                FscImportReplyItem item = BuildRawFscItem(rawFscs[i].Key, rawFscs[i].Value, rawCerts, expectedVin);
                                candidates.Add(item);
                            }
                            catch (Exception ex) {
                                if (IsSecurityFatalException(ex)) throw;
                                if (firstIsolatedError == null) firstIsolatedError = ex;
                            }
                        } else {
                            FscImportReplyItem item = BuildRawFscItem(rawFscs[i].Key, rawFscs[i].Value, rawCerts, expectedVin);
                            candidates.Add(item);
                        }
                    }
                }
            }

            if (candidates.Count == 0) {
                if (firstIsolatedError != null) throw firstIsolatedError;
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            }

            List<FscImportReplyItem> matched = FilterMatchingFscItems(candidates, expectedVin, neededIds, neededPairs, requireCertIds, requireCertAppNos, requireAllCerts);
            if (matched.Count == 0)
                throw new InvalidOperationException(Strings.Get("ErrFscMismatch"));
            return matched.ToArray();
        }

        private static bool IsSecurityFatalException(Exception ex)
        {
            if (ex == null) return false;
            if (ex.Data != null && Equals(ex.Data["SecurityFatal"], true)) return true;
            string msg = ex.Message;
            return String.Equals(msg, Strings.Get("ErrZipTooLarge"), StringComparison.Ordinal);
        }

        private static InvalidOperationException SecurityFatal(string key)
        {
            InvalidOperationException ex = new InvalidOperationException(Strings.Get(key));
            ex.Data["SecurityFatal"] = true;
            return ex;
        }

        private static void ExpandFscInputFile(string name, byte[] bytes, List<KeyValuePair<string, byte[]>> dest, string expectedVin)
        {
            string safe = SanitizeFlatFileName(System.IO.Path.GetFileName(name ?? string.Empty));
            if (String.IsNullOrEmpty(safe))
                throw SecurityFatal("ErrReplyFormat");
            if (safe.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) {
                List<KeyValuePair<string, byte[]>> stagedEntries = new List<KeyValuePair<string, byte[]>>();
                using (System.IO.MemoryStream msZip = new System.IO.MemoryStream(bytes, false))
                using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(msZip, System.IO.Compression.ZipArchiveMode.Read)) {
                    if (archive.Entries.Count > 256)
                        throw SecurityFatal("ErrZipTooLarge");
                    long totalUncompressed = 0;
                    int added = 0;
                    foreach (System.IO.Compression.ZipArchiveEntry entry in archive.Entries) {
                        ValidateSafeZipEntryPath(entry.FullName);
                        if (String.IsNullOrEmpty(entry.Name)) continue;
                        string entrySafe = SanitizeFlatFileName(entry.Name);
                        if (String.IsNullOrEmpty(entrySafe))
                            throw SecurityFatal("ErrReplyFormat");
                        if (!String.IsNullOrEmpty(expectedVin)) ValidateZipPathVin(entry.FullName, expectedVin, true);
                        if (!IsFscOrCertOrXmlExtension(entrySafe)) continue;
                        byte[] data = ReadZipEntryBounded(entry, ref totalUncompressed);
                        stagedEntries.Add(new KeyValuePair<string, byte[]>(entry.FullName, data));
                        added++;
                    }
                    if (added == 0)
                        throw new InvalidOperationException(Strings.Get("ErrZipNoFsc"));
                }
                dest.AddRange(stagedEntries);
                return;
            }
            if (IsFscOrCertOrXmlExtension(safe))
                dest.Add(new KeyValuePair<string, byte[]>(name, bytes));
        }

        private static bool IsFscOrCertOrXmlExtension(string name)
        {
            return name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".fsc", StringComparison.OrdinalIgnoreCase)
                || IsCertExtension(name);
        }

        private static bool IsCertExtension(string name)
        {
            return name.EndsWith(".der", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".cer", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".crt", StringComparison.OrdinalIgnoreCase);
        }

        private static void ParseFscXml(string xmlText, string expectedVin, List<FscImportReplyItem> dest)
        {
            ValidateXmlWithoutDtd(xmlText);
            bool foundAny = false;
            System.Xml.XmlReaderSettings settings = new System.Xml.XmlReaderSettings();
            settings.DtdProcessing = System.Xml.DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.IgnoreComments = true;
            settings.IgnoreWhitespace = true;

            try {
                using (System.IO.StringReader sr = new System.IO.StringReader(xmlText))
                using (System.Xml.XmlReader reader = System.Xml.XmlReader.Create(sr, settings)) {
                    bool inProvided = false;
                    bool inSwId = false;
                    bool inFscItem = false;
                    string currentLeaf = null;
                    StringBuilder leafBuffer = new StringBuilder();
                    string vinShort = null;
                    string diagnoseAddr = null;
                    string appNo = null;
                    string upgIdx = null;
                    string fscB64 = null;
                    string certB64 = null;

                    while (reader.Read()) {
                        if (reader.NodeType == System.Xml.XmlNodeType.Element) {
                            string local = reader.LocalName;
                            if (String.Equals(local, "fscProvided", StringComparison.OrdinalIgnoreCase)
                                || String.Equals(local, "typeFSCProvided", StringComparison.OrdinalIgnoreCase)) {
                                inProvided = true;
                                inSwId = false;
                                inFscItem = false;
                                currentLeaf = null;
                                vinShort = null;
                                diagnoseAddr = null;
                                appNo = null;
                                upgIdx = null;
                                fscB64 = null;
                                certB64 = null;
                            }
                            else if (inProvided) {
                                if (String.Equals(local, "fscItem", StringComparison.OrdinalIgnoreCase)) inFscItem = true;
                                else if (String.Equals(local, "swID", StringComparison.OrdinalIgnoreCase)) inSwId = true;
                                else if (!reader.IsEmptyElement && IsFscLeafElement(local, inFscItem, inSwId)) {
                                    currentLeaf = local;
                                    leafBuffer.Length = 0;
                                }
                            }
                        }
                        else if ((reader.NodeType == System.Xml.XmlNodeType.Text || reader.NodeType == System.Xml.XmlNodeType.CDATA)
                                 && inProvided && currentLeaf != null) {
                            leafBuffer.Append(reader.Value);
                        }
                        else if (reader.NodeType == System.Xml.XmlNodeType.EndElement && inProvided) {
                            string local = reader.LocalName;
                            if (currentLeaf != null && String.Equals(local, currentLeaf, StringComparison.OrdinalIgnoreCase)) {
                                string text = leafBuffer.ToString().Trim();
                                if (String.Equals(local, "vinShort", StringComparison.OrdinalIgnoreCase)) vinShort = text;
                                else if (inFscItem && String.Equals(local, "diagnoseAddr", StringComparison.OrdinalIgnoreCase)) diagnoseAddr = text;
                                else if (inSwId && String.Equals(local, "applicationNo", StringComparison.OrdinalIgnoreCase)) appNo = text;
                                else if (inSwId && String.Equals(local, "upgradeIndex", StringComparison.OrdinalIgnoreCase)) upgIdx = text;
                                else if (inFscItem && String.Equals(local, "fsc", StringComparison.OrdinalIgnoreCase)) fscB64 = text;
                                else if (!inFscItem && String.Equals(local, "certificate", StringComparison.OrdinalIgnoreCase)) certB64 = text;
                                currentLeaf = null;
                            }
                            else if (String.Equals(local, "swID", StringComparison.OrdinalIgnoreCase)) inSwId = false;
                            else if (String.Equals(local, "fscItem", StringComparison.OrdinalIgnoreCase)) inFscItem = false;
                            else if (String.Equals(local, "fscProvided", StringComparison.OrdinalIgnoreCase)
                                     || String.Equals(local, "typeFSCProvided", StringComparison.OrdinalIgnoreCase)) {
                                inProvided = false;
                                if (!String.IsNullOrEmpty(fscB64)) {
                                    foundAny = true;
                                    dest.Add(BuildXmlFscItem(vinShort, diagnoseAddr, appNo, upgIdx, fscB64, certB64, expectedVin));
                                }
                            }
                        }
                    }
                }
            }
            catch (System.Xml.XmlException) {
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            }
            if (!foundAny)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
        }

        private static bool IsFscLeafElement(string local, bool inFscItem, bool inSwId)
        {
            return String.Equals(local, "vinShort", StringComparison.OrdinalIgnoreCase)
                || (inFscItem && String.Equals(local, "diagnoseAddr", StringComparison.OrdinalIgnoreCase))
                || (inSwId && String.Equals(local, "applicationNo", StringComparison.OrdinalIgnoreCase))
                || (inSwId && String.Equals(local, "upgradeIndex", StringComparison.OrdinalIgnoreCase))
                || (inFscItem && String.Equals(local, "fsc", StringComparison.OrdinalIgnoreCase))
                || (!inFscItem && String.Equals(local, "certificate", StringComparison.OrdinalIgnoreCase));
        }

        private static FscImportReplyItem BuildXmlFscItem(string vinShort, string diagnoseAddr, string appNoText, string upgText, string fscB64, string certB64, string expectedVin)
        {
            byte[] fscBytes;
            try { fscBytes = Convert.FromBase64String(fscB64); }
            catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrFscInvalid")); }

            int binAppNo;
            int binUpgIdx;
            string binVin;
            byte[] unsignedData;
            byte[] signature;
            ParseBinaryFsc(fscBytes, out binAppNo, out binUpgIdx, out binVin, out unsignedData, out signature);

            if (!String.IsNullOrEmpty(appNoText)) {
                int parsedApp = ParseHexWord(appNoText);
                if (parsedApp != binAppNo) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            }
            if (!String.IsNullOrEmpty(upgText)) {
                int parsedUpg = ParseHexWord(upgText);
                if (parsedUpg != binUpgIdx) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            }

            if (!String.IsNullOrEmpty(vinShort) && !String.IsNullOrEmpty(binVin) && !VinMatches(binVin, vinShort))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));

            byte[] certBytes = null;
            if (!String.IsNullOrEmpty(certB64)) {
                try { certBytes = Convert.FromBase64String(certB64); }
                catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrFscInvalid")); }
                if (!VerifyFscCertificateAndSignature(unsignedData, signature, certBytes))
                    throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            }

            string effectiveVin = !String.IsNullOrEmpty(binVin) ? binVin : vinShort;
            if (!String.IsNullOrEmpty(expectedVin) && !String.IsNullOrEmpty(effectiveVin) && !VinMatches(expectedVin, effectiveVin))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));

            string vin7 = !String.IsNullOrEmpty(vinShort)
                ? vinShort.Trim().ToUpperInvariant()
                : (effectiveVin != null && effectiveVin.Length >= 7 ? effectiveVin.Substring(effectiveVin.Length - 7).ToUpperInvariant() : string.Empty);

            return new FscImportReplyItem {
                ApplicationNoHex = binAppNo.ToString("X4", CultureInfo.InvariantCulture),
                UpgradeIndexHex = binUpgIdx.ToString("X4", CultureInfo.InvariantCulture),
                ApplicationNumber = binAppNo,
                UpgradeIndex = binUpgIdx,
                VinShort = vin7,
                VinFull = binVin,
                DiagnoseAddr = NormalizeHexAddr(diagnoseAddr),
                FscBase64 = Convert.ToBase64String(fscBytes),
                FscBytes = fscBytes,
                CertBase64 = certBytes != null ? Convert.ToBase64String(certBytes) : null,
                CertBytes = certBytes,
                SourceLabel = "xml"
            };
        }

        private static FscImportReplyItem BuildRawFscItem(string fscName, byte[] fscBytes, List<KeyValuePair<string, byte[]>> certs, string expectedVin)
        {
            int binAppNo;
            int binUpgIdx;
            string binVin;
            byte[] unsignedData;
            byte[] signature;
            ParseBinaryFsc(fscBytes, out binAppNo, out binUpgIdx, out binVin, out unsignedData, out signature);

            if (!String.IsNullOrEmpty(expectedVin) && !String.IsNullOrEmpty(binVin) && !VinMatches(expectedVin, binVin))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));

            byte[] matchedCert = FindVerifiedCompanionCert(fscName, unsignedData, signature, certs);
            if (matchedCert == null)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            string vin7 = !String.IsNullOrEmpty(binVin)
                ? (binVin.Length >= 7 ? binVin.Substring(binVin.Length - 7).ToUpperInvariant() : binVin.ToUpperInvariant())
                : (!String.IsNullOrEmpty(expectedVin) && expectedVin.Length >= 7 ? expectedVin.Substring(expectedVin.Length - 7).ToUpperInvariant() : string.Empty);

            return new FscImportReplyItem {
                ApplicationNoHex = binAppNo.ToString("X4", CultureInfo.InvariantCulture),
                UpgradeIndexHex = binUpgIdx.ToString("X4", CultureInfo.InvariantCulture),
                ApplicationNumber = binAppNo,
                UpgradeIndex = binUpgIdx,
                VinShort = vin7,
                VinFull = binVin,
                DiagnoseAddr = "00",
                FscBase64 = Convert.ToBase64String(fscBytes),
                FscBytes = fscBytes,
                CertBase64 = Convert.ToBase64String(matchedCert),
                CertBytes = matchedCert,
                SourceLabel = System.IO.Path.GetFileName(fscName)
            };
        }

        private static byte[] FindVerifiedCompanionCert(string fscName, byte[] unsignedData, byte[] signature, List<KeyValuePair<string, byte[]>> certs)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(fscName ?? string.Empty);
            for (int i = 0; i < certs.Count; i++) {
                string cStem = System.IO.Path.GetFileNameWithoutExtension(certs[i].Key ?? string.Empty);
                if (!String.IsNullOrEmpty(stem) && String.Equals(stem, cStem, StringComparison.OrdinalIgnoreCase)) {
                    if (VerifyFscCertificateAndSignature(unsignedData, signature, certs[i].Value))
                        return certs[i].Value;
                }
            }
            for (int i = 0; i < certs.Count; i++) {
                if (VerifyFscCertificateAndSignature(unsignedData, signature, certs[i].Value))
                    return certs[i].Value;
            }
            return null;
        }

        internal static void ParseBinaryFsc(byte[] data, out int appNo, out int upgIdx, out string vin, out byte[] unsignedData, out byte[] signature)
        {
            const int MinimalSize = 179;
            const int SignatureSize = 128;
            if (data == null || data.Length < MinimalSize)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            int reqSize = MinimalSize;
            appNo = (data[2] << 8) | data[3];
            upgIdx = (data[4] << 8) | data[5];

            byte reqIdType = data[14];
            int reqIdLen;
            if (reqIdType == 0 || reqIdType == 3) reqIdLen = 4;
            else if (reqIdType == 1) reqIdLen = 2;
            else if (reqIdType == 2) reqIdLen = 5;
            else throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            int pos = 23 + reqIdLen;
            reqSize += reqIdLen - 2;
            if (pos >= data.Length || reqSize > data.Length)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            byte individType = data[pos++];
            int individLen;
            if (individType == 0) individLen = 0;
            else if (individType == 1) individLen = 7;
            else if (individType == 2) individLen = 17;
            else throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            reqSize += individLen;
            if (pos + individLen > data.Length || reqSize > data.Length)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            vin = individLen > 0 ? Encoding.ASCII.GetString(data, pos, individLen).Trim('\0', ' ') : string.Empty;
            pos += individLen;

            int valStart = pos;
            while (pos < data.Length && data[pos] != 0) {
                do {
                    pos++;
                    if (pos >= data.Length) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
                    int len = data[pos++];
                    if (len > 0) pos += len;
                    if (pos >= data.Length) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
                } while (data[pos] != 0);
                pos++;
            }
            if (pos >= data.Length) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            pos++;
            reqSize += (pos - valStart) - 3;
            if (pos > data.Length || reqSize > data.Length)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            pos += 8;
            if (pos + 13 >= data.Length)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            int creationLen = data[pos + 12] == 90 ? 14 : 18;
            pos += creationLen;
            reqSize += creationLen - 14;
            if (pos > data.Length || reqSize > data.Length)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            int extStart = pos;
            while (pos < data.Length && data[pos] != 0) {
                int extHdrLen = data[pos] & 127;
                int afterHdr = pos + extHdrLen;
                if (afterHdr >= data.Length) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
                int extDataLen = data[afterHdr];
                int nextPos = afterHdr + extDataLen;
                if (nextPos <= pos || nextPos > data.Length) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
                pos = nextPos;
            }
            if (pos >= data.Length) throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            pos++;
            reqSize += (pos - extStart) - 1;
            if (pos + SignatureSize != data.Length)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));

            signature = new byte[SignatureSize];
            Buffer.BlockCopy(data, pos, signature, 0, SignatureSize);
            unsignedData = new byte[pos];
            Buffer.BlockCopy(data, 0, unsignedData, 0, pos);
        }

        private static bool VerifyFscCertificateAndSignature(byte[] unsignedData, byte[] signature, byte[] certBytes)
        {
            if (unsignedData == null || signature == null || certBytes == null || certBytes.Length == 0)
                return false;
            try {
                using (System.Security.Cryptography.X509Certificates.X509Certificate2 cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(certBytes)) {
                    System.Security.Cryptography.RSACryptoServiceProvider rsa = cert.PublicKey != null ? (cert.PublicKey.Key as System.Security.Cryptography.RSACryptoServiceProvider) : null;
                    if (rsa == null) return false;
                    string md5Oid = System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5");
                    return rsa.VerifyData(unsignedData, md5Oid, signature);
                }
            }
            catch (Exception) {
                return false;
            }
        }

        private static int ParseHexWord(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            int value;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value) || value < 0 || value > 0xFFFF)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            return value;
        }

        private static string NormalizeHexAddr(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return "00";
            string s = raw.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            int value;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value) || value < 0 || value > 0xFFFF)
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            return value.ToString("X2", CultureInfo.InvariantCulture);
        }

        internal static bool VinMatches(string a, string b)
        {
            if (String.IsNullOrEmpty(a) || String.IsNullOrEmpty(b)) return false;
            string left = a.Trim().ToUpperInvariant();
            string right = b.Trim().ToUpperInvariant();
            if (String.Equals(left, right, StringComparison.Ordinal)) return true;
            if (left.Length == 7 && right.Length == 17) return right.EndsWith(left, StringComparison.Ordinal);
            if (right.Length == 7 && left.Length == 17) return left.EndsWith(right, StringComparison.Ordinal);
            return false;
        }

        private static bool IsSingleUpgradeMinFlow(AuthRequest request)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return false;
            try {
                JsonObject obj = StrictJson.ParseObject(request.Payload);
                string flow = RequestSummaryHelper.GetStringIgnoreCase(obj, "flow");
                return String.Equals(flow, "ActivateHeadUnit", StringComparison.OrdinalIgnoreCase)
                    || String.Equals(flow, "HddDownloadFsc", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        private static bool IsTopLevelRequireCert(AuthRequest request)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return false;
            try {
                JsonObject obj = StrictJson.ParseObject(request.Payload);
                JsonNode reqCert = RequestSummaryHelper.GetValueIgnoreCase(obj, "requireCert");
                bool? b = reqCert != null ? reqCert.AsBoolean() : null;
                return b.HasValue && b.Value;
            }
            catch (Exception) { return false; }
        }

        private static List<KeyValuePair<int, int>> ExtractNeededFscPairs(AuthRequest request, out HashSet<int> requireCertAppNos)
        {
            List<KeyValuePair<int, int>> needed = new List<KeyValuePair<int, int>>();
            requireCertAppNos = new HashSet<int>();
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return needed;
            try {
                JsonObject obj = StrictJson.ParseObject(request.Payload);
                JsonArray arr = RequestSummaryHelper.GetValueIgnoreCase(obj, "needed") as JsonArray;
                if (arr == null) return needed;
                for (int i = 0; i < arr.Count; i++) {
                    JsonObject item = arr[i] as JsonObject;
                    if (item == null) continue;
                    string appNoText = RequestSummaryHelper.GetStringIgnoreCase(item, "appNo");
                    if (String.IsNullOrWhiteSpace(appNoText)) continue;
                    int appNo = ParseHexWord(appNoText);
                    string upgText = RequestSummaryHelper.GetStringIgnoreCase(item, "upgradeIndex");
                    int upg = String.IsNullOrWhiteSpace(upgText) ? 0 : ParseHexWord(upgText);
                    needed.Add(new KeyValuePair<int, int>(appNo, upg));
                    JsonNode reqCert = RequestSummaryHelper.GetValueIgnoreCase(item, "requireCert");
                    if (reqCert != null && reqCert.AsBoolean() == true)
                        requireCertAppNos.Add(appNo);
                }
            }
            catch (Exception) { }
            return needed;
        }

        private static HashSet<string> ExtractNeededFscIds(AuthRequest request, out HashSet<string> requireCertIds)
        {
            HashSet<string> needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            requireCertIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return needed;
            try {
                JsonObject obj = StrictJson.ParseObject(request.Payload);
                JsonArray arr = RequestSummaryHelper.GetValueIgnoreCase(obj, "needed") as JsonArray;
                if (arr == null) return needed;
                for (int i = 0; i < arr.Count; i++) {
                    JsonObject item = arr[i] as JsonObject;
                    if (item == null) continue;
                    string appNo = RequestSummaryHelper.GetStringIgnoreCase(item, "appNo");
                    string upg = RequestSummaryHelper.GetStringIgnoreCase(item, "upgradeIndex");
                    if (!String.IsNullOrEmpty(appNo)) {
                        string key = (appNo + (upg ?? "0000")).ToUpperInvariant();
                        needed.Add(key);
                        JsonNode reqCert = RequestSummaryHelper.GetValueIgnoreCase(item, "requireCert");
                        if (reqCert != null && reqCert.AsBoolean() == true)
                            requireCertIds.Add(key);
                    }
                }
            }
            catch (Exception) { }
            return needed;
        }

        private static List<FscImportReplyItem> FilterMatchingFscItems(List<FscImportReplyItem> candidates, string expectedVin,
            HashSet<string> neededIds, List<KeyValuePair<int, int>> neededPairs, HashSet<string> requireCertIds, HashSet<int> requireCertAppNos,
            bool requireAllCerts)
        {
            List<FscImportReplyItem> result = new List<FscImportReplyItem>();
            Dictionary<string, int> indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<string> missingCertKeys = new List<string>();
            for (int i = 0; i < candidates.Count; i++) {
                FscImportReplyItem item = candidates[i];
                if (!String.IsNullOrEmpty(expectedVin)) {
                    string candidateVin = !String.IsNullOrEmpty(item.VinFull) ? item.VinFull : item.VinShort;
                    if (!String.IsNullOrEmpty(candidateVin) && !VinMatches(expectedVin, candidateVin)) continue;
                }
                if (neededPairs != null && neededPairs.Count > 0) {
                    bool matchedPair = false;
                    for (int n = 0; n < neededPairs.Count; n++) {
                        if (item.ApplicationNumber == neededPairs[n].Key && item.UpgradeIndex >= neededPairs[n].Value) {
                            matchedPair = true;
                            break;
                        }
                    }
                    if (!matchedPair) continue;
                }
                string key = item.ApplicationNoHex + item.UpgradeIndexHex;
                if (neededIds != null && neededIds.Count > 0 && !neededIds.Contains(key)) continue;
                bool certRequired = requireAllCerts
                    || (requireCertIds != null && requireCertIds.Contains(key))
                    || (requireCertAppNos != null && requireCertAppNos.Contains(item.ApplicationNumber));
                if (certRequired && (item.CertBytes == null || item.CertBytes.Length == 0)) {
                    missingCertKeys.Add(key);
                    continue;
                }
                int existingIdx;
                if (!indexByKey.TryGetValue(key, out existingIdx)) {
                    indexByKey[key] = result.Count;
                    result.Add(item);
                } else if ((result[existingIdx].CertBytes == null || result[existingIdx].CertBytes.Length == 0)
                    && item.CertBytes != null && item.CertBytes.Length > 0) {
                    result[existingIdx] = item;
                }
            }
            if ((neededIds != null && neededIds.Count > 0) || (neededPairs != null && neededPairs.Count > 0)) {
                for (int i = 0; i < missingCertKeys.Count; i++) {
                    if (!indexByKey.ContainsKey(missingCertKeys[i]))
                        throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
                }
            } else if (requireAllCerts && result.Count == 0 && missingCertKeys.Count > 0) {
                throw new InvalidOperationException(Strings.Get("ErrFscInvalid"));
            }
            return result;
        }

        private static void ValidateEcuValidationStatus(JsonObject obj)
        {
            string err = RequestSummaryHelper.GetStringIgnoreCase(obj, "errorMessage");
            string errCode = RequestSummaryHelper.GetStringIgnoreCase(obj, "errorCode");
            if (!String.IsNullOrEmpty(err) || !String.IsNullOrEmpty(errCode)) {
                JsonNode certs = RequestSummaryHelper.GetValueIgnoreCase(obj, "bindings");
                if (certs == null) certs = RequestSummaryHelper.GetValueIgnoreCase(obj, "certificates");
                if (certs == null) certs = RequestSummaryHelper.GetValueIgnoreCase(obj, "certList");
                if (certs == null) throw new InvalidOperationException(Strings.Get("ErrEcuValStatus"));
            }
            JsonNode stVal = RequestSummaryHelper.GetValueIgnoreCase(obj, "status");
            JsonObject stObj = stVal as JsonObject;
            if (stObj != null) {
                string code = RequestSummaryHelper.GetStringIgnoreCase(stObj, "code");
                if (!String.IsNullOrEmpty(code)
                    && !String.Equals(code, "0200", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(code, "200", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(code, "OK", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(code, "0", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrEcuValStatus"));
            }
            else if (stVal != null && !(stVal is JsonArray)) {
                string s = null;
                try { s = stVal.AsString(); } catch (Exception) { }
                if (!String.IsNullOrEmpty(s)
                    && !String.Equals(s, "OK", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(s, "SUCCESS", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(s, "200", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(s, "0200", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrEcuValStatus"));
            }
        }

        private static string FindVinRecursive(JsonNode value)
        {
            JsonObject obj = value as JsonObject;
            if (obj != null) {
                string direct = RequestSummaryHelper.FindVinIgnoreCase(obj);
                if (!String.IsNullOrEmpty(direct)) return direct;
                string[] containers = { "ecuValidationResponse", "response", "data", "result", "vehicle", "bindings", "certificates", "certList", "ecus" };
                for (int i = 0; i < containers.Length; i++) {
                    JsonNode child = RequestSummaryHelper.GetValueIgnoreCase(obj, containers[i]);
                    if (child == null) continue;
                    string nested = FindVinRecursive(child);
                    if (!String.IsNullOrEmpty(nested)) return nested;
                }
            }
            JsonArray arr = value as JsonArray;
            if (arr != null) {
                for (int i = 0; i < arr.Count; i++) {
                    string nested = FindVinRecursive(arr[i]);
                    if (!String.IsNullOrEmpty(nested)) return nested;
                }
            }
            return null;
        }

        private static string GetStringIgnoreCase(JsonObject obj, string key)
        {
            return RequestSummaryHelper.GetStringIgnoreCase(obj, key);
        }

        private static void CheckBase64Bounded(string value, long maxBytes)
        {
            CheckBase64(value);
            if (((long)value.Length * 3L) / 4L > maxBytes)
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
        }

        private static long WatchFolderMonitorMaxPayloadBytes()
        {
            return ReplyFileLoader.MaxPayloadBytes;
        }

        private static void ValidateXmlWithoutDtd(string xmlText)
        {
            if (String.IsNullOrWhiteSpace(xmlText))
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            System.Xml.XmlReaderSettings settings = new System.Xml.XmlReaderSettings();
            settings.DtdProcessing = System.Xml.DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            try {
                using (System.IO.StringReader sr = new System.IO.StringReader(xmlText))
                using (System.Xml.XmlReader reader = System.Xml.XmlReader.Create(sr, settings)) {
                    while (reader.Read()) { }
                }
            }
            catch (System.Xml.XmlException) {
                throw SecurityFatal("ErrReplyFormat");
            }
        }

        private static void ValidateSafeZipEntryPath(string fullName)
        {
            if (String.IsNullOrWhiteSpace(fullName))
                throw SecurityFatal("ErrReplyFormat");
            if (fullName.IndexOf("..", StringComparison.Ordinal) >= 0)
                throw SecurityFatal("ErrReplyFormat");
            if (fullName.StartsWith("/", StringComparison.Ordinal) || fullName.StartsWith("\\", StringComparison.Ordinal) || fullName.IndexOf(':') >= 0)
                throw SecurityFatal("ErrReplyFormat");
        }

        private static string SanitizeFlatFileName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            string trimmed = name.Trim();
            if (trimmed.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return null;
            if (trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed.Contains("..")) return null;
            return trimmed;
        }

        private static byte[] ReadZipEntryBounded(System.IO.Compression.ZipArchiveEntry entry, ref long totalUncompressed)
        {
            long maxEntry = WatchFolderMonitorMaxPayloadBytes();
            if (entry.Length == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            if (entry.Length < 0 || entry.Length > maxEntry)
                throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
            using (System.IO.Stream stream = entry.Open())
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream()) {
                byte[] buffer = new byte[8192];
                int read;
                long copied = 0;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                    copied += read;
                    totalUncompressed += read;
                    if (copied > maxEntry || totalUncompressed > maxEntry * 2L)
                        throw new InvalidOperationException(Strings.Get("ErrZipTooLarge"));
                    ms.Write(buffer, 0, read);
                }
                if (ms.Length == 0)
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                return ms.ToArray();
            }
        }

        private static void ValidateZipPathVin(string fullName, string expectedVin, bool allowShortVin = false)
        {
            string[] segs = fullName.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++) {
                string seg = segs[i].Trim();
                if (seg.Length == 17 && IsAlnum17(seg)) {
                    bool matched = allowShortVin
                        ? VinMatches(expectedVin, seg)
                        : String.Equals(seg, expectedVin, StringComparison.OrdinalIgnoreCase);
                    if (!matched)
                        throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
                }
            }
        }

        private static bool IsAlnum17(string value)
        {
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
                if (!ok) return false;
            }
            return true;
        }

        private static string DecodeUtf8Strict(byte[] bytes)
        {
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(bytes, false))
            using (System.IO.StreamReader reader = new System.IO.StreamReader(ms, new UTF8Encoding(false, true), true))
                return reader.ReadToEnd();
        }

        internal static byte[] ParseProtection(AuthRequest request, string text)
        {
            if (request == null || request.Kind != "ProgrammingProtection")
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            JsonObject input = ReadObject(request.Payload);
            RequireVin(input, "VIN17", request.Vin);
            long reqVer = Integer(input, "MessageFormatVersion");
            if ((reqVer != 1 && reqVer != 2) || input["RebuildToken"] != null)
                throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
            foreach (string field in new[] { "Host", "System", "Date" }) RequireString(input, field);
            JsonArray groups = input["TokenRequests"] as JsonArray;
            if (groups == null || groups.Count != 1) throw new InvalidOperationException(Strings.Get("ErrProtNeedOneFeature"));
            JsonObject group = groups[0] as JsonObject;
            if (group == null || RequireString(group, "Type") != "vin")
                throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
            JsonArray features = group["Features"] as JsonArray;
            if (features == null || features.Count == 0)
                throw new InvalidOperationException(Strings.Get("ErrProtNeedOneFeature"));
            HashSet<long> requestedFeatures = new HashSet<long>();
            foreach (JsonNode entry in features) {
                JsonObject feature = entry as JsonObject;
                if (feature == null || feature["DiagnosisAddress"] != null || feature["ECU-UID"] != null)
                    throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
                long fid = DecodeNumber(RequireString(feature, "Feature"), Int64.MaxValue);
                if (!requestedFeatures.Add(fid))
                    throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
            }

            JsonObject response = ReadObject(text);
            RequireVin(response, "VIN17", request.Vin);
            if (Integer(response, "MessageFormatVersion") != 2)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            JsonObject status = response["Status"] as JsonObject;
            JsonArray details = status == null ? null : status["Detailed"] as JsonArray;
            if (details == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            Integer(status, "Overall");
            foreach (JsonNode entry in details) {
                JsonObject detail = entry as JsonObject;
                if (detail == null || !requestedFeatures.Contains(DecodeNumber(RequireString(detail, "Feature"), Int64.MaxValue)))
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                Integer(detail, "StatusCode");
                JsonNode address = detail["DiagnosisAddress"];
                if (address != null && address.Kind != JsonKind.Null &&
                    (address.Kind != JsonKind.String || DecodeNumber(address.AsString(), Int32.MaxValue) != 0))
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
            }
            JsonArray tokens = response["TokenPackage"] as JsonArray;
            if (tokens == null || tokens.Count != requestedFeatures.Count)
                throw new InvalidOperationException(Strings.Get("ErrProtTokenMismatch"));
            HashSet<long> seenTokens = new HashSet<long>();
            foreach (JsonNode entry in tokens) {
                JsonObject token = entry as JsonObject;
                if (token == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                long fid = DecodeNumber(RequireString(token, "Feature"), Int64.MaxValue);
                if (!requestedFeatures.Contains(fid) || !seenTokens.Add(fid))
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                JsonNode target = token["DiagnosisAddress"];
                if (target != null && (target.Kind != JsonKind.String || target.AsString() != String.Empty))
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                RequireString(token, "TokenId");
                RequireString(token, "TokenRaw");
                if (RequireString(token, "SigningCert").Length < 2)
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            }
            return new UTF8Encoding(false, true).GetBytes(text);
        }

        internal static byte[] ParseSfaPackage(AuthRequest request, string text)
        {
            if (request == null || request.Kind != "SfaPackage")
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            JsonObject input = ReadObject(request.Payload);
            RequireVin(input, "VIN17", request.Vin);
            long reqVer = Integer(input, "MessageFormatVersion");
            if ((reqVer != 1 && reqVer != 2) || input["TokenRequests"] != null)
                throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
            if (input["RebuildToken"] != null && input["RebuildToken"].Kind != JsonKind.Boolean)
                throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
            foreach (string field in new[] { "Host", "System", "Date" }) RequireString(input, field);

            JsonObject response = ReadObject(text);
            RequireVin(response, "VIN17", request.Vin);
            long version = Integer(response, "MessageFormatVersion");
            if (version != 1 && version != 2)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            JsonObject status = response["Status"] as JsonObject;
            if (status == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            long overall = Integer(status, "Overall");
            JsonNode details = status["Detailed"], tokens = response["TokenPackage"];
            if ((details != null && !(details is JsonArray)) || (tokens != null && !(tokens is JsonArray)) ||
                (overall == 0 && (details == null || tokens == null)))
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            return new UTF8Encoding(false, true).GetBytes(text);
        }

        internal static byte[] ParseNewFeature(AuthRequest request, string text)
        {
            if (request == null || request.Kind != "SfaNewFeature")
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            JsonObject input = ReadObject(request.Payload);
            RequireVin(input, "VIN17", request.Vin);
            long reqVer = Integer(input, "MessageFormatVersion");
            if (reqVer != 1 && reqVer != 2)
                throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));

            bool returnToken = true;
            JsonNode rt = input["ReturnToken"];
            if (rt != null) {
                if (rt.Kind != JsonKind.Boolean) throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
                returnToken = rt.AsBoolean() == true;
            }

            HashSet<string> targets = null;
            if (input["TokenRequests"] != null) {
                targets = CollectTargets(input);
            }

            JsonObject model = ReadObject(text);
            RequireVin(model, "VIN17", request.Vin);
            long version = Integer(model, "MessageFormatVersion");
            if (version != 1 && version != 2)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            JsonObject status = model["Status"] as JsonObject;
            if (status == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            long overall = Integer(status, "Overall");
            JsonNode detailsNode = status["Detailed"];
            if (detailsNode != null && !(detailsNode is JsonArray))
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));

            if (returnToken && overall == 0) {
                JsonArray tokens = model["TokenPackage"] as JsonArray;
                if (tokens == null || tokens.Count == 0)
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                ValidateTokenPackage(tokens, version, targets, false);
            } else {
                JsonNode tokensNode = model["TokenPackage"];
                if (tokensNode != null && !(tokensNode is JsonArray))
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                JsonArray tokens = tokensNode as JsonArray;
                if (tokens != null && tokens.Count > 0)
                    ValidateTokenPackage(tokens, version, targets, false);
            }
            return new UTF8Encoding(false, true).GetBytes(text);
        }

        internal static byte[] ParseKdsToken(AuthRequest request, string text)
        {
            return ParseTokenCore(request, text, "KdsToken", true);
        }

        internal static byte[] ParseToken(AuthRequest request, string text)
        {
            return ParseTokenCore(request, text, "SecureToken", false);
        }

        private static byte[] ParseTokenCore(AuthRequest request, string text, string expectedKind, bool allowNonZeroStatusWithoutTokens)
        {
            if (request == null || request.Kind != expectedKind)
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            JsonObject input = ReadObject(request.Payload);
            RequireVin(input, "VIN17", request.Vin);
            long reqVer = Integer(input, "MessageFormatVersion");
            if (reqVer != 1 && reqVer != 2)
                throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));

            HashSet<string> targets = CollectTargets(input);

            JsonObject model = ReadObject(text);
            RequireVin(model, "VIN17", request.Vin);
            long version = Integer(model, "MessageFormatVersion");
            if (version != 1 && version != 2)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            JsonObject status = model["Status"] as JsonObject;
            JsonArray details = status == null ? null : status["Detailed"] as JsonArray;
            if (details == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            long overall = Integer(status, "Overall");
            foreach (JsonNode entry in details) {
                JsonObject detail = entry as JsonObject;
                if (detail == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                string address = ReadAddressForDetail(detail, version);
                if (!targets.Contains(Target(RequireString(detail, "Feature"), address)))
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                Integer(detail, version == 1 ? "Status" : "StatusCode");
            }

            JsonArray tokens = model["TokenPackage"] as JsonArray;
            if (allowNonZeroStatusWithoutTokens && overall != 0 && (tokens == null || tokens.Count == 0)) {
                return new UTF8Encoding(false, true).GetBytes(text);
            }
            if (tokens == null || tokens.Count == 0)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));

            ValidateTokenPackage(tokens, version, targets, true);
            return new UTF8Encoding(false, true).GetBytes(text);
        }

        private static HashSet<string> CollectTargets(JsonObject input)
        {
            HashSet<string> targets = new HashSet<string>(StringComparer.Ordinal);
            JsonArray groups = input["TokenRequests"] as JsonArray;
            if (groups == null || groups.Count == 0) throw new InvalidOperationException(Strings.Get("ErrRequestIncomplete"));
            foreach (JsonNode item in groups) {
                JsonObject group = item as JsonObject;
                if (group == null) throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
                string type = RequireString(group, "Type");
                if (type != "vin" && type != "ecu-uid" && type != "vin_ecu-uid")
                    throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
                JsonArray features = group["Features"] as JsonArray;
                if (features == null || features.Count == 0)
                    throw new InvalidOperationException(Strings.Get("ErrRequestIncomplete"));
                foreach (JsonNode entry in features) {
                    JsonObject feature = entry as JsonObject;
                    if (feature == null) throw new InvalidOperationException(Strings.Get("ErrRequestFormat"));
                    string featureId = RequireString(feature, "Feature");
                    string address;
                    if (type == "vin") {
                        JsonNode addrNode = feature["DiagnosisAddress"];
                        if (addrNode == null || addrNode.Kind == JsonKind.Null || (addrNode.Kind == JsonKind.String && addrNode.AsString() == String.Empty))
                            address = "*";
                        else
                            address = RequireString(feature, "DiagnosisAddress");
                    } else {
                        address = RequireString(feature, "DiagnosisAddress");
                    }
                    targets.Add(Target(featureId, address));
                }
            }
            return targets;
        }

        private static string ReadAddressForDetail(JsonObject detail, long version)
        {
            if (version == 1) {
                JsonNode d = detail["DiagAddr"];
                if (d == null || d.Kind == JsonKind.Null) return "*";
                return Integer(detail, "DiagAddr").ToString(CultureInfo.InvariantCulture);
            }
            JsonNode addr = detail["DiagnosisAddress"];
            if (addr == null || addr.Kind == JsonKind.Null) return "*";
            if (addr.Kind != JsonKind.String) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            string s = addr.AsString();
            return String.IsNullOrEmpty(s) ? "*" : s;
        }

        private static string ReadAddressForToken(JsonObject token, long version)
        {
            if (version == 1) {
                JsonNode d = token["DiagAddr"];
                if (d == null || d.Kind == JsonKind.Null) return "*";
                return Integer(token, "DiagAddr").ToString(CultureInfo.InvariantCulture);
            }
            JsonNode addr = token["DiagnosisAddress"];
            if (addr == null) return "*";
            if (addr.Kind == JsonKind.Null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            if (addr.Kind != JsonKind.String) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            string s = addr.AsString();
            return s == String.Empty ? "*" : s;
        }

        private static void ValidateTokenPackage(JsonArray tokens, long version, HashSet<string> targets, bool requireAllTargets)
        {
            HashSet<string> received = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonNode entry in tokens) {
                JsonObject token = entry as JsonObject;
                if (token == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                string address = ReadAddressForToken(token, version);
                string target = Target(RequireString(token, "Feature"), address);
                if (targets != null) {
                    if (!targets.Contains(target) || !received.Add(target))
                        throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                } else {
                    if (!received.Add(target))
                        throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                }
                RequireString(token, version == 1 ? "TokenID" : "TokenId");
                RequireString(token, version == 1 ? "TokenWithCert" : "TokenRaw");
                if (version == 2 && RequireString(token, "SigningCert").Length < 2)
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            }
            if (requireAllTargets && targets != null && !received.SetEquals(targets))
                throw new InvalidOperationException(Strings.Get("ErrMissingTargets"));
        }

        private static long Integer(JsonObject value, string key)
        {
            JsonNode item = value[key];
            if (item == null || item.Kind != JsonKind.Integer)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            long? v = item.AsInt64();
            if (!v.HasValue) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            return v.Value;
        }

        private static string Target(string feature, string address)
        {
            string f = DecodeNumber(feature, Int64.MaxValue).ToString(CultureInfo.InvariantCulture);
            string a = address == "*" ? "*" : DecodeNumber(address, Int32.MaxValue).ToString(CultureInfo.InvariantCulture);
            return f + ":" + a;
        }

        private static long DecodeNumber(string input, long max)
        {
            try {
                string value = input;
                if (value.StartsWith("+", StringComparison.Ordinal)) value = value.Substring(1);
                int radix = 10;
                if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { radix = 16; value = value.Substring(2); }
                else if (value.StartsWith("#", StringComparison.Ordinal)) { radix = 16; value = value.Substring(1); }
                else if (value.Length > 1 && value[0] == '0') {
                    bool allOctal = true;
                    for (int i = 1; i < value.Length; i++) {
                        if (value[i] < '0' || value[i] > '7') {
                            allOctal = false;
                            break;
                        }
                    }
                    if (allOctal) {
                        radix = 8;
                        value = value.Substring(1);
                    }
                }
                long result = Convert.ToInt64(value, radix);
                if (result < 0 || result > max || value.Length == 0) throw new FormatException();
                return result;
            }
            catch (Exception error) {
                if (!(error is FormatException) && !(error is OverflowException) && !(error is ArgumentException)) throw;
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }
        }

        internal static Sec4DiagReplyPayload ParseSec4DiagPayload(AuthRequest request, string text, string route)
        {
            if (request == null || request.Kind != "Sec4Diag" || (route != "CaSubCa" && route != "S29"))
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            JsonObject model = ReadObject(text);
            foreach (string name in new[] { "vin17", "certificate", "certificateChain" }) {
                foreach (JsonPropertyEntry property in model.Properties()) {
                    if (property.Name != name && String.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                }
            }
            RequireVin(model, "vin17", request.Vin);
            string cert = RequireString(model, "certificate");
            JsonArray chainNode = model["certificateChain"] as JsonArray;
            if (chainNode == null || chainNode.Count < (route == "S29" ? 2 : 1))
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            byte[] certBytes = DecodeBase64Required(cert);
            System.Security.Cryptography.X509Certificates.X509Certificate2 leafCert = null;
            try {
                if (certBytes.Length >= 4 && certBytes[0] == 0x30) {
                    leafCert = ValidateDerX509TimeWindow(certBytes);
                }
                ValidateSec4DiagRequestPublicKeyBinding(request, leafCert);
            }
            finally {
                if (leafCert != null) leafCert.Dispose();
            }

            string[] chain = new string[chainNode.Count];
            for (int i = 0; i < chainNode.Count; i++) {
                JsonNode item = chainNode[i];
                if (item.Kind != JsonKind.String || String.IsNullOrWhiteSpace(item.AsString()))
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                string entry = item.AsString();
                byte[] entryBytes = DecodeBase64Required(entry);
                if (entryBytes.Length >= 4 && entryBytes[0] == 0x30) {
                    using (ValidateDerX509TimeWindow(entryBytes)) { }
                }
                chain[i] = entry;
            }
            return new Sec4DiagReplyPayload {
                Vin17 = model["vin17"].AsString(),
                Certificate = cert,
                CertificateChain = chain
            };
        }

        private static byte[] DecodeBase64Required(string value)
        {
            try {
                byte[] decoded = Convert.FromBase64String(value);
                if (decoded.Length == 0) throw new FormatException();
                return decoded;
            }
            catch (FormatException) {
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }
        }

        private static System.Security.Cryptography.X509Certificates.X509Certificate2 ValidateDerX509TimeWindow(byte[] certBytes)
        {
            System.Security.Cryptography.X509Certificates.X509Certificate2 x509 = null;
            try {
                x509 = new System.Security.Cryptography.X509Certificates.X509Certificate2(certBytes);
                DateTime utcNow = DateTime.UtcNow;
                DateTime notBeforeUtc = x509.NotBefore.ToUniversalTime();
                DateTime notAfterUtc = x509.NotAfter.ToUniversalTime();
                if (utcNow.AddMinutes(5) < notBeforeUtc || utcNow > notAfterUtc) {
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                }
                return x509;
            }
            catch (Exception ex) {
                if (x509 != null) x509.Dispose();
                if (ex is InvalidOperationException) throw;
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }
        }

        private static void ValidateSec4DiagRequestPublicKeyBinding(AuthRequest request, System.Security.Cryptography.X509Certificates.X509Certificate2 leafCert)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.Payload)) return;
            JsonObject reqObj;
            try { reqObj = StrictJson.ParseObject(request.Payload); }
            catch (Exception) { return; }
            string reqPubB64 = RequestSummaryHelper.GetStringIgnoreCase(reqObj, "publicKey");
            if (String.IsNullOrWhiteSpace(reqPubB64)) return;
            byte[] reqSpki;
            try { reqSpki = Convert.FromBase64String(reqPubB64.Trim()); }
            catch (FormatException) { return; }
            if (reqSpki.Length < 16 || reqSpki[0] != 0x30) return;

            byte[] expectedKeyBytes;
            if (!TryExtractSpkiSubjectPublicKey(reqSpki, out expectedKeyBytes)) return;
            if (leafCert == null || leafCert.PublicKey == null || leafCert.PublicKey.EncodedKeyValue == null) {
                throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
            }
            byte[] actualKeyBytes = leafCert.PublicKey.EncodedKeyValue.RawData;
            if (actualKeyBytes == null || actualKeyBytes.Length != expectedKeyBytes.Length) {
                throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
            }
            for (int i = 0; i < expectedKeyBytes.Length; i++) {
                if (actualKeyBytes[i] != expectedKeyBytes[i]) {
                    throw new InvalidOperationException(Strings.Get("ErrReplyMismatch"));
                }
            }
        }

        private static bool TryExtractSpkiSubjectPublicKey(byte[] spkiDer, out byte[] keyBytes)
        {
            keyBytes = null;
            int seqContentPos;
            int seqContentLen;
            if (!TryReadDerElement(spkiDer, 0, 0x30, out seqContentPos, out seqContentLen)) return false;
            int seqEnd = seqContentPos + seqContentLen;
            if (seqEnd != spkiDer.Length) return false;

            int algContentPos;
            int algContentLen;
            if (!TryReadDerElement(spkiDer, seqContentPos, 0x30, out algContentPos, out algContentLen)) return false;
            int bitPos = algContentPos + algContentLen;

            int bitContentPos;
            int bitContentLen;
            if (!TryReadDerElement(spkiDer, bitPos, 0x03, out bitContentPos, out bitContentLen)) return false;
            if (bitContentPos + bitContentLen != seqEnd || bitContentLen < 2) return false;
            if (spkiDer[bitContentPos] != 0x00) return false;

            keyBytes = new byte[bitContentLen - 1];
            Buffer.BlockCopy(spkiDer, bitContentPos + 1, keyBytes, 0, keyBytes.Length);
            return true;
        }

        private static bool TryReadDerElement(byte[] data, int offset, byte expectedTag, out int contentOffset, out int contentLength)
        {
            contentOffset = 0;
            contentLength = 0;
            if (data == null || offset < 0 || offset + 2 > data.Length || data[offset] != expectedTag) return false;
            int lenByte = data[offset + 1];
            if ((lenByte & 0x80) == 0) {
                contentLength = lenByte;
                contentOffset = offset + 2;
            } else {
                int count = lenByte & 0x7F;
                if (count < 1 || count > 4 || offset + 2 + count > data.Length) return false;
                int acc = 0;
                for (int i = 0; i < count; i++) {
                    acc = (acc << 8) | data[offset + 2 + i];
                }
                contentLength = acc;
                contentOffset = offset + 2 + count;
            }
            return contentLength >= 0 && contentOffset + contentLength <= data.Length;
        }

        internal static object HydrateSec4DiagResponse(Sec4DiagReplyPayload payload, Type responseWrapperType)
        {
            if (payload == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            if (responseWrapperType == null) return payload;
            object wrapper = Activator.CreateInstance(responseWrapperType);
            PropertyInfo responseProp = responseWrapperType.GetProperty("Response", BindingFlags.Instance | BindingFlags.Public);
            if (responseProp == null || !responseProp.CanWrite)
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            object responseObj = Activator.CreateInstance(responseProp.PropertyType);
            NativeResultReader.TrySetProperty(responseObj, "Vin17", payload.Vin17);
            NativeResultReader.TrySetProperty(responseObj, "Certificate", payload.Certificate);
            NativeResultReader.TrySetProperty(responseObj, "CertificateChain", payload.CertificateChain);
            responseProp.SetValue(wrapper, responseObj, null);
            return wrapper;
        }

        internal static JsonObject ReadObject(string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            string trimmed = text.TrimStart();
            bool isBundle = trimmed.StartsWith("{\"__bridgeBundle\":", StringComparison.Ordinal);
            long maxChars = isBundle ? (ReplyFileLoader.MaxPayloadBytes * 3L) : ReplyFileLoader.MaxPayloadBytes;
            if (text.Length > maxChars)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            try {
                return StrictJson.ParseObject(text);
            }
            catch (JsonFormatException) {
                throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
            }
        }

        internal static string RequireString(JsonObject model, string key)
        {
            JsonNode value = model[key];
            if (value == null || value.Kind != JsonKind.String || String.IsNullOrWhiteSpace(value.AsString()))
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
            return value.AsString();
        }

        internal static void RequireVin(JsonObject model, string key, string expected)
        {
            if (String.IsNullOrWhiteSpace(expected) || !String.Equals(RequireString(model, key), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
        }

        private static void CheckBase64(string value)
        {
            try { if (Convert.FromBase64String(value).Length == 0) throw new FormatException(); }
            catch (FormatException) { throw new InvalidOperationException(Strings.Get("ErrReplyFormat")); }
        }
    }
}
