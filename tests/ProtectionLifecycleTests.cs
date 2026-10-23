using System;
using System.IO;
using System.Text;
using System.Threading;
using Bridge.IstaManualAuth;

internal static class ProtectionLifecycleTests
{
    private const string Vin="TEST0000000000000";
    private static int count;
    private static AuthRequest Request(string kind="ProgrammingProtection")
    {
        return AuthRequest.Create(kind,ProtectionReplyTests.Request,Encoding.UTF8.GetBytes(ProtectionReplyTests.Request),Vin,"request.json");
    }
    private static void Check(bool value,string name)
    {if(!value) throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    private static void Reject<T>(Action action,string name) where T:Exception
    {try {action();} catch(T) {Check(true,name);return;}throw new Exception("Expected "+typeof(T).Name+": "+name);}
    private static void Ready(TokenReplyRegistry registry,CaptureStore store,object owner,AuthRequest request,string reply)
    {
        registry.Reserve(owner,request,Vin);
        string directory=registry.Attach(owner,store.Save(request,reply));
        string copy=Path.Combine(directory,"request.json");File.WriteAllBytes(copy,request.PayloadBytes);
        registry.Confirm(owner,directory,copy);registry.FinishCapture(owner,directory,true);
    }
    internal static int Run(string root)
    {
        count=0;
        string directory=Path.Combine(root,"protection-lifecycle");Directory.CreateDirectory(directory);
        string source=Path.Combine(directory,"request.json");
        File.WriteAllText(source,ProtectionReplyTests.Request,new UTF8Encoding(false));
        CaptureStore store=new CaptureStore(Path.Combine(directory,"sessions"));
        byte[] prepared=null;string lastSaved=null;
        EntryPoints.CaptureHandler save=delegate(AuthRequest request,CaptureStore target,Func<string,PreparedReply> prepare) {
            PreparedReply result=prepare(ProtectionReplyTests.Reply);prepared=result.TokenBytes;
            return new CaptureOutcome {Action=CaptureAction.Saved,Reply=result,SessionDirectory=lastSaved=target.Save(request,ProtectionReplyTests.Reply)};
        };
        string reply=EntryPoints.ExchangeProtection(Request(),source,delegate {return Vin;},CancellationToken.None,store,save);
        Check(reply==ProtectionReplyTests.Reply,"protection exchange delivers full original vehicle-token response");
        Check(Array.TrueForAll(prepared,delegate(byte value) {return value==0;}),"protection exchange clears temporary response bytes after return");
        Check(File.ReadAllText(source)==ProtectionReplyTests.Request,"protection exchange preserves the native request file");
        Reject<InvalidOperationException>(delegate {EntryPoints.ExchangeProtection(Request("SecureToken"),source,delegate {return Vin;},CancellationToken.None,store,save);},"direct route cannot use protection exchange");
        Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeProtection(Request(),source,delegate {return Vin;},CancellationToken.None,store,
            delegate(AuthRequest r,CaptureStore s,Func<string,PreparedReply> p) {return new CaptureOutcome {Action=CaptureAction.Cancelled};});},"cancelled protection exchange returns no response");
        Reject<TimeoutException>(delegate {EntryPoints.ExchangeProtection(Request(),source,delegate {return Vin;},CancellationToken.None,store,
            delegate(AuthRequest r,CaptureStore s,Func<string,PreparedReply> p) {return new CaptureOutcome {Action=CaptureAction.TimedOut};});},"timed out protection exchange returns no response");
        using(CancellationTokenSource cancellation=new CancellationTokenSource()) {
            Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeProtection(Request(),source,delegate {return Vin;},cancellation.Token,store,
                delegate(AuthRequest r,CaptureStore s,Func<string,PreparedReply> p) {CaptureOutcome result=save(r,s,p);cancellation.Cancel();return result;});},"session cancellation wins over prepared protection reply");
            Check(Array.TrueForAll(prepared,delegate(byte value) {return value==0;}),"cancelled prepared protection bytes are cleared");
            Check(!Directory.Exists(lastSaved),"late cancellation deletes committed request, encrypted reply and metadata");
        }
        string currentVin=Vin;
        Reject<InvalidOperationException>(delegate {EntryPoints.ExchangeProtection(Request(),source,delegate {return currentVin;},CancellationToken.None,store,
            delegate(AuthRequest r,CaptureStore s,Func<string,PreparedReply> p) {CaptureOutcome result=save(r,s,p);currentVin="TEST0000000000001";return result;});},"late vehicle change blocks prepared protection reply");
        Check(Array.TrueForAll(prepared,delegate(byte value) {return value==0;}),"vehicle mismatch still clears prepared response bytes");
        Reject<InvalidOperationException>(delegate {EntryPoints.ExchangeProtection(Request(),source,delegate {return Vin;},CancellationToken.None,store,
            delegate(AuthRequest r,CaptureStore s,Func<string,PreparedReply> p) {CaptureOutcome result=save(r,s,p);File.AppendAllText(source," ");return result;});},"request mutation after preparation blocks protection handoff");
        File.WriteAllText(source,ProtectionReplyTests.Request,new UTF8Encoding(false));

        using(TokenReplyRegistry registry=new TokenReplyRegistry(store,Path.Combine(directory,"work"))) {
            object owner=new object(),scope=new object();string path;
            AuthRequest first=Request();Ready(registry,store,owner,first,ProtectionReplyTests.Reply);
            Check(registry.GetPendingRequestId(owner,"ProgrammingProtection")==first.RequestId && registry.GetPendingRequestId(owner,"SecureToken")==null,"pending request snapshot is isolated by protection route");
            Reject<InvalidOperationException>(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"ordinary import cannot consume a pending protection response");
            Check(registry.TryAcquire(owner,delegate {return Vin;},out path,scope,"ProgrammingProtection") && File.ReadAllText(path)==ProtectionReplyTests.Reply,"correct protection route remains available after mismatched import");
            string lease=path;registry.FinishNativeImport(owner,scope);
            Check(!File.Exists(lease) && !Directory.Exists(Path.GetDirectoryName(lease)),"early native import return releases an unparsed protection lease");

            AuthRequest pending=Request();Ready(registry,store,owner,pending,ProtectionReplyTests.Reply);
            string pendingId=registry.GetPendingRequestId(owner,"ProgrammingProtection");
            registry.FinishPendingCapture(owner,pendingId,"SecureToken");
            Check(registry.GetPendingRequestId(owner,"ProgrammingProtection")==pendingId,"wrong-route early cleanup cannot finish protection capture");
            registry.FinishPendingCapture(owner,pendingId,"ProgrammingProtection");
            AuthRequest next=Request();Ready(registry,store,owner,next,ProtectionReplyTests.Reply);
            registry.FinishPendingCapture(owner,pendingId,"ProgrammingProtection");
            Check(registry.GetPendingRequestId(owner,"ProgrammingProtection")==next.RequestId,"old invocation cleanup cannot cancel a newer request");
            Check(registry.TryAcquire(owner,delegate {return Vin;},out path,scope,"ProgrammingProtection"),"new protection request can enter native parsing");
            lease=path;registry.CheckParser(owner,lease,delegate {return Vin;},true);
            registry.FinishNativeImport(owner,scope);
            Check(File.Exists(lease),"scope cleanup leaves an actively parsing reply until parser finally");
            registry.Release(lease);
            Check(!File.Exists(lease),"parser finally removes protection plaintext after early scope end");

            const string directRequest="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x100\",\"DiagnosisAddress\":\"0x12\"}]}]}";
            AuthRequest direct=AuthRequest.Create("SecureToken",directRequest,Encoding.UTF8.GetBytes(directRequest),Vin,"request.json");
            string directReply=ProtectionReplyTests.Reply.Replace("\"DiagnosisAddress\":\"\"","\"DiagnosisAddress\":\"0x12\"");
            Ready(registry,store,owner,direct,directReply);
            Reject<InvalidOperationException>(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path,scope,"ProgrammingProtection");},"protection import cannot consume a direct ECU-token reply");
            Check(registry.TryAcquire(owner,delegate {return Vin;},out path) && File.ReadAllText(path)==directReply,"direct response remains usable after protection-route mismatch");
            registry.Release(path);
        }
        return count;
    }
}
