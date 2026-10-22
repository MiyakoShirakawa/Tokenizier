using System;
using System.Text;
using System.Threading;
using Bridge.IstaManualAuth;
using BMW.Rheingold.CoreFramework.Contracts;

internal static class Sec4DiagResultTests
{
    private const string Vin="TEST0000000000000";
    private static int count;
    private static void Check(bool value,string label)
    {
        if(!value) throw new Exception(label);
        count++;Console.WriteLine("PASS "+label);
    }
    private sealed class Device {internal string Vin=Sec4DiagResultTests.Vin;}
    private sealed class Handler {internal string Key="original-public-key";}
    private static AuthRequest Request()
    {
        string text="{\"vin17\":\""+Vin+"\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"publicKey\":\"AA==\"}";
        return AuthRequest.Create("Sec4Diag",text,Encoding.UTF8.GetBytes(text),Vin,"request.json");
    }
    private static BoolResultObject Native(bool accepted=true)
    {
        return new BoolResultObject {Result=accepted,ErrorCode="",ErrorMessage="",ErrorCodeInt=0,StatusCode=0,
            Context="synthetic native context",Time=new DateTime(2026,10,22,1,2,3,DateTimeKind.Utc)};
    }
    private sealed class Fixture : IDisposable
    {
        internal readonly Sec4DiagResultRegistry Registry;
        internal readonly object Owner=new object(),Ecu=new object();
        internal readonly Device Actual=new Device(),OuterDevice=new Device();
        internal readonly Handler Handler=new Handler();
        internal readonly AuthRequest Captured=Request();
        internal readonly object Scope,Attempt;
        internal bool ContextValid=true,ThrowContext;
        internal Fixture(Sec4DiagResultRegistry registry=null)
        {
            Registry=registry??new Sec4DiagResultRegistry();Scope=Registry.BeginOuter(Owner,OuterDevice);
            Attempt=Registry.BeginAttempt(Ecu,Actual);
            Check(Registry.BindCurrent(Captured,Actual,Handler,Verify),"Sec4Diag request binds before manual collection");
        }
        internal bool Verify(object device)
        {
            if(ThrowContext) throw new InvalidOperationException("synthetic context verification failure");
            Device actual=device as Device;
            return ContextValid && actual!=null && actual.Vin==Vin && Actual.Vin==Vin && Handler.Key=="original-public-key";
        }
        internal void Proof(bool value=true,object handler=null)
        {Registry.ObserveProof(Ecu,Actual,handler??Handler,value);}
        internal void Finish(BoolResultObject result=null)
        {Registry.CompleteAttempt(Attempt,result??Native());Registry.EndAttempt(Attempt);}
        internal Sec4DiagResultCompletion Take(BoolResultObject result=null,object ecu=null)
        {
            Sec4DiagResultCompletion completion;
            Check(Registry.TryComplete(Scope,ecu??Ecu,result??Native(),out completion),"outer native return consumes its manual request once");
            return completion;
        }
        public void Dispose() {Registry.EndAttempt(Attempt);Registry.EndOuter(Scope);}
    }

