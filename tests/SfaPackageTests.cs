using System;
using System.IO;
using System.Text;
using System.Threading;
using Bridge.IstaManualAuth;

internal static class SfaPackageTests
{
    private const string Vin="TEST0000000000000";
    internal const string Request="{\"VIN17\":\"TEST0000000000000\",\"Host\":\"TEST\",\"System\":\"ISTA\",\"RebuildToken\":false,\"MessageFormatVersion\":2,\"Date\":\"20261023000000Z\"}";
    internal const string Reply="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
    private static int count;
    private static void Check(bool value,string label) {if(!value) throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    private static void Reject<T>(Action action,string label) where T:Exception
    {try {action();} catch(T) {Check(true,label);return;}throw new Exception("Expected "+typeof(T).Name+": "+label);}
    private static AuthRequest Create(string text,string kind="SfaPackage")
    {return AuthRequest.Create(kind,text,Encoding.UTF8.GetBytes(text),Vin,"request.json");}
    internal static int Run(string root)
    {
        count=0;
        AuthRequest request=Create(Request);
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseSfaPackage(request,Reply))==Reply,"vehicle-package response retains full native JSON");
        string vehicle=Reply.Replace("\"0x12\"","\"\"");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseSfaPackage(request,vehicle))==vehicle,"vehicle-package transport leaves native vehicle-token branch intact");
        string failure="{\"VIN17\":\""+Vin+"\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":7}}";
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseSfaPackage(request,failure))==failure,"backend failure envelope is not rewritten into success; native consumption may reject it");
        string empty="{\"VIN17\":\""+Vin+"\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[]}";
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseSfaPackage(request,empty))==empty,"empty package retains native no-token interpretation");
        string v1=Reply.Replace("Version\":2","Version\":1").Replace("DiagnosisAddress\":\"0x12\"","DiagAddr\":18").Replace("TokenId","TokenID").Replace("TokenRaw","TokenWithCert");
        Check(Encoding.UTF8.GetString(ReplyAdapter.ParseSfaPackage(request,v1))==v1,"v1 package reaches its native parser without conversion");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(request,Reply.Replace(Vin,"TEST0000000000001"));},"vehicle-package reply must match request VIN");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(Create(Request.Replace(Vin,"TEST0000000000001")),Reply);},"vehicle-package request VIN must match context");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(Create(Request,"SecureToken"),Reply);},"direct-token context cannot enter vehicle-package transport");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseToken(request,Reply);},"vehicle-package context cannot enter direct-token parser");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(Create(Request.Replace("false","\"false\"")),Reply);},"vehicle-package rebuild flag retains boolean contract");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(Create(Request.Replace("\"RebuildToken\":false","\"TokenRequests\":[]")),Reply);},"direct-package request is not guessed as newest vehicle request");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(request,Reply.Replace("Version\":2","Version\":3"));},"unknown response version is rejected");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(request,failure.Replace("Overall\":7","Overall\":0"));},"success envelope cannot omit native arrays");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(request,Reply.Replace("Detailed\":[]","Detailed\":{}"));},"malformed status detail container is rejected");
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSfaPackage(request,Reply+" {}");},"trailing package content is rejected");
        string directory=Path.Combine(root,"sfa-package");Directory.CreateDirectory(directory);
        string source=Path.Combine(directory,"request.json");File.WriteAllText(source,Request,new UTF8Encoding(false));
        CaptureStore store=new CaptureStore(Path.Combine(directory,"sessions"));
        AuthRequest loaded=AuthRequest.FromSfaFile(source);
        Check(loaded.Kind=="SfaPackage" && loaded.Payload==Request,"native file is tagged with the exact package route");
        byte[] prepared=null;
        EntryPoints.CaptureHandler save=delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {
            PreparedReply result=prepare(Reply);prepared=result.TokenBytes;
            return new CaptureOutcome {Action=CaptureAction.Saved,Reply=result,SessionDirectory=target.Save(value,Reply)};
        };
        string delivered=EntryPoints.ExchangeSfa(loaded,source,delegate {return Vin;},CancellationToken.None,store,save);
        Check(delivered==Reply && store.ReadReply(loaded,Path.Combine(directory,"sessions",loaded.RequestId))==Reply,"manual package exchange returns complete text to the native save boundary");
        Check(Array.TrueForAll(prepared,delegate(byte item) {return item==0;}),"package exchange clears transient response bytes after handoff");
        Check(File.ReadAllText(source)==Request,"manual package exchange leaves original request unchanged");
        Reject<InvalidOperationException>(delegate {EntryPoints.ExchangeSfa(loaded,source,delegate {return "TEST0000000000001";},CancellationToken.None,store,save);},"changed current vehicle is rejected before opening capture");
        Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeSfa(AuthRequest.FromSfaFile(source),source,delegate {return Vin;},CancellationToken.None,store,
            delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {return new CaptureOutcome {Action=CaptureAction.Cancelled};});},"manual package cancellation cannot return response text");
        Reject<TimeoutException>(delegate {EntryPoints.ExchangeSfa(AuthRequest.FromSfaFile(source),source,delegate {return Vin;},CancellationToken.None,store,
            delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {return new CaptureOutcome {Action=CaptureAction.TimedOut};});},"manual package timeout cannot return response text");
        using(CancellationTokenSource cancellation=new CancellationTokenSource()) {
            Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeSfa(AuthRequest.FromSfaFile(source),source,delegate {return Vin;},cancellation.Token,store,
                delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {cancellation.Cancel();return save(value,target,prepare);});},"native session cancellation wins over manual package submission");
        }
        using(CancellationTokenSource cancellation=new CancellationTokenSource()) {
            AuthRequest aborted=AuthRequest.FromSfaFile(source);
            Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeSfa(aborted,source,delegate {return Vin;},cancellation.Token,store,
                delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {CaptureOutcome result=save(value,target,prepare);cancellation.Cancel();return result;});},"late cancellation blocks committed SFA package handoff");
            Check(!Directory.Exists(Path.Combine(directory,"sessions",aborted.RequestId)),"late SFA cancellation removes committed capture directory");
        }
        Reject<InvalidOperationException>(delegate {EntryPoints.ExchangeSfa(AuthRequest.FromSfaFile(source),source,delegate {return Vin;},CancellationToken.None,store,
            delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {File.WriteAllText(source,"{}");return save(value,target,prepare);});},"request file changes during wait block response handoff");
        return count;
    }
}
