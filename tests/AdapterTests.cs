using System;
using System.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using BMW.Rheingold.CoreFramework.Contracts.Vehicle;
using BMW.Rheingold.InfoProvider;
using BMW.Rheingold.InfoProvider.Sec4Diag.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Bridge.IstaManualAuth;

internal static class AdapterTests
{
    private static int count;
    private const string Vin="TEST0000000000000";
    private const string TokenRequest="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
    private const string TokenReply="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
    private const string CertificateReply="{\"vin17\":\"TEST0000000000000\",\"certificate\":\"AA==\",\"certificateChain\":[\"AQ==\"]}";
    private static AuthRequest Token() {return AuthRequest.Create("SecureToken",TokenRequest,Encoding.UTF8.GetBytes(TokenRequest),Vin,"native-request.json");}
    private static Sec4DiagResponseData ParseSec4DiagDto(AuthRequest req, string reply, string route)
    {
        var payload = ReplyAdapter.ParseSec4DiagPayload(req, reply, route);
        var wrapper = (WebCallResponse<Sec4DiagResponseData>)ReplyAdapter.HydrateSec4DiagResponse(payload, typeof(WebCallResponse<Sec4DiagResponseData>));
        return wrapper.Response;
    }
    private sealed class VehicleProxy : RealProxy
    {
        internal int Calls;
        internal VehicleProxy():base(typeof(IVehicle)) { }
        public override IMessage Invoke(IMessage message) {
            IMethodCallMessage call=(IMethodCallMessage)message;
            if(call.MethodName!="get_VIN17") throw new Exception("Only VIN reads are allowed in test.");
            Calls++;return new ReturnMessage(Vin,null,0,call.LogicalCallContext,call);
        }
    }
    private sealed class SessionContext {internal IVehicle Vehicle {get;set;}}
    private static void Check(bool result, string message)
    {
        if (!result) throw new Exception(message);
        count++;
        Console.WriteLine("PASS " + message);
    }

    private static void NativeJson()
    {
        string input = "{\"vin17\":\"TEST0000000000000\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"publicKey\":\"AA==\"}";
        AuthRequest request = AuthRequest.Create("Sec4Diag", input, Encoding.UTF8.GetBytes(input), "TEST0000000000000", "request.json");
        string reply = "{\"vin17\":\"TEST0000000000000\",\"certificate\":\"AA==\",\"certificateChain\":[\"AQ==\"]}";
        var dto = ParseSec4DiagDto(request, reply, "CaSubCa");
        Check(dto.Vin17 == request.Vin && dto.Certificate == "AA==" && dto.CertificateChain[0] == "AQ==", "complete native JSON preserves native certificate roles");
    }

    private static void Reject(Action action, string label)
    {
        try { action(); } catch (InvalidOperationException) { Check(true, label); return; }
        throw new Exception("Expected rejection: " + label);
    }

    private static void RejectionsAndToken()
    {
        string raw="{\"vin17\":\"TEST0000000000000\"}";
        AuthRequest req=AuthRequest.Create("Sec4Diag",raw,Encoding.UTF8.GetBytes(raw),"TEST0000000000000","request.json");
        string reply="{\"vin17\":\"TEST0000000000000\",\"certificate\":\"AA==\",\"certificateChain\":[\"AQ==\"]}";
        Reject(delegate { ParseSec4DiagDto(req,reply.Replace("TEST0000000000000","TEST0000000000001"),"CaSubCa"); },"wrong VIN is rejected");
        Reject(delegate { ParseSec4DiagDto(req,reply,"S29"); },"S29 requires both chain entries");
        Reject(delegate { ParseSec4DiagDto(req,reply.Replace("\"certificate\":","\"certificate\":\"AQ==\",\"certificate\":"),"CaSubCa"); },"duplicate properties are rejected");
        Reject(delegate { ParseSec4DiagDto(req,Convert.ToBase64String(Encoding.UTF8.GetBytes(reply)),"CaSubCa"); },"unconfirmed encodings do not reach native response");
        string tokenRequest="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
        string tokenReply="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
        AuthRequest token=AuthRequest.Create("SecureToken",tokenRequest,Encoding.UTF8.GetBytes(tokenRequest),req.Vin,"request.json");
        byte[] bytes=ReplyAdapter.ParseToken(token,tokenReply);
        Check(Encoding.UTF8.GetString(bytes)==tokenReply,"complete native token JSON is preserved byte for byte");
    }