    private static void ExactProofAndErrors()
    {
        using(Fixture f=new Fixture()) {
            f.Proof();BoolResultObject attempt=Native();f.Finish(attempt);BoolResultObject final=Native();
            Sec4DiagResultCompletion value=f.Take(final);
            Check(value.AuthorizationProof && Object.ReferenceEquals(value.Request,f.Captured) &&
                Object.ReferenceEquals(value.NativeResult,final) && Object.ReferenceEquals(value.AttemptResult,attempt),
                "only current native authorization and both complete native results supply green evidence");
            Check(!Object.ReferenceEquals(f.OuterDevice,f.Actual),"ICOM outer device and actual initialization device remain separate native contexts");
            Sec4DiagResultCompletion duplicate;
            Check(!f.Registry.TryComplete(f.Scope,f.Ecu,final,out duplicate) && duplicate==null,"outer result association is consumed exactly once");
            Check(final.Result && final.ErrorCode=="" && final.Context=="synthetic native context" && final.Time.Kind==DateTimeKind.Utc,
                "reading authorization evidence preserves every native result field");
        }
        using(Fixture f=new Fixture()) {
            f.Finish();Check(!f.Take().AuthorizationProof,"certificate collection and native initialization alone cannot prove authentication");
        }
        using(Fixture f=new Fixture()) {
            f.Proof();f.Proof(false);f.Finish();Check(!f.Take().AuthorizationProof,"last native rejection replaces earlier accepted authorization evidence");
        }
        using(Fixture f=new Fixture()) {
            f.Proof(true,new Handler());f.Finish();Check(!f.Take().AuthorizationProof,"a different actual authorization handler cannot prove the captured request");
        }
        using(Fixture f=new Fixture()) {
            f.Registry.ObserveProof(new object(),f.Actual,f.Handler,true);f.Finish();
            Check(!f.Take().AuthorizationProof,"authorization from another ECUKom cannot provide this attempt evidence");
        }
        using(Fixture f=new Fixture()) {
            f.Registry.ObserveProof(f.Ecu,new Device(),f.Handler,true);f.Finish();
            Check(!f.Take().AuthorizationProof,"authorization from another actual device cannot provide this attempt evidence");
        }
        using(Fixture f=new Fixture()) {
            f.Proof();AuthRequest replacement=Request();
            f.Registry.BindCurrent(replacement,f.Actual,f.Handler,f.Verify);f.Finish();
            Sec4DiagResultCompletion value=f.Take();
            Check(value.Request==replacement && !value.AuthorizationProof,"a newer collected request invalidates the older request authorization proof");
        }
        foreach(string error in new[] {"native-exception","gateway-repair","native-false","unknown-status","attempt-error"}) {
            using(Fixture f=new Fixture()) {
                f.Proof();BoolResultObject attempt=Native(),final=Native();
                if(error=="native-exception") {final.ErrorCode="Exception";final.ErrorCodeInt=5;final.ErrorMessage="native connection failure";}
                if(error=="gateway-repair") {final.ErrorCode="Sec4CN-Gateway";final.ErrorMessage="ZGW repair required";}
                if(error=="native-false") {final.Result=false;final.ErrorCodeInt=1;final.ErrorMessage="认证已取消。";}
                if(error=="unknown-status") final.StatusCode=7;
                if(error=="attempt-error") {attempt.ErrorCodeInt=5;attempt.ErrorCode="Exception";attempt.ErrorMessage="native attempt failure";}
                f.Finish(attempt);Sec4DiagResultCompletion value=f.Take(final);
                Check(!value.AuthorizationProof && Object.ReferenceEquals(value.NativeResult,final) && Object.ReferenceEquals(value.AttemptResult,attempt),
                    error+" retains the original full native result and cannot produce green evidence");
            }
        }
        using(Fixture f=new Fixture()) {
            BoolResultObject cancelled=Native(false);cancelled.ErrorCodeInt=1;cancelled.ErrorMessage="认证已取消。";
            f.Finish(cancelled);Sec4DiagResultCompletion value=f.Take(cancelled);
            Check(value.Request==f.Captured && !value.AuthorizationProof && ((BoolResultObject)value.NativeResult).ErrorCodeInt==1,
                "cancellation before a reply retains the request and the genuine native failure");
        }
    }

