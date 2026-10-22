using System;
using BMW.Rheingold.CoreFramework.Contracts;

namespace Bridge.IstaManualAuth
{
    internal sealed class Sec4DiagResultCompletion
    {
        internal readonly AuthRequest Request;
        internal readonly object NativeResult;
        internal readonly object AttemptResult;
        internal readonly bool AuthorizationProof;

        internal Sec4DiagResultCompletion(AuthRequest request,object nativeResult,object attemptResult,bool authorizationProof)
        {
            Request=request;NativeResult=nativeResult;AttemptResult=attemptResult;AuthorizationProof=authorizationProof;
        }
    }

    internal sealed class Sec4DiagResultRegistry
    {
        private sealed class Binding
        {
            internal AuthRequest Request;
            internal object Handler;
            internal Attempt Attempt;
            internal Func<object,bool> VerifyContext;
            internal bool InitiallyValid;
        }

        private sealed class Root
        {
            internal Scope Origin;
            internal object Owner;
            internal object OuterDevice;
            internal Attempt Latest;
            internal Binding Binding;
            internal bool Completed;
        }

        private sealed class Scope
        {
            internal Sec4DiagResultRegistry Registry;
            internal Scope Parent;
            internal Attempt ParentAttempt;
            internal Root Root;
            internal bool Retry;
            internal bool RetryAllowed;
            internal bool Active;
        }

        private sealed class Attempt
        {
            internal Scope Scope;
            internal Attempt Parent;
            internal object Ecu;
            internal object Device;
            internal object Handler;
            internal object NativeResult;
            internal bool ProofSeen;
            internal bool Accepted;
            internal bool NativeClean;
            internal bool Completed;
            internal bool Ended;
            internal bool Active;
        }

        [ThreadStatic] private static Scope currentScope;
        [ThreadStatic] private static Attempt currentAttempt;

        internal object BeginOuter(object owner,object outerDevice)
        {
            Scope parent=currentScope;
            bool retry=parent!=null && parent.Registry==this && parent.Active && parent.RetryAllowed &&
                !parent.Root.Completed && Object.ReferenceEquals(parent.Root.Owner,owner) && Object.ReferenceEquals(parent.Root.OuterDevice,outerDevice);
            if(parent!=null) parent.RetryAllowed=false;
            if(owner==null || outerDevice==null) return null;
            Scope scope=new Scope {Registry=this,Parent=parent,ParentAttempt=currentAttempt,Active=true,Retry=retry};
            scope.Root=retry?parent.Root:new Root {Owner=owner,OuterDevice=outerDevice,Origin=scope};
            currentScope=scope;currentAttempt=null;
            return scope;
        }

        internal void AllowRetry(object value)
        {
            Scope scope=Current(value);
            if(scope!=null && !scope.Root.Completed) scope.RetryAllowed=true;
        }

        internal object BeginAttempt(object ecu,object actualDevice)
        {
            Scope scope=Current(currentScope);
            if(scope==null || scope.Root.Completed || ecu==null || actualDevice==null) return null;
            Attempt attempt=new Attempt {Scope=scope,Parent=currentAttempt,Ecu=ecu,Device=actualDevice,Active=true};
            currentAttempt=attempt;scope.Root.Latest=attempt;
            return attempt;
        }

        internal bool BindCurrent(AuthRequest request,object device,object actualHandler,Func<object,bool> verifyContext)
        {
            Attempt attempt=ActiveAttempt();
            if(attempt==null || request==null || actualHandler==null || verifyContext==null ||
                !Object.ReferenceEquals(attempt.Device,device)) return false;
            Binding binding=new Binding {Request=request,Handler=actualHandler,Attempt=attempt,VerifyContext=verifyContext};
            binding.InitiallyValid=Verify(binding,device);
            attempt.Scope.Root.Binding=binding;
            attempt.ProofSeen=false;attempt.Accepted=false;attempt.Handler=null;
            return true;
        }

        internal void ObserveProof(object ecu,object actualDevice,object actualHandler,bool nativeAccepted)
        {
            Attempt attempt=ActiveAttempt();
            if(attempt==null || !Object.ReferenceEquals(attempt.Ecu,ecu) || !Object.ReferenceEquals(attempt.Device,actualDevice)) return;
            attempt.ProofSeen=true;attempt.Accepted=nativeAccepted;attempt.Handler=actualHandler;
        }

