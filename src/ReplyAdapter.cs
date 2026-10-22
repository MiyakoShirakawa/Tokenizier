using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BMW.Rheingold.InfoProvider.Sec4Diag.Models;

namespace Bridge.IstaManualAuth
{
    internal sealed class PreparedReply
    {
        internal Sec4DiagResponseData CertificateResponse;
        internal byte[] TokenBytes;
    }
    internal static class ReplyAdapter
    {
        internal static byte[] ParseToken(AuthRequest request, string text)
        {
            if (request == null || request.Kind != "SecureToken") throw new InvalidOperationException("无法匹配认证请求。");
            request.Verify();
            JObject input = ReadObject(request.Payload);
            RequireVin(input, "VIN17", request.Vin);
            if (Integer(input,"MessageFormatVersion") != 2) throw new InvalidOperationException("请求格式不正确。");
            HashSet<string> targets = new HashSet<string>(StringComparer.Ordinal);
            JArray groups = input["TokenRequests"] as JArray;
            if (groups == null || groups.Count == 0) throw new InvalidOperationException("请求内容不完整。");
            foreach (JToken item in groups) {
                JObject group = item as JObject;
                if (group == null) throw new InvalidOperationException("请求格式不正确。");
                string type = RequireString(group,"Type");
                if (type != "vin" && type != "ecu-uid" && type != "vin_ecu-uid") throw new InvalidOperationException("请求格式不正确。");
                JArray features = group["Features"] as JArray;
                if (features == null || features.Count == 0) throw new InvalidOperationException("请求内容不完整。");
                foreach (JToken entry in features) {
                    JObject feature = entry as JObject;
                    if (feature == null) throw new InvalidOperationException("请求格式不正确。");
                    targets.Add(Target(RequireString(feature,"Feature"),RequireString(feature,"DiagnosisAddress")));
                }
            }
            JObject model = ReadObject(text);
            RequireVin(model,"VIN17",request.Vin);
            long version = Integer(model,"MessageFormatVersion");
            if (version != 1 && version != 2) throw new InvalidOperationException("回复格式不正确。");
            JObject status = model["Status"] as JObject;
            JArray details = status == null ? null : status["Detailed"] as JArray;
            if (details == null) throw new InvalidOperationException("回复内容不完整。");
            Integer(status,"Overall");
            foreach (JToken entry in details) {
                JObject detail = entry as JObject;
                if (detail == null) throw new InvalidOperationException("回复格式不正确。");
                string address = version == 1 ? Integer(detail,"DiagAddr").ToString(CultureInfo.InvariantCulture) : RequireString(detail,"DiagnosisAddress");
                if (!targets.Contains(Target(RequireString(detail,"Feature"),address))) throw new InvalidOperationException("回复与认证请求不匹配。");
                Integer(detail,version == 1 ? "Status" : "StatusCode");
            }
            JArray tokens = model["TokenPackage"] as JArray;
            if (tokens == null || tokens.Count == 0) throw new InvalidOperationException("回复内容不完整。");
            HashSet<string> received = new HashSet<string>(StringComparer.Ordinal);
            foreach (JToken entry in tokens) {
                JObject token = entry as JObject;
                if (token == null) throw new InvalidOperationException("回复格式不正确。");
                string address = version == 1 ? Integer(token,"DiagAddr").ToString(CultureInfo.InvariantCulture) : RequireString(token,"DiagnosisAddress");
                string target = Target(RequireString(token,"Feature"),address);
                if (!targets.Contains(target) || !received.Add(target)) throw new InvalidOperationException("回复与认证请求不匹配。");
                RequireString(token,version == 1 ? "TokenID" : "TokenId");
                RequireString(token,version == 1 ? "TokenWithCert" : "TokenRaw");
                if (version == 2 && RequireString(token,"SigningCert").Length < 2) throw new InvalidOperationException("回复内容不完整。");
            }
            return new UTF8Encoding(false,true).GetBytes(text);
        }