    private static void LiveContext()
    {
        foreach(string change in new[] {"vin","key","request","check-false","check-throws","ecu-replaced"}) {
            using(Fixture f=new Fixture()) {
                f.Proof();f.Finish();
                if(change=="vin") f.Actual.Vin="TEST0000000000001";
                if(change=="key") f.Handler.Key="changed-public-key";
                if(change=="request") f.Captured.PayloadBytes[0]^=1;
                if(change=="check-false") f.ContextValid=false;
                if(change=="check-throws") f.ThrowContext=true;
                Check(!f.Take(null,change=="ecu-replaced"?new object():f.Ecu).AuthorizationProof,
                    change+" prevents reuse of earlier authorization proof");
            }
        }
        using(Fixture f=new Fixture()) {
            f.Proof();BoolResultObject result=Native(false);f.Finish(result);
            result.Result=true;Check(!f.Take(result).AuthorizationProof,"later mutation cannot erase a failed native attempt snapshot");
        }
        using(Fixture f=new Fixture()) {
            f.Proof();f.Registry.EndAttempt(f.Attempt);f.Registry.CompleteAttempt(f.Attempt,Native());
            Check(!f.Take().AuthorizationProof,"missing complete-attempt delivery cannot become successful after cleanup");
        }
    }

    private static void RetryAndReentry()
    {
        using(Fixture f=new Fixture()) {
            f.Proof();f.Finish();f.Registry.AllowRetry(f.Scope);
            object child=f.Registry.BeginOuter(f.Owner,f.OuterDevice),ecu=new object();Device actual=new Device();
            object attempt=f.Registry.BeginAttempt(ecu,actual);
            try {
                f.Registry.ObserveProof(ecu,actual,f.Handler,true);BoolResultObject result=Native();
                f.Registry.CompleteAttempt(attempt,result);f.Registry.EndAttempt(attempt);
                Sec4DiagResultCompletion early;
                Check(!f.Registry.TryComplete(child,ecu,result,out early),"explicit native retry cannot publish before its root returns");
            } finally {f.Registry.EndAttempt(attempt);f.Registry.EndOuter(child);}
            Check(f.Take(null,ecu).AuthorizationProof,"native retry with a fresh actual-handler check and valid VIN/key can complete the original root");
        }
        foreach(string invalid in new[] {"no-new-proof","new-handler","wrong-vin"}) {
            using(Fixture f=new Fixture()) {
                f.Proof();f.Finish();f.Registry.AllowRetry(f.Scope);
                object child=f.Registry.BeginOuter(f.Owner,f.OuterDevice),ecu=new object();Device actual=new Device();
                object attempt=f.Registry.BeginAttempt(ecu,actual);
                try {
                    if(invalid=="wrong-vin") actual.Vin="TEST0000000000001";
                    if(invalid!="no-new-proof") f.Registry.ObserveProof(ecu,actual,invalid=="new-handler"?new Handler():f.Handler,true);
                    f.Registry.CompleteAttempt(attempt,Native());f.Registry.EndAttempt(attempt);
                } finally {f.Registry.EndAttempt(attempt);f.Registry.EndOuter(child);}
                Check(!f.Take(null,ecu).AuthorizationProof,invalid+" cannot inherit the earlier retry authorization proof");
            }
        }
        using(Fixture f=new Fixture()) {
            f.Proof();f.Finish();
            object child=f.Registry.BeginOuter(f.Owner,f.OuterDevice),attempt=f.Registry.BeginAttempt(new object(),new Device());
            try {
                f.Registry.CompleteAttempt(attempt,Native());f.Registry.EndAttempt(attempt);Sec4DiagResultCompletion unrelated;
                Check(!f.Registry.TryComplete(child,f.Ecu,Native(),out unrelated),"unmarked same-thread reentry has no access to the outer manual request");
            } finally {f.Registry.EndAttempt(attempt);f.Registry.EndOuter(child);}
            Check(f.Take().AuthorizationProof,"ending independent reentry restores the original root and its evidence");
        }
        using(Fixture f=new Fixture()) {
            f.Proof();f.Finish();object child=f.Registry.BeginOuter(f.Owner,f.OuterDevice),ecu=new object();Device actual=new Device();
            object attempt=f.Registry.BeginAttempt(ecu,actual);AuthRequest childRequest=Request();
            try {
                f.Registry.BindCurrent(childRequest,actual,f.Handler,f.Verify);f.Registry.ObserveProof(ecu,actual,f.Handler,true);
                f.Registry.CompleteAttempt(attempt,Native());f.Registry.EndAttempt(attempt);
                Sec4DiagResultCompletion childResult;
                Check(f.Registry.TryComplete(child,ecu,Native(),out childResult) && childResult.Request==childRequest && childResult.AuthorizationProof,
                    "independent reentry publishes only its own collected request");
            } finally {f.Registry.EndAttempt(attempt);f.Registry.EndOuter(child);}
            Check(f.Take().Request==f.Captured,"independent reentry never consumes the parent request");
        }
        foreach(bool changedOwner in new[] {true,false}) {
            using(Fixture f=new Fixture()) {
                f.Proof();f.Finish();f.Registry.AllowRetry(f.Scope);
                object child=f.Registry.BeginOuter(changedOwner?new object():f.Owner,changedOwner?f.OuterDevice:new Device());
                try {
                    Sec4DiagResultCompletion other;
                    Check(!f.Registry.TryComplete(child,f.Ecu,Native(),out other),"retry permission rejects a changed "+(changedOwner?"owner":"outer device"));
                } finally {f.Registry.EndOuter(child);}
                object next=f.Registry.BeginOuter(f.Owner,f.OuterDevice);
                try {
                    Sec4DiagResultCompletion other;
                    Check(!f.Registry.TryComplete(next,f.Ecu,Native(),out other),"a consumed retry permission cannot transfer to a later reentry");
                } finally {f.Registry.EndOuter(next);}
                Check(f.Take().AuthorizationProof,"rejected retry identity leaves the original root intact");
            }
        }
        using(Fixture f=new Fixture()) {
            f.Proof();f.Finish();object second=f.Registry.BeginAttempt(f.Ecu,f.Actual);
            f.Registry.ObserveProof(f.Ecu,f.Actual,f.Handler,true);f.Registry.CompleteAttempt(second,Native());f.Registry.EndAttempt(second);
            Check(!f.Take().AuthorizationProof,"a new unmarked initialization attempt cannot silently inherit the previous request");
        }
    }