        internal void CompleteAttempt(object value,object nativeResult)
        {
            Attempt attempt=value as Attempt;
            if(attempt==null || attempt!=ActiveAttempt()) return;
            attempt.NativeResult=nativeResult;attempt.NativeClean=Clean(nativeResult);attempt.Completed=true;
        }

        internal void EndAttempt(object value)
        {
            Attempt attempt=value as Attempt;
            if(attempt==null || attempt!=ActiveAttempt()) return;
            attempt.Active=false;attempt.Ended=true;currentAttempt=attempt.Parent;
            if(attempt.Scope.Root.Latest!=attempt) ClearAttempt(attempt);
        }

        internal bool TryComplete(object value,object currentEcuKom,object nativeResult,out Sec4DiagResultCompletion completion)
        {
            completion=null;
            Scope scope=Current(value);
            if(scope==null || scope.Root.Origin!=scope || scope.Root.Completed) return false;
            Root root=scope.Root;root.Completed=true;
            Binding binding=root.Binding;
            if(binding==null) return false;
            Attempt attempt=root.Latest;
            bool proof=attempt!=null && attempt.Completed && attempt.Ended && !attempt.Active &&
                Object.ReferenceEquals(attempt.Ecu,currentEcuKom) && attempt.ProofSeen && attempt.Accepted &&
                Object.ReferenceEquals(attempt.Handler,binding.Handler) && (binding.Attempt==attempt || attempt.Scope.Retry) &&
                binding.InitiallyValid && attempt.NativeClean && Clean(attempt.NativeResult) && Clean(nativeResult) && Verify(binding,attempt.Device);
            completion=new Sec4DiagResultCompletion(binding.Request,nativeResult,attempt==null?null:attempt.NativeResult,proof);
            return true;
        }

        internal void EndOuter(object value)
        {
            Scope scope=Current(value);
            if(scope==null) return;
            scope.Active=false;scope.RetryAllowed=false;
            while(currentAttempt!=null && currentAttempt!=scope.ParentAttempt) {
                Attempt previous=currentAttempt.Parent;ClearAttempt(currentAttempt);currentAttempt=previous;
            }
            currentScope=scope.Parent;currentAttempt=scope.ParentAttempt;
            Root root=scope.Root;
            if(root.Origin==scope) {
                if(root.Latest!=null) ClearAttempt(root.Latest);
                if(root.Binding!=null) {
                    root.Binding.Request=null;root.Binding.Handler=null;root.Binding.Attempt=null;root.Binding.VerifyContext=null;
                }
                root.Binding=null;root.Latest=null;root.Owner=null;root.OuterDevice=null;root.Origin=null;root.Completed=true;
            }
            scope.Parent=null;scope.ParentAttempt=null;scope.Root=null;scope.Registry=null;
        }

        private Scope Current(object value)
        {
            Scope scope=value as Scope;
            return scope!=null && scope==currentScope && scope.Registry==this && scope.Active?scope:null;
        }

        private Attempt ActiveAttempt()
        {
            return currentAttempt!=null && currentAttempt.Active && Current(currentAttempt.Scope)!=null &&
                !currentAttempt.Scope.Root.Completed?currentAttempt:null;
        }

        private static bool Verify(Binding binding,object device)
        {
            try {binding.Request.Verify();return binding.VerifyContext(device);}
            catch {return false;}
        }

        private static bool Clean(object value)
        {
            try {
                IBoolResultObject result=value as IBoolResultObject;
                return result!=null && result.Result && String.IsNullOrEmpty(result.ErrorCode) && String.IsNullOrEmpty(result.ErrorMessage) &&
                    result.ErrorCodeInt==0 && result.StatusCode==0;
            }
            catch {return false;}
        }

        private static void ClearAttempt(Attempt attempt)
        {
            attempt.Active=false;attempt.Accepted=false;attempt.ProofSeen=false;attempt.NativeClean=false;
            attempt.Ecu=null;attempt.Device=null;attempt.Handler=null;attempt.NativeResult=null;attempt.Parent=null;
        }
    }
}