    private static void TokenContracts()
    {
        AuthRequest request=Token();
        string v1="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":1,\"Status\":{\"Overall\":1,\"Detailed\":[{\"Feature\":\"1\",\"DiagAddr\":18,\"Status\":2}]},\"TokenPackage\":[{\"Feature\":\"1\",\"DiagAddr\":18,\"TokenID\":\"123\",\"TokenWithCert\":\"0x1234\"}]}";
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseToken(request,v1))==v1,"native v1 uses its own fields and retains nonzero status");
        string equivalent=TokenReply.Replace("0x12\"","022\"").Replace("0x1\"","+1\"");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseToken(request,equivalent))==equivalent,"native numeric encodings correlate without rewriting payload");
        string dec08Req="{\"VIN17\":\""+Vin+"\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x09\",\"DiagnosisAddress\":\"0x08\",\"ECU-UID\":\"0x1234\"}]}]}";
        string dec08Rep="{\"VIN17\":\""+Vin+"\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[{\"Feature\":\"09\",\"DiagnosisAddress\":\"08\",\"StatusCode\":0}]},\"TokenPackage\":[{\"Feature\":\"0009\",\"DiagnosisAddress\":\"08\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
        AuthRequest dec08Tok=AuthRequest.Create("SecureToken",dec08Req,Encoding.UTF8.GetBytes(dec08Req),Vin,"dec08.json");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseToken(dec08Tok,dec08Rep))==dec08Rep,"leading-zero decimal 08 and 09 correlate cleanly without octal FormatException");
        string dec18Rep=TokenReply.Replace("0x12\"","0018\"");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseToken(request,dec18Rep))==dec18Rep,"leading-zero decimal 0018 correlates with 0x12");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace(Vin,"TEST0000000000001"));},"token reply must match request VIN");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace("DiagnosisAddress\":\"0x12","DiagnosisAddress\":\"0x13"));},"foreign ECU is rejected");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace("Feature\":\"0x1","Feature\":\"0x2"));},"foreign feature is rejected");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace("TokenId","TokenID"));},"v2 token ID spelling is not guessed");
        Reject(delegate {ReplyAdapter.ParseToken(request,v1.Replace("TokenID","TokenId"));},"v1 token ID spelling is not guessed");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace("Version\":2","Version\":3"));},"unknown token version is rejected");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace("Overall\":0","Overall\":\"0\""));},"status type is checked");
        Reject(delegate {ReplyAdapter.ParseToken(request,TokenReply.Replace("DiagnosisAddress\":\"0x12","DiagnosisAddress\":\""));},"vehicle-level token is not coerced into ECU token");
        JObject duplicate=JObject.Parse(TokenReply);JArray package=(JArray)duplicate["TokenPackage"];package.Add(package[0].DeepClone());
        Reject(delegate {ReplyAdapter.ParseToken(request,duplicate.ToString());},"duplicate response targets are rejected");
        JObject detail=JObject.Parse(TokenReply);((JArray)detail["Status"]["Detailed"]).Add(new JObject {{"Feature","0x2"},{"DiagnosisAddress","0x12"},{"StatusCode",3}});
        Reject(delegate {ReplyAdapter.ParseToken(request,detail.ToString());},"status details must belong to requested targets");
        string multi=TokenRequest.Replace("\"ECU-UID\":\"0x1234\"}","\"ECU-UID\":\"0x1234\"},{\"Feature\":\"0x2\",\"DiagnosisAddress\":\"0x13\"}");
        AuthRequest partial=AuthRequest.Create("SecureToken",multi,Encoding.UTF8.GetBytes(multi),Vin,"request.json");
        Reject(delegate {ReplyAdapter.ParseToken(partial,TokenReply);},"partial response cannot complete all requested targets");
        Reject(delegate {ReplyAdapter.ParseToken(request,"{\"VIN17\":\""+Vin+"\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":1,\"Detailed\":[]}}");},"status-only reply cannot manufacture a response");
        Reject(delegate {ReplyAdapter.ReadObject(TokenReply+" {}");},"trailing JSON is rejected");

        string vinTokenReq = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x100\"}]}]}";
        string vinTokenRep = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x100\",\"DiagnosisAddress\":\"\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        AuthRequest vinTok = AuthRequest.Create("SecureToken", vinTokenReq, Encoding.UTF8.GetBytes(vinTokenReq), Vin, "vin-req.json");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseToken(vinTok, vinTokenRep)) == vinTokenRep, "vin-scoped SecureToken without DiagnosisAddress matches empty response address");
        Reject(delegate { ReplyAdapter.ParseToken(vinTok, vinTokenRep.Replace("\"DiagnosisAddress\":\"\"", "\"DiagnosisAddress\":\"0x12\"")); }, "vin-scoped SecureToken rejects ECU-addressed response");

        string nfReqNoRet = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"ReturnToken\":false,\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x100\"}]}]}";
        string nfRepNoTok = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[]}";
        AuthRequest nfAuth = AuthRequest.Create("SfaNewFeature", nfReqNoRet, Encoding.UTF8.GetBytes(nfReqNoRet), Vin, "nf.json");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseNewFeature(nfAuth, nfRepNoTok)) == nfRepNoTok, "SfaNewFeature ReturnToken=false accepts empty TokenPackage");

        string nfReqRet = nfReqNoRet.Replace("false", "true");
        AuthRequest nfAuthRet = AuthRequest.Create("SfaNewFeature", nfReqRet, Encoding.UTF8.GetBytes(nfReqRet), Vin, "nf2.json");
        Reject(delegate { ReplyAdapter.ParseNewFeature(nfAuthRet, nfRepNoTok); }, "SfaNewFeature ReturnToken=true rejects empty TokenPackage");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseNewFeature(nfAuthRet, vinTokenRep)) == vinTokenRep, "SfaNewFeature ReturnToken=true accepts valid token");

        string kdsErrRep = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":1,\"Detailed\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"StatusCode\":70}]}}";
        AuthRequest kdsReq = AuthRequest.Create("KdsToken", TokenRequest, Encoding.UTF8.GetBytes(TokenRequest), Vin, "kds.json");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseKdsToken(kdsReq, kdsErrRep)) == kdsErrRep, "KdsToken preserves nonzero backend error envelope for native KDS code mapping");

        string bigPad = new string('A', 2 * 1024 * 1024);
        string bigReply = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"" + bigPad + "\",\"SigningCert\":\"0xBB\"}]}";
        Check(ReplyAdapter.ParseToken(request, bigReply).Length > 2 * 1024 * 1024, "large token reply above 1MB is accepted");
    }

    private static void LocalizationAndStrictJson()
    {
        UiLanguage orig = Strings.CurrentLanguage;
        try {
            Strings.CurrentLanguage = UiLanguage.ZhCn;
            string zh = Strings.Get("Submit");
            string kdsZh = Strings.Get("BadgeKdsOffline");
            Strings.CurrentLanguage = UiLanguage.EnUs;
            string en = Strings.Get("Submit");
            string kdsEn = Strings.Get("BadgeKdsOffline");
            Strings.CurrentLanguage = UiLanguage.JaJp;
            string ja = Strings.Get("Submit");
            string kdsJa = Strings.Get("BadgeKdsOffline");
            Check(zh != en && en != ja && zh != ja &&
                kdsZh == "KDS 离线防盗" && kdsEn == "KDS Offline" && kdsJa == "KDS オフライン",
                "runtime language switcher supplies distinct ZH/EN/JA strings including BadgeKdsOffline");
        } finally { Strings.CurrentLanguage = orig; }

        bool dupThrown = false;
        try { StrictJson.ParseObject("{\"a\":1,\"a\":2}"); } catch (JsonFormatException) { dupThrown = true; }
        Check(dupThrown, "StrictJson rejects duplicate keys");
    }

    private static void CertificateExchange(string root)
    {
        string text="{\"vin17\":\""+Vin+"\",\"publicKey\":\"AA==\",\"certReqProfile\":\"crp_subCA_4ISTA\"}";
        Func<AuthRequest> request=delegate {return AuthRequest.Create("Sec4Diag",text,Encoding.UTF8.GetBytes(text),Vin,"request.json");};
        CaptureStore store=new CaptureStore(Path.Combine(root,"certificates"));
        string currentVin=Vin,currentKey="AA==",lastSaved=null; bool modified=false;
        Action verify=delegate {if(modified) throw new InvalidOperationException("request changed");};
        EntryPoints.CaptureHandler save=delegate(AuthRequest req,CaptureStore target,Func<string,PreparedReply> prepare) {
            PreparedReply reply=prepare(CertificateReply);
            return new CaptureOutcome {Action=CaptureAction.Saved,Reply=reply,SessionDirectory=lastSaved=target.Save(req,CertificateReply)};
        };
        var response=(WebCallResponse<Sec4DiagResponseData>)EntryPoints.ExchangeSec4Diag(request(),"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,save,null,typeof(WebCallResponse<Sec4DiagResponseData>));
        Check(response.Response!=null && response.IsSuccessful,"native generic wrapper recognizes a delivered response");
        Check(response.HttpStatus==null,"adapter does not manufacture HTTP status");
        var s29=ParseSec4DiagDto(request(),CertificateReply.Replace("[\"AQ==\"]","[\"AQ==\",\"Ag==\"]"),"S29");
        Check(s29.Certificate=="AA==" && s29.CertificateChain.SequenceEqual(new[] {"AQ==","Ag=="}),"S29 certificate roles retain native order");
        EntryPoints.CaptureHandler cancel=delegate(AuthRequest req,CaptureStore target,Func<string,PreparedReply> prepare) {return new CaptureOutcome {Action=CaptureAction.Cancelled};};
        try {EntryPoints.ExchangeSec4Diag(request(),"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,cancel,null,typeof(WebCallResponse<Sec4DiagResponseData>));throw new Exception("cancellation accepted");}
        catch(OperationCanceledException) {Check(true,"cancel yields no native response");}
        bool bound=false;Action boundVerify=null;AuthRequest boundRequest=request();
        EntryPoints.CaptureHandler cancelAfterBind=delegate(AuthRequest req,CaptureStore target,Func<string,PreparedReply> prepare) {
            Check(bound && Object.ReferenceEquals(req,boundRequest),"Sec4Diag exchange binds the exact request before cancelled collection");
            return cancel(req,target,prepare);
        };
        try {
            EntryPoints.ExchangeSec4Diag(boundRequest,"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,cancelAfterBind,
                delegate(AuthRequest req,Action check) {bound=Object.ReferenceEquals(req,boundRequest);boundVerify=check;},typeof(WebCallResponse<Sec4DiagResponseData>));
            throw new Exception("cancellation accepted");
        } catch(OperationCanceledException) {Check(true,"bound Sec4Diag cancellation still propagates to the original native error mapping");}
        currentKey="AQ==";
        Reject(delegate {boundVerify();},"Sec4Diag terminal context check reuses the live original public-key verifier");currentKey="AA==";
        currentVin="TEST0000000000001";
        bound=false;
        Reject(delegate {EntryPoints.ExchangeSec4Diag(request(),"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,save,
            delegate {bound=true;},typeof(WebCallResponse<Sec4DiagResponseData>));},"changed current VIN blocks delivery");
        Check(!bound,"invalid initial Sec4Diag context cannot bind a terminal request");currentVin=Vin;
        currentKey="AQ==";
        Reject(delegate {EntryPoints.ExchangeSec4Diag(request(),"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,save,null,typeof(WebCallResponse<Sec4DiagResponseData>));},"changed handler public key blocks delivery");currentKey="AA==";
        EntryPoints.CaptureHandler changeDuringWait=delegate(AuthRequest req,CaptureStore target,Func<string,PreparedReply> prepare) {CaptureOutcome outcome=save(req,target,prepare);modified=true;return outcome;};
        Reject(delegate {EntryPoints.ExchangeSec4Diag(request(),"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,changeDuringWait,null,typeof(WebCallResponse<Sec4DiagResponseData>));},"request rechecked after manual wait");modified=false;
        Check(!Directory.Exists(lastSaved),"late invalid certificate context removes committed capture files");
        EntryPoints.CaptureHandler nested=delegate(AuthRequest req,CaptureStore target,Func<string,PreparedReply> prepare) {
            Reject(delegate {EntryPoints.Collect(req,target,prepare,cancel);},"concurrent manual dialog is rejected");return cancel(req,target,prepare);
        };
        try {EntryPoints.Collect(request(),store,null,nested);} catch(OperationCanceledException) { }
        Check(((WebCallResponse<Sec4DiagResponseData>)EntryPoints.ExchangeSec4Diag(request(),"CaSubCa",delegate {return currentVin;},delegate {return currentKey;},verify,store,save,null,typeof(WebCallResponse<Sec4DiagResponseData>))).Response!=null,"cancel and failure release dialog guard");
    }

    private static void Registry(string root)
    {
        string work=Path.Combine(root,"work"),sessions=Path.Combine(root,"sessions");
        CaptureStore store=new CaptureStore(sessions);object owner=new object();string path;
        using(TokenReplyRegistry registry=new TokenReplyRegistry(store,work)) {
            Check(!registry.TryAcquire(new object(),delegate {return Vin;},out path),"independent native import retains file chooser");
            AuthRequest request=Token();registry.Reserve(owner,request,Vin);
            Reject(delegate {registry.Reserve(owner,Token(),Vin);},"one outstanding request per native session");
            Reject(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"unconfirmed native export cannot be imported");
            string saved=store.Save(request,TokenReply),export=registry.Attach(owner,saved),native=Path.Combine(export,"request.json");
            Check(store.ReadReply(request,saved)==TokenReply,"DPAPI record reads only with bound request");
            Check(!File.ReadAllText(Path.Combine(saved,"reply.dpapi")).Contains("TokenRaw"),"persistent reply is not plaintext");
            File.WriteAllText(native,"modified");
            Reject(delegate {registry.Confirm(owner,export,native);},"native copy hash must equal generated request");
            File.WriteAllBytes(native,request.PayloadBytes);registry.Confirm(owner,export,native);
            Reject(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"copied request waits for native success return");
            registry.FinishCapture(owner,export,true);
            Check(registry.HasReadyReply(owner),"ready reply flag is true before acquisition");
            Reject(delegate {registry.TryAcquire(owner,delegate {return "TEST0000000000001";},out path);},"session VIN is rechecked at import");
            Check(registry.TryAcquire(owner,delegate {return Vin;},out path) && File.ReadAllText(path)==TokenReply,"bound reply reaches an owned native-compatible path");
            Check(!registry.HasReadyReply(owner),"ready reply flag clears after acquisition");
            string lease=path;
            Reject(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"concurrent import cannot acquire same reply");
            using(TokenReplyRegistry observer=new TokenReplyRegistry(store,work)) Check(File.Exists(lease),"startup cleanup leaves active lease untouched");
            registry.SelectionFinished(lease,true);Check(File.Exists(lease),"successful selection keeps file until native parser returns");
            registry.Release(lease);Check(!Directory.Exists(Path.GetDirectoryName(lease)),"parser completion removes plaintext and ownership files");
            Reject(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"consumed reply cannot replay");
            string external=Path.Combine(root,"user-response.json");File.WriteAllText(external,"external");registry.Release(external);
            Check(File.ReadAllText(external)=="external","cleanup does not delete user response files");
            AuthRequest failed=Token();registry.Reserve(owner,failed,Vin);
            string failedExport=registry.Attach(owner,store.Save(failed,TokenReply)),failedNative=Path.Combine(failedExport,"request.json");
            File.WriteAllBytes(failedNative,failed.PayloadBytes);registry.Confirm(owner,failedExport,failedNative);registry.FinishCapture(owner,failedExport,false);
            Reject(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"native failure after copied request invalidates pending association");
            AuthRequest retry=Token();registry.Reserve(owner,retry,Vin);string retryExport=registry.Attach(owner,store.Save(retry,TokenReply)),retryNative=Path.Combine(retryExport,"request.json");
            File.WriteAllBytes(retryNative,retry.PayloadBytes);registry.Confirm(owner,retryExport,retryNative);registry.FinishCapture(owner,retryExport,true);registry.TryAcquire(owner,delegate {return Vin;},out path);
            string rejected=path;registry.SelectionFinished(rejected,false);
            Check(!Directory.Exists(Path.GetDirectoryName(rejected)),"native validation failure cleans plaintext");
            AuthRequest changed=Token();object changedOwner=new object();registry.Reserve(changedOwner,changed,Vin);
            string changedSaved=store.Save(changed,TokenReply),changedExport=registry.Attach(changedOwner,changedSaved),changedNative=Path.Combine(changedExport,"request.json");
            File.WriteAllBytes(changedNative,changed.PayloadBytes);registry.Confirm(changedOwner,changedExport,changedNative);registry.FinishCapture(changedOwner,changedExport,true);
            File.AppendAllText(Path.Combine(changedSaved,"request.json")," ");
            Reject(delegate {registry.TryAcquire(changedOwner,delegate {return Vin;},out path);},"persisted request tampering cannot be imported");
        }
        string abandoned=Path.Combine(work,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(abandoned);
        string fileName="TokenRequest_"+Vin+"_"+Guid.NewGuid().ToString("N")+"_response.json";
        File.WriteAllText(Path.Combine(abandoned,"owner.lock"),"");File.WriteAllText(Path.Combine(abandoned,fileName),TokenReply);
        File.WriteAllText(Path.Combine(abandoned,"owner.json"),JsonConvert.SerializeObject(new {owner="Bridge.IstaManualAuth.ResponseLease",schemaVersion=1,leaseId=Path.GetFileName(abandoned),fileName=fileName}));
        string unrelated=Path.Combine(work,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(unrelated);File.WriteAllText(Path.Combine(unrelated,"keep.txt"),"keep");
        using(TokenReplyRegistry registry=new TokenReplyRegistry(store,work)) {
            Check(!Directory.Exists(abandoned),"startup removes abandoned owned plaintext");
            Check(File.Exists(Path.Combine(unrelated,"keep.txt")),"startup leaves unrelated directories intact");
        }
        string malformed=Path.Combine(work,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(malformed);
        File.WriteAllText(Path.Combine(malformed,"owner.lock"),"");File.WriteAllText(Path.Combine(malformed,"owner.json"),"{\"owner\":\"Bridge.IstaManualAuth.ResponseLease\",\"schemaVersion\":\"bad\"}");
        using(TokenReplyRegistry registry=new TokenReplyRegistry(store,work)) {
            Check(Directory.Exists(malformed),"malformed ownership record cannot break startup or authorize deletion");
            AuthRequest request=Token();object holder=new object();registry.Reserve(holder,request,Vin);
            string export=registry.Attach(holder,store.Save(request,TokenReply)),native=Path.Combine(export,"request.json");
            File.WriteAllBytes(native,request.PayloadBytes);registry.Confirm(holder,export,native);registry.FinishCapture(holder,export,true);
            registry.TryAcquire(holder,delegate {return Vin;},out path);string locked=path;
            using(FileStream reader=new FileStream(locked,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                registry.Release(locked);Check(File.Exists(locked) && registry.CleanupFailures>0,"locked-file cleanup reports failure without masking native result");
            }
            using(TokenReplyRegistry restart=new TokenReplyRegistry(store,work)) Check(!Directory.Exists(Path.GetDirectoryName(locked)),"next startup completes cleanup after sharing lock ends");
            AuthRequest active=Token();object activeOwner=new object();registry.Reserve(activeOwner,active,Vin);
            string activeExport=registry.Attach(activeOwner,store.Save(active,TokenReply)),activeNative=Path.Combine(activeExport,"request.json");
            File.WriteAllBytes(activeNative,active.PayloadBytes);registry.Confirm(activeOwner,activeExport,activeNative);registry.FinishCapture(activeOwner,activeExport,true);registry.TryAcquire(activeOwner,delegate {return Vin;},out path);
            registry.Dispose();Check(!File.Exists(path),"process registry disposal cleans outstanding plaintext");
        }
    }

    private static void ContextGetter()
    {
        VehicleProxy proxy=new VehicleProxy();SessionContext context=new SessionContext {Vehicle=(IVehicle)proxy.GetTransparentProxy()};
        MethodInfo read=typeof(EntryPoints).GetMethod("SessionVin",BindingFlags.Static|BindingFlags.NonPublic);
        Check((string)read.Invoke(null,new object[] {context})==Vin && proxy.Calls==1,"native internal Vehicle getter reads VIN through IVehicle only");
    }

    private static int Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"IstaManualAdapter-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try { NativeJson(); RejectionsAndToken(); TokenContracts(); LocalizationAndStrictJson(); CertificateExchange(root); Registry(root); ContextGetter(); count+=RunPhase1AdapterTests(root); count+=ReviewTests.Run(root); count+=ResultTests.Run(root); count+=Sec4DiagResultTests.Run(root); count+=SfaPackageTests.Run(root); count+=ProtectionReplyTests.Run(root); count+=SfaPlanningTests.Run(); count+=ProtectionLifecycleTests.Run(root); Console.WriteLine("Passed " + count + " adapter checks. Synthetic evidence: "+root); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static int RunPhase1AdapterTests(string root)
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string msg) { Check(cond, msg); added++; };
        Action<Action, string> deny = delegate(Action act, string msg) { Reject(act, msg); added++; };

        string[] phase1Keys = {
            "KindSecureCoding", "KindEcuValidation", "KindFscActivate", "FilterFscReply",
            "ErrZipNoNcd", "ErrZipNoFsc", "ErrFscNeedCert", "ErrFscInvalid", "ErrFscMismatch",
            "ErrScStatus", "ErrEcuValStatus", "StatusMultiFilesSelected"
        };
        UiLanguage[] langs = { Strings.ParseLanguage("zh-CN"), Strings.ParseLanguage("en-US"), Strings.ParseLanguage("ja-JP") };
        UiLanguage origLang = Strings.CurrentLanguage;
        try {
            foreach (UiLanguage lang in langs) {
                Strings.CurrentLanguage = lang;
                foreach (string key in phase1Keys) {
                    string val = Strings.Get(key);
                    verify(!string.IsNullOrEmpty(val) && val != key, "localization has " + key + " for " + lang);
                }
            }
        }
        finally { Strings.CurrentLanguage = origLang; }

        string scReqPath = Path.Combine(root, "sc_request.json");
        string scReqJson = "{\"fa\":\"<fa/>\",\"testerNo\":\"1\",\"vpc\":\"abc\",\"calcEcuData\":{\"ecuData\":[{\"btld\":\"btld_00001234_001_001_001\",\"cafd\":[\"cafd_0000aaaa_001_001_001\",\"cafd_0000bbbb_001_001_001\"]}]}}";
        File.WriteAllText(scReqPath, scReqJson, new UTF8Encoding(false));
        AuthRequest scReq = EntryPoints.ConsumeDirectReplyAborted(null) ? null : CreateScReq(scReqPath, Vin);
        RequestSummary scSum = RequestSummaryHelper.Summarize(scReq);
        verify(scSum.KindLabel == Strings.Get("KindSecureCoding") && scSum.TargetsSummary.Contains("btld_00001234_001_001_001") && scSum.TargetsSummary.Contains("2 CAFD"),
            "SecureCoding summary extracts kind and CAFD targets");

        string sampleNcdB64 = Convert.ToBase64String(new byte[] { 0x01, 0x02, 0x03, 0x04 });
        string scGoodJson = "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\",\"errorMessage\":\"\",\"appErrorId\":\"\"},\"signedNcd\":[{\"btld\":\"btld_00001234\",\"cafd\":\"cafd_0000aaaa\",\"ncd\":\"" + sampleNcdB64 + "\"}]}";
        SecureCodingReplyPayload scFormA = ReplyAdapter.ParseSecureCoding(scReq, scGoodJson);
        verify(!scFormA.IsPrecomputedZip && scFormA.Vin17 == Vin, "SecureCoding Form A accepts valid SCB ResponseJson");

        string scUpperDataMemberJson = "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\",\"errorMessage\":\"\",\"appErrorId\":\"\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"btld_00001234\",\"CAFD-SGBM-ID\":\"cafd_0000aaaa\",\"ncd\":\"" + sampleNcdB64 + "\"}]}";
        SecureCodingReplyPayload scFormANativeKeys = ReplyAdapter.ParseSecureCoding(scReq, scUpperDataMemberJson);
        verify(!scFormANativeKeys.IsPrecomputedZip && scFormANativeKeys.Vin17 == Vin, "SecureCoding Form A accepts native BTLD-SGBM-NO and CAFD-SGBM-ID keys");

        deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, ""); }, "SecureCoding rejects empty reply");
        deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, scGoodJson.Replace(Vin, "TEST0000000000999")); }, "SecureCoding rejects VIN mismatch");
        deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, scGoodJson.Replace("\"0200\"", "\"0300\"")); }, "SecureCoding rejects non-0200 status");
        deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, "{\"vin17\":\"" + Vin + "\",\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[{\"btld\":\"b\",\"cafd\":\"c\",\"ncd\":\"" + sampleNcdB64 + "\"}]}"); }, "SecureCoding rejects duplicate JSON keys");
        deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\"},\"signedNcd\":[]}"); }, "SecureCoding rejects empty signedNcd array");
        deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, scGoodJson.Replace("\"btld_00001234\"", "\"..\\\\..\\\\evil\"")); }, "SecureCoding Form A rejects path traversal in BTLD");
        verify(scFormA.ResponseJsonText.Contains("\"BTLD-SGBM-NO\":\"btld_00001234\"") && scFormA.ResponseJsonText.Contains("\"CAFD-SGBM-ID\":\"cafd_0000aaaa\""),
            "SecureCoding Form A normalizes btld/cafd aliases into canonical DataMember keys");
        SecureCodingReplyPayload scHexVpc = ReplyAdapter.ParseSecureCoding(scReq, scUpperDataMemberJson.Replace("\"signedNcd\"", "\"vpcResponse\":\"01A2B3C4\",\"signedNcd\""));
        verify(scHexVpc.ResponseJsonText.Contains("\"vpcResponse\":\"01A2B3C4\""), "SecureCoding Form A accepts non-Base64 hex vpcResponse verbatim");
        string scOtherEcuPath = Path.Combine(root, "sc_other_ecu_req.json");
        File.WriteAllText(scOtherEcuPath, "{\"fa\":\"<fa/>\",\"testerNo\":\"1\",\"vpc\":\"abc\",\"calcEcuData\":{\"ecuData\":[{\"btld\":\"btld_00005678_001_001_001\",\"cafd\":[\"cafd_0000cccc_001_001_001\"]}]}}", new UTF8Encoding(false));
        AuthRequest scOtherEcuReq = CreateScReq(scOtherEcuPath, Vin);
        deny(delegate { ReplyAdapter.ParseSecureCoding(scOtherEcuReq, scGoodJson); }, "SecureCoding Form A rejects signedNcd belonging to different ECU BTLD/CAFD");
        string scTwoEcuPath = Path.Combine(root, "sc_two_ecu_req.json");
        File.WriteAllText(scTwoEcuPath, "{\"fa\":\"<fa/>\",\"testerNo\":\"1\",\"vpc\":\"abc\",\"calcEcuData\":{\"ecuData\":[{\"btld\":\"btld_00001234_001_001_001\",\"cafd\":[\"cafd_0000aaaa_001_001_001\"]},{\"btld\":\"btld_00005678_001_001_001\",\"cafd\":[\"cafd_0000cccc_001_001_001\"]}]}}", new UTF8Encoding(false));
        AuthRequest scTwoEcuReq = CreateScReq(scTwoEcuPath, Vin);
        deny(delegate { ReplyAdapter.ParseSecureCoding(scTwoEcuReq, scGoodJson); }, "SecureCoding Form A rejects partial signedNcd missing second requested ECU");

        string scZipPath = Path.Combine(root, "sc_offline.zip");
        WriteZipFile(scZipPath, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "ncd/" + Vin + "/cafd_0000aaaa_001_001_001.ncd", new byte[] { 0x10, 0x20, 0x30 } },
            { "ncd/" + Vin + "/cafd_0000bbbb_001_001_001.ncd", new byte[] { 0x40, 0x50, 0x60 } },
            { "fp_backend.xml", Encoding.UTF8.GetBytes("<fp><ok/></fp>") },
            { "vpc_crc.txt", Encoding.UTF8.GetBytes("01A2B3C4") }
        });
        string[] scZipPayloads = ReplyFileLoader.LoadCandidatesForKind(new[] { scZipPath }, "SecureCoding");
        verify(scZipPayloads.Length == 1 && scZipPayloads[0].Contains("\"__bridgeBundle\":\"ncdzip\""), "ReplyFileLoader packs Form B .ncd .zip cleanly");
        SecureCodingReplyPayload scFormB = ReplyAdapter.ParseSecureCoding(scReq, scZipPayloads[0]);
        verify(scFormB.IsPrecomputedZip && scFormB.NcdFiles.ContainsKey("cafd_0000aaaa_001_001_001.ncd") && !string.IsNullOrEmpty(scFormB.FpBase64) && scFormB.VpcResponse == "01A2B3C4",
            "SecureCoding Form B parses precomputed .ncd .zip + fp.xml + verbatim vpcResponse");

        string scMissingCafdZip = Path.Combine(root, "sc_missing_cafd.zip");
        WriteZipFile(scMissingCafdZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "ncd/" + Vin + "/cafd_00009999_001_001_001.ncd", new byte[] { 0x01, 0x02 } }
        });
        deny(delegate { ReplyAdapter.ParseSecureCodingZip(scReq, File.ReadAllBytes(scMissingCafdZip)); }, "SecureCoding Form B rejects ZIP missing requested calcEcuData CAFD");

        string scTraversalZip = Path.Combine(root, "sc_slip.zip");
        WriteZipFile(scTraversalZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "../evil.ncd", new byte[] { 1, 2 } }
        });
        deny(delegate { ReplyAdapter.ParseSecureCodingZip(scReq, File.ReadAllBytes(scTraversalZip)); }, "SecureCoding zip rejects path traversal");

        string scWrongVinZip = Path.Combine(root, "sc_badvin.zip");
        WriteZipFile(scWrongVinZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "WBA99999999999999/cafd_0000aaaa.ncd", new byte[] { 1, 2 } }
        });
        deny(delegate { ReplyAdapter.ParseSecureCodingZip(scReq, File.ReadAllBytes(scWrongVinZip)); }, "SecureCoding zip rejects mismatched VIN segment");

        string scNoNcdZip = Path.Combine(root, "sc_empty_ncd.zip");
        WriteZipFile(scNoNcdZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "fp_backend.xml", Encoding.UTF8.GetBytes("<fp/>") }
        });
        deny(delegate { ReplyAdapter.ParseSecureCodingZip(scReq, File.ReadAllBytes(scNoNcdZip)); }, "SecureCoding zip rejects missing .ncd files");

        string scXxeZip = Path.Combine(root, "sc_xxe.zip");
        WriteZipFile(scXxeZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "cafd_0000aaaa.ncd", new byte[] { 1, 2 } },
            { "fp_backend.xml", Encoding.UTF8.GetBytes("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><fp>&e;</fp>") }
        });
        deny(delegate { ReplyAdapter.ParseSecureCodingZip(scReq, File.ReadAllBytes(scXxeZip)); }, "SecureCoding zip rejects XXE DTD in fp.xml");

        string scZeroEntryZip = Path.Combine(root, "sc_zero_entry.zip");
        WriteZipFile(scZeroEntryZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "cafd_0000aaaa.ncd", new byte[0] }
        });
        try {
            ReplyAdapter.ParseSecureCodingZip(scReq, File.ReadAllBytes(scZeroEntryZip));
            Check(false, "SecureCoding 0-byte zip entry throws");
        }
        catch (InvalidOperationException ex) {
            verify(String.Equals(ex.Message, Strings.Get("ErrReplyIncomplete"), StringComparison.Ordinal),
                "SecureCoding 0-byte zip entry throws ErrReplyIncomplete instead of ErrZipTooLarge");
        }

        string evReqPayload = "{\"vin\":\"" + Vin + "\",\"ecuValidationRequest\":[{\"ecu\":\"IPB\"}]}";
        AuthRequest evReq = AuthRequest.Create("EcuValidation", evReqPayload, Encoding.UTF8.GetBytes(evReqPayload), Vin, "ValidationRequest.json");
        RequestSummary evSum = RequestSummaryHelper.Summarize(evReq);
        verify(evSum.KindLabel == Strings.Get("KindEcuValidation") && evSum.TargetsSummary == "1 ECU", "EcuValidation summary displays ECU count");
        string evGoodJson = "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\"},\"bindings\":[{\"ecu\":\"IPB\"}]}";
        verify(ReplyAdapter.ParseEcuValidation(evReq, evGoodJson) == evGoodJson, "EcuValidation accepts valid response JSON");
        deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, "{}"); }, "EcuValidation rejects empty JSON object");
        deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, "{\"vin17\":\"" + Vin + "\",\"vin17\":\"" + Vin + "\",\"bindings\":[]}"); }, "EcuValidation rejects duplicate JSON keys");
        deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, "{\"ecuValidationResponse\":{\"vin17\":\"WBA00000000000001\"},\"status\":\"OK\"}"); }, "EcuValidation rejects nested VIN mismatch");
        deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, "{\"status\":{\"code\":\"0200\"},\"bindings\":[{\"ecu\":\"IPB\"}]}"); }, "EcuValidation rejects VIN-less response when request specifies VIN");
        deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"500\"}}"); }, "EcuValidation rejects failure status");
        deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, "{\"foo\":\"bar\"}"); }, "EcuValidation rejects unrelated JSON object");

        string largeBundle = "{\"__bridgeBundle\":\"ncdzip\",\"name\":\"big.zip\",\"b64\":\"" + new string('A', 17500000) + "\"}";
        CaptureStore largeStore = new CaptureStore(Path.Combine(root, "large-sessions"));
        string largeSessionDir = largeStore.Save(evReq, largeBundle);
        verify(largeStore.ReadReply(evReq, largeSessionDir).Length == largeBundle.Length, "CaptureStore.Save accepts >16MB Base64 __bridgeBundle wrapper");

        System.Security.Cryptography.RSACryptoServiceProvider rsa;
        byte[] certDer;
        CreateSelfSignedRsaCert(out rsa, out certDer);
        try {
            byte[] fscBytes9C = BuildSignedFscBytes(0x009C, 0x0001, Vin, rsa);
            byte[] fscBytesA0 = BuildSignedFscBytes(0x00A0, 0x0002, Vin, rsa);
            string fscReqPayload = "{\"vin\":\"" + Vin + "\",\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0001\"}]}";
            AuthRequest fscReq = AuthRequest.Create("FscActivate", fscReqPayload, Encoding.UTF8.GetBytes(fscReqPayload), Vin, "FscRequest.json");
            RequestSummary fscSum = RequestSummaryHelper.Summarize(fscReq);
            verify(fscSum.KindLabel == Strings.Get("KindFscActivate") && fscSum.TargetsSummary == "009C0001", "FscActivate summary extracts AppNo+UpgradeIndex");

            string validXml = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscBytes9C) + "</fsc></fscItem><certificate code=\"Base64\">" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>";
            FscImportReplyItem[] xmlItems = ReplyAdapter.ParseFscImport(fscReq, validXml);
            verify(xmlItems.Length == 1 && xmlItems[0].ApplicationNoHex == "009C" && xmlItems[0].DiagnoseAddr == "63", "FscActivate parses signed BMW SWT XML");

            string xxeXml = "<!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]>" + validXml;
            deny(delegate { ReplyAdapter.ParseFscImport(fscReq, xxeXml); }, "FscActivate rejects XXE DTD in XML");

            string fscDir = Path.Combine(root, "fsc-files");
            Directory.CreateDirectory(fscDir);
            string rawFscPath = Path.Combine(fscDir, "009C0001.fsc");
            string rawDerPath = Path.Combine(fscDir, "009C0001.der");
            File.WriteAllBytes(rawFscPath, fscBytes9C);
            File.WriteAllBytes(rawDerPath, certDer);

            string[] pairPayload = ReplyFileLoader.LoadCandidatesForKind(new[] { rawFscPath, rawDerPath }, "FscActivate");
            FscImportReplyItem[] pairItems = ReplyAdapter.ParseFscImport(fscReq, pairPayload[0]);
            verify(pairItems.Length == 1 && pairItems[0].CertBytes != null && pairItems[0].VinShort == Vin.Substring(Vin.Length - 7),
                "FscActivate pairs raw .fsc + companion .der and verifies RSA-MD5 signature");

            string rawOnlyDir = Path.Combine(root, "fsc-nocert");
            Directory.CreateDirectory(rawOnlyDir);
            string noCertFsc = Path.Combine(rawOnlyDir, "009C0001.fsc");
            File.WriteAllBytes(noCertFsc, fscBytes9C);
            string[] noCertPayload = ReplyFileLoader.LoadCandidatesForKind(new[] { noCertFsc }, "FscActivate");
            deny(delegate { ReplyAdapter.ParseFscImport(fscReq, noCertPayload[0]); }, "FscActivate rejects .fsc without companion cert");

            string wrongNeedPayload = ReplyFileLoader.LoadCandidatesForKind(new[] { CreateWrongZip(root, fscBytesA0, certDer) }, "FscActivate")[0];
            deny(delegate { ReplyAdapter.ParseFscImport(fscReq, wrongNeedPayload); }, "FscActivate rejects unmatched AppNo/UpgradeIndex");

            byte[] tamperedFsc = (byte[])fscBytes9C.Clone();
            tamperedFsc[tamperedFsc.Length - 1] ^= 0xFF;
            string badSigZip = Path.Combine(root, "fsc_badsig.zip");
            WriteZipFile(badSigZip, new System.Collections.Generic.Dictionary<string, byte[]> {
                { "bad.fsc", tamperedFsc },
                { "cert.der", certDer }
            });
            string badSigBundle = ReplyFileLoader.LoadCandidatesForKind(new[] { badSigZip }, "FscActivate")[0];
            deny(delegate { ReplyAdapter.ParseFscImport(fscReq, badSigBundle); }, "FscActivate rejects invalid RSA signature");

            string salapaReqPayload = "{\"vin\":\"" + Vin + "\",\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0001\",\"requireCert\":true}]}";
            AuthRequest salapaReq = AuthRequest.Create("FscActivate", salapaReqPayload, Encoding.UTF8.GetBytes(salapaReqPayload), Vin, "FscRequest.json");
            string xmlNoCert = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscBytes9C) + "</fsc></fscItem></fscProvided>";
            deny(delegate { ReplyAdapter.ParseFscImport(salapaReq, xmlNoCert); }, "FscActivate rejects XML lacking certificate when requireCert=true (Salapa)");

            string watchDir = Path.Combine(root, "fsc-watch");
            Directory.CreateDirectory(watchDir);
            System.Collections.Generic.List<string[]> received = new System.Collections.Generic.List<string[]>();
            using (System.Threading.ManualResetEventSlim got = new System.Threading.ManualResetEventSlim(false))
            using (WatchFolderMonitor mon = new WatchFolderMonitor(watchDir, fscReq, false, delegate(string[] c) { received.Add(c); got.Set(); })) {
                File.WriteAllBytes(Path.Combine(watchDir, "car_cert.der"), certDer);
                System.Threading.Thread.Sleep(100);
                File.WriteAllBytes(Path.Combine(watchDir, "009C0001.fsc"), fscBytes9C);
                mon.ScanNow();
                verify(got.Wait(2000) && received.Count > 0 && ReplyAdapter.ParseFscImport(fscReq, received[0][0]).Length == 1,
                    "WatchFolderMonitor detects companion .der + .fsc pair for FscActivate");
            }

            byte[] fscBytes9CUpg2 = BuildSignedFscBytes(0x009C, 0x0002, Vin, rsa);
            string huPayload = "{\"vin\":\"" + Vin + "\",\"flow\":\"ActivateHeadUnit\",\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0002\"}]}";
            AuthRequest huReq = AuthRequest.Create("FscActivate", huPayload, Encoding.UTF8.GetBytes(huPayload), Vin, "FscRequest.json");
            string huUp2Xml = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0002</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscBytes9CUpg2) + "</fsc></fscItem><certificate code=\"Base64\">" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>";
            string huReqMin1Payload = "{\"vin\":\"" + Vin + "\",\"flow\":\"ActivateHeadUnit\",\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0001\"}]}";
            AuthRequest huReqMin1 = AuthRequest.Create("FscActivate", huReqMin1Payload, Encoding.UTF8.GetBytes(huReqMin1Payload), Vin, "FscRequest.json");
            FscImportReplyItem[] higherUi = ReplyAdapter.ParseFscImport(huReqMin1, huUp2Xml);
            verify(higherUi.Length == 1 && higherUi[0].UpgradeIndex == 2, "ActivateHeadUnit flow accepts higher upgradeIndex >= requested");
            deny(delegate { ReplyAdapter.ParseFscImport(huReq, validXml); }, "ActivateHeadUnit flow rejects lower upgradeIndex < requested");

            string hddReqCertPayload = "{\"vin\":\"" + Vin + "\",\"flow\":\"HddDownloadFsc\",\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0001\",\"requireCert\":true}]}";
            AuthRequest hddReqCert = AuthRequest.Create("FscActivate", hddReqCertPayload, Encoding.UTF8.GetBytes(hddReqCertPayload), Vin, "FscRequest.json");
            string huUp2NoCertXml = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0002</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscBytes9CUpg2) + "</fsc></fscItem></fscProvided>";
            deny(delegate { ReplyAdapter.ParseFscImport(hddReqCert, huUp2NoCertXml); }, "HddDownloadFsc requireCert=true rejects higher upgradeIndex XML without certificate");
            verify(ReplyAdapter.ParseFscImport(hddReqCert, huUp2Xml).Length == 1, "HddDownloadFsc requireCert=true accepts higher upgradeIndex XML with certificate");

            string emptyCertWatch = Path.Combine(root, "fsc-watch-emptycert");
            Directory.CreateDirectory(emptyCertWatch);
            File.WriteAllBytes(Path.Combine(emptyCertWatch, "00_empty.der"), new byte[0]);
            File.WriteAllBytes(Path.Combine(emptyCertWatch, "car_cert.der"), certDer);
            System.Collections.Generic.List<string[]> emptyCertReceived = new System.Collections.Generic.List<string[]>();
            using (System.Threading.ManualResetEventSlim gotEmptyCert = new System.Threading.ManualResetEventSlim(false))
            using (WatchFolderMonitor monEmptyCert = new WatchFolderMonitor(emptyCertWatch, fscReq, false, delegate(string[] c) { emptyCertReceived.Add(c); gotEmptyCert.Set(); })) {
                File.WriteAllBytes(Path.Combine(emptyCertWatch, "009C0001.fsc"), fscBytes9C);
                monEmptyCert.ScanNow();
                verify(gotEmptyCert.Wait(2000) && emptyCertReceived.Count > 0 && ReplyAdapter.ParseFscImport(fscReq, emptyCertReceived[0][0]).Length == 1,
                    "WatchFolderMonitor FscActivate skips 0-byte companion cert without aborting valid pair");
            }
            string dirtyWatchDir = Path.Combine(root, "fsc-watch-dirty");
            Directory.CreateDirectory(dirtyWatchDir);
            string staleOtherZip = Path.Combine(dirtyWatchDir, "00_other_car.zip");
            WriteZipFile(staleOtherZip, new System.Collections.Generic.Dictionary<string, byte[]> {
                { "WBA99999999999999/other.xml", Encoding.UTF8.GetBytes("<fscProvided><vinShort>9999999</vinShort></fscProvided>") }
            });
            File.WriteAllText(Path.Combine(dirtyWatchDir, "01_stale_invalid.xml"), "<broken/>", Encoding.UTF8);
            System.Collections.Generic.List<string[]> dirtyReceived = new System.Collections.Generic.List<string[]>();
            using (System.Threading.ManualResetEventSlim gotDirty = new System.Threading.ManualResetEventSlim(false))
            using (WatchFolderMonitor monDirty = new WatchFolderMonitor(dirtyWatchDir, fscReq, false, delegate(string[] c) { dirtyReceived.Add(c); gotDirty.Set(); })) {
                File.WriteAllText(Path.Combine(dirtyWatchDir, "z_valid.xml"), validXml, Encoding.UTF8);
                monDirty.ScanNow();
                verify(gotDirty.Wait(2000) && dirtyReceived.Count > 0 && ReplyAdapter.ParseFscImport(fscReq, dirtyReceived[0][0]).Length == 1,
                    "WatchFolderMonitor FscActivate isolates stale wrong-VIN/invalid files from newly dropped valid FSC");
            }

            byte[] largeNcdData = new byte[13000000];
            largeNcdData[0] = 0xAA; largeNcdData[largeNcdData.Length - 1] = 0xBB;
            byte[] largeScZip = BuildStoredZipBytes(
                "ncd/" + Vin + "/cafd_0000aaaa_001_001_001.ncd", largeNcdData,
                "ncd/" + Vin + "/cafd_0000bbbb_001_001_001.ncd", new byte[] { 0x05, 0x06 },
                "fp.xml", Encoding.UTF8.GetBytes("<fa />"));
            string largeNcdBundle = "{\"__bridgeBundle\":\"ncdzip\",\"name\":\"large.zip\",\"b64\":\"" + Convert.ToBase64String(largeScZip) + "\"}";
            verify(largeNcdBundle.Length > 16 * 1024 * 1024, "Large ncdzip bundle string exceeds 16 MB Base64 char threshold");
            SecureCodingReplyPayload largeScParsed = ReplyAdapter.ParseSecureCoding(scReq, largeNcdBundle);
            verify(largeScParsed != null && largeScParsed.IsPrecomputedZip && largeScParsed.NcdFiles.ContainsKey("cafd_0000aaaa_001_001_001.ncd"),
                "ReplyAdapter.ParseSecureCoding accepts >16 MB Base64 ncdzip bundle");

            byte[] largePadFscZip = BuildStoredZipBytes("009C0001.fsc", fscBytes9C, "cert.der", certDer, "padding_large.bin", new byte[13000000]);
            string largeFscBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"large_fsc.zip\",\"b64\":\"" + Convert.ToBase64String(largePadFscZip) + "\"}]}";
            verify(largeFscBundle.Length > 16 * 1024 * 1024, "Large fsc bundle string exceeds 16 MB Base64 char threshold");
            FscImportReplyItem[] largeFscItems = ReplyAdapter.ParseFscImport(fscReq, largeFscBundle);
            verify(largeFscItems != null && largeFscItems.Length == 1 && largeFscItems[0].ApplicationNoHex == "009C",
                "ReplyAdapter.ParseFscImport accepts >16 MB Base64 fsc bundle");

            string oversizedRawJson = "{\"VIN17\":\"" + Vin + "\",\"pad\":\"" + new string('A', (16 * 1024 * 1024) + 100) + "\"}";
            deny(delegate { ReplyAdapter.ParseSecureCoding(scReq, oversizedRawJson); }, "Oversized non-bundle raw JSON >16 MB remains rejected");

            string wrongSiblingBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"wrong.zip\",\"b64\":\"" + Convert.ToBase64String(File.ReadAllBytes(staleOtherZip)) + "\"},{\"name\":\"valid.xml\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(validXml)) + "\"}]}";
            FscImportReplyItem[] isolatedItems = ReplyAdapter.ParseFscImport(fscReq, wrongSiblingBundle);
            verify(isolatedItems != null && isolatedItems.Length == 1 && isolatedItems[0].ApplicationNoHex == "009C",
                "ParseFscImport multi-file bundle skips wrong-VIN sibling and returns valid matching FSC");

            string zeroFscZip = Path.Combine(root, "fsc_zero_entry.zip");
            WriteZipFile(zeroFscZip, new System.Collections.Generic.Dictionary<string, byte[]> {
                { "empty.fsc", new byte[0] }
            });
            string zeroFscBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"zero.zip\",\"b64\":\"" + Convert.ToBase64String(File.ReadAllBytes(zeroFscZip)) + "\"}]}";
            try {
                ReplyAdapter.ParseFscImport(fscReq, zeroFscBundle);
                Check(false, "FscActivate 0-byte zip entry throws");
            }
            catch (InvalidOperationException ex) {
                verify(String.Equals(ex.Message, Strings.Get("ErrReplyIncomplete"), StringComparison.Ordinal),
                    "FscActivate 0-byte zip entry throws ErrReplyIncomplete");
            }
            string zeroPlusValidBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"zero.zip\",\"b64\":\"" + Convert.ToBase64String(File.ReadAllBytes(zeroFscZip)) + "\"},{\"name\":\"valid.xml\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(validXml)) + "\"}]}";
            FscImportReplyItem[] zeroIsolated = ReplyAdapter.ParseFscImport(fscReq, zeroPlusValidBundle);
            verify(zeroIsolated != null && zeroIsolated.Length == 1 && zeroIsolated[0].ApplicationNoHex == "009C",
                "FscActivate multi-file bundle skips 0-byte entry sibling and delivers valid XML");

            byte[] extFscBytes = BuildSignedFscWithExtensionBytes(0x009C, 0x0001, Vin, rsa);
            string extFscZip = Path.Combine(root, "fsc_ext.zip");
            WriteZipFile(extFscZip, new System.Collections.Generic.Dictionary<string, byte[]> {
                { "009C0001_ext.fsc", extFscBytes },
                { "cert.der", certDer }
            });
            FscImportReplyItem[] extItems = ReplyAdapter.ParseFscImport(fscReq, ReplyFileLoader.LoadCandidatesForKind(new[] { extFscZip }, "FscActivate")[0]);
            verify(extItems != null && extItems.Length == 1 && extItems[0].ApplicationNoHex == "009C",
                "ParseBinaryFsc advances past self-inclusive extension block cleanly and verifies RSA-MD5 signature");

            byte[] twoValFsc = BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa,
                new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x02, 0x02, 0x11, 0x22, 0x00, 0x00 },
                new byte[] { 0x00 });
            FscImportReplyItem[] twoValItems = ReplyAdapter.ParseFscImport(fscReq, "<fscProvided><fscItem><fsc>" + Convert.ToBase64String(twoValFsc) + "</fsc></fscItem><certificate>" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>");
            verify(twoValItems != null && twoValItems.Length == 1 && twoValItems[0].ApplicationNoHex == "009C",
                "ParseBinaryFsc handles two-entry BMW validity block cleanly");

            byte[] emptyValFsc = BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa,
                new byte[] { 0x00 },
                new byte[] { 0x02, 0xAA, 0x03, 0xBB, 0xCC, 0x00 });
            FscImportReplyItem[] emptyValItems = ReplyAdapter.ParseFscImport(fscReq, "<fscProvided><fscItem><fsc>" + Convert.ToBase64String(emptyValFsc) + "</fsc></fscItem><certificate>" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>");
            verify(emptyValItems != null && emptyValItems.Length == 1 && emptyValItems[0].ApplicationNoHex == "009C",
                "ParseBinaryFsc handles empty validity plus self-inclusive extension block cleanly");

            byte[] singleNullFsc = BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa,
                new byte[] { 0x01, 0x00, 0x00 },
                new byte[] { 0x00 });
            deny(delegate {
                ReplyAdapter.ParseFscImport(fscReq, "<fscProvided><fscItem><fsc>" + Convert.ToBase64String(singleNullFsc) + "</fsc></fscItem><certificate>" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>");
            }, "ParseBinaryFsc rejects non-BMW single-null validity block");

            byte[] exclExtFsc = BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa,
                new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 },
                new byte[] { 0x02, 0xAA, 0xBB, 0x03, 0x11, 0x22, 0x33, 0x00 });
            deny(delegate {
                ReplyAdapter.ParseFscImport(fscReq, "<fscProvided><fscItem><fsc>" + Convert.ToBase64String(exclExtFsc) + "</fsc></fscItem><certificate>" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>");
            }, "ParseBinaryFsc rejects exclusive-length extension block mismatching native ISTA");

            string badCerSiblingDir = Path.Combine(root, "fsc-bad-cer-first");
            Directory.CreateDirectory(badCerSiblingDir);
            string badCerZero = Path.Combine(badCerSiblingDir, "00_empty.cer");
            File.WriteAllBytes(badCerZero, new byte[0]);
            File.WriteAllBytes(Path.Combine(badCerSiblingDir, "good_cert.der"), certDer);
            string goodFscStandalone = Path.Combine(badCerSiblingDir, "009C0001.fsc");
            File.WriteAllBytes(goodFscStandalone, fscBytes9C);
            FscImportReplyItem[] multiSelectItems = ReplyAdapter.ParseFscImport(fscReq, ReplyFileLoader.LoadCandidatesForKind(new[] { badCerZero, goodFscStandalone }, "FscActivate")[0]);
            verify(multiSelectItems != null && multiSelectItems.Length == 1 && multiSelectItems[0].ApplicationNoHex == "009C",
                "LoadFscCandidates ignores skipped bad cert at filePaths[0] and resolves directory cert from validated .fsc");

            string badPrimaryWatch = Path.Combine(root, "fsc-watch-badprimary");
            Directory.CreateDirectory(badPrimaryWatch);
            File.WriteAllBytes(Path.Combine(badPrimaryWatch, "00_empty.fsc"), new byte[0]);
            using (FileStream fsBig = new FileStream(Path.Combine(badPrimaryWatch, "01_huge.xml"), FileMode.Create, FileAccess.Write)) {
                fsBig.SetLength((16L * 1024L * 1024L) + 128L);
            }
            System.Collections.Generic.List<string[]> badPrimaryReceived = new System.Collections.Generic.List<string[]>();
            using (System.Threading.ManualResetEventSlim gotBadPrimary = new System.Threading.ManualResetEventSlim(false))
            using (WatchFolderMonitor monBadPrimary = new WatchFolderMonitor(badPrimaryWatch, fscReq, false, delegate(string[] c) { badPrimaryReceived.Add(c); gotBadPrimary.Set(); })) {
                File.WriteAllText(Path.Combine(badPrimaryWatch, "valid_next.xml"), validXml, Encoding.UTF8);
                monBadPrimary.ScanNow();
                verify(gotBadPrimary.Wait(2000) && badPrimaryReceived.Count > 0 && ReplyAdapter.ParseFscImport(fscReq, badPrimaryReceived[0][0]).Length == 1,
                    "WatchFolderMonitor FscActivate does not wedge when 0-byte or >16 MB primary files are present");
            }

            string noCertProvidedXml = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscBytes9C) + "</fsc></fscItem></fscProvided>";
            string fallbackValidBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"a_nocert.xml\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(noCertProvidedXml)) + "\"},{\"name\":\"b_valid.fsc\",\"b64\":\"" + Convert.ToBase64String(fscBytes9C) + "\"},{\"name\":\"b_cert.der\",\"b64\":\"" + Convert.ToBase64String(certDer) + "\"}]}";
            FscImportReplyItem[] recoveredCertItems = ReplyAdapter.ParseFscImport(salapaReq, fallbackValidBundle);
            verify(recoveredCertItems != null && recoveredCertItems.Length == 1 && recoveredCertItems[0].CertBytes != null && recoveredCertItems[0].CertBytes.Length > 0,
                "FilterMatchingFscItems continues past earlier cert-less match to pick valid cert-bearing FSC");
            deny(delegate { ReplyAdapter.ParseFscImport(salapaReq, noCertProvidedXml); },
                "FilterMatchingFscItems still rejects cert-less match when no cert-bearing candidate exists");

            string shortVin7 = Vin.Substring(Vin.Length - 7);
            string shortVinPayload = "{\"vin\":\"" + shortVin7 + "\"}";
            AuthRequest shortVinReq = AuthRequest.Create("FscActivate", shortVinPayload, Encoding.UTF8.GetBytes(shortVinPayload), shortVin7, "FscRequest.json");
            byte[] vin17DirFscZip = BuildStoredZipBytes(Vin + "/009C0001.fsc", fscBytes9C, Vin + "/cert.der", certDer);
            string vin17DirFscBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"vin17_nav.zip\",\"b64\":\"" + Convert.ToBase64String(vin17DirFscZip) + "\"}]}";
            FscImportReplyItem[] shortVinItems = ReplyAdapter.ParseFscImport(shortVinReq, vin17DirFscBundle);
            verify(shortVinItems != null && shortVinItems.Length == 1 && shortVinItems[0].ApplicationNoHex == "009C",
                "ParseFscImport with 7-char svin accepts <VIN17>/... .zip FSC bundle via VinMatches");

            byte[] wrongVin17DirFscZip = BuildStoredZipBytes("WBA99999999999999/009C0001.fsc", fscBytes9C, "WBA99999999999999/cert.der", certDer);
            string wrongVin17DirBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"wrong_vin17_nav.zip\",\"b64\":\"" + Convert.ToBase64String(wrongVin17DirFscZip) + "\"}]}";
            deny(delegate { ReplyAdapter.ParseFscImport(shortVinReq, wrongVin17DirBundle); },
                "ParseFscImport with 7-char svin rejects <WrongVIN17>/... .zip FSC bundle");

            string topReqCertPayload = "{\"vin\":\"" + Vin + "\",\"requireCert\":true}";
            AuthRequest topReqCert = AuthRequest.Create("FscActivate", topReqCertPayload, Encoding.UTF8.GetBytes(topReqCertPayload), Vin, "FscRequest.json");
            deny(delegate { ReplyAdapter.ParseFscImport(topReqCert, noCertProvidedXml); },
                "ParseFscImport rejects cert-less XML when top-level requireCert=true");

            string mixedCertDupBundle = "{\"__bridgeBundle\":\"fsc\",\"files\":[{\"name\":\"00_nocert.xml\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(noCertProvidedXml)) + "\"},{\"name\":\"zz_withcert.xml\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(validXml)) + "\"}]}";
            FscImportReplyItem[] reqCertMixed = ReplyAdapter.ParseFscImport(topReqCert, mixedCertDupBundle);
            verify(reqCertMixed != null && reqCertMixed.Length == 1 && reqCertMixed[0].CertBytes != null && reqCertMixed[0].CertBytes.Length > 0,
                "ParseFscImport with top-level requireCert=true picks cert-bearing duplicate over earlier cert-less XML");

            string noReqCertPayload = "{\"vin\":\"" + Vin + "\"}";
            AuthRequest noReqCert = AuthRequest.Create("FscActivate", noReqCertPayload, Encoding.UTF8.GetBytes(noReqCertPayload), Vin, "FscRequest.json");
            FscImportReplyItem[] optCertMixed = ReplyAdapter.ParseFscImport(noReqCert, mixedCertDupBundle);
            verify(optCertMixed != null && optCertMixed.Length == 1 && optCertMixed[0].CertBytes != null && optCertMixed[0].CertBytes.Length > 0,
                "FilterMatchingFscItems prefers later cert-bearing duplicate even when requireCert is absent");
        }
        finally { rsa.Dispose(); }

        added += RunKdsOfflineAdapterTests(root);
        added += RunSec4DiagCryptoBindingTests();

        return added;
    }

    private static int RunSec4DiagCryptoBindingTests()
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string msg) { Check(cond, msg); added++; };
        Action<Action, string> deny = delegate(Action act, string msg) { Reject(act, msg); added++; };

        System.Security.Cryptography.RSACryptoServiceProvider rsa1 = null;
        System.Security.Cryptography.RSACryptoServiceProvider rsa2 = null;
        try {
            byte[] spki1;
            byte[] validCert1;
            CreateRsaCertWithWindow("250101000000Z", "350101000000Z", out rsa1, out spki1, out validCert1);
            byte[] spki2;
            byte[] validCert2;
            CreateRsaCertWithWindow("250101000000Z", "350101000000Z", out rsa2, out spki2, out validCert2);
            System.Security.Cryptography.RSACryptoServiceProvider rsaExp;
            byte[] spkiExp;
            byte[] expiredCert;
            CreateRsaCertWithWindow("200101000000Z", "220101000000Z", out rsaExp, out spkiExp, out expiredCert);
            rsaExp.Dispose();

            string secReq1Json = "{\"vin17\":\"" + Vin + "\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"publicKey\":\"" + Convert.ToBase64String(spki1) + "\"}";
            AuthRequest secReq1 = AuthRequest.Create("Sec4Diag", secReq1Json, Encoding.UTF8.GetBytes(secReq1Json), Vin, "sec4_req1.json");
            string validReply1 = "{\"vin17\":\"" + Vin + "\",\"certificate\":\"" + Convert.ToBase64String(validCert1) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validCert1) + "\"]}";
            var okDto = ParseSec4DiagDto(secReq1, validReply1, "CaSubCa");
            verify(okDto != null && okDto.Vin17 == Vin, "ParseSec4DiagPayload accepts DER X.509 certificate matching request SPKI publicKey");

            string wrongKeyReply = "{\"vin17\":\"" + Vin + "\",\"certificate\":\"" + Convert.ToBase64String(validCert2) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validCert2) + "\"]}";
            deny(delegate { ParseSec4DiagDto(secReq1, wrongKeyReply, "CaSubCa"); }, "ParseSec4DiagPayload rejects stale session certificate with mismatched SPKI publicKey");

            string expiredLeafReply = "{\"vin17\":\"" + Vin + "\",\"certificate\":\"" + Convert.ToBase64String(expiredCert) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(validCert1) + "\"]}";
            string secReqExpJson = "{\"vin17\":\"" + Vin + "\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"publicKey\":\"" + Convert.ToBase64String(spkiExp) + "\"}";
            AuthRequest secReqExp = AuthRequest.Create("Sec4Diag", secReqExpJson, Encoding.UTF8.GetBytes(secReqExpJson), Vin, "sec4_exp.json");
            deny(delegate { ParseSec4DiagDto(secReqExp, expiredLeafReply, "CaSubCa"); }, "ParseSec4DiagPayload rejects expired leaf DER X.509 certificate");

            string expiredChainReply = "{\"vin17\":\"" + Vin + "\",\"certificate\":\"" + Convert.ToBase64String(validCert1) + "\",\"certificateChain\":[\"" + Convert.ToBase64String(expiredCert) + "\"]}";
            deny(delegate { ParseSec4DiagDto(secReq1, expiredChainReply, "CaSubCa"); }, "ParseSec4DiagPayload rejects expired chain DER X.509 certificate");

            string evReqJson = "{\"vin\":\"" + Vin + "\",\"ecuValidationRequest\":[{\"ecu\":\"IPB\"}]}";
            AuthRequest evReq = AuthRequest.Create("EcuValidation", evReqJson, Encoding.UTF8.GetBytes(evReqJson), Vin, "ev.json");
            string evExpiredJson = "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\"},\"certificates\":[{\"ecu\":\"IPB\",\"certificate\":\"" + Convert.ToBase64String(expiredCert) + "\"}]}";
            deny(delegate { ReplyAdapter.ParseEcuValidation(evReq, evExpiredJson); }, "ParseEcuValidation rejects expired embedded DER X.509 certificate");
        }
        finally {
            if (rsa1 != null) rsa1.Dispose();
            if (rsa2 != null) rsa2.Dispose();
        }
        return added;
    }

    private static void CreateRsaCertWithWindow(string notBeforeUtc, string notAfterUtc,
        out System.Security.Cryptography.RSACryptoServiceProvider rsa, out byte[] spkiDer, out byte[] certDer)
    {
        rsa = new System.Security.Cryptography.RSACryptoServiceProvider(1024);
        System.Security.Cryptography.RSAParameters p = rsa.ExportParameters(false);
        byte[] modPos = TrimAndPrefixZero(p.Modulus);
        byte[] pubKeySeq = DerSeq(DerInt(modPos), DerInt(p.Exponent));
        spkiDer = DerSeq(
            DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), DerNull()),
            DerBitString(pubKeySeq));
        byte[] algId = DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), DerNull());
        byte[] name = DerSeq(DerSet(DerSeq(DerOid(new byte[] { 0x55, 0x04, 0x03 }), DerUtf8("TestSec4Diag"))));
        byte[] validity = DerSeq(DerUtcTime(notBeforeUtc), DerUtcTime(notAfterUtc));
        byte[] tbs = DerSeq(DerInt(new byte[] { 0x01 }), algId, name, validity, name, spkiDer);
        byte[] sig = rsa.SignData(tbs, System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5"));
        certDer = DerSeq(tbs, algId, DerBitString(sig));
    }

    private static int RunKdsOfflineAdapterTests(string root)
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string label) { Check(cond, label); added++; };
        Action<Action, string> deny = delegate(Action act, string label) { Reject(act, label); added++; };

        string kdsReqJson = "{\"vin17\":\"" + Vin + "\",\"flow\":\"KdsOffline\"}";
        AuthRequest kdsReq = AuthRequest.Create("KdsOffline", kdsReqJson, Encoding.UTF8.GetBytes(kdsReqJson), Vin, "KdsRequest.json");
        RequestSummary kdsSum = RequestSummaryHelper.Summarize(kdsReq);
        verify(kdsSum.KindLabel == Strings.Get("BadgeKdsOffline") && kdsSum.TargetsSummary == Vin,
            "KdsOffline RequestSummary displays BadgeKdsOffline and VIN");

        string leafName = "KdsId_0x12_response.json";
        string kdsReplyJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Token\":\"abc\"}";
        string nestedZipPath = Path.Combine(root, "kds_nested.zip");
        WriteZipFile(nestedZipPath, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "sub/dir/" + leafName, Encoding.UTF8.GetBytes(kdsReplyJson) },
            { "readme.txt", Encoding.UTF8.GetBytes("info") }
        });
        byte[] cleanZip = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(nestedZipPath), "kds_nested.zip");
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(cleanZip, false))
        using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
            verify(arch.Entries.Count == 1 && arch.Entries[0].FullName == leafName && arch.Entries[0].Name == leafName,
                "ParseKdsOfflineArchive re-packs flat clean staging zip preserving leaf .json filename");
        }

        byte[] fromSingleJson = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, kdsReplyJson, leafName);
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(fromSingleJson, false))
        using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
            verify(arch.Entries.Count == 1 && arch.Entries[0].FullName == leafName,
                "ParseKdsOfflineArchive wraps single JSON text into clean zip");
        }
        string kdsSingleFile = Path.Combine(root, leafName);
        File.WriteAllText(kdsSingleFile, kdsReplyJson, new UTF8Encoding(false));
        string[] jsonBundle = ReplyFileLoader.LoadCandidatesForKind(new[] { kdsSingleFile }, "KdsOffline");
        byte[] fromBundleJson = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, jsonBundle[0]);
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(fromBundleJson, false))
        using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
            verify(arch.Entries.Count == 1 && arch.Entries[0].FullName == leafName,
                "KdsOffline single .json via ReplyFileLoader preserves KdsId leaf name cleanly");
        }
        string[] zipBundle = ReplyFileLoader.LoadCandidatesForKind(new[] { nestedZipPath }, "KdsOffline");
        verify(ReplyAdapter.ParseKdsOfflineArchive(kdsReq, zipBundle[0]).Length > 0,
            "KdsOffline .zip via ReplyFileLoader validates and re-packs cleanly");

        string traversalZip = Path.Combine(root, "kds_slip.zip");
        WriteZipFile(traversalZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "../" + leafName, Encoding.UTF8.GetBytes(kdsReplyJson) }
        });
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(traversalZip), "slip.zip"); }, "KdsOffline rejects ../ traversal entry");

        string rootedZip = Path.Combine(root, "kds_rooted.zip");
        WriteZipFile(rootedZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "/abs/" + leafName, Encoding.UTF8.GetBytes(kdsReplyJson) }
        });
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(rootedZip), "rooted.zip"); }, "KdsOffline rejects rooted zip entry");

        string noJsonZip = Path.Combine(root, "kds_nojson.zip");
        WriteZipFile(noJsonZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "readme.txt", Encoding.UTF8.GetBytes("hello") }
        });
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(noJsonZip), "nojson.zip"); }, "KdsOffline rejects zip without .json entries");

        string dupKeyZip = Path.Combine(root, "kds_dupkey.zip");
        WriteZipFile(dupKeyZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { leafName, Encoding.UTF8.GetBytes("{\"VIN17\":\"" + Vin + "\",\"a\":1,\"a\":2}") }
        });
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(dupKeyZip), "dup.zip"); }, "KdsOffline enforces StrictJson duplicate key rejection inside zip");

        string wrongVinZip = Path.Combine(root, "kds_wrongvin.zip");
        WriteZipFile(wrongVinZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { leafName, Encoding.UTF8.GetBytes("{\"VIN17\":\"WRONG000000000001\"}") }
        });
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(wrongVinZip), "wrongvin.zip"); }, "KdsOffline rejects VIN17 mismatch inside zip");

        System.Collections.Generic.Dictionary<string, byte[]> manyEntries = new System.Collections.Generic.Dictionary<string, byte[]>();
        for (int i = 0; i < 65; i++) manyEntries["KdsId_0x" + i.ToString() + "_res.json"] = Encoding.UTF8.GetBytes(kdsReplyJson);
        string tooManyZip = Path.Combine(root, "kds_65.zip");
        WriteZipFile(tooManyZip, manyEntries);
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(tooManyZip), "many.zip"); }, "KdsOffline rejects archive exceeding 64 entries");

        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, "{\"VIN17\":\"WRONG000000000001\"}"); }, "KdsOffline rejects mismatched VIN17 JSON");
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, kdsReqJson, "KdsRequest.json"); }, "KdsOffline rejects KdsRequest.json echoed as reply");
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, "{\"VIN17\":\"" + Vin + "\"}", leafName); }, "KdsOffline rejects bare VIN17-only JSON without response fields");
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, kdsReplyJson); }, "KdsOffline rejects raw pasted JSON lacking KdsId");

        string derivedJson = "{\"VIN17\":\"" + Vin + "\",\"KdsId\":\"0x12\",\"MessageFormatVersion\":2,\"Token\":\"abc\"}";
        byte[] derivedZip = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, derivedJson);
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(derivedZip, false))
        using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
            verify(arch.Entries.Count == 1 && arch.Entries[0].FullName == "KdsId_0x12_response.json",
                "ParseKdsOfflineArchive derives KdsId_0x<dec>_response.json from JSON KdsId field");
        }

        string zeroNonJsonZip = Path.Combine(root, "kds_zero_readme.zip");
        WriteZipFile(zeroNonJsonZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "README.txt", new byte[0] },
            { leafName, Encoding.UTF8.GetBytes(kdsReplyJson) }
        });
        verify(ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(zeroNonJsonZip), "kds_zero_readme.zip").Length > 0,
            "ParseKdsOfflineArchive tolerates 0-byte non-JSON files in ZIP");

        string badEntryNameZip = Path.Combine(root, "kds_badname.zip");
        WriteZipFile(badEntryNameZip, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "random.json", Encoding.UTF8.GetBytes(kdsReplyJson) }
        });
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, File.ReadAllBytes(badEntryNameZip), "kds_badname.zip"); },
            "ParseKdsOfflineArchive rejects ZIP entry missing KdsId filename pattern and JSON KdsId");

        verify(typeof(EntryPoints).GetMethod("TryCollectKdsOfflineFromDirectory", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) == null,
            "KdsOffline removes stale pre-scan helper TryCollectKdsOfflineFromDirectory");

        string kdsSeqWatch = Path.Combine(root, "kds-watch-seq");
        Directory.CreateDirectory(kdsSeqWatch);
        File.WriteAllText(Path.Combine(kdsSeqWatch, "KdsId_0x99_preexisting.json"), kdsReplyJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(kdsSeqWatch, "KdsRequest.json"), kdsReqJson, new UTF8Encoding(false));
        System.Collections.Generic.List<string[]> seqRec = new System.Collections.Generic.List<string[]>();
        using (System.Threading.AutoResetEvent gotSeq = new System.Threading.AutoResetEvent(false))
        using (WatchFolderMonitor monSeq = new WatchFolderMonitor(kdsSeqWatch, kdsReq, false, delegate(string[] c) { seqRec.Add(c); gotSeq.Set(); })) {
            File.WriteAllText(Path.Combine(kdsSeqWatch, "KdsId_0x12_response.json"), kdsReplyJson, new UTF8Encoding(false));
            monSeq.ScanNow();
            verify(gotSeq.WaitOne(2000) && seqRec.Count == 1 && seqRec[0][0].StartsWith("{\"__bridgeBundle\":\"kdsjson\"", StringComparison.Ordinal),
                "WatchFolderMonitor delivers first KdsOffline .json arrival as kdsjson");
            File.WriteAllText(Path.Combine(kdsSeqWatch, "KdsId_0x40_response.json"), kdsReplyJson, new UTF8Encoding(false));
            monSeq.ScanNow();
            verify(gotSeq.WaitOne(2000) && seqRec.Count == 2 && seqRec[1][0].StartsWith("{\"__bridgeBundle\":\"kdsfiles\"", StringComparison.Ordinal),
                "WatchFolderMonitor re-collects earlier + new KdsOffline .json arrivals into kdsfiles");
            byte[] seqZip = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, seqRec[1][0]);
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(seqZip, false))
            using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
                verify(arch.Entries.Count == 2 && arch.GetEntry("KdsId_0x12_response.json") != null &&
                    arch.GetEntry("KdsId_0x40_response.json") != null &&
                    arch.GetEntry("KdsId_0x99_preexisting.json") == null,
                    "WatchFolderMonitor sequential KdsOffline preserves both dropped ECUs while ignoring preexisting file");
            }
        }

        string kdsWatch = Path.Combine(root, "kds-watch");
        Directory.CreateDirectory(kdsWatch);
        File.WriteAllText(Path.Combine(kdsWatch, "preexisting_unrelated.json"), "{\"note\":\"old\"}", new UTF8Encoding(false));
        System.Collections.Generic.List<string[]> kdsWatchRec = new System.Collections.Generic.List<string[]>();
        using (System.Threading.ManualResetEventSlim gotKds = new System.Threading.ManualResetEventSlim(false))
        using (WatchFolderMonitor mon = new WatchFolderMonitor(kdsWatch, kdsReq, false, delegate(string[] c) { kdsWatchRec.Add(c); gotKds.Set(); })) {
            File.Copy(nestedZipPath, Path.Combine(kdsWatch, "reply_kds.zip"));
            mon.ScanNow();
            verify(gotKds.Wait(2000) && kdsWatchRec.Count > 0 && ReplyAdapter.ParseKdsOfflineArchive(kdsReq, kdsWatchRec[0][0]).Length > 0,
                "WatchFolderMonitor detects .zip reply for KdsOffline");
        }

        string kdsMultiWatch = Path.Combine(root, "kds-watch-multi");
        Directory.CreateDirectory(kdsMultiWatch);
        File.WriteAllText(Path.Combine(kdsMultiWatch, "00_stale.json"), "{\"stale\":true}", new UTF8Encoding(false));
        System.Collections.Generic.List<string[]> kdsMultiRec = new System.Collections.Generic.List<string[]>();
        using (System.Threading.ManualResetEventSlim gotMulti = new System.Threading.ManualResetEventSlim(false))
        using (WatchFolderMonitor monMulti = new WatchFolderMonitor(kdsMultiWatch, kdsReq, false, delegate(string[] c) { kdsMultiRec.Add(c); gotMulti.Set(); })) {
            File.WriteAllText(Path.Combine(kdsMultiWatch, "KdsId_0x12_response.json"), kdsReplyJson, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(kdsMultiWatch, "KdsId_0x40_response.json"), kdsReplyJson, new UTF8Encoding(false));
            monMulti.ScanNow();
            verify(gotMulti.Wait(2000) && kdsMultiRec.Count > 0, "WatchFolderMonitor triggers on Stage 2 multi-JSON KdsOffline files");
            byte[] stage2PackedZip = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, kdsMultiRec[0][0]);
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(stage2PackedZip, false))
            using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
                verify(arch.Entries.Count == 2 && arch.GetEntry("KdsId_0x12_response.json") != null && arch.GetEntry("KdsId_0x40_response.json") != null,
                    "WatchFolderMonitor Stage 2 KdsOffline aggregates multi-JSON while ignoring pre-existing JSON");
            }
        }

        string hex18Json = "{\"VIN17\":\"" + Vin + "\",\"KdsId\":18,\"MessageFormatVersion\":2,\"Token\":\"abc\"}";
        byte[] hex18Zip = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, hex18Json);
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(hex18Zip, false))
        using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
            verify(arch.Entries.Count == 1 && arch.GetEntry("KdsId_0x12_response.json") != null,
                "ResolveKdsEntryName formats integer KdsId 18 as hex KdsId_0x12_response.json");
        }

        string hex64Json = "{\"VIN17\":\"" + Vin + "\",\"KdsId\":64,\"MessageFormatVersion\":2,\"Token\":\"abc\"}";
        byte[] hex64Zip = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, hex64Json);
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(hex64Zip, false))
        using (System.IO.Compression.ZipArchive arch = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read)) {
            verify(arch.Entries.Count == 1 && arch.GetEntry("KdsId_0x40_response.json") != null,
                "ResolveKdsEntryName formats integer KdsId 64 as hex KdsId_0x40_response.json");
        }

        string hex26Json = "{\"VIN17\":\"" + Vin + "\",\"KdsId\":26,\"MessageFormatVersion\":2,\"Token\":\"abc\"}";
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, hex26Json); },
            "ResolveKdsEntryName rejects integer KdsId 26 (0x1A) incompatible with native digit regex");

        byte[] largeKdsZip = BuildStoredZipBytes(leafName, Encoding.UTF8.GetBytes(kdsReplyJson), "padding_large.bin", new byte[13000000]);
        string largeKdsBundle = "{\"__bridgeBundle\":\"kdszip\",\"name\":\"large_kds.zip\",\"b64\":\"" + Convert.ToBase64String(largeKdsZip) + "\"}";
        verify(largeKdsBundle.Length > 16 * 1024 * 1024, "Large kdszip bundle string exceeds 16 MB Base64 char threshold");
        verify(ReplyAdapter.ParseKdsOfflineArchive(kdsReq, largeKdsBundle).Length > 0,
            "ReplyAdapter.ParseKdsOfflineArchive accepts >16 MB Base64 kdszip bundle");

        string paddedVinJson = "{\"VIN17\":\" " + Vin + " \",\"MessageFormatVersion\":2,\"Token\":\"abc\"}";
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, paddedVinJson); },
            "RequireKdsVin17 rejects whitespace-padded VIN17 matching native untrimmed ValidateResponseFile");

        byte[] dupSamePatternZip = BuildStoredZipBytes(
            "KdsId_0x12_attempt1.json", Encoding.UTF8.GetBytes(kdsReplyJson),
            "KdsId_0x12_attempt2.json", Encoding.UTF8.GetBytes(kdsReplyJson));
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, dupSamePatternZip, "dup1.zip"); },
            "ParseKdsOfflineArchive rejects duplicate numeric KdsId across distinct zip filenames");

        byte[] dupZeroPadZip = BuildStoredZipBytes(
            "KdsId_0x12_a.json", Encoding.UTF8.GetBytes(kdsReplyJson),
            "KdsId_0x012_b.json", Encoding.UTF8.GetBytes(kdsReplyJson));
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, dupZeroPadZip, "dup2.zip"); },
            "ParseKdsOfflineArchive rejects duplicate numeric KdsId with zero-padded hex 0x012 in zip");

        byte[] kds18JsonBytes = Encoding.UTF8.GetBytes("{\"VIN17\":\"" + Vin + "\",\"KdsId\":18,\"MessageFormatVersion\":2,\"Token\":\"abc\"}");
        byte[] dupMixedZip = BuildStoredZipBytes(
            "KdsId_0x12_custom.json", Encoding.UTF8.GetBytes(kdsReplyJson),
            "retry.json", kds18JsonBytes);
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, dupMixedZip, "dup3.zip"); },
            "ParseKdsOfflineArchive rejects duplicate numeric KdsId mixing filename and JSON KdsId in zip");

        string dupKdsFiles1 = "{\"__bridgeBundle\":\"kdsfiles\",\"files\":[" +
            "{\"name\":\"KdsId_0x12_attempt1.json\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(kdsReplyJson)) + "\"}," +
            "{\"name\":\"KdsId_0x12_attempt2.json\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(kdsReplyJson)) + "\"}" +
            "]}";
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, dupKdsFiles1); },
            "ParseKdsOfflineArchive kdsfiles rejects duplicate numeric KdsId across distinct filenames");

        string dupKdsFiles2 = "{\"__bridgeBundle\":\"kdsfiles\",\"files\":[" +
            "{\"name\":\"KdsId_0x12_a.json\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(kdsReplyJson)) + "\"}," +
            "{\"name\":\"KdsId_0x012_b.json\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(kdsReplyJson)) + "\"}" +
            "]}";
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, dupKdsFiles2); },
            "ParseKdsOfflineArchive kdsfiles rejects zero-padded 0x012 duplicate KdsId");

        string dupKdsFiles3 = "{\"__bridgeBundle\":\"kdsfiles\",\"files\":[" +
            "{\"name\":\"KdsId_0x12_custom.json\",\"b64\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(kdsReplyJson)) + "\"}," +
            "{\"name\":\"retry.json\",\"b64\":\"" + Convert.ToBase64String(kds18JsonBytes) + "\"}" +
            "]}";
        deny(delegate { ReplyAdapter.ParseKdsOfflineArchive(kdsReq, dupKdsFiles3); },
            "ParseKdsOfflineArchive kdsfiles rejects mixed filename and JSON KdsId collision");

        return added;
    }

    private static byte[] BuildSignedFscWithExtensionBytes(int appNo, int upgIdx, string vin, System.Security.Cryptography.RSACryptoServiceProvider rsa)
    {
        return BuildSignedFscBytesWithLayouts(appNo, upgIdx, vin, rsa,
            new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 },
            new byte[] { 0x02, 0xAA, 0x03, 0xBB, 0xCC, 0x00 });
    }

    private static byte[] BuildStoredZipBytes(string name1, byte[] data1, string name2, byte[] data2, string name3 = null, byte[] data3 = null)
    {
        using (MemoryStream ms = new MemoryStream()) {
            using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true)) {
                var e1 = archive.CreateEntry(name1, System.IO.Compression.CompressionLevel.NoCompression);
                using (Stream s1 = e1.Open()) s1.Write(data1, 0, data1.Length);
                var e2 = archive.CreateEntry(name2, System.IO.Compression.CompressionLevel.NoCompression);
                using (Stream s2 = e2.Open()) s2.Write(data2, 0, data2.Length);
                if (name3 != null && data3 != null) {
                    var e3 = archive.CreateEntry(name3, System.IO.Compression.CompressionLevel.NoCompression);
                    using (Stream s3 = e3.Open()) s3.Write(data3, 0, data3.Length);
                }
            }
            return ms.ToArray();
        }
    }

    private static AuthRequest CreateScReq(string path, string vin)
    {
        return (AuthRequest)typeof(AuthRequest).GetMethod("FromSecureCodingFile", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { path, vin, "request.json" });
    }

    private static string CreateWrongZip(string root, byte[] fscBytes, byte[] certDer)
    {
        string p = Path.Combine(root, "fsc_wrong_app.zip");
        WriteZipFile(p, new System.Collections.Generic.Dictionary<string, byte[]> {
            { "00A00002.fsc", fscBytes },
            { "cert.der", certDer }
        });
        return p;
    }

    private static void WriteZipFile(string zipPath, System.Collections.Generic.Dictionary<string, byte[]> entries)
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using (FileStream fs = File.Create(zipPath))
        using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create)) {
            foreach (System.Collections.Generic.KeyValuePair<string, byte[]> kv in entries) {
                System.IO.Compression.ZipArchiveEntry entry = archive.CreateEntry(kv.Key);
                using (Stream es = entry.Open()) es.Write(kv.Value, 0, kv.Value.Length);
            }
        }
    }

    private static byte[] BuildSignedFscBytes(int appNo, int upgIdx, string vin, System.Security.Cryptography.RSACryptoServiceProvider rsa)
    {
        return BuildSignedFscBytesWithLayouts(appNo, upgIdx, vin, rsa,
            new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 },
            new byte[] { 0x00 });
    }

    private static byte[] BuildSignedFscBytesWithLayouts(int appNo, int upgIdx, string vin, System.Security.Cryptography.RSACryptoServiceProvider rsa, byte[] validityBlock, byte[] extensionBlock)
    {
        System.Collections.Generic.List<byte> body = new System.Collections.Generic.List<byte>();
        body.Add(0x01);
        body.Add(0x04);
        body.Add((byte)((appNo >> 8) & 0xFF));
        body.Add((byte)(appNo & 0xFF));
        body.Add((byte)((upgIdx >> 8) & 0xFF));
        body.Add((byte)(upgIdx & 0xFF));
        for (int i = 0; i < 8; i++) body.Add((byte)(0x30 + i));
        body.Add(0x00);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x41 + i));
        for (int i = 0; i < 4; i++) body.Add(0x01);
        byte[] vinBytes = Encoding.ASCII.GetBytes(vin);
        body.Add((byte)(vinBytes.Length == 17 ? 2 : (vinBytes.Length == 7 ? 1 : 0)));
        if (vinBytes.Length == 17 || vinBytes.Length == 7) body.AddRange(vinBytes);
        body.AddRange(validityBlock);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x50 + i));
        body.AddRange(Encoding.ASCII.GetBytes("202601011200Z "));
        body.AddRange(extensionBlock);
        byte[] unsignedData = body.ToArray();
        byte[] sig = rsa.SignData(unsignedData, System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5"));
        byte[] full = new byte[unsignedData.Length + sig.Length];
        Buffer.BlockCopy(unsignedData, 0, full, 0, unsignedData.Length);
        Buffer.BlockCopy(sig, 0, full, unsignedData.Length, sig.Length);
        return full;
    }

    private static void CreateSelfSignedRsaCert(out System.Security.Cryptography.RSACryptoServiceProvider rsa, out byte[] certDer)
    {
        rsa = new System.Security.Cryptography.RSACryptoServiceProvider(1024);
        System.Security.Cryptography.RSAParameters p = rsa.ExportParameters(false);
        byte[] modPos = TrimAndPrefixZero(p.Modulus);
        byte[] pubKeySeq = DerSeq(DerInt(modPos), DerInt(p.Exponent));
        byte[] spki = DerSeq(
            DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), DerNull()),
            DerBitString(pubKeySeq));
        byte[] algId = DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), DerNull());
        byte[] name = DerSeq(DerSet(DerSeq(DerOid(new byte[] { 0x55, 0x04, 0x03 }), DerUtf8("TestFSC"))));
        byte[] validity = DerSeq(DerUtcTime("250101000000Z"), DerUtcTime("350101000000Z"));
        byte[] tbs = DerSeq(DerInt(new byte[] { 0x01 }), algId, name, validity, name, spki);
        byte[] sig = rsa.SignData(tbs, System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5"));
        certDer = DerSeq(tbs, algId, DerBitString(sig));
    }

    private static byte[] TrimAndPrefixZero(byte[] raw)
    {
        int start = 0;
        while (start < raw.Length - 1 && raw[start] == 0) start++;
        bool needZero = (raw[start] & 0x80) != 0;
        byte[] outBytes = new byte[(raw.Length - start) + (needZero ? 1 : 0)];
        Buffer.BlockCopy(raw, start, outBytes, needZero ? 1 : 0, raw.Length - start);
        return outBytes;
    }

    private static byte[] DerTag(byte tag, byte[] content)
    {
        System.Collections.Generic.List<byte> lenBytes = new System.Collections.Generic.List<byte>();
        int len = content.Length;
        if (len < 128) lenBytes.Add((byte)len);
        else {
            System.Collections.Generic.List<byte> tmp = new System.Collections.Generic.List<byte>();
            while (len > 0) { tmp.Insert(0, (byte)(len & 0xFF)); len >>= 8; }
            lenBytes.Add((byte)(0x80 | tmp.Count));
            lenBytes.AddRange(tmp);
        }
        byte[] res = new byte[1 + lenBytes.Count + content.Length];
        res[0] = tag;
        lenBytes.CopyTo(res, 1);
        Buffer.BlockCopy(content, 0, res, 1 + lenBytes.Count, content.Length);
        return res;
    }

    private static byte[] ConcatBytes(params byte[][] parts)
    {
        int total = 0;
        foreach (byte[] p in parts) total += p.Length;
        byte[] res = new byte[total];
        int off = 0;
        foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, res, off, p.Length); off += p.Length; }
        return res;
    }

    private static byte[] DerSeq(params byte[][] items) { return DerTag(0x30, ConcatBytes(items)); }
    private static byte[] DerSet(params byte[][] items) { return DerTag(0x31, ConcatBytes(items)); }
    private static byte[] DerInt(byte[] val) { return DerTag(0x02, TrimAndPrefixZero(val)); }
    private static byte[] DerOid(byte[] oid) { return DerTag(0x06, oid); }
    private static byte[] DerNull() { return new byte[] { 0x05, 0x00 }; }
    private static byte[] DerUtf8(string s) { return DerTag(0x0C, Encoding.UTF8.GetBytes(s)); }
    private static byte[] DerUtcTime(string s) { return DerTag(0x17, Encoding.ASCII.GetBytes(s)); }
    private static byte[] DerBitString(byte[] content) { return DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, content)); }
}