    private static void CleanupAndThreadIsolation()
    {
        Sec4DiagResultRegistry registry=new Sec4DiagResultRegistry();object owner=new object(),device=new Device(),scope;
        Exception original=new InvalidOperationException("synthetic native throw"),observed=null;
        scope=registry.BeginOuter(owner,device);object attempt=registry.BeginAttempt(new object(),device);
        registry.BindCurrent(Request(),device,new Handler(),delegate {return true;});
        try {
            try {throw original;}
            finally {registry.EndAttempt(attempt);registry.EndOuter(scope);}
        } catch(Exception error) {observed=error;}
        Check(Object.ReferenceEquals(original,observed),"scope cleanup preserves an escaping native exception without a fabricated result");
        Sec4DiagResultCompletion completion;
        Check(!registry.TryComplete(scope,new object(),Native(),out completion) &&
            !registry.BindCurrent(Request(),device,new Handler(),delegate {return true;}),"completed or exceptional scopes retain no active request binding");
        using(Fixture f=new Fixture(registry)) {
            bool isolated=false;
            Thread thread=new Thread(delegate() {
                Sec4DiagResultCompletion other;
                isolated=!registry.TryComplete(f.Scope,f.Ecu,Native(),out other) && registry.BeginAttempt(f.Ecu,f.Actual)==null;
            });
            thread.Start();thread.Join();Check(isolated,"another thread cannot inherit a Sec4Diag root or complete its request");
            f.Proof();f.Finish();Check(f.Take().AuthorizationProof,"thread isolation leaves the original root usable");
        }
    }

    internal static int Run(string root)
    {
        count=0;ExactProofAndErrors();LiveContext();RetryAndReentry();CleanupAndThreadIsolation();return count;
    }
}
