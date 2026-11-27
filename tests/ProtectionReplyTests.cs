using System;
using System.Text;
using Newtonsoft.Json.Linq;
using Bridge.IstaManualAuth;

internal static class ProtectionReplyTests
{
    private const string Vin="TEST0000000000000";
    internal const string Request="{\"VIN17\":\"TEST0000000000000\",\"Host\":\"TEST\",\"System\":\"ISTA\",\"MessageFormatVersion\":2,\"Date\":\"20261023000000Z\",\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x100\",\"FeatureSpecificFields\":[{\"Tag\":1,\"Value\":\"0x0102\"}]}]}]}";
    internal const string Reply="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x100\",\"DiagnosisAddress\":\"\",\"TokenId\":\"TEST\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
    private static int count;
    private static AuthRequest Create(string text,string kind="ProgrammingProtection")
    {return AuthRequest.Create(kind,text,Encoding.UTF8.GetBytes(text),Vin,"request.json");}
    private static string Change(string text,Action<JObject> edit)
    {JObject model=JObject.Parse(text);edit(model);return model.ToString();}
    private static JObject Feature(JObject model) {return (JObject)model["TokenRequests"][0]["Features"][0];}
    private static JObject Token(JObject model) {return (JObject)model["TokenPackage"][0];}
    private static void Check(bool value,string label)
    {if(!value) throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    private static void Reject(Action action,string label,string message=null)
    {try {action();} catch(InvalidOperationException error) {Check(message==null || error.Message==message,label);return;}throw new Exception("Expected rejection: "+label);}
    private static void Accept(string request,string reply,string label)
    {Check(Encoding.UTF8.GetString(ReplyAdapter.ParseProtection(Create(request),reply))==reply,label);}
    internal static int Run(string root)
    {
        count=0;
        Accept(Request,Reply,"protection preserves complete response without constructing a token");
        Accept(Request,Change(Reply,delegate(JObject m) {Token(m).Remove("DiagnosisAddress");}),"missing vehicle-token address retains native empty default");
        Accept(Request,Change(Reply,delegate(JObject m) {Token(m)["Feature"]="256";}),"protection feature identity compares numeric forms");
        Accept(Request,Change(Reply,delegate(JObject m) {m["Status"]["Overall"]=6;}),"protection preserves native nonzero overall status");
        string detailed=Change(Reply,delegate(JObject m) {m["Status"]["Detailed"]=JArray.Parse("[{\"Feature\":\"256\",\"StatusCode\":0}]");});
        Accept(Request,detailed,"vehicle feature status may omit ECU address");
        Accept(Request,Change(detailed,delegate(JObject m) {m["Status"]["Detailed"][0]["DiagnosisAddress"]="0x00";}),"vehicle status retains native no-address sentinel");
        Accept(Request,Change(detailed,delegate(JObject m) {m["Status"]["Detailed"][0]["DiagnosisAddress"]=JValue.CreateNull();}),"vehicle status null address follows native no-address branch");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request,"SecureToken"),Reply);},"direct route cannot infer programming protection from missing addresses");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request,"SfaPackage"),Reply);},"newest-package route cannot enter protection parser");
        Reject(delegate {ReplyAdapter.ParseToken(Create(Request),Reply);},"protection context cannot enter direct parser");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Reply.Replace(Vin,"TEST0000000000001"));},"protection reply VIN must match");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request.Replace(Vin,"TEST0000000000001")),Reply);},"protection request VIN must match context");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request.Replace("\"vin\"","\"ecu-uid\"")),Reply);},"protection request requires native VIN link type");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Change(Request,delegate(JObject m) {Feature(m)["DiagnosisAddress"]="";})),Reply);},"protection request rejects ECU addressing even when empty");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Change(Request,delegate(JObject m) {Feature(m)["ECU-UID"]="0x1";})),Reply);},"protection request rejects ECU UID route fields");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Change(Request,delegate(JObject m) {((JArray)m["TokenRequests"][0]["Features"]).Add(Feature(m).DeepClone());})),Reply);},"duplicate requested feature conditions are not merged");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Change(Request,delegate(JObject m) {((JArray)m["TokenRequests"][0]["Features"]).Add(JObject.Parse("{\"Feature\":\"0x101\"}"));})),Reply);},"single vehicle token cannot cover multiple requested features");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {Token(m)["DiagnosisAddress"]=JValue.CreateNull();}));},"null vehicle-token address cannot enter native isEmpty branch");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {Token(m)["DiagnosisAddress"]="0x12";}));},"ECU-bound response cannot substitute for vehicle token");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {Token(m)["DiagnosisAddress"]="0x00";}));},"zero ECU address is not an empty vehicle-token address");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {Token(m)["Feature"]="0x101";}));},"protection response feature must match request");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {((JArray)m["TokenPackage"]).Add(Token(m).DeepClone());}));},"duplicate vehicle tokens cannot be silently selected");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {m["TokenPackage"]=new JArray();}));},"empty protection package cannot supply a token");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {m["MessageFormatVersion"]=1;}));},"protection reply requires vehicle format v2");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {Token(m).Remove("SigningCert");}));},"vehicle token requires signing material");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(Reply,delegate(JObject m) {Token(m)["TokenRaw"]="";}));},"empty vehicle token material rejected");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(detailed,delegate(JObject m) {m["Status"]["Detailed"][0]["Feature"]="257";}));},"foreign detailed-status feature rejected");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Change(detailed,delegate(JObject m) {m["Status"]["Detailed"][0]["DiagnosisAddress"]="0x12";}));},"ECU-specific detailed status cannot replace vehicle status");
        Reject(delegate {ReplyAdapter.ParseProtection(Create(Request),Reply+" {}");},"trailing protection JSON rejected");

        string direct=Change(Request,delegate(JObject m) {Feature(m)["DiagnosisAddress"]="0x12";JObject second=(JObject)Feature(m).DeepClone();second["DiagnosisAddress"]="0x13";((JArray)m["TokenRequests"][0]["Features"]).Add(second);});
        string partial=Change(Reply,delegate(JObject m) {Token(m)["DiagnosisAddress"]="0x12";});
        Reject(delegate {ReplyAdapter.ParseToken(Create(direct,"SecureToken"),partial);},"manual diagnostic route requires every requested token target","回复未包含全部请求目标。");
        string complete=Change(partial,delegate(JObject m) {JObject second=(JObject)Token(m).DeepClone();second["DiagnosisAddress"]="0x13";((JArray)m["TokenPackage"]).Add(second);});
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseToken(Create(direct,"SecureToken"),complete))==complete,"complete diagnostic target set retains native JSON");
        string partialFailure=Change(partial,delegate(JObject m) {m["Status"]["Overall"]=6;m["Status"]["Detailed"]=JArray.Parse("[{\"Feature\":\"0x100\",\"DiagnosisAddress\":\"0x13\",\"StatusCode\":1}]");});
        Reject(delegate {ReplyAdapter.ParseToken(Create(direct,"SecureToken"),partialFailure);},"native partial failure does not satisfy complete manual token delivery","回复未包含全部请求目标。");

        string multiProtReq=Change(Request,delegate(JObject m) {((JArray)m["TokenRequests"][0]["Features"]).Add(JObject.Parse("{\"Feature\":\"0x101\"}"));});
        string multiProtRep=Change(Reply,delegate(JObject m) {JObject second=(JObject)Token(m).DeepClone();second["Feature"]="0x101";((JArray)m["TokenPackage"]).Add(second);});
        Accept(multiProtReq,multiProtRep,"multi-feature programming protection succeeds when all requested features have matching vehicle tokens");
        string dec08ProtReq=Change(Request,delegate(JObject m) {Feature(m)["Feature"]="0x08";});
        string dec08ProtRep=Change(Reply,delegate(JObject m) {Token(m)["Feature"]="08";});
        Accept(dec08ProtReq,dec08ProtRep,"protection accepts leading-zero decimal 08 feature matching 0x08");
        return count;
    }
}
