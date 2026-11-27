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
    }

    internal static class ReplyAdapter
    {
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
                else if (value.Length > 1 && value[0] == '0') { radix = 8; value = value.Substring(1); }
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
            CheckBase64(cert);
            string[] chain = new string[chainNode.Count];
            for (int i = 0; i < chainNode.Count; i++) {
                JsonNode item = chainNode[i];
                if (item.Kind != JsonKind.String || String.IsNullOrWhiteSpace(item.AsString()))
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                string entry = item.AsString();
                CheckBase64(entry);
                chain[i] = entry;
            }
            return new Sec4DiagReplyPayload {
                Vin17 = model["vin17"].AsString(),
                Certificate = cert,
                CertificateChain = chain
            };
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
            if (String.IsNullOrWhiteSpace(text) || text.Length > ReplyFileLoader.MaxPayloadBytes)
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
