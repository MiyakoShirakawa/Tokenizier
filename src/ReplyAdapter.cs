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
        internal static byte[] ParseProtection(AuthRequest request,string text)
        {
            if(request==null || request.Kind!="ProgrammingProtection") throw new InvalidOperationException("无法匹配认证请求。");
            request.Verify();
            JObject input=ReadObject(request.Payload);
            RequireVin(input,"VIN17",request.Vin);
            if(Integer(input,"MessageFormatVersion")!=2 || input["RebuildToken"]!=null)
                throw new InvalidOperationException("请求格式不正确。");
            foreach(string field in new[] {"Host","System","Date"}) RequireString(input,field);
            JArray groups=input["TokenRequests"] as JArray;
            if(groups==null || groups.Count!=1) throw new InvalidOperationException("编程保护请求须包含一个功能。");
            JObject group=groups[0] as JObject;
            if(group==null || RequireString(group,"Type")!="vin") throw new InvalidOperationException("请求格式不正确。");
            JArray features=group["Features"] as JArray;
            if(features==null || features.Count!=1) throw new InvalidOperationException("编程保护请求须包含一个功能。");
            JObject feature=features[0] as JObject;
            if(feature==null || feature["DiagnosisAddress"]!=null || feature["ECU-UID"]!=null)
                throw new InvalidOperationException("请求格式不正确。");
            long requestedFeature=DecodeNumber(RequireString(feature,"Feature"),Int64.MaxValue);

            JObject response=ReadObject(text);
            RequireVin(response,"VIN17",request.Vin);
            if(Integer(response,"MessageFormatVersion")!=2) throw new InvalidOperationException("回复格式不正确。");
            JObject status=response["Status"] as JObject;
            JArray details=status==null?null:status["Detailed"] as JArray;
            if(details==null) throw new InvalidOperationException("回复内容不完整。");
            Integer(status,"Overall");
            foreach(JToken entry in details) {
                JObject detail=entry as JObject;
                if(detail==null || DecodeNumber(RequireString(detail,"Feature"),Int64.MaxValue)!=requestedFeature)
                    throw new InvalidOperationException("回复与认证请求不匹配。");
                Integer(detail,"StatusCode");
                JToken address=detail["DiagnosisAddress"];
                if(address!=null && address.Type!=JTokenType.Null &&
                    (address.Type!=JTokenType.String || DecodeNumber((string)address,Int32.MaxValue)!=0))
                    throw new InvalidOperationException("回复与认证请求不匹配。");
            }
            JArray tokens=response["TokenPackage"] as JArray;
            if(tokens==null || tokens.Count!=1) throw new InvalidOperationException("编程保护回复须包含一个令牌。");
            JObject token=tokens[0] as JObject;
            if(token==null || DecodeNumber(RequireString(token,"Feature"),Int64.MaxValue)!=requestedFeature)
                throw new InvalidOperationException("回复与认证请求不匹配。");
            JToken target=token["DiagnosisAddress"];
            if(target!=null && (target.Type!=JTokenType.String || (string)target!=String.Empty))
                throw new InvalidOperationException("回复与认证请求不匹配。");
            RequireString(token,"TokenId");
            RequireString(token,"TokenRaw");
            if(RequireString(token,"SigningCert").Length<2) throw new InvalidOperationException("回复内容不完整。");
            // Native processing owns the signed token and the separately supplied ECU target set.
            return new UTF8Encoding(false,true).GetBytes(text);
        }

        internal static byte[] ParseSfaPackage(AuthRequest request,string text)
        {
            if(request==null || request.Kind!="SfaPackage") throw new InvalidOperationException("无法匹配认证请求。");
            request.Verify();
            JObject input=ReadObject(request.Payload);
            RequireVin(input,"VIN17",request.Vin);
            if(Integer(input,"MessageFormatVersion")!=2 || input["TokenRequests"]!=null ||
                input["RebuildToken"]==null || input["RebuildToken"].Type!=JTokenType.Boolean)
                throw new InvalidOperationException("请求格式不正确。");
            foreach(string field in new[] {"Host","System","Date"}) RequireString(input,field);
            JObject response=ReadObject(text);
            RequireVin(response,"VIN17",request.Vin);
            long version=Integer(response,"MessageFormatVersion");
            if(version!=1 && version!=2) throw new InvalidOperationException("回复格式不正确。");
            JObject status=response["Status"] as JObject;
            if(status==null) throw new InvalidOperationException("回复内容不完整。");
            long overall=Integer(status,"Overall");
            JToken details=status["Detailed"],tokens=response["TokenPackage"];
            if((details!=null && !(details is JArray)) || (tokens!=null && !(tokens is JArray)) ||
                (overall==0 && (details==null || tokens==null)))
                throw new InvalidOperationException("回复内容不完整。");
            // Vehicle-package requests carry no target list. Native SFA owns package/status interpretation.
            return new UTF8Encoding(false,true).GetBytes(text);
        }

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
            if(!received.SetEquals(targets)) throw new InvalidOperationException("回复未包含全部请求目标。");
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
