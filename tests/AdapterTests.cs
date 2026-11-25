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

        // Expanded vehicle-level SecureToken, NewFeature, KDS, and >1MB payload checks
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
            Strings.CurrentLanguage = UiLanguage.EnUs;
            string en = Strings.Get("Submit");
            Strings.CurrentLanguage = UiLanguage.JaJp;
            string ja = Strings.Get("Submit");
            Check(zh != en && en != ja && zh != ja, "runtime language switcher supplies distinct ZH/EN/JA strings");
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
        try { NativeJson(); RejectionsAndToken(); TokenContracts(); LocalizationAndStrictJson(); CertificateExchange(root); Registry(root); ContextGetter(); count+=ReviewTests.Run(root); count+=ResultTests.Run(root); count+=Sec4DiagResultTests.Run(root); count+=SfaPackageTests.Run(root); count+=ProtectionReplyTests.Run(root); count+=SfaPlanningTests.Run(); count+=ProtectionLifecycleTests.Run(root); Console.WriteLine("Passed " + count + " adapter checks. Synthetic evidence: "+root); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