        private static long Integer(JObject value, string key)
        {
            JToken item = value[key];
            if (item == null || item.Type != JTokenType.Integer) throw new InvalidOperationException("回复内容不完整。");
            try { return checked((long)item); }
            catch (Exception error) { if (!(error is OverflowException) && !(error is FormatException)) throw; throw new InvalidOperationException("回复格式不正确。"); }
        }

        private static string Target(string feature,string address)
        {
            return DecodeNumber(feature,Int64.MaxValue).ToString(CultureInfo.InvariantCulture) + ":" + DecodeNumber(address,Int32.MaxValue).ToString(CultureInfo.InvariantCulture);
        }

        private static long DecodeNumber(string input,long max)
        {
            try {
                string value=input;
                if (value.StartsWith("+",StringComparison.Ordinal)) value=value.Substring(1);
                int radix=10;
                if (value.StartsWith("0x",StringComparison.OrdinalIgnoreCase)) {radix=16;value=value.Substring(2);}
                else if (value.StartsWith("#",StringComparison.Ordinal)) {radix=16;value=value.Substring(1);}
                else if (value.Length>1 && value[0]=='0') {radix=8;value=value.Substring(1);}
                long result=Convert.ToInt64(value,radix);
                if (result<0 || result>max || value.Length==0) throw new FormatException();
                return result;
            }
            catch (Exception error) { if (!(error is FormatException) && !(error is OverflowException) && !(error is ArgumentException)) throw; throw new InvalidOperationException("回复格式不正确。"); }
        }
        internal static Sec4DiagResponseData ParseSec4Diag(AuthRequest request, string text, string route)
        {
            if (request == null || request.Kind != "Sec4Diag" || (route != "CaSubCa" && route != "S29"))
                throw new InvalidOperationException("无法匹配认证请求。");
            request.Verify();
            JObject model = ReadObject(text);
            foreach(string name in new[] {"vin17","certificate","certificateChain"})
                foreach(JProperty property in model.Properties())
                    if(property.Name!=name && String.Equals(property.Name,name,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("回复格式不正确。");
            RequireVin(model, "vin17", request.Vin);
            RequireString(model, "certificate");
            JArray chain = model["certificateChain"] as JArray;
            if (chain == null || chain.Count < (route == "S29" ? 2 : 1))
                throw new InvalidOperationException("回复内容不完整。");
            CheckBase64((string)model["certificate"]);
            foreach (JToken cert in chain) {
                if (cert.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)cert))
                    throw new InvalidOperationException("回复内容不完整。");
                CheckBase64((string)cert);
            }
            return model.ToObject<Sec4DiagResponseData>(JsonSerializer.Create(new JsonSerializerSettings {
                TypeNameHandling = TypeNameHandling.None, MetadataPropertyHandling = MetadataPropertyHandling.Ignore
            }));
        }

        internal static JObject ReadObject(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 1024 * 1024)
                throw new InvalidOperationException("回复内容不完整。");
            try {
                using (StringReader input = new StringReader(text.TrimStart('\ufeff')))
                using (JsonTextReader reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 }) {
                    JObject model = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    if (reader.Read()) throw new JsonReaderException("Trailing content");
                    return model;
                }
            }
            catch (JsonException) { throw new InvalidOperationException("回复格式不正确。"); }
        }

        internal static string RequireString(JObject model, string key)
        {
            JToken value = model[key];
            if (value == null || value.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)value))
                throw new InvalidOperationException("回复内容不完整。");
            return (string)value;
        }

        internal static void RequireVin(JObject model, string key, string expected)
        {
            if (String.IsNullOrWhiteSpace(expected) || !String.Equals(RequireString(model, key), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("回复与当前车辆不匹配。");
        }

        private static void CheckBase64(string value)
        {
            try { if (Convert.FromBase64String(value).Length == 0) throw new FormatException(); }
            catch (FormatException) { throw new InvalidOperationException("回复格式不正确。"); }
        }
    }
}
