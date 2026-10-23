using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PatchTool
{
    private const string EntryType="Bridge.IstaManualAuth.EntryPoints";
    private static readonly Dictionary<string,string> Sources=new Dictionary<string,string> {
        {"RheingoldVehicleCommunication.dll","f33951829711e09eea1b7a40f326e723fcc1bd0bebc9c0d2e8a9d7808b14cf02"},
        {"RheingoldProgramming.dll","5c47338bb5df47035db239d300f1a5754b41a370660d9bb9883b6177eec7d85e"},
        {"RheingoldSessionController.dll","2f1f386a211f2487554c54f1931856f6ede23781f1a9286ce20677399452a4e7"}
    };
    private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> roots)
    {foreach(TypeDefinition t in roots) {yield return t;foreach(TypeDefinition n in Types(t.NestedTypes)) yield return n;}}
    private static string Hash(byte[] bytes) {using(SHA256 sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    private static bool Calls(Instruction i,string name) {MethodReference m=i.Operand as MethodReference;return m!=null && m.Name==name;}
    private static string Code(OpCode code) {string s=code.Code.ToString();return code.OperandType==OperandType.ShortInlineBrTarget?s.Substring(0,s.Length-2):s;}

    private sealed class Delta
    {
        internal readonly MethodDefinition Method;
        internal readonly Instruction[] Original;
        internal readonly OpCode[] Codes;
        internal readonly object[] Operands;
        internal readonly string[] Locals;
        internal readonly ExceptionHandler[] Handlers;
        internal readonly Instruction[][] Regions;
        internal readonly ExceptionHandlerType[] HandlerTypes;
        internal readonly string[] CatchTypes;
        internal readonly HashSet<Instruction> Removed=new HashSet<Instruction>();
        internal readonly HashSet<Instruction> Returns=new HashSet<Instruction>();
        internal readonly Dictionary<ExceptionHandler,Instruction> MovedStarts=new Dictionary<ExceptionHandler,Instruction>();
        internal Instruction Epilogue;
        internal VariableDefinition ReturnLocal;
        internal string PatchedHash;
        internal int MaxStack;
        internal Delta(MethodDefinition method)
        {
            Method=method;Original=method.Body.Instructions.ToArray();Codes=Original.Select(i=>i.OpCode).ToArray();Operands=Original.Select(i=>i.Operand).ToArray();
            Locals=method.Body.Variables.Select(v=>v.VariableType.FullName).ToArray();Handlers=method.Body.ExceptionHandlers.ToArray();
            Regions=Handlers.Select(h=>new[] {h.TryStart,h.TryEnd,h.HandlerStart,h.HandlerEnd,h.FilterStart}).ToArray();
            HandlerTypes=Handlers.Select(h=>h.HandlerType).ToArray();CatchTypes=Handlers.Select(h=>h.CatchType==null?null:h.CatchType.FullName).ToArray();
        }
        internal void MoveTryStart(Instruction oldStart,Instruction newStart)
        {
            foreach(ExceptionHandler h in Handlers.Where(h=>h.TryStart==oldStart)) {h.TryStart=newStart;MovedStarts.Add(h,newStart);}
        }
        internal void VerifyNativeProjection()
        {
            Instruction[] kept=Original.Where(i=>!Removed.Contains(i)).ToArray();
            if(!Method.Body.Instructions.Where(i=>Original.Contains(i)).SequenceEqual(kept)) throw new InvalidDataException("Native instruction order changed: "+Method.FullName);
            for(int n=0;n<Original.Length;n++) {
                Instruction i=Original[n];if(Removed.Contains(i)) continue;
                if(Returns.Contains(i)) {
                    if(i.OpCode!=OpCodes.Stloc || i.Operand!=ReturnLocal || i.Next.OpCode!=OpCodes.Leave || i.Next.Operand!=Epilogue)
                        throw new InvalidDataException("Return/finally bridge changed.");
                } else if(Code(i.OpCode)!=Code(Codes[n]) || !Object.Equals(i.Operand,Operands[n])) throw new InvalidDataException("Native instruction changed: "+Method.FullName+" #"+n);
            }
            if(!Locals.SequenceEqual(Method.Body.Variables.Take(Locals.Length).Select(v=>v.VariableType.FullName))) throw new InvalidDataException("Native local changed.");
            if(!Handlers.SequenceEqual(Method.Body.ExceptionHandlers.Take(Handlers.Length))) throw new InvalidDataException("Native exception handler order changed.");
            for(int n=0;n<Handlers.Length;n++) {
                ExceptionHandler h=Handlers[n];Instruction[] old=Regions[n];
                if(h.HandlerType!=HandlerTypes[n] || (h.CatchType==null?null:h.CatchType.FullName)!=CatchTypes[n] ||
                    h.TryStart!=(MovedStarts.ContainsKey(h)?MovedStarts[h]:old[0]) || h.TryEnd!=old[1] || h.HandlerStart!=old[2] || h.HandlerEnd!=old[3] || h.FilterStart!=old[4]) throw new InvalidDataException("Native exception region changed.");
            }
            MaxStack=VerifyStack(Method);Method.Body.MaxStackSize=Math.Max(Method.Body.MaxStackSize,MaxStack);
            PatchedHash=Fingerprint(Method);
        }
    }

    private static void InsertBefore(MethodDefinition m,Instruction target,IEnumerable<Instruction> items)
    {ILProcessor il=m.Body.GetILProcessor();foreach(Instruction i in items) il.InsertBefore(target,i);}
    private static void InsertAfter(MethodDefinition m,Instruction target,IEnumerable<Instruction> items)
    {ILProcessor il=m.Body.GetILProcessor();foreach(Instruction i in items) {il.InsertAfter(target,i);target=i;}}
    private static MethodReference Hook(ModuleDefinition module,TypeDefinition helper,string name)
    {return module.ImportReference(helper.Methods.Single(m=>m.Name==name));}
    private static VariableDefinition Local(MethodDefinition m,TypeReference type) {VariableDefinition v=new VariableDefinition(type);m.Body.Variables.Add(v);m.Body.InitLocals=true;return v;}

    private static void ExpandBranches(MethodDefinition m)
    {
        foreach(Instruction i in m.Body.Instructions.Where(i=>i.OpCode.OperandType==OperandType.ShortInlineBrTarget)) {
            string name=i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2);
            i.OpCode=(OpCode)typeof(OpCodes).GetFields().Single(f=>f.FieldType==typeof(OpCode) && ((OpCode)f.GetValue(null)).Name==name).GetValue(null);
        }
    }

    private static void Finally(Delta delta,IEnumerable<Instruction> cleanup)
    {
        MethodDefinition m=delta.Method;ILProcessor il=m.Body.GetILProcessor();
        delta.ReturnLocal=Local(m,m.ReturnType);delta.Epilogue=Instruction.Create(OpCodes.Ldloc,delta.ReturnLocal);
        Instruction finallyStart=Instruction.Create(OpCodes.Nop);
        foreach(Instruction i in m.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()) {
            delta.Returns.Add(i);i.OpCode=OpCodes.Stloc;i.Operand=delta.ReturnLocal;il.InsertAfter(i,Instruction.Create(OpCodes.Leave,delta.Epilogue));
        }
        Instruction start=m.Body.Instructions[0];il.Append(finallyStart);foreach(Instruction i in cleanup) il.Append(i);
        il.Append(Instruction.Create(OpCodes.Endfinally));il.Append(delta.Epilogue);il.Append(Instruction.Create(OpCodes.Ret));
        m.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) {TryStart=start,TryEnd=finallyStart,HandlerStart=finallyStart,HandlerEnd=delta.Epilogue});
    }

    private static void ObserveReturns(Delta delta,Func<VariableDefinition,IEnumerable<Instruction>> observe)
    {
        MethodDefinition m=delta.Method;
        Instruction[] returns=delta.Original.Where(i=>i.OpCode==OpCodes.Ret).ToArray();
        if(returns.Length==0 || delta.Original.Any(i=>i.Operand is Instruction && returns.Contains((Instruction)i.Operand) ||
            i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(returns.Contains)))
            throw new InvalidDataException("Native return has an unsupported direct branch target: "+m.FullName);
        VariableDefinition value=Local(m,m.ReturnType);
        foreach(Instruction ret in returns) {
            List<Instruction> code=new List<Instruction> {Instruction.Create(OpCodes.Stloc,value)};
            code.AddRange(observe(value));code.Add(Instruction.Create(OpCodes.Ldloc,value));
            InsertBefore(m,ret,code);
        }
    }

    private static Delta PatchSec4DiagAttempt(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        if(m.Name!="InitVCI" || m.Parameters.Count!=3 || m.Parameters[0].Name!="device" ||
            m.ReturnType.FullName!="BMW.Rheingold.CoreFramework.Contracts.BoolResultObject")
            throw new InvalidDataException("Unexpected native VCI initialization signature.");
        Delta d=new Delta(m);VariableDefinition scope=Local(m,module.TypeSystem.Object);
        InsertBefore(m,d.Original[0],new[] {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"BeginSec4DiagAttempt")),Instruction.Create(OpCodes.Stloc,scope)});
        ObserveReturns(d,value=>new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Ldloc,value),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"CompleteSec4DiagAttempt"))});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"EndSec4DiagAttempt"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchSec4DiagProof(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        if(m.Name!="CheckAuthentificationState" || m.ReturnType.MetadataType!=MetadataType.Boolean || m.Parameters.Count!=1 ||
            m.Body.Variables[0].VariableType.FullName!="BMW.Rheingold.CoreFramework.Sec4Diag.ISec4DiagHandler")
            throw new InvalidDataException("Unexpected native authentication proof context.");
        Delta d=new Delta(m);VariableDefinition handler=m.Body.Variables[0];
        ObserveReturns(d,value=>new[] {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),
            Instruction.Create(OpCodes.Ldloc,handler),Instruction.Create(OpCodes.Ldloc,value),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"ObserveSec4DiagProof"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchSec4DiagOuter(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        if(m.Name!="HandleVCI" || m.Parameters.Count!=3 || !m.Parameters[0].ParameterType.IsByReference ||
            m.ReturnType.FullName!="BMW.Rheingold.CoreFramework.Contracts.BoolResultObject" || m.Body.ExceptionHandlers.Count!=0)
            throw new InvalidDataException("Unexpected native outer authentication signature.");
        Delta d=new Delta(m);
        MethodDefinition getEcu=m.DeclaringType.Methods.Single(x=>x.Name=="get_EcuKom");
        if(getEcu.Body.Instructions.Count!=3 || getEcu.Body.Instructions[0].OpCode!=OpCodes.Ldarg_0 ||
            getEcu.Body.Instructions[1].OpCode!=OpCodes.Ldfld || ((FieldReference)getEcu.Body.Instructions[1].Operand).Name!="ecuKom" ||
            getEcu.Body.Instructions[2].OpCode!=OpCodes.Ret)
            throw new InvalidDataException("Native current VCI context getter changed.");
        Instruction[] retries=d.Original.Where(i=>Calls(i,"HandleVCI") && ((MethodReference)i.Operand).FullName==m.FullName).ToArray();
        if(retries.Length!=2) throw new InvalidDataException("Unexpected native authentication retry sites.");
        VariableDefinition scope=Local(m,module.TypeSystem.Object);
        InsertBefore(m,d.Original[0],new[] {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Ldind_Ref),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"BeginSec4DiagOuter")),Instruction.Create(OpCodes.Stloc,scope)});
        foreach(Instruction retry in retries) InsertBefore(m,retry,new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"AllowSec4DiagRetry"))});
        ObserveReturns(d,value=>new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,getEcu),
            Instruction.Create(OpCodes.Ldloc,value),Instruction.Create(OpCodes.Call,Hook(module,helper,"ObserveSec4DiagFinal"))});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"EndSec4DiagOuter"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchSec4Diag(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        Instruction factory=o.Single(i=>Calls(i,"Create") && ((MethodReference)i.Operand).DeclaringType.Name=="Sec4DiagProcessorFactory");
        Instruction backend=o.Single(i=>Calls(i,"SendDataToBackend"));Instruction nativeStart=factory.Previous,consume=backend.Next.Next;
        if(backend.Next.OpCode!=OpCodes.Stloc_0 || consume.OpCode!=OpCodes.Ldloc_0) throw new InvalidDataException("Unexpected response local.");
        Instruction build=o.Single(i=>Calls(i,"BuildRequestModel")),vin=o.Single(i=>Calls(i,"get_VIN"));
        bool background=m.Name=="RequestCaAndSubCACertificates";
        List<Instruction> code=new List<Instruction>();
        if(background) {code.Add(Instruction.Create(OpCodes.Ldarg,m.Parameters.Single(p=>p.Name=="testRun")));code.Add(Instruction.Create(OpCodes.Brtrue,nativeStart));}
        code.AddRange(new[] {Instruction.Create(OpCodes.Ldarg,m.Parameters[1]),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Callvirt,(MethodReference)vin.Operand),
            Instruction.Create(OpCodes.Callvirt,(MethodReference)build.Operand),Instruction.Create(OpCodes.Ldarg,m.Parameters[1]),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),
            Instruction.Create(OpCodes.Ldstr,background?"CaSubCa":"S29"),Instruction.Create(OpCodes.Call,Hook(module,helper,"ReceiveSec4Diag")),Instruction.Create(OpCodes.Stloc_0),Instruction.Create(OpCodes.Br,consume)});
        InsertBefore(m,nativeStart,code);
        if(!background) {
            int first=Array.IndexOf(o,nativeStart),last=Array.IndexOf(o,backend.Next);
            for(int n=first;n<=last;n++) {d.Removed.Add(o[n]);m.Body.Instructions.Remove(o[n]);}
        } else {
            Instruction log=o.Single(i=>i.OpCode==OpCodes.Ldstr && ((string)i.Operand).StartsWith("Successfull:",StringComparison.Ordinal));
            Instruction returnStart=o[o.Length-2];
            InsertBefore(m,log,new[] {Instruction.Create(OpCodes.Ldarg,m.Parameters.Single(p=>p.Name=="testRun")),Instruction.Create(OpCodes.Brfalse,returnStart)});
        }
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchSave(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="session");
        FieldReference[] destinations=o.Where(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="requestDestinationFolderPath").Select(i=>(FieldReference)i.Operand).ToArray();
        if(destinations.Length==0 || destinations.Any(f=>f.FullName!=destinations[0].FullName)) throw new InvalidDataException("Unexpected destination field.");
        FieldReference destination=destinations[0];
        Instruction start=d.Handlers.Single().TryStart;
        Instruction show=o.Single(i=>Calls(i,"ShowWindow")),copy=o.Single(i=>Calls(i,"Copy") && ((MethodReference)i.Operand).DeclaringType.FullName=="System.IO.File");
        VariableDefinition directory=Local(m,module.TypeSystem.String),owner=Local(m,module.TypeSystem.Object),success=Local(m,module.TypeSystem.Boolean);
        List<Instruction> code=new List<Instruction> {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),Instruction.Create(OpCodes.Stloc,owner),Instruction.Create(OpCodes.Ldarg,m.Parameters[0])};
        if(m.Parameters.Count==3) code.Add(Instruction.Create(OpCodes.Ldarg,m.Parameters[1]));
        else {code.Add(Instruction.Create(OpCodes.Ldarg,m.Parameters[0]));code.Add(Instruction.Create(OpCodes.Call,module.ImportReference(typeof(Path).GetMethod("GetFileName",new[] {typeof(string)}))));}
        code.Add(Instruction.Create(OpCodes.Ldloc,owner));code.Add(m.Parameters.Count==3?Instruction.Create(OpCodes.Ldarg,m.Parameters[2]):Instruction.Create(OpCodes.Ldc_I4_0));
        code.Add(Instruction.Create(OpCodes.Call,Hook(module,helper,"CaptureTokenFile")));code.Add(Instruction.Create(OpCodes.Stloc,directory));
        code.Add(Instruction.Create(OpCodes.Ldloc,directory));code.Add(Instruction.Create(OpCodes.Brfalse,start));
        code.Add(Instruction.Create(OpCodes.Ldloc_0));code.Add(Instruction.Create(OpCodes.Ldloc,directory));code.Add(Instruction.Create(OpCodes.Stfld,destination));code.Add(Instruction.Create(OpCodes.Br,show.Next));
        InsertBefore(m,start,code);d.MoveTryStart(start,code[0]);
        if(copy.Previous.OpCode!=OpCodes.Ldloc_1) throw new InvalidDataException("Unexpected saved file local.");
        InsertAfter(m,copy,new[] {Instruction.Create(OpCodes.Ldloc,owner),Instruction.Create(OpCodes.Ldloc,directory),Instruction.Create(OpCodes.Ldloc_1),Instruction.Create(OpCodes.Call,Hook(module,helper,"ConfirmTokenRequestExported"))});
        Instruction successfulReturn=o.First(i=>i.OpCode==OpCodes.Ret);
        if(successfulReturn.Previous.OpCode!=OpCodes.Newobj || ((MethodReference)successfulReturn.Previous.Operand).DeclaringType.FullName!=m.ReturnType.FullName) throw new InvalidDataException("Unexpected save result.");
        InsertBefore(m,successfulReturn,new[] {Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Stloc,success)});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldloc,owner),Instruction.Create(OpCodes.Ldloc,directory),Instruction.Create(OpCodes.Ldloc,success),Instruction.Create(OpCodes.Call,Hook(module,helper,"FinishTokenCapture"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchImport(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="session");
        FieldReference selected=(FieldReference)o.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="selectedPath").Operand;
        Instruction start=d.Handlers.First(h=>h.HandlerType==ExceptionHandlerType.Catch).TryStart,show=o.Single(i=>Calls(i,"ShowWindow"));
        VariableDefinition path=Local(m,module.TypeSystem.String),success=Local(m,module.TypeSystem.Boolean);
        Instruction[] code={Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),Instruction.Create(OpCodes.Ldloca,path),Instruction.Create(OpCodes.Call,Hook(module,helper,"TryGetTokenReplyPath")),
            Instruction.Create(OpCodes.Brfalse,start),Instruction.Create(OpCodes.Ldloc_0),Instruction.Create(OpCodes.Ldloc,path),Instruction.Create(OpCodes.Stfld,selected),Instruction.Create(OpCodes.Br,show.Next)};
        InsertBefore(m,start,code);d.MoveTryStart(start,code[0]);
        Instruction extract=o.Single(i=>Calls(i,"ExtractJsonZipFile"));
        Instruction result=o.Skip(Array.IndexOf(o,extract)).First(i=>i.OpCode==OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName==m.ReturnType.FullName);
        Instruction completed=result.Next.Next;
        if(completed.Previous.OpCode!=OpCodes.Stloc_3 || completed.Previous.Previous.OpCode!=OpCodes.Newobj) throw new InvalidDataException("Unexpected import result.");
        InsertBefore(m,completed,new[] {Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Stloc,success)});
        Instruction retry=o.Single(i=>Calls(i,"ImportTokenResponseJson"));
        if(retry.Previous.OpCode!=OpCodes.Ldarg_0) throw new InvalidDataException("Unexpected import retry.");
        InsertBefore(m,retry.Previous,new[] {Instruction.Create(OpCodes.Ldloc,path),Instruction.Create(OpCodes.Ldc_I4_0),Instruction.Create(OpCodes.Call,Hook(module,helper,"TokenSelectionFinished")),Instruction.Create(OpCodes.Ldnull),Instruction.Create(OpCodes.Stloc,path)});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldloc,path),Instruction.Create(OpCodes.Ldloc,success),Instruction.Create(OpCodes.Call,Hook(module,helper,"TokenSelectionFinished"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchFetch(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);
        FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="session");
        Instruction start=d.Handlers.Single().TryStart;
        Instruction[] guard={Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Call,Hook(module,helper,"BeginTokenReplyProcessing"))};
        InsertBefore(m,start,guard);d.MoveTryStart(start,guard[0]);
        Instruction service=d.Original.Single(i=>Calls(i,"FetchCalculationOfSecureTokensOffline"));
        InsertAfter(m,service,new[] {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Call,Hook(module,helper,"CheckTokenReplyProcessing"))});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Call,Hook(module,helper,"ReleaseOwnedTokenReplyFile"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchSfaTransport(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="session");
        Instruction read=o.Single(i=>Calls(i,"ReadAllText")),save=o.Single(i=>Calls(i,"TrySaveValidationJson"));
        Instruction resume=o.Single(i=>Calls(i,"get_SavingDefaultPath"));
        Instruction body=o.Single(i=>i.OpCode==OpCodes.Ldfld && ((FieldReference)i.Operand).Name=="Item1");
        if(m.Parameters.Count!=1 || m.Parameters[0].ParameterType.FullName!="System.String" ||
            read.Next.OpCode!=OpCodes.Stloc_1 || body.Previous.OpCode!=OpCodes.Ldloc_3 ||
            save.Next.OpCode!=OpCodes.Ldloc_0 || save.Next.Next.OpCode!=OpCodes.Newobj ||
            !o.Any(i=>Calls(i,"GetBackendServiceUrl")) || !o.Any(i=>Calls(i,"PostJsonRequestToServer")))
            throw new InvalidDataException("Unexpected SFA transport boundary.");
        VariableDefinition reply=Local(m,module.TypeSystem.String);
        Instruction start=read.Next.Next;
        InsertBefore(m,start,new[] {Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Ldloc_1),
            Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"ReceiveSfaReply")),Instruction.Create(OpCodes.Stloc,reply)});
        int first=Array.IndexOf(o,start),last=Array.IndexOf(o,resume);
        foreach(Instruction i in o.Skip(first).Take(last-first)) d.Removed.Add(i);
        d.Removed.Add(body.Previous);d.Removed.Add(body);
        InsertBefore(m,body.Previous,new[] {Instruction.Create(OpCodes.Ldloc,reply)});
        foreach(Instruction i in o.Where(i=>!d.Removed.Contains(i))) {
            if(i.Operand is Instruction && d.Removed.Contains((Instruction)i.Operand) ||
                i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(d.Removed.Contains))
                throw new InvalidDataException("SFA transport has an external branch entry.");
        }
        foreach(Instruction i in d.Removed) m.Body.Instructions.Remove(i);
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchProtectionScope(ModuleDefinition module,TypeDefinition helper,MethodDefinition m,bool capture)
    {
        if(m.Name!=(capture?"GenerateProgrammingProtectionTokenRequestFile":"ImportProgrammingProtectionTokens") ||
            m.Parameters.Count!=(capture?2:1)) throw new InvalidDataException("Unexpected protection scope signature.");
        Delta d=new Delta(m);FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="_session");
        VariableDefinition scope=Local(m,module.TypeSystem.Object);
        InsertBefore(m,d.Original[0],new[] {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),
            Instruction.Create(OpCodes.Call,Hook(module,helper,capture?"BeginProtectionCapture":"BeginProtectionImport")),Instruction.Create(OpCodes.Stloc,scope)});
        List<Instruction> cleanup=new List<Instruction>();
        if(!capture) {cleanup.Add(Instruction.Create(OpCodes.Ldarg_0));cleanup.Add(Instruction.Create(OpCodes.Ldfld,session));}
        cleanup.Add(Instruction.Create(OpCodes.Ldloc,scope));
        cleanup.Add(Instruction.Create(OpCodes.Call,Hook(module,helper,capture?"EndProtectionCapture":"EndProtectionImport")));
        Finally(d,cleanup);ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchProtectionTransport(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        Instruction network=o.Single(i=>Calls(i,"RetrieveSfaResponseFromServer"));
        Instruction save=o.Single(i=>Calls(i,"SaveResponseJson"));
        Instruction body=save.Previous.Previous;
        Instruction resume=body.Previous.Previous.Previous;
        if(m.Parameters.Count!=1 || m.Parameters[0].ParameterType.MetadataType!=MetadataType.String ||
            !Calls(body,"get_ResultObject") || body.Previous.OpCode!=OpCodes.Ldloc_0 ||
            resume.OpCode!=OpCodes.Ldarg_0 || resume.Next.OpCode!=OpCodes.Ldfld ||
            !Calls(save.Previous,"get_SavingProgrammingProtectionDefaultPath") || Array.IndexOf(o,network)!=5)
            throw new InvalidDataException("Unexpected protection transport boundary.");
        VariableDefinition reply=Local(m,module.TypeSystem.String);
        FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="_session");
        InsertBefore(m,o[0],new[] {Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld,session),Instruction.Create(OpCodes.Call,Hook(module,helper,"ReceiveProtectionReply")),
            Instruction.Create(OpCodes.Stloc,reply)});
        foreach(Instruction i in o.Take(Array.IndexOf(o,resume))) d.Removed.Add(i);
        d.Removed.Add(body.Previous);d.Removed.Add(body);
        InsertBefore(m,body.Previous,new[] {Instruction.Create(OpCodes.Ldloc,reply)});
        foreach(Instruction i in o.Where(i=>!d.Removed.Contains(i))) {
            if(i.Operand is Instruction && d.Removed.Contains((Instruction)i.Operand) ||
                i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(d.Removed.Contains))
                throw new InvalidDataException("Protection transport has an external branch entry.");
        }
        foreach(Instruction i in d.Removed) m.Body.Instructions.Remove(i);
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchSfaPlanning(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        if(m.Name!="Handle" || m.Parameters.Count!=1 || m.Parameters[0].Name!="session")
            throw new InvalidDataException("Unexpected SFA planning signature.");
        Delta d=new Delta(m);Instruction[] o=d.Original;
        Instruction retriever=o.Single(i=>i.OpCode==OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName==
            "BMW.Rheingold.Programming.Controller.Sfa.SecureTokenRetriever");
        Instruction load=o.Single(i=>Calls(i,"LoadSecureTokensFromServer"));
        Instruction generate=o.Single(i=>Calls(i,"TryGenerateTargetState"));
        Instruction persist=o.Single(i=>Calls(i,"set_TargetFeatures"));
        if(retriever.Next.OpCode!=OpCodes.Ldarg_1 || load.Next.OpCode!=OpCodes.Callvirt || !Calls(load.Next,"get_ResultObject") ||
            !Calls(generate.Next,"get_ResultObject") || generate.Next.Next!=persist)
            throw new InvalidDataException("Unexpected SFA planning consumers.");
        VariableDefinition scope=Local(m,module.TypeSystem.Object);
        InsertAfter(m,retriever,new[] {Instruction.Create(OpCodes.Ldarg,m.Parameters[0]),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"BeginSfaPlanning")),Instruction.Create(OpCodes.Stloc,scope)});
        foreach(Instruction producer in new[] {load,generate}) InsertAfter(m,producer,new[] {Instruction.Create(OpCodes.Dup),
            Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"CheckSfaPlanningResult"))});
        InsertAfter(m,persist,new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"CompleteSfaPlanning"))});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"EndSfaPlanning"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchTokenResult(ModuleDefinition module,TypeDefinition helper,MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        FieldDefinition session=m.DeclaringType.Fields.Single(f=>f.Name=="session");
        Instruction popup=o.Single(i=>Calls(i,"ShowUserTokenImportFinishedPopup"));
        Instruction service=o.Single(i=>Calls(i,"ImportTokenResponse") && ((MethodReference)i.Operand).DeclaringType.FullName=="BMW.Rheingold.Programming.Common.SecureEcuModeService");
        Instruction returned=o.Single(i=>i.OpCode==OpCodes.Ret);
        if(service.Next.OpCode!=OpCodes.Stloc_1 || returned.Previous.OpCode!=OpCodes.Ldloc_3 ||
            popup.Previous.OpCode!=OpCodes.Callvirt || !Calls(popup.Previous,"get_Result")) throw new InvalidDataException("Unexpected token result presentation.");
        VariableDefinition attempted=Local(m,module.TypeSystem.Boolean),handled=Local(m,module.TypeSystem.Boolean),scope=Local(m,module.TypeSystem.Object);
        InsertBefore(m,o[0],new[] {Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,session),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"BeginNativeTokenImport")),Instruction.Create(OpCodes.Stloc,scope)});
        InsertBefore(m,popup,new[] {Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Stloc,attempted),
            Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Ldloc_1),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"PresentTokenNativeResult")),Instruction.Create(OpCodes.Stloc,handled),
            Instruction.Create(OpCodes.Ldloc,handled),Instruction.Create(OpCodes.Brfalse,popup),Instruction.Create(OpCodes.Pop),Instruction.Create(OpCodes.Pop),Instruction.Create(OpCodes.Br,popup.Next)});
        InsertBefore(m,returned,new[] {Instruction.Create(OpCodes.Ldloc,attempted),Instruction.Create(OpCodes.Brtrue,returned),
            Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Ldloc_3),
            Instruction.Create(OpCodes.Call,Hook(module,helper,"PresentTokenNativeResult")),Instruction.Create(OpCodes.Pop)});
        Finally(d,new[] {Instruction.Create(OpCodes.Ldloc,scope),Instruction.Create(OpCodes.Call,Hook(module,helper,"EndNativeTokenImport"))});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    private static Delta PatchManualSaveFailure(MethodDefinition m)
    {
        Delta d=new Delta(m);Instruction[] o=d.Original;
        Instruction saved=o.Single(i=>Calls(i,"SaveRequestToFile")),discard=saved.Next;
        MethodReference result=(MethodReference)o.Single(i=>Calls(i,"get_Result")).Operand;
        if(discard.OpCode!=OpCodes.Pop || m.Body.Variables[0].VariableType.FullName!=m.ReturnType.FullName ||
            result.ReturnType.MetadataType!=MetadataType.Boolean) throw new InvalidDataException("Unexpected manual request save result.");
        InsertBefore(m,discard,new[] {Instruction.Create(OpCodes.Dup),Instruction.Create(OpCodes.Callvirt,result),Instruction.Create(OpCodes.Brtrue,discard),
            Instruction.Create(OpCodes.Pop),Instruction.Create(OpCodes.Ldloc_0),Instruction.Create(OpCodes.Ret)});
        ExpandBranches(m);d.VerifyNativeProjection();return d;
    }

    internal static string Fingerprint(MethodDefinition m)
    {
        if(!m.HasBody) return "no-body:"+m.Attributes+":"+m.ImplAttributes;
        Instruction[] body=m.Body.Instructions.ToArray();Dictionary<Instruction,int> indices=body.Select((i,n)=>new {i,n}).ToDictionary(x=>x.i,x=>x.n);
        Func<Instruction,string> target=i=>i==null?"end":indices[i].ToString(CultureInfo.InvariantCulture);
        StringBuilder text=new StringBuilder(m.Attributes+":"+m.ImplAttributes+":"+m.Body.InitLocals);
        foreach(VariableDefinition v in m.Body.Variables) text.Append("\nlocal:").Append(v.VariableType.FullName);
        foreach(Instruction i in body) {
            string operand=i.Operand is Instruction?target((Instruction)i.Operand):i.Operand is Instruction[]?String.Join(",",((Instruction[])i.Operand).Select(target)):
                i.Operand is VariableDefinition?"local:"+((VariableDefinition)i.Operand).Index:i.Operand is ParameterDefinition?"arg:"+((ParameterDefinition)i.Operand).Index:
                i.Operand is MemberReference?((MemberReference)i.Operand).FullName:Convert.ToString(i.Operand,CultureInfo.InvariantCulture);
            text.Append('\n').Append(Code(i.OpCode)).Append(':').Append(operand);
        }
        foreach(ExceptionHandler h in m.Body.ExceptionHandlers) text.Append("\nEH:").Append(h.HandlerType).Append(':').Append(target(h.TryStart)).Append(':').Append(target(h.TryEnd)).Append(':').Append(target(h.HandlerStart)).Append(':').Append(target(h.HandlerEnd)).Append(':').Append(target(h.FilterStart)).Append(':').Append(h.CatchType==null?"":h.CatchType.FullName);
        return Hash(Encoding.UTF8.GetBytes(text.ToString()));
    }

    private static int FixedCount(string behaviour)
    {
        if(behaviour=="Pop0" || behaviour=="Push0") return 0;
        if(behaviour=="PopAll") return -1;
        return behaviour.Split('_').Length;
    }

    private static int VerifyStack(MethodDefinition m)
    {
        Dictionary<Instruction,int> heights=new Dictionary<Instruction,int>();Queue<Instruction> queue=new Queue<Instruction>();
        Action<Instruction,int> add=(i,h)=> {
            if(i==null || !m.Body.Instructions.Contains(i)) throw new InvalidDataException("Invalid IL target.");
            int old;if(heights.TryGetValue(i,out old)) {if(old!=h) throw new InvalidDataException("IL stack join differs: "+m.Name+" "+i+" "+old+"/"+h);} else {heights.Add(i,h);queue.Enqueue(i);}
        };
        add(m.Body.Instructions[0],0);
        foreach(ExceptionHandler h in m.Body.ExceptionHandlers) {add(h.HandlerStart,h.HandlerType==ExceptionHandlerType.Catch?1:0);if(h.FilterStart!=null) add(h.FilterStart,1);}
        int maximum=0;
        while(queue.Count>0) {
            Instruction i=queue.Dequeue();int input=heights[i],pop=FixedCount(i.OpCode.StackBehaviourPop.ToString()),push=FixedCount(i.OpCode.StackBehaviourPush.ToString());
            if(i.OpCode.StackBehaviourPop==StackBehaviour.Varpop) {
                MethodReference called=i.Operand as MethodReference;
                if(i.OpCode==OpCodes.Ret) pop=m.ReturnType.MetadataType==MetadataType.Void?0:1;
                else if(called!=null) pop=called.Parameters.Count+(called.HasThis && i.OpCode!=OpCodes.Newobj?1:0);
                else throw new InvalidDataException("Unsupported variable pop.");
            }
            if(i.OpCode.StackBehaviourPush==StackBehaviour.Varpush) {
                MethodReference called=(MethodReference)i.Operand;push=i.OpCode==OpCodes.Newobj || called.ReturnType.MetadataType!=MetadataType.Void?1:0;
            }
            if(pop<0) pop=input;
            if(input<pop) throw new InvalidDataException("IL stack underflow: "+m.Name+" "+i);
            int output=input-pop+push;maximum=Math.Max(maximum,Math.Max(input,output));
            if(i.OpCode==OpCodes.Ret || i.OpCode==OpCodes.Endfinally || i.OpCode==OpCodes.Throw || i.OpCode==OpCodes.Rethrow) {if(output!=0) throw new InvalidDataException("IL terminal stack not empty.");continue;}
            if(i.OpCode==OpCodes.Leave || i.OpCode==OpCodes.Leave_S) {add((Instruction)i.Operand,0);continue;}
            if(i.Operand is Instruction) add((Instruction)i.Operand,output);
            if(i.Operand is Instruction[]) foreach(Instruction target in (Instruction[])i.Operand) add(target,output);
            if(i.OpCode.FlowControl!=FlowControl.Branch) add(i.Next,output);
        }
        return maximum;
    }

    private static string[] Resources(ModuleDefinition m)
    {return m.Resources.Select(r=>r.Name+":"+r.Attributes+":"+r.ResourceType+":"+(r is EmbeddedResource?Hash(((EmbeddedResource)r).GetResourceData()):r.ToString())).OrderBy(s=>s,StringComparer.Ordinal).ToArray();}

    private static int Main(string[] args)
    {
        try {
            if(args.Length!=5) throw new ArgumentException("Expected five staging arguments.");
            string output=Path.GetFullPath(args[1]).TrimEnd(Path.DirectorySeparatorChar);
            if(Path.GetFileName(output)!="dist" || !File.Exists(Path.Combine(Path.GetDirectoryName(output),@"src\ManualAuth.cs")))
                throw new InvalidOperationException("Output must be the source workspace's independent dist directory.");
            foreach(KeyValuePair<string,string> source in Sources) {
                string path=source.Key=="RheingoldSessionController.dll"?args[4]:Path.Combine(args[0],source.Key);
                if(Hash(File.ReadAllBytes(path))!=source.Value) throw new InvalidDataException("Unexpected original: "+source.Key);
            }
            return PatchInstalledFiles(args);
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }

    internal static int PatchInstalledFiles(string[] args)
    {
        try {
            if(args.Length!=5) throw new ArgumentException("Usage: PatchTool <original-bin> <stage-directory> <support-dll> <dependency-bin> <session-source>");
            string input=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
            if(String.Equals(input.TrimEnd(Path.DirectorySeparatorChar),output.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Patch output must be separate from its original input.");
            DefaultAssemblyResolver resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(input);resolver.AddSearchDirectory(Path.GetFullPath(args[3]));resolver.AddSearchDirectory(Path.GetDirectoryName(args[2]));
            ReaderParameters reader=new ReaderParameters {AssemblyResolver=resolver,InMemory=true,ReadSymbols=false};List<object> report=new List<object>();
            using(ModuleDefinition helperModule=ModuleDefinition.ReadModule(args[2],reader)) {
                TypeDefinition helper=Types(helperModule.Types).Single(t=>t.FullName==EntryType);
                foreach(KeyValuePair<string,string> source in Sources) {
                    string path=source.Key=="RheingoldSessionController.dll"?Path.GetFullPath(args[4]):Path.Combine(input,source.Key);
                    using(ModuleDefinition module=ModuleDefinition.ReadModule(path,reader)) {
                        if(module.AssemblyReferences.Any(r=>r.Name=="Bridge.IstaManualAuth")) throw new InvalidDataException("An existing SFA adapter must be restored before patching.");
                        Dictionary<string,string> before=Types(module.Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName,m=>Fingerprint(m));
                        string[] resources=Resources(module),refs=module.AssemblyReferences.Select(r=>r.FullName).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
                        List<Delta> changes=new List<Delta>();
                        if(source.Key=="RheingoldVehicleCommunication.dll") {
                            TypeDefinition ecu=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.VehicleCommunication.ECUKom");
                            foreach(string name in new[] {"RequestCaAndSubCACertificates","RequestCertificate"}) changes.Add(PatchSec4Diag(module,helper,ecu.Methods.Single(m=>m.Name==name)));
                            changes.Add(PatchSec4DiagAttempt(module,helper,ecu.Methods.Single(m=>m.Name=="InitVCI" && m.Parameters.Count==3)));
                            changes.Add(PatchSec4DiagProof(module,helper,ecu.Methods.Single(m=>m.Name=="CheckAuthentificationState" && m.Parameters.Count==1)));
                        } else if(source.Key=="RheingoldProgramming.dll") {
                            TypeDefinition manager=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManualManager");
                            foreach(MethodDefinition m in manager.Methods.Where(m=>m.Name=="SaveRequestToFile").ToArray()) changes.Add(PatchSave(module,helper,m));
                            changes.Add(PatchManualSaveFailure(manager.Methods.Single(m=>m.Name=="StartFullManualProcedure")));
                            changes.Add(PatchImport(module,helper,manager.Methods.Single(m=>m.Name=="ImportTokenResponseJson" && m.Parameters.Count==2)));
                            TypeDefinition generator=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeTokenGenerator");
                            changes.Add(PatchFetch(module,helper,generator.Methods.Single(m=>m.Name=="FetchCalculationOfSecureTokensOffline")));
                            TypeDefinition resultManager=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManager");
                            changes.Add(PatchTokenResult(module,helper,resultManager.Methods.Single(m=>m.Name=="ImportTokenResponse" && m.Parameters.Count==0)));
                            TypeDefinition sfa=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Common.SfaService");
                            changes.Add(PatchSfaTransport(module,helper,sfa.Methods.Single(m=>m.Name=="TryRetrieveSecureTokensFromServer")));
                            TypeDefinition protection=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.Common.SecureEcuModeService");
                            changes.Add(PatchProtectionScope(module,helper,protection.Methods.Single(m=>m.Name=="GenerateProgrammingProtectionTokenRequestFile" && m.Parameters.Count==2),true));
                            changes.Add(PatchProtectionScope(module,helper,protection.Methods.Single(m=>m.Name=="ImportProgrammingProtectionTokens" && m.Parameters.Count==1),false));
                            changes.Add(PatchProtectionTransport(module,helper,protection.Methods.Single(m=>m.Name=="PostEcuProgrammingProtectionTokenRequest")));
                            TypeDefinition planning=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.Programming.ProgrammingEngine.States.RetrieveTargetSFADataState");
                            changes.Add(PatchSfaPlanning(module,helper,planning.Methods.Single(m=>m.Name=="Handle")));
                        } else {
                            TypeDefinition logic=Types(module.Types).Single(t=>t.FullName=="BMW.Rheingold.RheingoldSessionController.Logic");
                            changes.Add(PatchSec4DiagOuter(module,helper,logic.Methods.Single(m=>m.Name=="HandleVCI" && m.Parameters.Count==3)));
                        }
                        string staged=Path.Combine(output,source.Key);module.Write(staged,new WriterParameters {WriteSymbols=false});
                        using(ModuleDefinition written=ModuleDefinition.ReadModule(staged,reader)) {
                            Dictionary<string,MethodDefinition> methods=Types(written.Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
                            if(methods.Count!=before.Count) throw new InvalidDataException("Method inventory changed.");
                            foreach(KeyValuePair<string,string> original in before) {
                                Delta changed=changes.SingleOrDefault(d=>d.Method.FullName==original.Key);
                                if(Fingerprint(methods[original.Key])!=(changed==null?original.Value:changed.PatchedHash)) throw new InvalidDataException("Serialized IL differs: "+original.Key);
                                if(changed!=null) VerifyStack(methods[original.Key]);
                            }
                            if(!resources.SequenceEqual(Resources(written)) || written.Assembly.Name.FullName!=module.Assembly.Name.FullName ||
                                !refs.SequenceEqual(written.AssemblyReferences.Where(r=>r.Name!="Bridge.IstaManualAuth").Select(r=>r.FullName).OrderBy(s=>s,StringComparer.Ordinal))) throw new InvalidDataException("Assembly resources/identity/native references changed.");
                        }
                        foreach(Delta d in changes) report.Add(new {assembly=source.Key,method=d.Method.FullName,originalBodyFingerprint=before[d.Method.FullName],originalInstructions=d.Original.Length,retainedNativeInstructions=d.Original.Length-d.Removed.Count,
                            removedProducerInstructions=d.Removed.Count,originalLocals=d.Locals.Length,originalExceptionHandlers=d.Handlers.Length,finallyAdded=d.ReturnLocal!=null,verifiedStackMaximum=d.MaxStack,patchedBodyFingerprint=d.PatchedHash});
                        Console.WriteLine(source.Key+": unchanged native methods="+(before.Count-changes.Count)+", verified modified methods="+changes.Count+", original resources/identity/references preserved");
                    }
                }
            }
            string evidence=Path.Combine(Path.GetDirectoryName(output),"evidence");Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence,"patch-verification.json"),new JavaScriptSerializer().Serialize(new {modifiedMethods=report,scope="Static CIL preservation, serialization readback and stack heights; no native services executed."}),new UTF8Encoding(false));
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
