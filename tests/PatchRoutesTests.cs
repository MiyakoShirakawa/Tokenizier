using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PatchRoutesTests
{
    private static int count;
    private const string Entry="Bridge.IstaManualAuth.EntryPoints";
    private static void Check(bool ok,string label) {if(!ok) throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> roots) {foreach(var t in roots) {yield return t;foreach(var n in Types(t.NestedTypes)) yield return n;}}
    private static bool Call(Instruction i,string name) {var m=i.Operand as MethodReference;return m!=null && m.Name==name;}
    private static bool Hook(Instruction i,string name) {return Call(i,name) && ((MethodReference)i.Operand).DeclaringType.FullName==Entry;}
    private static HashSet<Instruction> Reach(MethodDefinition method,Func<Instruction,bool?> condition,Instruction start=null)
    {
        HashSet<Instruction> seen=new HashSet<Instruction>();Queue<Instruction> queue=new Queue<Instruction>();queue.Enqueue(start??method.Body.Instructions[0]);
        while(queue.Count>0) {
            Instruction i=queue.Dequeue();if(i==null || !seen.Add(i)) continue;
            if(i.OpCode.FlowControl==FlowControl.Return || i.OpCode.FlowControl==FlowControl.Throw || i.OpCode==OpCodes.Endfinally) continue;
            if(i.OpCode.FlowControl==FlowControl.Cond_Branch) {
                bool? value=condition(i);
                if(value!=false) {if(i.Operand is Instruction) queue.Enqueue((Instruction)i.Operand);else foreach(var target in (Instruction[])i.Operand) queue.Enqueue(target);}
                if(value!=true) queue.Enqueue(i.Next);
            } else if(i.Operand is Instruction) queue.Enqueue((Instruction)i.Operand);
            else queue.Enqueue(i.Next);
        }
        return seen;
    }
    private static bool? ParameterBranch(Instruction i,string parameter,bool value)
    {
        var p=i.Previous==null?null:i.Previous.Operand as ParameterDefinition;
        if(p!=null && p.Name==parameter) return i.OpCode==OpCodes.Brtrue?value:!value;
        return null;
    }
    private static bool InFinally(MethodDefinition method,Instruction i)
    {
        var b=method.Body.Instructions;
        return method.Body.ExceptionHandlers.Any(h=>h.HandlerType==ExceptionHandlerType.Finally && b.IndexOf(i)>=b.IndexOf(h.HandlerStart) && b.IndexOf(i)<b.IndexOf(h.HandlerEnd));
    }
    private static void Dump(StringBuilder text,MethodDefinition m)
    {
        text.AppendLine(m.MetadataToken+" "+m.FullName);
        var list=m.Body.Instructions;
        foreach(var i in list) text.AppendLine(list.IndexOf(i)+": "+i.OpCode+" "+(i.Operand is Instruction?"index:"+list.IndexOf((Instruction)i.Operand):Convert.ToString(i.Operand)));
        foreach(var h in m.Body.ExceptionHandlers) text.AppendLine("EH: "+h.HandlerType+" try["+list.IndexOf(h.TryStart)+","+list.IndexOf(h.TryEnd)+") handler["+list.IndexOf(h.HandlerStart)+","+list.IndexOf(h.HandlerEnd)+")");
    }
    private static void Certificate(ModuleDefinition module,StringBuilder dump)
    {
        var ecu=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.VehicleCommunication.ECUKom");
        var ca = ecu.Methods.Single(m => m.Name == "RequestCaAndSubCACertificates");
        foreach (bool testRun in new[] { false, true }) {
            var path = Reach(ca, i => ParameterBranch(i, "testRun", testRun));
            Check(path.Any(i => Hook(i, "ReceiveSec4Diag")) == !testRun, "CA testRun=" + testRun + " selects intended reply producer");
            Check(path.Any(i => Call(i, "SendDataToBackend")) == testRun && path.Any(i => Call(i, "GetUserTokenByOperationId")) == testRun, "CA testRun=" + testRun + " keeps network and account token on original branch");
            Check(path.Any(i => Call(i, "CreateS29CertificateInstallCertificatesAndWriteToFile")), "CA testRun=" + testRun + " reaches native certificate consumer");
        }
        var s29 = ecu.Methods.Single(m => m.Name == "RequestCertificate"); var foreground = Reach(s29, i => null);
        Check(foreground.Any(i => Hook(i, "ReceiveSec4Diag")) && !foreground.Any(i => Call(i, "SendDataToBackend") || Call(i, "GetUserTokenByOperationId") || Call(i, "TryGetService")), "S29 foreground receives full response without backend or login client dependency");
        Check(foreground.Any(i => Call(i, "CreateS29CertificateInstallCertificatesAndWriteToFileForAos")), "S29 retains native certificate construction");
        var handleS29 = ecu.Methods.Single(m => m.Name == "HandleS29Authentication");
        var handleReach = Reach(handleS29, i => null);
        Check(handleReach.Any(i => Call(i, "RequestCaAndSubCACertificates")), "HandleS29Authentication reaches certificate acquisition offline without SEC4DIAG_Error_004 abort");
        Dump(dump, ca); Dump(dump, s29); Dump(dump, handleS29);
    }
    private static string Effect(Instruction i)
    {
        var member=i.Operand as MemberReference;
        return i.OpCode+":"+(member==null?Convert.ToString(i.Operand):member.FullName);
    }
    private static void PreservesNativeEffects(MethodDefinition original,MethodDefinition patched,bool finalGetter)
    {
        Func<Instruction,bool> nativeCall=i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName!=Entry &&
            !(finalGetter && Call(i,"get_EcuKom") && ((MethodReference)i.Operand).DeclaringType.FullName==patched.DeclaringType.FullName);
        Func<Instruction,bool> stateWrite=i=>i.OpCode==OpCodes.Stfld || i.OpCode==OpCodes.Stsfld ||
            i.OpCode.Name.StartsWith("stind",StringComparison.Ordinal) || i.OpCode==OpCodes.Stobj;
        Func<Instruction,bool> constant=i=>i.OpCode==OpCodes.Ldstr || i.OpCode.Name.StartsWith("ldc",StringComparison.Ordinal);
        string label=patched.Name+" "+patched.Parameters.Count;
        Check(original.Body.Instructions.Where(nativeCall).Select(Effect).SequenceEqual(patched.Body.Instructions.Where(nativeCall).Select(Effect)),label+" retains every native call in order");
        Check(original.Body.Instructions.Where(stateWrite).Select(Effect).SequenceEqual(patched.Body.Instructions.Where(stateWrite).Select(Effect)),label+" retains native state writes without adding result mutations");
        Check(original.Body.Instructions.Where(constant).Select(Effect).SequenceEqual(patched.Body.Instructions.Where(constant).Select(Effect)),label+" retains native error messages, codes and boolean constants");
        Check(original.Body.Instructions.Count(i=>i.OpCode.FlowControl==FlowControl.Cond_Branch)==patched.Body.Instructions.Count(i=>i.OpCode.FlowControl==FlowControl.Cond_Branch) &&
            original.Body.Instructions.Where(i=>i.OpCode==OpCodes.Switch).Select(i=>((Instruction[])i.Operand).Length).SequenceEqual(patched.Body.Instructions.Where(i=>i.OpCode==OpCodes.Switch).Select(i=>((Instruction[])i.Operand).Length)),label+" adds no native decision branches");
        Check(original.Body.Variables.Select(v=>v.VariableType.FullName).SequenceEqual(patched.Body.Variables.Take(original.Body.Variables.Count).Select(v=>v.VariableType.FullName)) &&
            original.Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(patched.Parameters.Select(p=>p.ParameterType.FullName)) && original.ReturnType.FullName==patched.ReturnType.FullName,label+" preserves original locals and signature");
        Check(original.Body.ExceptionHandlers.Select(h=>h.HandlerType+":"+(h.CatchType==null?"":h.CatchType.FullName)).SequenceEqual(patched.Body.ExceptionHandlers.Take(original.Body.ExceptionHandlers.Count).Select(h=>h.HandlerType+":"+(h.CatchType==null?"":h.CatchType.FullName))) &&
            original.Body.Instructions.Count(i=>i.OpCode==OpCodes.Throw || i.OpCode==OpCodes.Rethrow)==patched.Body.Instructions.Count(i=>i.OpCode==OpCodes.Throw || i.OpCode==OpCodes.Rethrow),label+" preserves native exception handlers and throws");
    }
    private static VariableDefinition Scope(MethodDefinition method,string beginName,string endName,int returns)
    {
        var begin=method.Body.Instructions.Single(i=>Hook(i,beginName));var end=method.Body.Instructions.Single(i=>Hook(i,endName));
        var scope=begin.Next.Operand as VariableDefinition;
        var final=method.Body.ExceptionHandlers.Single(h=>h.HandlerType==ExceptionHandlerType.Finally && end.Offset>=h.HandlerStart.Offset && end.Offset<h.HandlerEnd.Offset);
        Check(begin.Next.OpCode==OpCodes.Stloc && scope!=null && end.Previous.OpCode==OpCodes.Ldloc && end.Previous.Operand==scope &&
            final.TryStart==method.Body.Instructions[0] && begin.Offset<final.TryEnd.Offset,method.Name+" always closes its exact observation scope");
        Check(final.HandlerEnd.OpCode==OpCodes.Ldloc && final.HandlerEnd.Next.OpCode==OpCodes.Ret &&
            method.Body.Instructions.Count(i=>i.OpCode==OpCodes.Ret)==1 && method.Body.Instructions.Count(i=>i.OpCode==OpCodes.Leave && i.Operand==final.HandlerEnd)==returns,
            method.Name+" returns all original paths through one result-preserving finally bridge");
        return scope;
    }
    private static void ObservedObjectReturns(MethodDefinition method,string hookName,VariableDefinition scope,int count)
    {
        var observations=method.Body.Instructions.Where(i=>Hook(i,hookName)).ToArray();
        Check(observations.Length==count,method.Name+" observes every native object return");
        foreach(var observation in observations) {
            var value=observation.Previous.Operand as VariableDefinition;
            var reload=observation.Next;var bridge=reload.Next;var leave=bridge.Next;var target=leave.Operand as Instruction;
            Check(value!=null && observation.Previous.OpCode==OpCodes.Ldloc && reload.OpCode==OpCodes.Ldloc && reload.Operand==value &&
                bridge.OpCode==OpCodes.Stloc && leave.OpCode==OpCodes.Leave && target!=null && target.OpCode==OpCodes.Ldloc && target.Operand==bridge.Operand && target.Next.OpCode==OpCodes.Ret,
                method.Name+" callback at "+observation.Offset+" returns the same native result object");
            if(hookName=="CompleteSec4DiagAttempt")
                Check(observation.Previous.Previous.OpCode==OpCodes.Ldloc && observation.Previous.Previous.Operand==scope &&
                    observation.Previous.Previous.Previous.OpCode==OpCodes.Stloc && observation.Previous.Previous.Previous.Operand==value,
                    "initialization completion receives its exact scope and untouched result");
            else
                Check(Call(observation.Previous.Previous,"get_EcuKom") && observation.Previous.Previous.Previous.OpCode==OpCodes.Ldarg_0 &&
                    observation.Previous.Previous.Previous.Previous.OpCode==OpCodes.Ldloc && observation.Previous.Previous.Previous.Previous.Operand==scope &&
                    observation.Previous.Previous.Previous.Previous.Previous.OpCode==OpCodes.Stloc && observation.Previous.Previous.Previous.Previous.Previous.Operand==value,
                    "outer completion receives its exact scope, current ECU and untouched result");
        }
    }
    private static void CertificateResultScopes(ModuleDefinition module,ModuleDefinition native,StringBuilder dump)
    {
        var init=(MethodDefinition)module.LookupToken(0x060000b7);var proof=(MethodDefinition)module.LookupToken(0x060000c2);
        var originalInit=(MethodDefinition)native.LookupToken(0x060000b7);var originalProof=(MethodDefinition)native.LookupToken(0x060000c2);
        PreservesNativeEffects(originalInit,init,false);PreservesNativeEffects(originalProof,proof,false);
        var attempt=Scope(init,"BeginSec4DiagAttempt","EndSec4DiagAttempt",2);
        var begin=init.Body.Instructions.Single(i=>Hook(i,"BeginSec4DiagAttempt"));
        Check(begin.Previous.OpCode==OpCodes.Ldarg && begin.Previous.Operand==init.Parameters[0] && begin.Previous.Previous.OpCode==OpCodes.Ldarg_0,
            "initialization scope binds the actual native ECU and device argument");
        ObservedObjectReturns(init,"CompleteSec4DiagAttempt",attempt,2);
        Check(init.Body.ExceptionHandlers.Count==originalInit.Body.ExceptionHandlers.Count+1 &&
            init.Body.ExceptionHandlers.Last().HandlerType==ExceptionHandlerType.Finally &&
            !init.Body.Instructions.Any(i=>Hook(i,"ObserveSec4DiagFinal") || Hook(i,"ObserveSec4DiagProof")),"initialization attempts cannot publish a final authentication result");
        var callbacks=proof.Body.Instructions.Where(i=>Hook(i,"ObserveSec4DiagProof")).ToArray();
        Check(callbacks.Length==4 && proof.Body.Instructions.Count(i=>i.OpCode==OpCodes.Ret)==4 && proof.Body.ExceptionHandlers.Count==originalProof.Body.ExceptionHandlers.Count,
            "native authentication proof retains every original bool return and exception region");
        foreach(var callback in callbacks) {
            var value=callback.Previous.Operand as VariableDefinition;
            Check(callback.Previous.OpCode==OpCodes.Ldloc && value!=null && value.VariableType.MetadataType==MetadataType.Boolean &&
                callback.Previous.Previous.OpCode==OpCodes.Ldloc && callback.Previous.Previous.Operand==proof.Body.Variables[0] &&
                callback.Previous.Previous.Previous.OpCode==OpCodes.Ldarg && callback.Previous.Previous.Previous.Operand==proof.Parameters[0] &&
                callback.Previous.Previous.Previous.Previous.OpCode==OpCodes.Ldarg_0 &&
                callback.Previous.Previous.Previous.Previous.Previous.OpCode==OpCodes.Stloc && callback.Previous.Previous.Previous.Previous.Previous.Operand==value &&
                callback.Next.OpCode==OpCodes.Ldloc && callback.Next.Operand==value && callback.Next.Next.OpCode==OpCodes.Ret,
                "proof at "+callback.Offset+" observes actual handler local zero and restores the original bool");
        }
        var returns=proof.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray();
        Check(!proof.Body.Instructions.Any(i=>i.Operand is Instruction && returns.Contains((Instruction)i.Operand) ||
            i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(returns.Contains)),"no native branch bypasses an authentication proof callback");
        Check(proof.Body.Variables[0].VariableType.FullName=="BMW.Rheingold.CoreFramework.Sec4Diag.ISec4DiagHandler" &&
            proof.Body.Instructions.Any(i=>Call(i,"get_RoleMaskAsInt")) && proof.Body.Instructions.Any(i=>Call(i,"IsOkay")),
            "authorization proof remains behind the native job and handler role checks");
        Check(!proof.Body.Instructions.Any(i=>Hook(i,"ObserveSec4DiagFinal") || Hook(i,"BeginSec4DiagOuter")),"an authorization bool cannot publish an outer operation result");
        Dump(dump,init);Dump(dump,proof);
    }
    private static void OuterCertificateScope(ModuleDefinition module,ModuleDefinition native,StringBuilder dump)
    {
        var outer=(MethodDefinition)module.LookupToken(0x060002ae);var original=(MethodDefinition)native.LookupToken(0x060002ae);
        PreservesNativeEffects(original,outer,true);
        var scope=Scope(outer,"BeginSec4DiagOuter","EndSec4DiagOuter",6);
        var begin=outer.Body.Instructions.Single(i=>Hook(i,"BeginSec4DiagOuter"));
        Check(begin.Previous.OpCode==OpCodes.Ldind_Ref && begin.Previous.Previous.OpCode==OpCodes.Ldarg &&
            begin.Previous.Previous.Operand==outer.Parameters[0] && begin.Previous.Previous.Previous.OpCode==OpCodes.Ldarg_0,
            "outer scope captures the operation owner and dereferenced original device");
        ObservedObjectReturns(outer,"ObserveSec4DiagFinal",scope,6);
        var retries=outer.Body.Instructions.Where(i=>Call(i,"HandleVCI") && ((MethodReference)i.Operand).FullName==outer.FullName).ToArray();
        Check(retries.Length==2 && outer.Body.Instructions.Count(i=>Hook(i,"AllowSec4DiagRetry"))==2 &&
            retries.All(i=>Hook(i.Previous,"AllowSec4DiagRetry") && i.Previous.Previous.OpCode==OpCodes.Ldloc && i.Previous.Previous.Operand==scope),
            "only the two original recursive calls authorize one child retry scope");
        Check(outer.Body.Instructions.Count(i=>Call(i,"ResetTemporaryInstancesAndDisconnectVCI"))==2 &&
            outer.Body.Instructions.Count(i=>Call(i,"HandleVCIDevice"))==1 && !outer.Body.Instructions.Any(i=>Hook(i,"ObserveSec4DiagProof")),
            "outer observer retains native reset and device handling without inventing authorization proof");
        var getter=outer.DeclaringType.Methods.Single(m=>m.Name=="get_EcuKom");
        Check(getter.Body.Instructions.Count==3 && getter.Body.Instructions[0].OpCode==OpCodes.Ldarg_0 &&
            getter.Body.Instructions[1].OpCode==OpCodes.Ldfld && ((FieldReference)getter.Body.Instructions[1].Operand).Name=="ecuKom" && getter.Body.Instructions[2].OpCode==OpCodes.Ret,
            "outer result observes the pure current ECU field getter after all native retries");
        Check(outer.Body.ExceptionHandlers.Count==1 && ((MethodReference)outer.Body.Instructions.First(i=>Hook(i,"ObserveSec4DiagFinal")).Operand).ReturnType.MetadataType==MetadataType.Void,
            "outer observation cannot replace the original native return or swallow a native throw");
        Dump(dump,outer);
    }
    private static void SfaTransport(ModuleDefinition module,StringBuilder dump)
    {
        var method=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Common.SfaService").Methods.Single(m=>m.Name=="TryRetrieveSecureTokensFromServer");
        var body=method.Body.Instructions;
        var receive=body.Single(i=>Hook(i,"ReceiveSfaReply"));
        var signature=(MethodReference)receive.Operand;
        Check(signature.ReturnType.FullName=="System.String" && signature.Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(new[] {"System.String","System.String","System.Object"}),"SFA manual transport accepts request path, original text and live session and returns only text");
        Check(receive.Previous.OpCode==OpCodes.Ldfld && ((FieldReference)receive.Previous.Operand).Name=="session" &&
            receive.Previous.Previous.OpCode==OpCodes.Ldarg_0 &&
            (receive.Previous.Previous.Previous.OpCode==OpCodes.Ldloc_1 || (receive.Previous.Previous.Previous.OpCode==OpCodes.Ldloc && ((VariableDefinition)receive.Previous.Previous.Previous.Operand).Index==1)) &&
            receive.Previous.Previous.Previous.Previous.OpCode==OpCodes.Ldarg && receive.Previous.Previous.Previous.Previous.Operand==method.Parameters[0],
            "SFA manual transport receives the original request and owning session");
        Check(body.Count(i=>Call(i,"ReadAllText"))==1 && body.Single(i=>Call(i,"ReadAllText")).Next.OpCode==OpCodes.Stloc_1 &&
            body.Single(i=>Call(i,"ReadAllText")).Offset<receive.Offset,"SFA reads the request once before manual collection");
        Check(!body.Any(i=>Call(i,"GetBackendServiceUrl") || Call(i,"PostJsonRequestToServer") || Call(i,"PromptUser")),"SFA manual transport removes backend lookup, HTTP and DNS-only prompt");
        var save=body.Single(i=>Call(i,"TrySaveValidationJson"));
        var reply=receive.Next.Operand as VariableDefinition;
        Check(receive.Next.OpCode==OpCodes.Stloc && reply!=null && reply.VariableType.FullName=="System.String" &&
            save.Previous.Previous.Previous.Previous.OpCode==OpCodes.Ldloc && save.Previous.Previous.Previous.Previous.Operand==reply,
            "SFA delivers the collected text unchanged to native JSON saving");
        Check(receive.Next.Next==body.Single(i=>Call(i,"get_SavingDefaultPath")) &&
            body.Count(i=>Call(i,"GetConventionalName"))==1 && body.Count(i=>Call(i,"Combine"))==1,
            "SFA resumes at native reply path generation");
        Check(save.Next.OpCode==OpCodes.Ldloc_0 && save.Next.Next.OpCode==OpCodes.Newobj &&
            ((MethodReference)save.Next.Next.Operand).DeclaringType.FullName==method.ReturnType.FullName,
            "SFA returns the native save result with its original response path");
        Check(!body.Any(i=>Call(i,"get_SuccessResult") || Call(i,"set_Result") ||
            i.OpCode==OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName.Contains("ValueTuple")),
            "SFA transport creates no synthetic success or transport tuple");
        var handler=method.Body.ExceptionHandlers.Single();
        Check(handler.HandlerType==ExceptionHandlerType.Catch && receive.Offset>=handler.TryStart.Offset && receive.Offset<handler.TryEnd.Offset &&
            save.Offset>=handler.TryStart.Offset && save.Offset<handler.TryEnd.Offset,
            "SFA cancellation, timeout and save exceptions remain inside the native catch");
        var failure=Reach(method,i=>null,handler.HandlerStart);
        Check(failure.Any(i=>Call(i,"GetBoolResultObjectAndLogException")) && !failure.Contains(save) && !failure.Contains(receive) &&
            failure.Any(i=>i.OpCode==OpCodes.Ret),"SFA exceptional collection returns the native failure without saving or collecting again");
        Check(!body.Any(i=>Call(i,"WriteSecureToken") || Call(i,"WriteSecureTokens") || Call(i,"FetchCalculationOfSecureTokensOffline") || Call(i,"TryGenerateTargetState")),
            "SFA transport adds no token parsing, target-state generation or vehicle write");
        var normal=Reach(method,i=>null);
        Check(normal.Contains(save) && !normal.Any(i=>Call(i,"GetBoolResultObjectAndLogException")) &&
            normal.Count(i=>i.OpCode==OpCodes.Ret)==1 && method.Parameters.Count==1 && !method.Parameters[0].ParameterType.IsByReference,
            "SFA normal completion preserves one native result return and no out parameter");
        Dump(dump,method);
    }

    private static void Programming(ModuleDefinition module,StringBuilder dump)
    {
        var manager=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManualManager");
        foreach(var save in manager.Methods.Where(m=>m.Name=="SaveRequestToFile")) {
            foreach(bool background in save.Parameters.Count==3?new[] {false,true}:new[] {false}) {
                var capture=save.Body.Instructions.Single(i=>Hook(i,"CaptureTokenFile"));var directory=(VariableDefinition)capture.Next.Operand;
                var path=Reach(save,delegate(Instruction i) {
                    if(i.Previous!=null && i.Previous.OpCode==OpCodes.Ldloc && i.Previous.Operand==directory) return (bool?)background;
                    if(i.Previous!=null && i.Previous.OpCode==OpCodes.Ldarg_3 && (i.OpCode==OpCodes.Brfalse || i.OpCode==OpCodes.Brtrue)) return i.OpCode==OpCodes.Brfalse?!background:background;
                    return null;
                });
                Check(!path.Any(i=>Call(i,"ShowWindow")) && path.Any(i=>Call(i,"Copy")),"save "+save.Parameters.Count+" background="+background+" skips chooser and retains native copy");
            }
            Check(InFinally(save,save.Body.Instructions.Single(i=>Hook(i,"FinishTokenCapture"))),"save "+save.Parameters.Count+" always finalizes pending export");
            var confirmation=save.Body.Instructions.Single(i=>Hook(i,"ConfirmTokenRequestExported"));
            Check(save.Body.ExceptionHandlers.Any(h=>h.HandlerType==ExceptionHandlerType.Catch && confirmation.Offset>=h.TryStart.Offset && confirmation.Offset<h.TryEnd.Offset),"save "+save.Parameters.Count+" export verification retains native error handler");
            Dump(dump,save);
        }
        var import=manager.Methods.Single(m=>m.Name=="ImportTokenResponseJson" && m.Parameters.Count==2);
        var fullManual = manager.Methods.Single(m => m.Name == "StartFullManualProcedure");
        var savedRequest = fullManual.Body.Instructions.Single(i => Call(i, "SaveRequestToFile"));
        var saveGuard = savedRequest.Next.Next.Next;
        Check(savedRequest.Next.OpCode == OpCodes.Dup && Call(savedRequest.Next.Next, "get_Result") && saveGuard.OpCode == OpCodes.Brtrue &&
            ((Instruction)saveGuard.Operand).OpCode == OpCodes.Pop, "manual procedure checks the original save result before discarding it");
        Check(fullManual.Body.Instructions.Any(i => Hook(i, "HasReadyTokenReply")), "manual procedure skips redundant question prompt when reply is already captured");
        foreach (bool success in new[] { false, true }) {
            var path = Reach(fullManual, i => Object.ReferenceEquals(i, saveGuard) ? (bool?)success : null, savedRequest);
            Check(path.Any(i => Call(i, "ImportTokenResponseJson")) == success, "manual save success=" + success + " selects the native continuation path");
        }
        Check(saveGuard.Next.OpCode == OpCodes.Pop && saveGuard.Next.Next.OpCode == OpCodes.Ldloc && saveGuard.Next.Next.Next.OpCode == OpCodes.Ret &&
            fullManual.Body.Variables[0].VariableType.FullName == fullManual.ReturnType.FullName, "failed manual save returns the existing empty native answer without importing");
        Dump(dump, fullManual);

        var tokenGen = Types(module.Types).Single(t => t.Name == "SecureECUModeTokenGenerator");
        var retrieveSfa = tokenGen.Methods.Single(m => m.Name == "RetrieveSfaResponseFromServer" && m.Parameters.Count == 3);
        Check(retrieveSfa.Body.Instructions.Any(i => Hook(i, "ReceiveDirectSfaReply")) && !retrieveSfa.Body.Instructions.Any(i => Call(i, "PostJsonRequestToServer")),
            "direct SFA response retrieval replaces backend HTTP with manual/watch hook");
        var getTokensEcu = tokenGen.Methods.Single(m => m.Name == "GetSecureTokensForEcu" && m.Parameters.Count == 3);
        Check(getTokensEcu.Body.Instructions.Any(i => Hook(i, "ConsumeDirectReplyAborted")) &&
            getTokensEcu.Body.Instructions.Any(i => i.OpCode == OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName.Contains("List`1<System.String>")),
            "GetSecureTokensForEcu guards null response path list and propagates direct-reply abort");
        var sfaOnline = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Common.SfaService").Methods.Single(m => m.Name == "IsSecureFeatureActivationServerOnline");
        Check(sfaOnline.Body.Instructions.Count == 2 && Call(sfaOnline.Body.Instructions[0], "get_SuccessResult") && sfaOnline.Body.Instructions[1].OpCode == OpCodes.Ret,
            "IsSecureFeatureActivationServerOnline returns SuccessResult offline");
        var connMgr = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager").Methods.Single(m => m.Name == "RegisterCallbackAndPassCertificatesToPsdz");
        Check(connMgr.Body.Instructions.Any(i => Hook(i, "ReceiveSec4Diag")) && !connMgr.Body.Instructions.Any(i => Call(i, "SendDataToBackend")),
            "ConnectionManager AOS PSdZ Sec4Diag uses ReceiveSec4Diag offline");
        foreach(bool manual in new[] {false,true}) {
            var path=Reach(import,i=>i.Previous!=null && Hook(i.Previous,"TryGetTokenReplyPath")?(bool?)!manual:null);
            Check(path.Any(i=>Call(i,"ShowWindow"))==!manual,"import manual="+manual+" selects intended source path");
            Check(path.Any(i=>Call(i,"ValidateResponseFile")) && path.Any(i=>Call(i,"ExtractJsonZipFile")),"import manual="+manual+" retains native validation and extraction");
        }
        Check(import.Body.Instructions.Any(i=>Hook(i,"TokenSelectionFinished") && InFinally(import,i)),"import failure cleanup runs in finally");
        var fetch=Types(module.Types).Single(t=>t.Name=="SecureECUModeTokenGenerator").Methods.Single(m=>m.Name=="FetchCalculationOfSecureTokensOffline");
        Check(InFinally(fetch,fetch.Body.Instructions.Single(i=>Hook(i,"ReleaseOwnedTokenReplyFile"))),"native parser return and exceptions release owned file in finally");
        Instruction before=fetch.Body.Instructions.Single(i=>Hook(i,"BeginTokenReplyProcessing")),after=fetch.Body.Instructions.Single(i=>Hook(i,"CheckTokenReplyProcessing"));
        Instruction service=fetch.Body.Instructions.Single(i=>Call(i,"FetchCalculationOfSecureTokensOffline") && ((MethodReference)i.Operand).DeclaringType.FullName!=Entry);
        Check(before.Offset<service.Offset && after.Offset>service.Offset && after.Next.OpCode==OpCodes.Stind_Ref,"parser scope checks surround service before its out result becomes available");
        Check(new[] {before,after}.All(i=>fetch.Body.ExceptionHandlers.Any(h=>h.HandlerType==ExceptionHandlerType.Catch && i.Offset>=h.TryStart.Offset && i.Offset<h.TryEnd.Offset)),"scope or cancellation failure uses native parser catch and null out result");
        Check(fetch.Parameters[1].ParameterType.IsByReference && fetch.Body.Instructions.Any(i=>Call(i,"FetchCalculationOfSecureTokensOffline") && ((MethodReference)i.Operand).DeclaringType.FullName!=Entry),"parser retains native out result and service call");
        Check(!fetch.Body.Instructions.Any(i=>Hook(i,"PresentTokenNativeResult")),"native token parsing does not publish an authentication result");
        var resultManager=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManager").Methods.Single(m=>m.Name=="ImportTokenResponse" && m.Parameters.Count==0);
        var notifications=resultManager.Body.Instructions.Where(i=>Hook(i,"PresentTokenNativeResult")).ToArray();
        Check(notifications.Length==2,"native import result has normal and final-return presentation gates");
        var normal=notifications[0];var terminal=notifications[1];
        var popup=resultManager.Body.Instructions.Single(i=>Call(i,"ShowUserTokenImportFinishedPopup"));
        var nativeImport=resultManager.Body.Instructions.Single(i=>Call(i,"ImportTokenResponse") && ((MethodReference)i.Operand).DeclaringType.FullName=="BMW.Rheingold.Programming.Common.SecureEcuModeService");
        var beginScope=resultManager.Body.Instructions.Single(i=>Hook(i,"BeginNativeTokenImport"));
        var endScope=resultManager.Body.Instructions.Single(i=>Hook(i,"EndNativeTokenImport"));
        var invocationScope=beginScope.Next.Operand as VariableDefinition;
        Check(beginScope.Previous.OpCode==OpCodes.Ldfld && ((FieldReference)beginScope.Previous.Operand).Name=="session" &&
            beginScope.Next.OpCode==OpCodes.Stloc && invocationScope!=null && beginScope.Offset<nativeImport.Offset,
            "native manager creates one opaque invocation scope before starting its original import");
        Check(normal.Previous.Previous.OpCode==OpCodes.Ldloc && normal.Previous.Previous.Operand==invocationScope &&
            terminal.Previous.Previous.OpCode==OpCodes.Ldloc && terminal.Previous.Previous.Operand==invocationScope &&
            notifications.All(i=>((MethodReference)i.Operand).Parameters.Count==2),
            "normal and exceptional native results retain the exact manager invocation scope");
        Check(nativeImport.Offset<normal.Offset && nativeImport.Next.OpCode==OpCodes.Stloc_1 &&
            (normal.Previous.OpCode==OpCodes.Ldloc_1 || (normal.Previous.OpCode==OpCodes.Ldloc && ((VariableDefinition)normal.Previous.Operand).Index==1)),
            "normal result presentation receives the complete original service result after native import");
        Check(normal.Next.Next.Next.OpCode==OpCodes.Brfalse && normal.Next.Next.Next.Operand==popup &&
            normal.Next.Next.Next.Next.OpCode==OpCodes.Pop && normal.Next.Next.Next.Next.Next.OpCode==OpCodes.Pop &&
            normal.Next.Next.Next.Next.Next.Next.OpCode==OpCodes.Br && normal.Next.Next.Next.Next.Next.Next.Operand==popup.Next,"manual presentation skips only the original boolean popup and preserves its nonmanual branch");
        var returnBridge=terminal.Next.Next;
        var returned=returnBridge.Next.Operand as Instruction;
        Check((terminal.Previous.OpCode==OpCodes.Ldloc_3 || (terminal.Previous.OpCode==OpCodes.Ldloc && ((VariableDefinition)terminal.Previous.Operand).Index==3)) &&
            terminal.Next.OpCode==OpCodes.Pop && returnBridge.OpCode==OpCodes.Stloc &&
            returnBridge.Next.OpCode==OpCodes.Leave && returned!=null && returned.OpCode==OpCodes.Ldloc && returned.Operand==returnBridge.Operand && returned.Next.OpCode==OpCodes.Ret,
            "terminal notification returns the original native object through its cleanup bridge");
        Check(normal.Previous.Previous.Previous.OpCode==OpCodes.Stloc &&
            terminal.Previous.Previous.Previous.OpCode==OpCodes.Brtrue &&
            terminal.Previous.Previous.Previous.Operand==returnBridge &&
            terminal.Previous.Previous.Previous.Previous.Operand==normal.Previous.Previous.Previous.Operand,"one manager invocation attempts result delivery once across native return branches");
        Check(resultManager.Body.Instructions.Any(i=>Call(i,"GetKnownErrorCode")) &&
            resultManager.Body.Instructions.Any(i=>Call(i,"GetBoolResultObjectAndLogError")) &&
            InFinally(resultManager,resultManager.Body.Instructions.Single(i=>Call(i,"ClosePSdZConnection"))),"native cancellation recognition, exception result construction and connection finally remain");
        var scopeFinally=resultManager.Body.ExceptionHandlers.Single(h=>h.HandlerType==ExceptionHandlerType.Finally &&
            endScope.Offset>=h.HandlerStart.Offset && endScope.Offset<h.HandlerEnd.Offset);
        var close=resultManager.Body.Instructions.Single(i=>Call(i,"ClosePSdZConnection"));
        Check(endScope.Previous.OpCode==OpCodes.Ldloc && endScope.Previous.Operand==invocationScope &&
            scopeFinally.TryStart==resultManager.Body.Instructions[0] && close.Offset<scopeFinally.TryEnd.Offset &&
            beginScope.Offset>=scopeFinally.TryStart.Offset && terminal.Offset<scopeFinally.TryEnd.Offset,
            "outer finally closes the matching invocation scope on every native return and escaping connection-cleanup error");
        Check(!resultManager.Body.Instructions.Any(i=>Call(i,"set_Result") || Call(i,"set_ErrorCode") || Call(i,"set_ErrorMessage")) &&
            resultManager.Body.Instructions.Count(i=>Call(i,"ImportTokenResponse"))==1,"presentation hook does not rewrite native result fields or invoke import again");
        var session=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.ProgrammingEngine.ProgrammingSession");
        var vehicle=session.Properties.Single(p=>p.Name=="Vehicle");
        var cancellation=session.Properties.Single(p=>p.Name=="CancellationToken");
        Check(cancellation.GetMethod.IsPublic && cancellation.PropertyType.FullName=="System.Threading.CancellationToken","cancellation token getter is confirmed on this native build");
        Check(session.Methods.Single(m=>m.Name=="RequestTermination").Body.Instructions.Any(i=>Call(i,"Cancel") && ((MethodReference)i.Operand).DeclaringType.FullName=="System.Threading.CancellationTokenSource"),"native termination signals the same cancellation token source");
        Console.WriteLine("CONTEXT "+vehicle.GetMethod.Attributes+" "+vehicle.GetMethod.FullName);
        Check(!vehicle.GetMethod.IsStatic,"session Vehicle getter is an instance context read");
        TypeDefinition vehicleType=vehicle.PropertyType.Resolve();PropertyDefinition vin=null;
        while(vehicleType!=null && vin==null) {vin=vehicleType.Properties.SingleOrDefault(p=>p.Name=="VIN17");vehicleType=vehicleType.BaseType==null?null:vehicleType.BaseType.Resolve();}
        Console.WriteLine("CONTEXT "+(vin==null?"missing VIN":vin.GetMethod.Attributes+" "+vin.GetMethod.FullName));
        Check(vin!=null && vin.GetMethod.IsPublic && vin.PropertyType.FullName=="System.String","current VIN getter matches context association contract");
        Dump(dump,import);Dump(dump,fetch);Dump(dump,resultManager);
    }
    private static int Main(string[] args)
    {
        try {
            var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(args[0]);resolver.AddSearchDirectory(args[1]);
            var reader=new ReaderParameters {AssemblyResolver=resolver,InMemory=true};StringBuilder dump=new StringBuilder();
            using(var module=ModuleDefinition.ReadModule(Path.Combine(args[0],"RheingoldVehicleCommunication.dll"),reader))
            using(var native=ModuleDefinition.ReadModule(args[3],reader)) {Certificate(module,dump);CertificateResultScopes(module,native,dump);}
            using(var module=ModuleDefinition.ReadModule(Path.Combine(args[0],"RheingoldProgramming.dll"),reader))
            using(var native=ModuleDefinition.ReadModule(args[5],reader)) {Programming(module,dump);SfaTransport(module,dump);count+=ProtectionRouteTests.Run(module,native);RunPhase1RouteTests(module,dump);}
            using(var module=ModuleDefinition.ReadModule(Path.Combine(args[0],"RheingoldSessionController.dll"),reader))
            using(var native=ModuleDefinition.ReadModule(args[4],reader)) OuterCertificateScope(module,native,dump);
            using(var module=ModuleDefinition.ReadModule(Path.Combine(args[0],"RheingoldFASTA.dll"),reader))
            using(var native=ModuleDefinition.ReadModule(args[6],reader)) FastaOfflineGuardRoutes(module,native,dump);
            File.WriteAllText(args[2],dump.ToString(),new UTF8Encoding(false));Console.WriteLine("Passed "+count+" static route checks; no native methods executed.");return 0;
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }

    private static void RunPhase1RouteTests(ModuleDefinition module, StringBuilder dump)
    {
        var scLogic = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic");
        var calcNcd = scLogic.Methods.Single(m => m.Name == "CalculateAndSignNcd" && m.Parameters.Count == 1);
        Check(calcNcd.Body.Instructions.Any(i => Hook(i, "ReceiveSecureCodingReply")) &&
            !calcNcd.Body.Instructions.Any(i => Call(i, "GetBackendServiceUrl") || Call(i, "TryCalculateNcdAtUrl")),
            "CalculateAndSignNcd intercepts via EntryPoints.ReceiveSecureCodingReply with zero backend calls");

        var scState = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.ProgrammingEngine.States.CalculateNCDState")
            .Methods.Single(m => m.Name == "Handle" && m.Parameters.Count == 1);
        var abortedHook = scState.Body.Instructions.Single(i => Hook(i, "ConsumeSecureCodingAborted"));
        var createUserMsg = scState.Body.Instructions.Single(i => Call(i, "CreateUserMessage"));
        Check(abortedHook.Offset < createUserMsg.Offset, "CalculateNCDState checks aborted state before retry or offline fallback popups");

        var scAction = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureCoding.Actions.RequestOnlineNcdCalculationAction")
            .Methods.Single(m => m.Name == "RequestOnlineNcdCalculationAndDisplayResult");
        var actHook = scAction.Body.Instructions.Single(i => Hook(i, "ConsumeSecureCodingAborted"));
        var notifyQ = scAction.Body.Instructions.Single(i => Call(i, "NotifyQuestion"));
        Check(actHook.Offset < notifyQ.Offset, "RequestOnlineNcdCalculationAction exits cleanly on abort before NotifyQuestion retry popup");

        var evs = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ECUValidationService");
        var checkSrv = evs.Methods.Single(m => m.Name == "CheckECUValidationServer" && m.Parameters.Count == 0);
        Check(checkSrv.Body.Instructions.Any(i => Call(i, "get_SuccessResult")) &&
            !checkSrv.Body.Instructions.Any(i => Call(i, "IsBackendServerOnline")),
            "CheckECUValidationServer returns offline success without contacting backend");
        var retrieveCerts = evs.Methods.Single(m => m.Name == "RetrieveCertificatesFromServer" && m.Parameters.Count == 1);
        Check(retrieveCerts.Body.Instructions.Any(i => Hook(i, "ReceiveEcuValidationReply")) &&
            !retrieveCerts.Body.Instructions.Any(i => Call(i, "GetBackendServiceUrl") || Call(i, "PostJsonRequestToServer")),
            "RetrieveCertificatesFromServer intercepts via EntryPoints.ReceiveEcuValidationReply");

        var fscSvc = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Common.FscImportService");
        var dlRep = fscSvc.Methods.Single(m => m.Name == "DownloadRepFsc" && m.Parameters.Count == 0);
        var dlNew = fscSvc.Methods.Single(m => m.Name == "DownloadNewFsc" && m.Parameters.Count == 0);
        Check(dlRep.Body.Instructions.Any(i => Hook(i, "TryCollectRepFscFromWatch")) &&
            dlRep.Body.Instructions.Any(i => Call(i, "WriteSWTCache")) &&
            !dlRep.Body.Instructions.Any(i => Call(i, "GetSWTCodes")),
            "DownloadRepFsc routes Stage 1 via TryCollectRepFscFromWatch into EvaluateFscs and WriteSWTCache");
        Check(dlNew.Body.Instructions.Any(i => Hook(i, "ReceiveNewFscViaAuth")) &&
            !dlNew.Body.Instructions.Any(i => Call(i, "GetSWTCodes")),
            "DownloadNewFsc routes Stage 2 via ReceiveNewFscViaAuth into EvaluateFscs");

        var fscMgr = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.FscImportManager");
        var checkState = fscMgr.Methods.Single(m => m.Name == "CheckFscImportState");
        Check(checkState.Body.Instructions.Any(i => Hook(i, "HandleInteractiveFscImport")) &&
            !checkState.Body.Instructions.Any(i => Call(i, "ShowImportNewItemsPage") || Call(i, "ShowImportManualPage")) &&
            checkState.Body.Instructions.Any(i => Call(i, "Validate")) &&
            checkState.Body.Instructions.Any(i => Call(i, "FillTalWithFsc")) &&
            checkState.Body.Instructions.Any(i => Call(i, "CheckIbac")),
            "CheckFscImportState bypasses native manual pages while keeping Validate/FillTalWithFsc/CheckIbac");
        var fscStart = fscMgr.Methods.Single(m => m.Name == "Start" && m.Parameters.Count == 3);
        Check(fscStart.Body.Instructions.Any(i => Hook(i, "ConsumeFscAborted")),
            "FscImportManager.Start guards against showing empty native wizard when user cancels");
        Check(fscMgr.Methods.Any(m => m.Name == "ShowIbacStartPage") && fscMgr.Methods.Any(m => m.Name == "ShowIbacInputPage"),
            "15-char manual IBAC pages remain preserved intact");

        var getSingleFsc = fscSvc.Methods.Single(m => m.Name == "GetFscCodeByAppNoFromAll" && m.Parameters.Count == 2);
        Check(getSingleFsc.Body.Instructions.Any(i => Hook(i, "ReceiveSingleFsc")) &&
            getSingleFsc.Body.Instructions.Any(i => Call(i, "EvaluateFscCode")) &&
            !getSingleFsc.Body.Instructions.Any(i => Call(i, "GetSWTCodes")),
            "GetFscCodeByAppNoFromAll routes through EntryPoints.ReceiveSingleFsc into EvaluateFscCode without GetSWTCodes");
        var refreshRefFsc = fscSvc.Methods.Single(m => m.Name == "RefreshRefurbishFscCodesInCache" && m.Parameters.Count == 3);
        Check(refreshRefFsc.Body.Instructions.Any(i => Hook(i, "RefreshRefurbishFsc")) &&
            refreshRefFsc.Body.Instructions.Any(i => Call(i, "WriteSWTCache")) &&
            !refreshRefFsc.Body.Instructions.Any(i => Call(i, "GetRefurbishFscCode")),
            "RefreshRefurbishFscCodesInCache routes through EntryPoints.RefreshRefurbishFsc with conditional WriteSWTCache");
        var retActual = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.ProgrammingEngine.States.RetrieveActualSwtEnablingCodesState")
            .Methods.Single(m => m.Name == "Handle" && m.Parameters.Count == 1);
        Check(retActual.Body.Instructions.Any(i => Hook(i, "TryCollectRepFscFromWatch")) &&
            retActual.Body.Instructions.Any(i => Call(i, "set_RepEnablingCodes")) &&
            !retActual.Body.Instructions.Any(i => Call(i, "GetSWTCodes")) &&
            retActual.Body.ExceptionHandlers.Count == 3 &&
            retActual.Body.ExceptionHandlers[0].HandlerType == ExceptionHandlerType.Catch &&
            retActual.Body.ExceptionHandlers[0].TryStart.OpCode == OpCodes.Ldloc_2,
            "RetrieveActualSwtEnablingCodesState.Handle uses TryCollectRepFscFromWatch and keeps ldloc.2 inner catch TryStart");

        var kdsUi = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction");
        var kdsLegacy = kdsUi.Methods.Single(m => m.Name == "ShowWindowAndRunKdsOffline" && m.Parameters.Count == 1);
        var kdsModern = kdsUi.Methods.Single(m => m.Name == "ShowWindowAndRunNewAndImprovedKdsOffline" && m.Parameters.Count == 3);
        foreach (var km in new[] { kdsLegacy, kdsModern }) {
            var fin = km.Body.ExceptionHandlers.Single(h => h.HandlerType == ExceptionHandlerType.Finally);
            Check(km.Body.Instructions.Any(i => Hook(i, "ReceiveKdsOfflineReplyPath")) &&
                km.Body.Instructions.Any(i => Hook(i, "ReleaseOwnedKdsReplyFile")) &&
                !km.Body.Instructions.Any(i => Call(i, "Start") && ((MethodReference)i.Operand).DeclaringType.Name == "InteractionWizardController") &&
                km.Body.Instructions.Any(i => i.OpCode == OpCodes.Throw && i.Previous.OpCode == OpCodes.Newobj && ((MethodReference)i.Previous.Operand).DeclaringType.Name == "UserCanceledException") &&
                km.Body.Instructions.IndexOf(km.Body.Instructions.Single(i => Hook(i, "ReleaseOwnedKdsReplyFile"))) >= km.Body.Instructions.IndexOf(fin.HandlerStart),
                km.Name + " captures KDS reply offline, throws UserCanceledException on cancel, and releases zip in finally");
        }
        Check(kdsLegacy.Body.Instructions.Any(i => Call(i, "ComponentTheftProtectionOfflineProcessor")) &&
            kdsLegacy.Body.Instructions.Any(i => Call(i, "ShowRegisteredMessage")) &&
            kdsModern.Body.Instructions.Any(i => Call(i, "ComponentTheftProtectionOfflineNewAndImprovedProcessor")),
            "KdsOffline legacy and new-and-improved methods retain native offline processors");

        var hdd = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler");
        var hddDl = hdd.Methods.Single(m => m.Name == "DownloadFsc" && m.Parameters.Count == 2);
        Check(hddDl.Body.Instructions.Any(i => Hook(i, "ReceiveHddCardFsc")) &&
            !hddDl.Body.Instructions.Any(i => Call(i, "GetFSCList") || Call(i, "ConvertToIFSCProvided")) &&
            hddDl.Body.ExceptionHandlers.Count == 0,
            "HddFscHandler.DownloadFsc routes via EntryPoints.ReceiveHddCardFsc cleanly without EH leaks");
        var hddLoadLocal = hdd.Methods.Single(m => m.Name == "LoadLocalFsc" && m.Parameters.Count == 2);
        Check(hddLoadLocal.Body.Instructions.Any(i => Call(i, "DeserializeSWTCodeFromFile")),
            "HddFscHandler.LoadLocalFsc local loader remains untouched");
        var hddMaps = hdd.Methods.Single(m => m.Name == "GetNavigationMapsForExistingFSCs" && m.Parameters.Count == 2);
        var hddFscs = hdd.Methods.Single(m => m.Name == "GetNavigationFCSs" && m.Parameters.Count == 2);
        Check(hddMaps.Body.Instructions.Any(i => Hook(i, "CollectHddNavFscFromWatch")) &&
            !hddMaps.Body.Instructions.Any(i => Call(i, "GetIFscProvidedList")) &&
            hddMaps.Body.ExceptionHandlers.Count == 1 && hddMaps.Body.ExceptionHandlers[0].HandlerType == ExceptionHandlerType.Finally &&
            hddMaps.Body.ExceptionHandlers[0].TryStart.Offset > hddMaps.Body.Instructions.Single(i => Hook(i, "CollectHddNavFscFromWatch")).Offset,
            "HddFscHandler.GetNavigationMapsForExistingFSCs reads WatchFolder offline before intact Finally block");
        Check(hddFscs.Body.Instructions.Any(i => Hook(i, "CollectHddNavFscFromWatch")) &&
            !hddFscs.Body.Instructions.Any(i => Call(i, "GetIFscProvidedList")),
            "HddFscHandler.GetNavigationFCSs reads WatchFolder offline without contacting backend");

        var progSvc = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.ProgrammingService");
        var sp21 = progSvc.Methods.Single(m => m.Name == "ImportSecureTokenForSec4CnSp21");
        Check(sp21.Body.Instructions.Any(i => Call(i, "WriteSfaNewFeatureForVehicleAutomatic")),
            "ImportSecureTokenForSec4CnSp21 routes through SecureTokenAuto-covered WriteSfaNewFeatureForVehicleAutomatic");
        var executeIpb = progSvc.Methods.Single(m => m.Name == "ExecuteIPBEcuValidation");
        var ipbHook = executeIpb.Body.Instructions.Single(i => Hook(i, "ConsumeEcuValidationAborted"));
        var ipbBsp = executeIpb.Body.Instructions.Single(i => Call(i, "ExecuteEcuValidationViaBusinessServiceProgrammes"));
        Check(ipbHook.Offset < ipbBsp.Offset,
            "ExecuteIPBEcuValidation checks ConsumeEcuValidationAborted before BSP fallback");

        var voMgr = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.VehicleOrderImportManager");
        var downloadVo = voMgr.Methods.Single(m => m.Name == "DownloadVo" && m.Parameters.Count == 0);
        Check(downloadVo.Body.Instructions.Any(i => Hook(i, "ReceiveVehicleOrderDto")) &&
            !downloadVo.Body.Instructions.Any(i => Call(i, "GetServiceStateLayer2Update")),
            "VehicleOrderImportManager.DownloadVo routes via EntryPoints.ReceiveVehicleOrderDto without SSL2 backend");

        var zgwSvc = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ZgwRepairService");
        var getSvk = zgwSvc.Methods.Single(m => m.Name == "GetSvkFromWebservice" && m.Parameters.Count == 1);
        var getEcuList = zgwSvc.Methods.Single(m => m.Name == "GetEcuListFromWebService" && m.Parameters.Count == 1);
        Check(getSvk.Body.Instructions.Any(i => Hook(i, "ReceiveZgwRescueDto")) &&
            !getSvk.Body.Instructions.Any(i => Call(i, "GetServiceStateLayer2Update")),
            "ZgwRepairService.GetSvkFromWebservice routes via EntryPoints.ReceiveZgwRescueDto without SSL2 backend");
        Check(getEcuList.Body.Instructions.Any(i => Hook(i, "ReceiveZgwRescueDto")) &&
            !getEcuList.Body.Instructions.Any(i => Call(i, "GetServiceStateLayer2Update")),
            "ZgwRepairService.GetEcuListFromWebService routes via EntryPoints.ReceiveZgwRescueDto without SSL2 backend");

        var progErr = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.ProgrammingErrorHandler");
        var handleZgw = progErr.Methods.Single(m => m.Name == "HandleZgwRepair" && m.Parameters.Count == 0);
        Check(!handleZgw.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && String.Equals(i.Operand as string, "BMW.Rheingold.OnlineMode", StringComparison.Ordinal)) &&
            handleZgw.Body.Instructions.Any(i => Call(i, "StartSpecialPlan")),
            "ProgrammingErrorHandler.HandleZgwRepair allows offline ZGW repair into StartSpecialPlan");

        var connMgrType = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager");
        var getBau = connMgrType.Methods.Single(m => m.Name == "GetBauIStufe" && m.Parameters.Count == 0);
        Check(getBau.Body.Instructions.Any(i => Hook(i, "ResolveRescueBuildILevel")) &&
            getBau.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && String.Equals(i.Operand as string, "BMW.Rheingold.Programming.BuildILevel", StringComparison.Ordinal)),
            "ConnectionManager.GetBauIStufe enriches missing BuildILevel via EntryPoints.ResolveRescueBuildILevel");

        Dump(dump, calcNcd); Dump(dump, scState); Dump(dump, scAction);
        Dump(dump, checkSrv); Dump(dump, retrieveCerts); Dump(dump, executeIpb);
        Dump(dump, dlRep); Dump(dump, dlNew); Dump(dump, checkState); Dump(dump, fscStart);
        Dump(dump, getSingleFsc); Dump(dump, refreshRefFsc); Dump(dump, retActual);
        Dump(dump, kdsLegacy); Dump(dump, kdsModern); Dump(dump, hddDl); Dump(dump, hddMaps); Dump(dump, hddFscs);
        Dump(dump, downloadVo); Dump(dump, getSvk); Dump(dump, getEcuList); Dump(dump, handleZgw); Dump(dump, getBau);
    }

    private static void FastaOfflineGuardRoutes(ModuleDefinition module, ModuleDefinition native, StringBuilder dump)
    {
        var nop = Types(module.Types).Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop");
        var origNop = Types(native.Types).Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop");
        var mac = nop.Methods.Single(m => m.Name == "get_MacAddressForRequests" && m.Parameters.Count == 0);
        var origMac = origNop.Methods.Single(m => m.Name == "get_MacAddressForRequests" && m.Parameters.Count == 0);
        var perf = nop.Methods.Single(m => m.Name == "UpdateProtocolTypeItemToPerformed" && m.Parameters.Count == 1);
        var online = nop.Methods.Single(m => m.Name == "ProtocolOnlinePatch");
        Check(origMac.Body.Instructions.Any(i => i.OpCode == OpCodes.Throw), "native Fasta2ServiceNop.get_MacAddressForRequests originally throws");
        Check(mac.Body.Instructions.Count == 2 && mac.Body.Instructions[0].OpCode == OpCodes.Ldstr &&
            String.Equals(mac.Body.Instructions[0].Operand as string, "000000000000", StringComparison.Ordinal) &&
            mac.Body.Instructions[1].OpCode == OpCodes.Ret,
            "patched Fasta2ServiceNop.get_MacAddressForRequests returns zero MAC string without throwing");
        Check(perf.Body.Instructions.Count == 1 && perf.Body.Instructions[0].OpCode == OpCodes.Ret,
            "patched Fasta2ServiceNop.UpdateProtocolTypeItemToPerformed is a safe no-op");
        Check(online.Body.Instructions.Count == 1 && online.Body.Instructions[0].OpCode == OpCodes.Ret,
            "patched Fasta2ServiceNop.ProtocolOnlinePatch is a safe no-op");
        Check(!nop.Methods.Any(m => m.HasBody && m.Body.Instructions.Any(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName == "System.NotImplementedException")),
            "Fasta2ServiceNop has zero remaining NotImplementedException throws");
        Dump(dump, mac); Dump(dump, perf); Dump(dump, online);
    }
}
