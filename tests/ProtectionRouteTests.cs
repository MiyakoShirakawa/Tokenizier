using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ProtectionRouteTests
{
    private const string Entry = "Bridge.IstaManualAuth.EntryPoints";
    private static int count;
    private static void Check(bool value,string label)
    { if(!value) throw new Exception(label); count++; Console.WriteLine("PASS "+label); }
    private static bool Call(Instruction i,string name)
    { var m=i.Operand as MethodReference; return m!=null && m.Name==name; }
    private static bool Hook(Instruction i,string name)
    { return Call(i,name) && ((MethodReference)i.Operand).DeclaringType.FullName==Entry; }
    private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> roots)
    { foreach(var t in roots) {yield return t;foreach(var n in Types(t.NestedTypes)) yield return n;} }
    private static string[] Calls(MethodDefinition method)
    {
        return method.Body.Instructions.Where(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName!=Entry)
            .Select(i=>i.OpCode.Code+":"+((MethodReference)i.Operand).FullName).ToArray();
    }
    private static string[] Shape(MethodDefinition method)
    {
        var body=method.Body.Instructions;
        return body.Select(i=>i.OpCode.Name+":"+(i.Operand is Instruction?"target:"+body.IndexOf((Instruction)i.Operand):
            i.Operand is Instruction[]?String.Join(",",((Instruction[])i.Operand).Select(body.IndexOf)):
            i.Operand is MemberReference?((MemberReference)i.Operand).FullName:
            i.Operand is VariableDefinition?"local:"+((VariableDefinition)i.Operand).Index:
            i.Operand is ParameterDefinition?"arg:"+((ParameterDefinition)i.Operand).Index:Convert.ToString(i.Operand))).ToArray();
    }
    private static void Scope(MethodDefinition method,MethodDefinition original,string beginName,string endName,bool endSession)
    {
        var body=method.Body.Instructions;
        var begin=body.Single(i=>Hook(i,beginName));var end=body.Single(i=>Hook(i,endName));
        var scope=begin.Next.Operand as VariableDefinition;
        var outer=method.Body.ExceptionHandlers.Last();
        Check(begin.Next.OpCode==OpCodes.Stloc && scope!=null && begin.Previous.OpCode==OpCodes.Ldfld &&
            ((FieldReference)begin.Previous.Operand).Name=="_session" && begin.Previous.Previous==body[0],
            method.Name+" captures its exact session before native entry");
        Check(outer.HandlerType==ExceptionHandlerType.Finally && outer.TryStart==body[0] &&
            body.IndexOf(end)>=body.IndexOf(outer.HandlerStart) && body.IndexOf(end)<body.IndexOf(outer.HandlerEnd) &&
            end.Previous.OpCode==OpCodes.Ldloc && end.Previous.Operand==scope,
            method.Name+" releases its matching route scope in outer finally");
        Check(!endSession || (end.Previous.Previous.OpCode==OpCodes.Ldfld &&
            end.Previous.Previous.Operand==begin.Previous.Operand && end.Previous.Previous.Previous.OpCode==OpCodes.Ldarg_0),
            method.Name+" cleanup retains the exact session identity");
        Check(method.Body.ExceptionHandlers.Count==original.Body.ExceptionHandlers.Count+1 &&
            body.Count(i=>i.OpCode==OpCodes.Ret)==1 && outer.HandlerEnd.OpCode==OpCodes.Ldloc &&
            outer.HandlerEnd.Next.OpCode==OpCodes.Ret,
            method.Name+" covers native returns and escaping native cleanup errors");
        Check(Calls(method).SequenceEqual(Calls(original)),method.Name+" preserves all original native calls in order");
        var finish=body.Single(i=>Call(i,"FinishPsdzConnection"));
        Check(body.IndexOf(finish)<body.IndexOf(outer.TryEnd),method.Name+" includes PSdZ connection cleanup in scope lifetime");
    }
    internal static int Run(ModuleDefinition module,ModuleDefinition original)
    {
        count=0;
        var capture=(MethodDefinition)module.LookupToken(0x06001465);
        var import=(MethodDefinition)module.LookupToken(0x06001468);
        Scope(capture,(MethodDefinition)original.LookupToken(0x06001465),"BeginProtectionCapture","EndProtectionCapture",false);
        Scope(import,(MethodDefinition)original.LookupToken(0x06001468),"BeginProtectionImport","EndProtectionImport",true);
        var all=Types(module.Types).SelectMany(t=>t.Methods).Where(m=>m.HasBody).ToArray();
        Check(all.Where(m=>m.Body.Instructions.Any(i=>Hook(i,"BeginProtectionImport"))).SequenceEqual(new[] {import}),
            "ordinary token imports cannot create a protection import scope");
        Check(all.Where(m=>m.Body.Instructions.Any(i=>Hook(i,"BeginProtectionCapture"))).SequenceEqual(new[] {capture}),
            "ordinary request saves cannot create a protection capture scope");

        var transport=(MethodDefinition)module.LookupToken(0x0600146c);var body=transport.Body.Instructions;
        var receive=body.Single(i=>Hook(i,"ReceiveProtectionReply"));var save=body.Single(i=>Call(i,"SaveResponseJson"));
        Check(!body.Any(i=>Call(i,"RetrieveSfaResponseFromServer") || Call(i,"PostJsonRequestToServer") || Call(i,"get_SuccessResult")),
            "protection response acquisition replaces only its backend producer without synthetic success");
        Check(receive.Previous.OpCode==OpCodes.Ldfld && ((FieldReference)receive.Previous.Operand).Name=="_session" &&
            receive.Previous.Previous.OpCode==OpCodes.Ldarg_0 && receive.Previous.Previous.Previous.OpCode==OpCodes.Ldarg &&
            receive.Previous.Previous.Previous.Operand==transport.Parameters[0],"protection reply uses the original request path and session");
        Check(receive.Next.OpCode==OpCodes.Stloc && save.Previous.Previous.OpCode==OpCodes.Ldloc &&
            save.Previous.Previous.Operand==receive.Next.Operand && Call(save.Previous,"get_SavingProgrammingProtectionDefaultPath"),
            "manual protection response reaches original protection-directory save");
        var sourceTransport=(MethodDefinition)original.LookupToken(0x0600146c);
        var sourceSave=sourceTransport.Body.Instructions.Single(i=>Call(i,"SaveResponseJson"));
        Check(body.Skip(body.IndexOf(save)).Where(i=>i.Operand is MethodReference).Select(i=>((MethodReference)i.Operand).FullName)
            .SequenceEqual(sourceTransport.Body.Instructions.Skip(sourceTransport.Body.Instructions.IndexOf(sourceSave))
                .Where(i=>i.Operand is MethodReference).Select(i=>((MethodReference)i.Operand).FullName)),
            "protection save failure and path-return consumers remain native");

        foreach(int token in new[] {0x0600146d,0x0600146e,0x06001094}) {
            var method=(MethodDefinition)module.LookupToken(token);var native=(MethodDefinition)original.LookupToken(token);
            Check(Shape(method).SequenceEqual(Shape(native)),method.Name+" retains original parser blacklist current-SVT write and native result logic");
        }
        var planning=(MethodDefinition)module.LookupToken(0x06000d1e);var p=planning.Body.Instructions;
        var beginPlanning=p.Single(i=>Hook(i,"BeginSfaPlanning"));var scopePlanning=beginPlanning.Next.Operand as VariableDefinition;
        Check(beginPlanning.Previous.OpCode==OpCodes.Ldarg && beginPlanning.Previous.Operand==planning.Parameters[0] &&
            beginPlanning.Previous.Previous.OpCode==OpCodes.Newobj &&
            ((MethodReference)beginPlanning.Previous.Previous.Operand).DeclaringType.Name=="SecureTokenRetriever" &&
            beginPlanning.Next.OpCode==OpCodes.Stloc && scopePlanning!=null,
            "planning scope begins after retriever construction and preserves its stacked object");
        foreach(string name in new[] {"LoadSecureTokensFromServer","TryGenerateTargetState"}) {
            var producer=p.Single(i=>Call(i,name));
            Check(producer.Next.OpCode==OpCodes.Dup && producer.Next.Next.OpCode==OpCodes.Ldloc &&
                producer.Next.Next.Operand==scopePlanning && Hook(producer.Next.Next.Next,"CheckSfaPlanningResult") &&
                Call(producer.Next.Next.Next.Next,"get_ResultObject"),name+" checks native result before consuming its payload");
        }
        var persist=p.Single(i=>Call(i,"set_TargetFeatures"));
        Check(persist.Next.OpCode==OpCodes.Ldloc && persist.Next.Operand==scopePlanning && Hook(persist.Next.Next,"CompleteSfaPlanning"),
            "planning completes only after original target-feature persistence");
        var endPlanning=p.Single(i=>Hook(i,"EndSfaPlanning"));var final=planning.Body.ExceptionHandlers.Last();
        Check(final.HandlerType==ExceptionHandlerType.Finally && final.TryStart==p[0] &&
            p.IndexOf(endPlanning)>=p.IndexOf(final.HandlerStart) && p.IndexOf(endPlanning)<p.IndexOf(final.HandlerEnd) &&
            endPlanning.Previous.OpCode==OpCodes.Ldloc && endPlanning.Previous.Operand==scopePlanning,
            "planning cleanup covers alternate branches early exits and native catches");
        Check(Calls(planning).SequenceEqual(Calls((MethodDefinition)original.LookupToken(0x06000d1e))),
            "planning retains special-action bypass and all native calls");

        var manual=all.Single(m=>m.Name=="StartFullManualProcedure");var saved=manual.Body.Instructions.Single(i=>Call(i,"SaveRequestToFile"));
        Check(saved.Next.OpCode==OpCodes.Dup && Call(saved.Next.Next,"get_Result") && saved.Next.Next.Next.OpCode==OpCodes.Brtrue &&
            saved.Next.Next.Next.Next.OpCode==OpCodes.Pop && (saved.Next.Next.Next.Next.Next.OpCode==OpCodes.Ldloc_0 || saved.Next.Next.Next.Next.Next.OpCode==OpCodes.Ldloc || saved.Next.Next.Next.Next.Next.OpCode==OpCodes.Ldloc_S) &&
            saved.Next.Next.Next.Next.Next.Next.OpCode==OpCodes.Ret,"manual save failure returns the native empty answer before response import");
        var ctor=(MethodReference)manual.Body.Instructions[0].Operand;
        Check(manual.Body.Instructions[0].OpCode==OpCodes.Newobj && manual.Body.Instructions[1].OpCode==OpCodes.Stloc_0 &&
            ctor.DeclaringType.Name=="ManualProcedureAnswer" && !ctor.Resolve().Body.Instructions.Any(i=>i.OpCode==OpCodes.Stfld),
            "manual early failure answer has no response paths or automatic retry flag");
        return count;
    }
}
