using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Reflection;
using Bridge.IstaManualAuth;

internal static class ReviewTests
{
    private const string Vin="TEST0000000000000";
    private const string Request="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\"}]}]}";
    private const string Reply="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
    private static int count;
    private static void Check(bool value,string label) {if(!value) throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    private static void Reject<T>(Action action,string label) where T:Exception
    {
        try {action();} catch(T) {Check(true,label);return;}throw new Exception("Expected "+typeof(T).Name+": "+label);
    }
    private sealed class Fixture : IDisposable
    {
        internal readonly object Owner=new object();
        internal readonly CaptureStore Store;
        internal readonly TokenReplyRegistry Registry;
        internal readonly AuthRequest Captured;
        internal readonly string Export;
        internal Fixture(string root,CancellationToken cancellation=default(CancellationToken))
        {
            Store=new CaptureStore(Path.Combine(root,"sessions"));Registry=new TokenReplyRegistry(Store,Path.Combine(root,"work"));
            Captured=AuthRequest.Create("SecureToken",Request,Encoding.UTF8.GetBytes(Request),Vin,"native.json");
            Registry.Reserve(Owner,Captured,Vin,cancellation);
            Export=Registry.Attach(Owner,Store.Save(Captured,Reply));string native=Path.Combine(Export,"native.json");
            File.WriteAllBytes(native,Captured.PayloadBytes);Registry.Confirm(Owner,Export,native);Registry.FinishCapture(Owner,Export,true);
        }
        internal string Acquire(object scope=null) {string path;Check(Registry.TryAcquire(Owner,delegate {return Vin;},out path,scope),"review fixture acquires bound response");return path;}
        public void Dispose() {Registry.Dispose();}
    }
    private static AuthRequest Token() {return AuthRequest.Create("SecureToken",Request,Encoding.UTF8.GetBytes(Request),Vin,"native.json");}
    private static void ParserScope(string root)
    {
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-parser"))) {
            string path=fixture.Acquire();
            Reject<InvalidOperationException>(delegate {fixture.Registry.CheckParser(new object(),path,delegate {return Vin;},true);},"same VIN in another native session cannot consume a leased response");
            Reject<InvalidOperationException>(delegate {fixture.Registry.CheckParser(fixture.Owner,path,delegate {return "TEST0000000000001";},true);},"parser checks current VIN again after selection");
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);
            Reject<InvalidOperationException>(delegate {fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);},"concurrent native parser cannot reuse a lease");
            Reject<InvalidOperationException>(delegate {fixture.Registry.CheckParser(fixture.Owner,path,delegate {return "TEST0000000000001";},false);},"VIN changes during native parsing block returned result");
            fixture.Registry.Release(path);
            Reject<InvalidOperationException>(delegate {fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);},"released adapter paths cannot fall through to native parsing");
            string external=Path.Combine(root,"external-native-response.json");
            fixture.Registry.CheckParser(new object(),external,delegate {throw new Exception("External import must not read adapter context");},true);
            Check(true,"external native response preserves original context and service path");
            string ignored;
            Check(!fixture.Registry.TryAcquire(new object(),delegate {throw new Exception("Independent import must not read VIN");},out ignored),"no adapter association leaves VIN validation to native import");
        }
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-error"))) {
            string path=fixture.Acquire();Exception original=new IOException("synthetic native error"),observed=null;
            try {
                try {fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);throw original;}
                finally {fixture.Registry.Release(path);}
            } catch(Exception error) {observed=error;}
            Check(Object.ReferenceEquals(original,observed) && !File.Exists(path),"cleanup retains the original simulated parser exception");
        }
    }
    private static void Cancellation(string root)
    {
        bool noCleanupErrors=true,noCaptures=true;
        for(int iteration=0;iteration<100;iteration++) {
            CaptureStore store=new CaptureStore(Path.Combine(root,"concurrent-discard"));AuthRequest request=Token();
            string saved=store.Save(request,Reply);Directory.CreateDirectory(Path.Combine(saved,"request-export"));
            Exception failure=null;
            using(ManualResetEvent start=new ManualResetEvent(false)) {
                Thread[] workers=new Thread[4];
                for(int i=0;i<workers.Length;i++) {
                    workers[i]=new Thread(delegate() {start.WaitOne();try {new CaptureStore(Path.GetDirectoryName(saved)).Discard(request,saved);} catch(Exception error) {Interlocked.CompareExchange(ref failure,error,null);}});
                    workers[i].Start();
                }
                start.Set();foreach(Thread worker in workers) worker.Join();
            }
            noCleanupErrors &= failure==null;noCaptures &= !Directory.Exists(saved);
            store.Discard(request,saved);
        }
        Check(noCleanupErrors,"concurrent cancellation cleanup never replaces the cancellation result with a filesystem error");
        Check(noCaptures,"concurrent and repeated cleanup remove all owned capture files");

        using(CancellationTokenSource cts=new CancellationTokenSource())
        using(TokenReplyRegistry registry=new TokenReplyRegistry(new CaptureStore(Path.Combine(root,"cancel-before-sessions")),Path.Combine(root,"cancel-before-work"))) {
            cts.Cancel();bool shown=false;CaptureStore store=new CaptureStore(Path.Combine(root,"cancel-before-sessions"));
            Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeToken(Token(),new object(),delegate {return Vin;},cts.Token,store,registry,
                delegate(AuthRequest request,CaptureStore target,Func<string,PreparedReply> prepare) {shown=true;return null;});},"terminated native session cannot begin manual collection");
            Check(!shown,"already-cancelled session does not open a dialog");
        }
        using(CancellationTokenSource cts=new CancellationTokenSource())
        using(TokenReplyRegistry registry=new TokenReplyRegistry(new CaptureStore(Path.Combine(root,"cancel-after-sessions")),Path.Combine(root,"cancel-after-work"))) {
            CaptureStore store=new CaptureStore(Path.Combine(root,"cancel-after-sessions"));object owner=new object();AuthRequest request=Token();byte[] prepared=null;
            Reject<OperationCanceledException>(delegate {EntryPoints.ExchangeToken(request,owner,delegate {return Vin;},cts.Token,store,registry,
                delegate(AuthRequest input,CaptureStore target,Func<string,PreparedReply> prepare) {
                    PreparedReply value=prepare(Reply);prepared=value.TokenBytes;string saved=target.Save(input,Reply);cts.Cancel();
                    return new CaptureOutcome {Action=CaptureAction.Saved,Reply=value,SessionDirectory=saved};
                });},"native cancellation after save blocks token handoff");
            Check(prepared!=null && Array.TrueForAll(prepared,b=>b==0),"cancelled handoff clears prepared reply bytes");
            Check(!Directory.Exists(Path.Combine(root,"cancel-after-sessions",request.RequestId)),"cancelled direct handoff removes committed capture files");
            string path;
            Reject<OperationCanceledException>(delegate {registry.TryAcquire(owner,delegate {return Vin;},out path);},"cancelled saved response cannot become importable");
            Check(Directory.GetFiles(Path.Combine(root,"cancel-after-work"),"*_response.json",SearchOption.AllDirectories).Length==0,"cancelled collection never materializes plaintext");
        }
        using(CancellationTokenSource cts=new CancellationTokenSource()) {
            CaptureStore store=new CaptureStore(Path.Combine(root,"cancel-attached-sessions"));
            using(TokenReplyRegistry registry=new TokenReplyRegistry(store,Path.Combine(root,"cancel-attached-work"))) {
                object owner=new object();AuthRequest request=Token();registry.Reserve(owner,request,Vin,cts.Token);
                string saved=store.Save(request,Reply);registry.Attach(owner,saved);cts.Cancel();
                Check(SpinWait.SpinUntil(delegate {return registry.GetPendingRequestId(owner,"SecureToken")==null;},3000),"cancellation after attachment completes registry cleanup");
                Check(!Directory.Exists(saved),"cancellation after attachment removes encrypted capture before export");
            }
        }
        using(CancellationTokenSource cts=new CancellationTokenSource())
        using(Fixture fixture=new Fixture(Path.Combine(root,"cancel-confirmed"),cts.Token)) {
            cts.Cancel();
            Check(SpinWait.SpinUntil(delegate {return fixture.Registry.GetPendingRequestId(fixture.Owner,"SecureToken")==null;},3000),"cancellation after confirmation completes registry cleanup");
            string saved=Path.GetDirectoryName(fixture.Export);
            Check(!File.Exists(Path.Combine(saved,"reply.dpapi")) && !File.Exists(Path.Combine(saved,"session.json")),"cancellation after confirmation removes encrypted reply and session metadata");
            Check(File.Exists(Path.Combine(fixture.Export,"native.json")),"capture cleanup preserves native-owned request export");
        }
        using(CancellationTokenSource cts=new CancellationTokenSource())
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-cancel-selected"),cts.Token)) {
            object scope=new object();string path=fixture.Acquire(scope);cts.Cancel();
            Check(SpinWait.SpinUntil(delegate {return !File.Exists(path);},3000),"native termination releases a selected reply before parser entry");
            Reject<OperationCanceledException>(delegate {string ignored;fixture.Registry.TryAcquire(fixture.Owner,delegate {return Vin;},out ignored);},"cancelled selected reply cannot replay");
            Reject<InvalidOperationException>(delegate {fixture.Registry.Reserve(fixture.Owner,Token(),Vin);},"native cancellation does not replace an import awaiting its terminal result");
            AuthRequest cancelled;
            Check(fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out cancelled) && cancelled.RequestId==fixture.Captured.RequestId,"cancelled import retains its exact request until native result delivery");
            AuthRequest replacement=Token();fixture.Registry.Reserve(fixture.Owner,replacement,Vin);
            string export=fixture.Registry.Attach(fixture.Owner,fixture.Store.Save(replacement,Reply)),native=Path.Combine(export,"native.json");
            File.WriteAllBytes(native,replacement.PayloadBytes);fixture.Registry.Confirm(fixture.Owner,export,native);fixture.Registry.FinishCapture(fixture.Owner,export,true);
            fixture.Registry.FinishCapture(fixture.Owner,fixture.Export,false);
            string replacementPath;
            Check(fixture.Registry.TryAcquire(fixture.Owner,delegate {return Vin;},out replacementPath),"old capture finalization cannot invalidate a replacement request");
        }
        using(CancellationTokenSource cts=new CancellationTokenSource())
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-cancel-parsing"),cts.Token)) {
            object scope=new object();string path=fixture.Acquire(scope);fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);cts.Cancel();
            Check(File.Exists(path),"cancellation does not delete a file while native parser owns it");
            try {Reject<OperationCanceledException>(delegate {fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},false);},"cancellation during native parsing blocks returned result");}
            finally {fixture.Registry.Release(path);}
            Check(!File.Exists(path),"native parser finally removes cancelled plaintext");
            AuthRequest completed;
            Check(fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out completed) && completed.RequestId==fixture.Captured.RequestId,"parser cancellation still accepts the original native terminal result");
        }
    }

    private static void NativeResultLifetime(string root)
    {
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-result"))) {
            object scope=new object();AuthRequest observed;
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out observed),"saved response alone cannot produce a native import result");
            string path=fixture.Acquire(scope);
            Check(!fixture.Registry.TryCompleteNativeResult(new object(),scope,out observed),"another native session cannot take a result for the same VIN");
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out observed),"selected response cannot finish before native parser releases its file");
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},false);
            fixture.Registry.Release(path);
            Check(!File.Exists(path),"native parser completion still removes plaintext before vehicle write finishes");
            Reject<InvalidOperationException>(delegate {fixture.Registry.Reserve(fixture.Owner,Token(),Vin);},"parser success cannot replace a request before native write returns");
            string ignored;
            Reject<InvalidOperationException>(delegate {fixture.Registry.TryAcquire(fixture.Owner,delegate {return Vin;},out ignored);},"native outcome wait cannot parse the same reply again");
            Check(fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out observed) && Object.ReferenceEquals(observed,fixture.Captured),"native terminal result takes the original request association");
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out observed) && observed==null,"native result association is consumed once");
            fixture.Registry.Reserve(fixture.Owner,Token(),Vin);
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out observed),"an old result cannot claim a replacement request before native consumption");
        }
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-selection-error"))) {
            object scope=new object();string path=fixture.Acquire(scope);fixture.Registry.SelectionFinished(path,false);
            AuthRequest observed;
            Check(!File.Exists(path) && fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out observed) && observed.RequestId==fixture.Captured.RequestId,"native selection failure cleans plaintext and preserves terminal error association");
        }
    }

    private static void NativeInvocationBinding(string root)
    {
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-invocations"))) {
            object first=new object(),second=new object();string path=fixture.Acquire(first);
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},false);
            fixture.Registry.Release(path);
            AuthRequest observed;string ignored;
            Reject<InvalidOperationException>(delegate {fixture.Registry.TryAcquire(fixture.Owner,delegate {return Vin;},out ignored,second);},"second native invocation cannot acquire a reply while the first writes its token");
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,second,out observed) && observed==null,"same-session second invocation cannot steal the first invocation result");
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,null,out observed),"scope-free result cannot consume a scoped native import");
            fixture.Registry.FinishNativeImport(fixture.Owner,second);
            Reject<InvalidOperationException>(delegate {fixture.Registry.Reserve(fixture.Owner,Token(),Vin);},"inner invocation cleanup leaves the outer native write association intact");
            Check(fixture.Registry.TryCompleteNativeResult(fixture.Owner,first,out observed) && Object.ReferenceEquals(observed,fixture.Captured),"first native invocation retains its complete request association after competing result and cleanup");
        }
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-scope-error"))) {
            object scope=new object();string path=fixture.Acquire(scope);fixture.Registry.Release(path);
            Exception original=new IOException("synthetic native connection-close error"),observed=null;
            try {
                try {throw original;}
                finally {fixture.Registry.FinishNativeImport(fixture.Owner,scope);}
            } catch(Exception error) {observed=error;}
            Check(Object.ReferenceEquals(original,observed),"invocation cleanup preserves an escaping native connection-close exception");
            fixture.Registry.Reserve(fixture.Owner,Token(),Vin);
            AuthRequest request;
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,scope,out request),"exceptional invocation exit permits another request without fabricating a result");
        }
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-scope-parser"))) {
            object scope=new object();string path=fixture.Acquire(scope);
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},true);
            fixture.Registry.FinishNativeImport(fixture.Owner,scope);
            Check(File.Exists(path),"invocation cleanup does not delete plaintext still held by the native parser");
            Reject<InvalidOperationException>(delegate {fixture.Registry.Reserve(fixture.Owner,Token(),Vin);},"ending result scope retains active parser ownership until release");
            fixture.Registry.CheckParser(fixture.Owner,path,delegate {return Vin;},false);
            fixture.Registry.Release(path);fixture.Registry.Reserve(fixture.Owner,Token(),Vin);
            Check(!File.Exists(path),"parser release clears the ended invocation and permits a new request");
        }
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-native-unscoped"))) {
            string path=fixture.Acquire();fixture.Registry.Release(path);
            AuthRequest observed;
            Check(!fixture.Registry.TryCompleteNativeResult(fixture.Owner,new object(),out observed),"direct native paths without a manager scope cannot publish a terminal result");
            fixture.Registry.Reserve(fixture.Owner,Token(),Vin);
            Check(true,"scope-free direct native paths release their request without waiting for a manager callback");
        }
    }
    private sealed class CancellationContext
    {
        internal CancellationToken Value;
        internal int Reads;
        public CancellationToken CancellationToken {get {Reads++;return Value;}}
    }
    private static void NativeContext()
    {
        using(CancellationTokenSource cts=new CancellationTokenSource()) {
            CancellationContext context=new CancellationContext {Value=cts.Token};
            MethodInfo read=typeof(EntryPoints).GetMethod("SessionCancellation",BindingFlags.Static|BindingFlags.NonPublic);
            CancellationToken value=(CancellationToken)read.Invoke(null,new object[] {context});cts.Cancel();
            Check(value.IsCancellationRequested && context.Reads==1,"native cancellation getter supplies the live token without service execution");
        }
        string path;
        Check(!EntryPoints.TryGetTokenReplyPath(new object(),out path) && path==null,"independent native import does not initialize helper storage or read session properties");
    }
    private static void RecordBinding(string root)
    {
        CaptureStore store=new CaptureStore(Path.Combine(root,"review-record-binding"));
        AuthRequest first=Token(),second=Token();string firstPath=store.Save(first,Reply),secondPath=store.Save(second,Reply.Replace("1234","abcd"));
        Check(first.RequestSha256==second.RequestSha256 && first.RequestId!=second.RequestId,"record-binding fixture uses identical requests in distinct local records");
        File.Copy(Path.Combine(secondPath,"reply.dpapi"),Path.Combine(firstPath,"reply.dpapi"),true);
        Reject<System.Security.Cryptography.CryptographicException>(delegate {store.ReadReply(first,firstPath);},"DPAPI reply cannot move between records with identical request bytes");
    }
    internal static int Run(string root)
    {
        count=0;
        string certRequest="{\"vin17\":\""+Vin+"\",\"publicKey\":\"AA==\"}";
        AuthRequest cert=AuthRequest.Create("Sec4Diag",certRequest,Encoding.UTF8.GetBytes(certRequest),Vin,"request.json");
        string certReply="{\"vin17\":\""+Vin+"\",\"Vin17\":\"TEST0000000000001\",\"certificate\":\"AA==\",\"certificateChain\":[\"AQ==\"]}";
        Reject<InvalidOperationException>(delegate {ReplyAdapter.ParseSec4DiagPayload(cert,certReply,"CaSubCa");},"case-variant response properties cannot overwrite checked native VIN");
        using(Fixture fixture=new Fixture(Path.Combine(root,"review-lock"))) {
            string path=fixture.Acquire();bool denied=false;
            try {File.WriteAllText(path,Reply.Replace(Vin,"TEST0000000000001"));} catch(IOException) {denied=true;}
            Check(denied && File.ReadAllText(path)==Reply,"leased response cannot change between native selection and parser consumption");
            using(FileStream nativeReader=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) Check(nativeReader.ReadByte()=='{',"native reader can open the protected response concurrently");
            Reject<IOException>(delegate {File.Delete(path);},"leased response cannot be deleted before native parser finishes");
            Reject<IOException>(delegate {File.Move(path,path+".moved");},"leased response cannot be renamed before native parser finishes");
        }
        ParserScope(root);Cancellation(root);NativeResultLifetime(root);NativeInvocationBinding(root);NativeContext();RecordBinding(root);
        return count;
    }
}
