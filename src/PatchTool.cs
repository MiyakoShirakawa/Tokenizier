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
    private const string EntryType = "Bridge.IstaManualAuth.EntryPoints";

    internal sealed class ModulePatchSummary
    {
        public string id { get; set; }
        public string status { get; set; }
        public string reason { get; set; }
        public List<string> methods { get; set; }
        public ModulePatchSummary() { methods = new List<string>(); reason = ""; }
    }

    internal sealed class PatchExecutionReport
    {
        public bool ok { get; set; }
        public string error { get; set; }
        public List<ModulePatchSummary> modules { get; set; }
        public List<string> patchedAssemblies { get; set; }
        public List<object> modifiedMethods { get; set; }
        public string scope { get; set; }
        public PatchExecutionReport()
        {
            modules = new List<ModulePatchSummary>();
            patchedAssemblies = new List<string>();
            modifiedMethods = new List<object>();
            scope = "Structural CIL verification, serialization readback and stack heights; no native services executed.";
        }
    }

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
        internal readonly HashSet<Instruction> Removed = new HashSet<Instruction>();
        internal readonly HashSet<Instruction> Returns = new HashSet<Instruction>();
        internal readonly Dictionary<ExceptionHandler, Instruction> MovedStarts = new Dictionary<ExceptionHandler, Instruction>();
        internal readonly Dictionary<Instruction, Instruction> MovedBranches = new Dictionary<Instruction, Instruction>();
        internal Instruction Epilogue;
        internal VariableDefinition ReturnLocal;
        internal string PatchedHash;
        internal string PatchedText;
        internal int MaxStack;
        internal bool FullReplacement;

        internal Delta(MethodDefinition method)
        {
            Method = method; Original = method.Body.Instructions.ToArray(); Codes = Original.Select(i => i.OpCode).ToArray(); Operands = Original.Select(i => i.Operand).ToArray();
            Locals = method.Body.Variables.Select(v => v.VariableType.FullName).ToArray(); Handlers = method.Body.ExceptionHandlers.ToArray();
            Regions = Handlers.Select(h => new[] { h.TryStart, h.TryEnd, h.HandlerStart, h.HandlerEnd, h.FilterStart }).ToArray();
            HandlerTypes = Handlers.Select(h => h.HandlerType).ToArray(); CatchTypes = Handlers.Select(h => h.CatchType == null ? null : h.CatchType.FullName).ToArray();
        }

        internal void MoveTryStart(Instruction oldStart, Instruction newStart)
        {
            foreach (ExceptionHandler h in Handlers.Where(h => h.TryStart == oldStart)) {
                h.TryStart = newStart;
                MovedStarts[h] = newStart;
            }
        }

        internal void VerifyNativeProjection()
        {
            if (!FullReplacement) {
                Instruction[] kept = Original.Where(i => !Removed.Contains(i)).ToArray();
                if (!Method.Body.Instructions.Where(i => Original.Contains(i)).SequenceEqual(kept))
                    throw new InvalidDataException("Native instruction order changed: " + Method.FullName);
                for (int n = 0; n < Original.Length; n++) {
                    Instruction i = Original[n]; if (Removed.Contains(i)) continue;
                    if (Returns.Contains(i)) {
                        if (i.OpCode != OpCodes.Stloc || i.Operand != ReturnLocal || i.Next.OpCode != OpCodes.Leave || i.Next.Operand != Epilogue)
                            throw new InvalidDataException("Return/finally bridge changed.");
                    } else {
                        object expectedOperand = MovedBranches.ContainsKey(i) ? MovedBranches[i] : Operands[n];
                        if (Code(i.OpCode) != Code(Codes[n]) || !Object.Equals(i.Operand, expectedOperand)) {
                            throw new InvalidDataException("Native instruction changed: " + Method.FullName + " #" + n);
                        }
                    }
                }
                if (!Locals.SequenceEqual(Method.Body.Variables.Take(Locals.Length).Select(v => v.VariableType.FullName)))
                    throw new InvalidDataException("Native local changed.");
                if (!Handlers.SequenceEqual(Method.Body.ExceptionHandlers.Take(Handlers.Length)))
                    throw new InvalidDataException("Native exception handler order changed.");
                for (int n = 0; n < Handlers.Length; n++) {
                    ExceptionHandler h = Handlers[n]; Instruction[] old = Regions[n];
                    if (h.HandlerType != HandlerTypes[n] || (h.CatchType == null ? null : h.CatchType.FullName) != CatchTypes[n] ||
                        h.TryStart != (MovedStarts.ContainsKey(h) ? MovedStarts[h] : old[0]) || h.TryEnd != old[1] || h.HandlerStart != old[2] || h.HandlerEnd != old[3] || h.FilterStart != old[4])
                        throw new InvalidDataException("Native exception region changed.");
                }
            }
            MaxStack = VerifyStack(Method);
            Method.Body.MaxStackSize = Math.Max(Method.Body.MaxStackSize, MaxStack);
            PatchedText = FingerprintText(Method);
            PatchedHash = Hash(Encoding.UTF8.GetBytes(PatchedText));
        }
    }

    private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> roots)
    {
        foreach (TypeDefinition t in roots) {
            yield return t;
            foreach (TypeDefinition n in Types(t.NestedTypes)) yield return n;
        }
    }

    private static TypeDefinition FindType(ModuleDefinition module, string fullName)
    {
        return Types(module.Types).SingleOrDefault(t => t.FullName == fullName);
    }

    private static string Hash(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    private static bool Calls(Instruction i, string name)
    {
        MethodReference m = i.Operand as MethodReference;
        return m != null && m.Name == name;
    }

    private static bool Calls(Instruction i, string declaringTypeSuffix, string name)
    {
        MethodReference m = i.Operand as MethodReference;
        return m != null && m.Name == name && m.DeclaringType.FullName.EndsWith(declaringTypeSuffix, StringComparison.Ordinal);
    }

    private static string Code(OpCode code)
    {
        string s = code.Code.ToString();
        return code.OperandType == OperandType.ShortInlineBrTarget ? s.Substring(0, s.Length - 2) : s;
    }

    private static void InsertBefore(MethodDefinition m, Instruction target, IEnumerable<Instruction> items)
    {
        ILProcessor il = m.Body.GetILProcessor();
        foreach (Instruction i in items) il.InsertBefore(target, i);
    }

    private static void InsertAfter(MethodDefinition m, Instruction target, IEnumerable<Instruction> items)
    {
        ILProcessor il = m.Body.GetILProcessor();
        foreach (Instruction i in items) { il.InsertAfter(target, i); target = i; }
    }

    private static MethodReference Hook(ModuleDefinition module, TypeDefinition helper, string name)
    {
        return module.ImportReference(helper.Methods.Single(m => m.Name == name));
    }

    private static VariableDefinition Local(MethodDefinition m, TypeReference type)
    {
        VariableDefinition v = new VariableDefinition(type);
        m.Body.Variables.Add(v);
        m.Body.InitLocals = true;
        return v;
    }

    private static VariableDefinition GetLoadedLocal(MethodDefinition m, Instruction i)
    {
        if (i.OpCode == OpCodes.Ldloc_0) return m.Body.Variables[0];
        if (i.OpCode == OpCodes.Ldloc_1) return m.Body.Variables[1];
        if (i.OpCode == OpCodes.Ldloc_2) return m.Body.Variables[2];
        if (i.OpCode == OpCodes.Ldloc_3) return m.Body.Variables[3];
        if (i.OpCode == OpCodes.Ldloc || i.OpCode == OpCodes.Ldloc_S || i.OpCode == OpCodes.Ldloca || i.OpCode == OpCodes.Ldloca_S)
            return (VariableDefinition)i.Operand;
        return null;
    }

    private static VariableDefinition GetStoredLocal(MethodDefinition m, Instruction i)
    {
        if (i.OpCode == OpCodes.Stloc_0) return m.Body.Variables[0];
        if (i.OpCode == OpCodes.Stloc_1) return m.Body.Variables[1];
        if (i.OpCode == OpCodes.Stloc_2) return m.Body.Variables[2];
        if (i.OpCode == OpCodes.Stloc_3) return m.Body.Variables[3];
        if (i.OpCode == OpCodes.Stloc || i.OpCode == OpCodes.Stloc_S)
            return (VariableDefinition)i.Operand;
        return null;
    }

    private static bool IsLdarg(Instruction i, MethodDefinition m, int paramIndex)
    {
        int slot = m.HasThis ? paramIndex + 1 : paramIndex;
        if (slot == 0 && i.OpCode == OpCodes.Ldarg_0) return true;
        if (slot == 1 && i.OpCode == OpCodes.Ldarg_1) return true;
        if (slot == 2 && i.OpCode == OpCodes.Ldarg_2) return true;
        if (slot == 3 && i.OpCode == OpCodes.Ldarg_3) return true;
        if (i.OpCode == OpCodes.Ldarg || i.OpCode == OpCodes.Ldarg_S) {
            ParameterDefinition p = i.Operand as ParameterDefinition;
            return p != null && p == m.Parameters[paramIndex];
        }
        return false;
    }

    private static FieldDefinition FindField(TypeDefinition type, string[] preferredNames, string typeSuffix)
    {
        foreach (string name in preferredNames) {
            FieldDefinition f = type.Fields.FirstOrDefault(x => x.Name == name);
            if (f != null) return f;
        }
        if (!String.IsNullOrEmpty(typeSuffix)) {
            FieldDefinition[] byType = type.Fields.Where(x => x.FieldType.FullName.EndsWith(typeSuffix, StringComparison.Ordinal)).ToArray();
            if (byType.Length == 1) return byType[0];
        }
        throw new InvalidDataException("Missing expected field on " + type.FullName);
    }

    private static void ExpandBranches(MethodDefinition m)
    {
        foreach (Instruction i in m.Body.Instructions.Where(i => i.OpCode.OperandType == OperandType.ShortInlineBrTarget)) {
            string name = i.OpCode.Name.Substring(0, i.OpCode.Name.Length - 2);
            i.OpCode = (OpCode)typeof(OpCodes).GetFields().Single(f => f.FieldType == typeof(OpCode) && ((OpCode)f.GetValue(null)).Name == name).GetValue(null);
        }
    }

    private static void RedirectBranches(Delta delta, Instruction oldTarget, Instruction newTarget)
    {
        foreach (Instruction i in delta.Original) {
            if (delta.Removed.Contains(i)) continue;
            if (i.Operand == oldTarget) {
                i.Operand = newTarget;
                delta.MovedBranches[i] = newTarget;
            }
            else if (i.Operand is Instruction[]) {
                Instruction[] arr = (Instruction[])i.Operand;
                for (int k = 0; k < arr.Length; k++) if (arr[k] == oldTarget) arr[k] = newTarget;
            }
        }
        delta.MoveTryStart(oldTarget, newTarget);
    }

    private static void CheckNoExternalBranchesInto(Delta delta, HashSet<Instruction> removed)
    {
        foreach (Instruction i in delta.Original.Where(x => !removed.Contains(x))) {
            if (i.Operand is Instruction && removed.Contains((Instruction)i.Operand))
                throw new InvalidDataException("External branch targets removed block in " + delta.Method.FullName);
            if (i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(removed.Contains))
                throw new InvalidDataException("External switch targets removed block in " + delta.Method.FullName);
        }
        foreach (ExceptionHandler h in delta.Handlers) {
            if (removed.Contains(h.TryStart) || removed.Contains(h.TryEnd) || removed.Contains(h.HandlerStart) || removed.Contains(h.HandlerEnd) ||
                (h.FilterStart != null && removed.Contains(h.FilterStart)))
                throw new InvalidDataException("Exception handler boundary points into removed block in " + delta.Method.FullName);
        }
    }

    private static void RemoveRange(Delta delta, int firstIndexInclusive, int lastIndexExclusive)
    {
        Instruction[] o = delta.Original;
        for (int n = firstIndexInclusive; n < lastIndexExclusive; n++) delta.Removed.Add(o[n]);
        CheckNoExternalBranchesInto(delta, delta.Removed);
        foreach (Instruction i in delta.Removed) delta.Method.Body.Instructions.Remove(i);
    }

    private static void Finally(Delta delta, IEnumerable<Instruction> cleanup)
    {
        MethodDefinition m = delta.Method; ILProcessor il = m.Body.GetILProcessor();
        delta.ReturnLocal = Local(m, m.ReturnType); delta.Epilogue = Instruction.Create(OpCodes.Ldloc, delta.ReturnLocal);
        Instruction finallyStart = Instruction.Create(OpCodes.Nop);
        foreach (Instruction i in m.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray()) {
            delta.Returns.Add(i); i.OpCode = OpCodes.Stloc; i.Operand = delta.ReturnLocal;
            il.InsertAfter(i, Instruction.Create(OpCodes.Leave, delta.Epilogue));
        }
        Instruction start = m.Body.Instructions[0]; il.Append(finallyStart);
        foreach (Instruction i in cleanup) il.Append(i);
        il.Append(Instruction.Create(OpCodes.Endfinally)); il.Append(delta.Epilogue); il.Append(Instruction.Create(OpCodes.Ret));
        m.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) { TryStart = start, TryEnd = finallyStart, HandlerStart = finallyStart, HandlerEnd = delta.Epilogue });
    }

    private static void ObserveReturns(Delta delta, Func<VariableDefinition, IEnumerable<Instruction>> observe)
    {
        MethodDefinition m = delta.Method;
        Instruction[] returns = delta.Original.Where(i => i.OpCode == OpCodes.Ret).ToArray();
        if (returns.Length == 0 || delta.Original.Any(i => i.Operand is Instruction && returns.Contains((Instruction)i.Operand) ||
            i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(returns.Contains)))
            throw new InvalidDataException("Native return has an unsupported direct branch target: " + m.FullName);
        VariableDefinition value = Local(m, m.ReturnType);
        foreach (Instruction ret in returns) {
            List<Instruction> code = new List<Instruction> { Instruction.Create(OpCodes.Stloc, value) };
            code.AddRange(observe(value));
            code.Add(Instruction.Create(OpCodes.Ldloc, value));
            InsertBefore(m, ret, code);
        }
    }

    private static Dictionary<Instruction, int> AnalyzeStack(MethodDefinition m, out int maxStack)
    {
        Dictionary<Instruction, int> heights = new Dictionary<Instruction, int>();
        Queue<Instruction> queue = new Queue<Instruction>();
        Action<Instruction, int> add = (i, h) => {
            if (i == null || !m.Body.Instructions.Contains(i)) throw new InvalidDataException("Invalid IL target.");
            int old;
            if (heights.TryGetValue(i, out old)) {
                if (old != h) throw new InvalidDataException("IL stack join differs: " + m.Name + " " + i + " " + old + "/" + h);
            } else {
                heights.Add(i, h); queue.Enqueue(i);
            }
        };
        add(m.Body.Instructions[0], 0);
        foreach (ExceptionHandler h in m.Body.ExceptionHandlers) {
            add(h.HandlerStart, h.HandlerType == ExceptionHandlerType.Catch ? 1 : 0);
            if (h.FilterStart != null) add(h.FilterStart, 1);
        }
        maxStack = 0;
        while (queue.Count > 0) {
            Instruction i = queue.Dequeue();
            int input = heights[i], pop = FixedCount(i.OpCode.StackBehaviourPop.ToString()), push = FixedCount(i.OpCode.StackBehaviourPush.ToString());
            if (i.OpCode.StackBehaviourPop == StackBehaviour.Varpop) {
                MethodReference called = i.Operand as MethodReference;
                if (i.OpCode == OpCodes.Ret) pop = m.ReturnType.MetadataType == MetadataType.Void ? 0 : 1;
                else if (called != null) pop = called.Parameters.Count + (called.HasThis && i.OpCode != OpCodes.Newobj ? 1 : 0);
                else throw new InvalidDataException("Unsupported variable pop.");
            }
            if (i.OpCode.StackBehaviourPush == StackBehaviour.Varpush) {
                MethodReference called = (MethodReference)i.Operand;
                push = i.OpCode == OpCodes.Newobj || called.ReturnType.MetadataType != MetadataType.Void ? 1 : 0;
            }
            if (pop < 0) pop = input;
            if (input < pop) throw new InvalidDataException("IL stack underflow: " + m.Name + " " + i);
            int output = input - pop + push;
            maxStack = Math.Max(maxStack, Math.Max(input, output));
            if (i.OpCode == OpCodes.Ret || i.OpCode == OpCodes.Endfinally || i.OpCode == OpCodes.Throw || i.OpCode == OpCodes.Rethrow) {
                if (output != 0) throw new InvalidDataException("IL terminal stack not empty.");
                continue;
            }
            if (i.OpCode == OpCodes.Leave || i.OpCode == OpCodes.Leave_S) { add((Instruction)i.Operand, 0); continue; }
            if (i.Operand is Instruction) add((Instruction)i.Operand, output);
            if (i.Operand is Instruction[]) foreach (Instruction target in (Instruction[])i.Operand) add(target, output);
            if (i.OpCode.FlowControl != FlowControl.Branch) add(i.Next, output);
        }
        return heights;
    }

    private static Dictionary<Instruction, int> ComputeStackMap(MethodDefinition m)
    {
        int unusedMax;
        return AnalyzeStack(m, out unusedMax);
    }

    private static int VerifyStack(MethodDefinition m)
    {
        int maxStack;
        AnalyzeStack(m, out maxStack);
        return maxStack;
    }

    private static int FindStatementStart(Instruction[] o, Dictionary<Instruction, int> stacks, int idx, ExceptionHandler[] handlers)
    {
        for (int n = idx; n >= 0; n--) {
            int h;
            if (stacks.TryGetValue(o[n], out h) && h == 0) return n;
            if (n > 0 && handlers.Any(eh => eh.TryStart == o[n] || eh.HandlerStart == o[n])) return n;
        }
        return 0;
    }

    private static MethodReference MakeGenericMethod(ModuleDefinition module, MethodReference genericMethod, GenericInstanceType ownerType)
    {
        MethodReference mr = new MethodReference(genericMethod.Name, module.ImportReference(genericMethod.ReturnType), ownerType) {
            HasThis = genericMethod.HasThis,
            ExplicitThis = genericMethod.ExplicitThis,
            CallingConvention = genericMethod.CallingConvention
        };
        foreach (ParameterDefinition p in genericMethod.Parameters) {
            TypeReference pt = p.ParameterType;
            if (pt.IsGenericParameter) {
                GenericParameter gp = (GenericParameter)pt;
                if (ownerType.ElementType.GenericParameters.Count > gp.Position)
                    pt = ownerType.ElementType.GenericParameters[gp.Position];
                else
                    pt = new GenericParameter("!" + gp.Position, ownerType.ElementType);
            } else {
                pt = module.ImportReference(pt);
            }
            mr.Parameters.Add(new ParameterDefinition(pt));
        }
        return module.ImportReference(mr);
    }

    private static TypeDefinition ResolveTypeRef(ModuleDefinition module, string fullName)
    {
        TypeDefinition local = FindType(module, fullName);
        if (local != null) return local;
        TypeReference tr = module.GetTypeReferences().FirstOrDefault(r => r.FullName == fullName);
        if (tr != null) return tr.Resolve();
        foreach (AssemblyNameReference ar in module.AssemblyReferences) {
            ModuleDefinition resolved = module.AssemblyResolver.Resolve(ar).MainModule;
            TypeDefinition found = FindType(resolved, fullName);
            if (found != null) return found;
        }
        throw new InvalidDataException("Cannot resolve type: " + fullName);
    }


    private static Delta PatchDirectSfaTransport(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 3 || m.Parameters[0].ParameterType.FullName != "System.String" ||
            m.Parameters[1].ParameterType.MetadataType != MetadataType.Boolean)
            throw new InvalidDataException("Unexpected RetrieveSfaResponseFromServer signature.");
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        Instruction read = o.Single(i => Calls(i, "ReadAllText"));
        VariableDefinition requestText = GetStoredLocal(m, read.Next);
        if (requestText == null) throw new InvalidDataException("Unexpected ReadAllText local in RetrieveSfaResponseFromServer.");
        Instruction post = o.Single(i => Calls(i, "PostJsonRequestToServer"));
        VariableDefinition tupleLocal = GetStoredLocal(m, post.Next);
        if (tupleLocal == null || !tupleLocal.VariableType.IsGenericInstance || !tupleLocal.VariableType.FullName.Contains("ValueTuple`2"))
            throw new InvalidDataException("Unexpected tuple local in RetrieveSfaResponseFromServer.");

        int startIdx = Array.IndexOf(o, read.Next) + 1;
        int resumeIdx = -1;
        for (int n = Array.IndexOf(o, post) + 1; n < o.Length; n++) {
            if (IsLdarg(o[n], m, 1) && (o[n].Next.OpCode == OpCodes.Brfalse || o[n].Next.OpCode == OpCodes.Brfalse_S) &&
                stacks.ContainsKey(o[n]) && stacks[o[n]] == 0) {
                resumeIdx = n; break;
            }
        }
        if (resumeIdx < 0) {
            for (int n = o.Length - 1; n > Array.IndexOf(o, post); n--) {
                if (o[n].OpCode == OpCodes.Newobj && ((MethodReference)o[n].Operand).DeclaringType.FullName == m.ReturnType.FullName) {
                    int stmt = FindStatementStart(o, stacks, n, d.Handlers);
                    if (stmt > Array.IndexOf(o, post)) { resumeIdx = stmt; break; }
                }
            }
        }
        if (resumeIdx <= startIdx) throw new InvalidDataException("Cannot locate resume point in RetrieveSfaResponseFromServer.");

        TypeDefinition tupleDef = tupleLocal.VariableType.Resolve();
        MethodReference tupleCtor = MakeGenericMethod(module, tupleDef.Methods.Single(x => x.IsConstructor && x.Parameters.Count == 2), (GenericInstanceType)tupleLocal.VariableType);
        TypeDefinition broDef = ResolveTypeRef(module, "BMW.Rheingold.CoreFramework.Contracts.BoolResultObject");
        MethodReference broCtor = module.ImportReference(broDef.Methods.Single(x => x.IsConstructor && x.Parameters.Count == 0));
        MethodReference broSuccess = module.ImportReference(broDef.Methods.Single(x => x.Name == "get_SuccessResult"));
        MethodReference broSetResult = module.ImportReference(broDef.Methods.Single(x => x.Name == "set_Result"));
        MethodReference broSetErrCode = module.ImportReference(broDef.Methods.Single(x => x.Name == "set_ErrorCode"));
        MethodReference broSetErrMsg = module.ImportReference(broDef.Methods.Single(x => x.Name == "set_ErrorMessage"));
        MethodReference retCtor = module.ImportReference(m.ReturnType.Resolve().Methods.Single(x => x.IsConstructor && x.Parameters.Count == 2));
        GenericInstanceType retGen = (GenericInstanceType)m.ReturnType;
        MethodReference retTypedCtor = MakeGenericMethod(module, retCtor, retGen);

        VariableDefinition succeeded = Local(m, module.TypeSystem.Boolean);
        VariableDefinition errCode = Local(m, module.TypeSystem.String);
        VariableDefinition errMsg = Local(m, module.TypeSystem.String);
        VariableDefinition reply = Local(m, module.TypeSystem.String);
        VariableDefinition failBro = Local(m, module.ImportReference(broDef));

        Instruction resumeIns = o[resumeIdx];
        Instruction failLabel = Instruction.Create(OpCodes.Newobj, broCtor);
        List<Instruction> code = new List<Instruction> {
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0]),
            Instruction.Create(OpCodes.Ldloc, requestText),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Ldarg, m.Parameters[1]),
            Instruction.Create(OpCodes.Ldarg, m.Parameters[2]),
            Instruction.Create(OpCodes.Ldloca, succeeded),
            Instruction.Create(OpCodes.Ldloca, errCode),
            Instruction.Create(OpCodes.Ldloca, errMsg),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "ReceiveDirectSfaReply")),
            Instruction.Create(OpCodes.Stloc, reply),
            Instruction.Create(OpCodes.Ldloc, succeeded),
            Instruction.Create(OpCodes.Brfalse, failLabel),
            Instruction.Create(OpCodes.Ldloca, tupleLocal),
            Instruction.Create(OpCodes.Ldloc, reply),
            Instruction.Create(OpCodes.Call, broSuccess),
            Instruction.Create(OpCodes.Call, tupleCtor),
            Instruction.Create(OpCodes.Br, resumeIns),
            failLabel,
            Instruction.Create(OpCodes.Stloc, failBro),
            Instruction.Create(OpCodes.Ldloc, failBro),
            Instruction.Create(OpCodes.Ldc_I4_0),
            Instruction.Create(OpCodes.Callvirt, broSetResult),
            Instruction.Create(OpCodes.Ldloc, failBro),
            Instruction.Create(OpCodes.Ldloc, errCode),
            Instruction.Create(OpCodes.Callvirt, broSetErrCode),
            Instruction.Create(OpCodes.Ldloc, failBro),
            Instruction.Create(OpCodes.Ldloc, errMsg),
            Instruction.Create(OpCodes.Callvirt, broSetErrMsg),
            Instruction.Create(OpCodes.Ldloc, failBro),
            Instruction.Create(OpCodes.Ldstr, ""),
            Instruction.Create(OpCodes.Newobj, retTypedCtor),
            Instruction.Create(OpCodes.Ret)
        };
        InsertBefore(m, o[startIdx], code);
        RemoveRange(d, startIdx, resumeIdx);
        ExpandBranches(m);
        d.VerifyNativeProjection();
        return d;
    }

    private static Delta PatchGetSecureTokensForEcu(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        Instruction saveCall = o.Single(i => Calls(i, "SaveResponseJson"));
        Instruction addCall = o.Skip(Array.IndexOf(o, saveCall)).First(i => Calls(i, "Add") && ((MethodReference)i.Operand).Parameters.Count == 1);
        int addStmtIdx = FindStatementStart(o, stacks, Array.IndexOf(o, addCall), d.Handlers);
        VariableDefinition listLocal = GetLoadedLocal(m, o[addStmtIdx]);
        if (listLocal == null || !listLocal.VariableType.FullName.Contains("IList`1<System.String>"))
            throw new InvalidDataException("Unexpected response path list local in GetSecureTokensForEcu.");
        MethodReference listStringCtor = module.ImportReference(typeof(List<string>).GetConstructor(Type.EmptyTypes));

        Instruction manualCall = o.Single(i => Calls(i, "StartFullManualProcedure"));
        int manualStmtIdx = FindStatementStart(o, stacks, Array.IndexOf(o, manualCall), d.Handlers);

        VariableDefinition broLocal = null;
        Instruction retrieveCall = o.Single(i => Calls(i, "RetrieveSfaResponseFromServer"));
        int retrieveIdx = Array.IndexOf(o, retrieveCall);
        for (int n = retrieveIdx + 1; n < Math.Min(retrieveIdx + 6, o.Length); n++) {
            VariableDefinition cand = GetStoredLocal(m, o[n]);
            if (cand != null && cand.VariableType.Name == "BoolResultObject") { broLocal = cand; break; }
        }
        if (broLocal == null) throw new InvalidDataException("Cannot find BoolResultObject status local in GetSecureTokensForEcu.");

        GenericInstanceType retGen = (GenericInstanceType)m.ReturnType;
        MethodReference retTypedCtor = MakeGenericMethod(module, module.ImportReference(m.ReturnType.Resolve().Methods.Single(x => x.IsConstructor && x.Parameters.Count == 2)), retGen);

        Instruction addStart = o[addStmtIdx];
        InsertBefore(m, addStart, new[] {
            Instruction.Create(OpCodes.Ldloc, listLocal),
            Instruction.Create(OpCodes.Brtrue, addStart),
            Instruction.Create(OpCodes.Newobj, listStringCtor),
            Instruction.Create(OpCodes.Stloc, listLocal)
        });

        Instruction manualStart = o[manualStmtIdx];
        Instruction abortBranch = Instruction.Create(OpCodes.Ldloc, broLocal);
        InsertBefore(m, manualStart, new[] {
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "ConsumeDirectReplyAborted")),
            Instruction.Create(OpCodes.Brfalse, manualStart),
            abortBranch,
            Instruction.Create(OpCodes.Ldnull),
            Instruction.Create(OpCodes.Newobj, retTypedCtor),
            Instruction.Create(OpCodes.Ret)
        });
        ExpandBranches(m);
        d.VerifyNativeProjection();
        return d;
    }

    private static Delta PatchFetch(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 3 || !m.Parameters[1].ParameterType.IsByReference)
            throw new InvalidDataException("Unexpected FetchCalculationOfSecureTokensOffline signature.");
        Delta d = new Delta(m); Instruction[] o = d.Original;
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        Instruction service = o.Single(i => Calls(i, "FetchCalculationOfSecureTokensOffline"));
        ExceptionHandler eh = d.Handlers.FirstOrDefault(h => h.HandlerType == ExceptionHandlerType.Catch &&
            Array.IndexOf(o, h.TryStart) <= Array.IndexOf(o, service) && Array.IndexOf(o, service) < Array.IndexOf(o, h.TryEnd));
        if (eh == null) throw new InvalidDataException("Missing expected exception handler in FetchCalculationOfSecureTokensOffline.");
        Instruction start = eh.TryStart;
        Instruction[] guard = {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0]), Instruction.Create(OpCodes.Call, Hook(module, helper, "BeginTokenReplyProcessing"))
        };
        InsertBefore(m, start, guard); d.MoveTryStart(start, guard[0]);
        InsertAfter(m, service, new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0]), Instruction.Create(OpCodes.Call, Hook(module, helper, "CheckTokenReplyProcessing"))
        });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldarg, m.Parameters[0]), Instruction.Create(OpCodes.Call, Hook(module, helper, "ReleaseOwnedTokenReplyFile")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }


    private static Delta PatchSave(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        FieldReference destination = (FieldReference)o.First(i => i.OpCode == OpCodes.Stfld && ((FieldReference)i.Operand).Name == "requestDestinationFolderPath").Operand;
        TypeReference closureType = destination.DeclaringType;
        VariableDefinition closureLocal = m.Body.Variables.Single(v => v.VariableType.FullName == closureType.FullName);

        Instruction show = o.Single(i => Calls(i, "ShowWindow"));
        Instruction copy = o.Single(i => Calls(i, "Copy") && ((MethodReference)i.Operand).DeclaringType.FullName == "System.IO.File");
        ExceptionHandler eh = d.Handlers.FirstOrDefault(h => h.HandlerType == ExceptionHandlerType.Catch &&
            Array.IndexOf(o, h.TryStart) <= Array.IndexOf(o, show) && Array.IndexOf(o, show) < Array.IndexOf(o, h.TryEnd));
        if (eh == null) throw new InvalidDataException("Missing try/catch around ShowWindow in SaveRequestToFile.");
        Instruction start = eh.TryStart;
        VariableDefinition savedPathLocal = GetLoadedLocal(m, copy.Previous);
        if (savedPathLocal == null) throw new InvalidDataException("Unexpected saved file local in SaveRequestToFile.");

        VariableDefinition directory = Local(m, module.TypeSystem.String), owner = Local(m, module.TypeSystem.Object), success = Local(m, module.TypeSystem.Boolean);
        List<Instruction> code = new List<Instruction> {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session), Instruction.Create(OpCodes.Stloc, owner),
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0])
        };
        if (m.Parameters.Count == 3) code.Add(Instruction.Create(OpCodes.Ldarg, m.Parameters[1]));
        else { code.Add(Instruction.Create(OpCodes.Ldarg, m.Parameters[0])); code.Add(Instruction.Create(OpCodes.Call, module.ImportReference(typeof(Path).GetMethod("GetFileName", new[] { typeof(string) })))); }
        code.Add(Instruction.Create(OpCodes.Ldloc, owner));
        code.Add(m.Parameters.Count == 3 ? Instruction.Create(OpCodes.Ldarg, m.Parameters[2]) : Instruction.Create(OpCodes.Ldc_I4_0));
        code.Add(Instruction.Create(OpCodes.Call, Hook(module, helper, "CaptureTokenFile")));
        code.Add(Instruction.Create(OpCodes.Stloc, directory));
        code.Add(Instruction.Create(OpCodes.Ldloc, directory)); code.Add(Instruction.Create(OpCodes.Brfalse, start));
        code.Add(Instruction.Create(OpCodes.Ldloc, closureLocal)); code.Add(Instruction.Create(OpCodes.Ldloc, directory)); code.Add(Instruction.Create(OpCodes.Stfld, destination));
        code.Add(Instruction.Create(OpCodes.Br, show.Next));
        InsertBefore(m, start, code); d.MoveTryStart(start, code[0]);
        InsertAfter(m, copy, new[] {
            Instruction.Create(OpCodes.Ldloc, owner), Instruction.Create(OpCodes.Ldloc, directory),
            Instruction.Create(OpCodes.Ldloc, savedPathLocal), Instruction.Create(OpCodes.Call, Hook(module, helper, "ConfirmTokenRequestExported"))
        });

        Instruction successfulReturn = o.First(i => i.OpCode == OpCodes.Ret);
        if (successfulReturn.Previous.OpCode != OpCodes.Newobj || ((MethodReference)successfulReturn.Previous.Operand).DeclaringType.FullName != m.ReturnType.FullName)
            throw new InvalidDataException("Unexpected save result.");
        InsertBefore(m, successfulReturn, new[] { Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Stloc, success) });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldloc, owner), Instruction.Create(OpCodes.Ldloc, directory), Instruction.Create(OpCodes.Ldloc, success), Instruction.Create(OpCodes.Call, Hook(module, helper, "FinishTokenCapture")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchManualProcedure(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        VariableDefinition answerLocal = m.Body.Variables.First(v => v.VariableType.FullName == m.ReturnType.FullName);

        Instruction saved = o.Single(i => Calls(i, "SaveRequestToFile")), discard = saved.Next;
        MethodReference result = (MethodReference)o.Single(i => Calls(i, "get_Result")).Operand;
        if (discard.OpCode != OpCodes.Pop || result.ReturnType.MetadataType != MetadataType.Boolean)
            throw new InvalidDataException("Unexpected manual request save result.");

        Instruction showQuestion = o.Single(i => Calls(i, "ShowQuestionWindow"));
        int questionStmtIdx = FindStatementStart(o, stacks, Array.IndexOf(o, showQuestion), d.Handlers);
        Instruction importCall = o.Single(i => Calls(i, "ImportTokenResponseJson"));
        int importStmtIdx = FindStatementStart(o, stacks, Array.IndexOf(o, importCall), d.Handlers);

        InsertBefore(m, discard, new[] {
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Callvirt, result), Instruction.Create(OpCodes.Brtrue, discard),
            Instruction.Create(OpCodes.Pop), Instruction.Create(OpCodes.Ldloc, answerLocal), Instruction.Create(OpCodes.Ret)
        });

        Instruction questionStart = o[questionStmtIdx];
        Instruction importStart = o[importStmtIdx];
        Instruction readyCheck = Instruction.Create(OpCodes.Ldarg_0);
        InsertBefore(m, questionStart, new[] {
            readyCheck,
            Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "HasReadyTokenReply")),
            Instruction.Create(OpCodes.Brtrue, importStart)
        });
        RedirectBranches(d, questionStart, readyCheck);

        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchImport(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        FieldReference selected = (FieldReference)o.Single(i => i.OpCode == OpCodes.Stfld && ((FieldReference)i.Operand).Name == "selectedPath").Operand;
        VariableDefinition closureLocal = m.Body.Variables.Single(v => v.VariableType.FullName == selected.DeclaringType.FullName);

        Instruction show = o.Single(i => Calls(i, "ShowWindow"));
        ExceptionHandler eh = d.Handlers.FirstOrDefault(h => h.HandlerType == ExceptionHandlerType.Catch &&
            Array.IndexOf(o, h.TryStart) <= Array.IndexOf(o, show) && Array.IndexOf(o, show) < Array.IndexOf(o, h.TryEnd));
        if (eh == null) throw new InvalidDataException("Missing catch handler in ImportTokenResponseJson.");
        Instruction start = eh.TryStart;

        VariableDefinition path = Local(m, module.TypeSystem.String), success = Local(m, module.TypeSystem.Boolean);
        Instruction[] code = {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session), Instruction.Create(OpCodes.Ldloca, path),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "TryGetTokenReplyPath")),
            Instruction.Create(OpCodes.Brfalse, start),
            Instruction.Create(OpCodes.Ldloc, closureLocal), Instruction.Create(OpCodes.Ldloc, path), Instruction.Create(OpCodes.Stfld, selected),
            Instruction.Create(OpCodes.Br, show.Next)
        };
        InsertBefore(m, start, code); d.MoveTryStart(start, code[0]);

        Instruction extract = o.Single(i => Calls(i, "ExtractJsonZipFile"));
        Instruction result = o.Skip(Array.IndexOf(o, extract)).First(i => i.OpCode == OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName == m.ReturnType.FullName);
        Instruction completed = result.Next.Next;
        if (GetStoredLocal(m, result.Next) == null || completed.OpCode != OpCodes.Leave && completed.OpCode != OpCodes.Leave_S)
            throw new InvalidDataException("Unexpected import result in ImportTokenResponseJson.");
        InsertBefore(m, completed, new[] { Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Stloc, success) });

        Instruction retry = o.Single(i => Calls(i, "ImportTokenResponseJson"));
        if (retry.Previous.OpCode != OpCodes.Ldarg_0) throw new InvalidDataException("Unexpected import retry in ImportTokenResponseJson.");
        InsertBefore(m, retry.Previous, new[] {
            Instruction.Create(OpCodes.Ldloc, path), Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Call, Hook(module, helper, "TokenSelectionFinished")),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Stloc, path)
        });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldloc, path), Instruction.Create(OpCodes.Ldloc, success), Instruction.Create(OpCodes.Call, Hook(module, helper, "TokenSelectionFinished")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchTokenResult(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        Instruction popup = o.Single(i => Calls(i, "ShowUserTokenImportFinishedPopup"));
        Instruction service = o.Single(i => Calls(i, "ImportTokenResponse") && ((MethodReference)i.Operand).DeclaringType.FullName == "BMW.Rheingold.Programming.Common.SecureEcuModeService");
        VariableDefinition serviceResultLocal = GetStoredLocal(m, service.Next);
        Instruction returned = o.Single(i => i.OpCode == OpCodes.Ret);
        VariableDefinition finalResultLocal = GetLoadedLocal(m, returned.Previous);
        if (serviceResultLocal == null || finalResultLocal == null || popup.Previous.OpCode != OpCodes.Callvirt || !Calls(popup.Previous, "get_Result"))
            throw new InvalidDataException("Unexpected token result presentation.");

        VariableDefinition attempted = Local(m, module.TypeSystem.Boolean), handled = Local(m, module.TypeSystem.Boolean), scope = Local(m, module.TypeSystem.Object);
        InsertBefore(m, o[0], new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "BeginNativeTokenImport")), Instruction.Create(OpCodes.Stloc, scope)
        });
        InsertBefore(m, popup, new[] {
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Stloc, attempted),
            Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Ldloc, serviceResultLocal),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "PresentTokenNativeResult")), Instruction.Create(OpCodes.Stloc, handled),
            Instruction.Create(OpCodes.Ldloc, handled), Instruction.Create(OpCodes.Brfalse, popup),
            Instruction.Create(OpCodes.Pop), Instruction.Create(OpCodes.Pop), Instruction.Create(OpCodes.Br, popup.Next)
        });
        InsertBefore(m, returned, new[] {
            Instruction.Create(OpCodes.Ldloc, attempted), Instruction.Create(OpCodes.Brtrue, returned),
            Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Ldloc, finalResultLocal),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "PresentTokenNativeResult")), Instruction.Create(OpCodes.Pop)
        });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Call, Hook(module, helper, "EndNativeTokenImport")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }


    private static Delta PatchSfaTransport(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        FieldDefinition session = FindField(m.DeclaringType, new[] { "session", "_session" }, "ProgrammingSession");
        Instruction read = o.Single(i => Calls(i, "ReadAllText")), save = o.Single(i => Calls(i, "TrySaveValidationJson"));
        Instruction resume = o.Single(i => Calls(i, "get_SavingDefaultPath"));
        Instruction body = o.Single(i => i.OpCode == OpCodes.Ldfld && ((FieldReference)i.Operand).Name == "Item1");
        VariableDefinition requestTextLocal = GetStoredLocal(m, read.Next);
        if (m.Parameters.Count != 1 || m.Parameters[0].ParameterType.FullName != "System.String" ||
            requestTextLocal == null || body.Previous.OpCode == OpCodes.Nop ||
            !o.Any(i => Calls(i, "GetBackendServiceUrl")) || !o.Any(i => Calls(i, "PostJsonRequestToServer")))
            throw new InvalidDataException("Unexpected SFA transport boundary.");

        VariableDefinition reply = Local(m, module.TypeSystem.String);
        Instruction start = read.Next.Next;
        InsertBefore(m, start, new[] {
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0]), Instruction.Create(OpCodes.Ldloc, requestTextLocal),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "ReceiveSfaReply")), Instruction.Create(OpCodes.Stloc, reply)
        });
        int first = Array.IndexOf(o, start), last = Array.IndexOf(o, resume);
        foreach (Instruction i in o.Skip(first).Take(last - first)) d.Removed.Add(i);
        d.Removed.Add(body.Previous); d.Removed.Add(body);
        InsertBefore(m, body.Previous, new[] { Instruction.Create(OpCodes.Ldloc, reply) });
        CheckNoExternalBranchesInto(d, d.Removed);
        foreach (Instruction i in d.Removed) m.Body.Instructions.Remove(i);
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchSfaOnlineCheck(ModuleDefinition module, MethodDefinition m)
    {
        if (m.Parameters.Count != 0 || !m.Body.Instructions.Any(i => Calls(i, "IsBackendServerOnline")))
            throw new InvalidDataException("Unexpected IsSecureFeatureActivationServerOnline shape.");
        Delta d = new Delta(m) { FullReplacement = true };
        TypeDefinition broDef = ResolveTypeRef(module, "BMW.Rheingold.CoreFramework.Contracts.BoolResultObject");
        MethodReference broSuccess = module.ImportReference(broDef.Methods.Single(x => x.Name == "get_SuccessResult"));
        m.Body.Instructions.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        ILProcessor il = m.Body.GetILProcessor();
        il.Append(Instruction.Create(OpCodes.Call, broSuccess));
        il.Append(Instruction.Create(OpCodes.Ret));
        d.VerifyNativeProjection();
        return d;
    }

    private static Delta PatchSfaPlanning(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 1) throw new InvalidDataException("Unexpected SFA planning signature.");
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Instruction retriever = o.Single(i => i.OpCode == OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName ==
            "BMW.Rheingold.Programming.Controller.Sfa.SecureTokenRetriever");
        Instruction load = o.Single(i => Calls(i, "LoadSecureTokensFromServer"));
        Instruction generate = o.Single(i => Calls(i, "TryGenerateTargetState"));
        Instruction persist = o.Single(i => Calls(i, "set_TargetFeatures"));
        if (!Calls(load.Next, "get_ResultObject") || !Calls(generate.Next, "get_ResultObject"))
            throw new InvalidDataException("Unexpected SFA planning consumers.");
        VariableDefinition scope = Local(m, module.TypeSystem.Object);
        InsertAfter(m, retriever, new[] {
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0]),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "BeginSfaPlanning")), Instruction.Create(OpCodes.Stloc, scope)
        });
        foreach (Instruction producer in new[] { load, generate }) InsertAfter(m, producer, new[] {
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Ldloc, scope),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "CheckSfaPlanningResult"))
        });
        InsertAfter(m, persist, new[] { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Call, Hook(module, helper, "CompleteSfaPlanning")) });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Call, Hook(module, helper, "EndSfaPlanning")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }


    private static Delta PatchProtectionScope(ModuleDefinition module, TypeDefinition helper, MethodDefinition m, bool capture)
    {
        if (m.Parameters.Count != (capture ? 2 : 1)) throw new InvalidDataException("Unexpected protection scope signature.");
        Delta d = new Delta(m);
        FieldDefinition session = FindField(m.DeclaringType, new[] { "_session", "session" }, "ProgrammingSession");
        VariableDefinition scope = Local(m, module.TypeSystem.Object);
        InsertBefore(m, d.Original[0], new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session),
            Instruction.Create(OpCodes.Call, Hook(module, helper, capture ? "BeginProtectionCapture" : "BeginProtectionImport")),
            Instruction.Create(OpCodes.Stloc, scope)
        });
        List<Instruction> cleanup = new List<Instruction>();
        if (!capture) { cleanup.Add(Instruction.Create(OpCodes.Ldarg_0)); cleanup.Add(Instruction.Create(OpCodes.Ldfld, session)); }
        cleanup.Add(Instruction.Create(OpCodes.Ldloc, scope));
        cleanup.Add(Instruction.Create(OpCodes.Call, Hook(module, helper, capture ? "EndProtectionCapture" : "EndProtectionImport")));
        Finally(d, cleanup); ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchProtectionTransport(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);
        FieldDefinition session = FindField(m.DeclaringType, new[] { "_session", "session" }, "ProgrammingSession");
        Instruction network = o.Single(i => Calls(i, "RetrieveSfaResponseFromServer"));
        Instruction save = o.Single(i => Calls(i, "SaveResponseJson"));
        int saveStmtIdx = FindStatementStart(o, stacks, Array.IndexOf(o, save), d.Handlers);
        Instruction body = save.Previous.Previous;
        if (m.Parameters.Count != 1 || m.Parameters[0].ParameterType.MetadataType != MetadataType.String ||
            !Calls(body, "get_ResultObject") || saveStmtIdx <= Array.IndexOf(o, network) ||
            !Calls(save.Previous, "get_SavingProgrammingProtectionDefaultPath"))
            throw new InvalidDataException("Unexpected protection transport boundary.");

        VariableDefinition reply = Local(m, module.TypeSystem.String);
        InsertBefore(m, o[0], new[] {
            Instruction.Create(OpCodes.Ldarg, m.Parameters[0]), Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, session), Instruction.Create(OpCodes.Call, Hook(module, helper, "ReceiveProtectionReply")),
            Instruction.Create(OpCodes.Stloc, reply)
        });
        foreach (Instruction i in o.Take(saveStmtIdx)) d.Removed.Add(i);
        d.Removed.Add(body.Previous); d.Removed.Add(body);
        InsertBefore(m, body.Previous, new[] { Instruction.Create(OpCodes.Ldloc, reply) });
        CheckNoExternalBranchesInto(d, d.Removed);
        foreach (Instruction i in d.Removed) m.Body.Instructions.Remove(i);
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }


    private static Delta PatchHandleS29OfflineGuard(MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Instruction err004 = o.FirstOrDefault(i => i.OpCode == OpCodes.Ldstr && ((string)i.Operand).Contains("SEC4DIAG_Error_004"));
        if (err004 == null) throw new InvalidDataException("Cannot locate SEC4DIAG_Error_004 guard in HandleS29Authentication.");
        int errIdx = Array.IndexOf(o, err004);
        Instruction internet = null;
        for (int n = errIdx - 1; n >= Math.Max(0, errIdx - 15); n--) {
            if (Calls(o[n], "CheckForInternetConnection")) { internet = o[n]; break; }
        }
        if (internet == null || internet.Next == null || !(internet.Next.Operand is Instruction) ||
            (internet.Next.OpCode != OpCodes.Brtrue && internet.Next.OpCode != OpCodes.Brtrue_S))
            throw new InvalidDataException("Cannot locate offline check branches in HandleS29Authentication.");
        Instruction proceedTarget = (Instruction)internet.Next.Operand;
        if (Array.IndexOf(o, proceedTarget) <= errIdx)
            throw new InvalidDataException("Unexpected HandleS29Authentication branch direction.");
        Instruction bypass = Instruction.Create(OpCodes.Br, proceedTarget);
        InsertBefore(m, internet, new[] { bypass });
        RedirectBranches(d, internet, bypass);
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchSec4Diag(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        bool background = m.Name == "RequestCaAndSubCACertificates";
        Instruction send = o.Single(i => Calls(i, "SendDataToBackend"));
        Instruction respStore = send.Next;
        VariableDefinition respLocal = GetStoredLocal(m, respStore);
        Instruction build = o.Single(i => Calls(i, "BuildRequestModel"));
        Instruction vin = o.Single(i => Calls(i, "get_VIN"));
        if (respLocal == null) throw new InvalidDataException("Unexpected Sec4Diag response local.");

        TypeReference wrapperType = respLocal.VariableType;
        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        ParameterDefinition deviceParam = m.Parameters.Single(p => p.ParameterType.Name.EndsWith("IVciDevice", StringComparison.Ordinal));
        ParameterDefinition handlerParam = m.Parameters.Single(p => p.ParameterType.Name.EndsWith("ISec4DiagHandler", StringComparison.Ordinal));

        if (!background) {
            Instruction firstAfterInit = o.First(i => Calls(i, "TryGetService") || Calls(i, "Sec4DiagProcessorFactory"));
            Dictionary<Instruction, int> stacks = ComputeStackMap(m);
            int removeStart = FindStatementStart(o, stacks, Array.IndexOf(o, firstAfterInit), d.Handlers);
            Instruction consume = respStore.Next;
            int removeEnd = Array.IndexOf(o, consume);

            List<Instruction> code = new List<Instruction> {
                Instruction.Create(OpCodes.Ldarg, handlerParam),
                Instruction.Create(OpCodes.Ldarg, deviceParam),
                Instruction.Create(OpCodes.Callvirt, (MethodReference)vin.Operand),
                Instruction.Create(OpCodes.Callvirt, (MethodReference)build.Operand),
                Instruction.Create(OpCodes.Ldarg, handlerParam),
                Instruction.Create(OpCodes.Ldarg, deviceParam),
                Instruction.Create(OpCodes.Ldstr, "S29"),
                Instruction.Create(OpCodes.Ldtoken, wrapperType),
                Instruction.Create(OpCodes.Call, getTypeFromHandle),
                Instruction.Create(OpCodes.Call, Hook(module, helper, "ReceiveSec4Diag")),
                Instruction.Create(OpCodes.Castclass, wrapperType),
                Instruction.Create(OpCodes.Stloc, respLocal),
                Instruction.Create(OpCodes.Br, consume)
            };
            InsertBefore(m, o[removeStart], code);
            RemoveRange(d, removeStart, removeEnd);
        } else {
            Instruction firstAfterInit = o.First(i => Calls(i, "TryGetService") || Calls(i, "Sec4DiagProcessorFactory"));
            Dictionary<Instruction, int> stacks = ComputeStackMap(m);
            int nativeStartIdx = FindStatementStart(o, stacks, Array.IndexOf(o, firstAfterInit), d.Handlers);
            Instruction nativeStart = o[nativeStartIdx];
            Instruction consume = respStore.Next;
            ParameterDefinition testRunParam = m.Parameters.Single(p => p.Name == "testRun");

            List<Instruction> code = new List<Instruction> {
                Instruction.Create(OpCodes.Ldarg, testRunParam),
                Instruction.Create(OpCodes.Brtrue, nativeStart),
                Instruction.Create(OpCodes.Ldarg, handlerParam),
                Instruction.Create(OpCodes.Ldarg, deviceParam),
                Instruction.Create(OpCodes.Callvirt, (MethodReference)vin.Operand),
                Instruction.Create(OpCodes.Callvirt, (MethodReference)build.Operand),
                Instruction.Create(OpCodes.Ldarg, handlerParam),
                Instruction.Create(OpCodes.Ldarg, deviceParam),
                Instruction.Create(OpCodes.Ldstr, "CaSubCa"),
                Instruction.Create(OpCodes.Ldtoken, wrapperType),
                Instruction.Create(OpCodes.Call, getTypeFromHandle),
                Instruction.Create(OpCodes.Call, Hook(module, helper, "ReceiveSec4Diag")),
                Instruction.Create(OpCodes.Castclass, wrapperType),
                Instruction.Create(OpCodes.Stloc, respLocal),
                Instruction.Create(OpCodes.Br, consume)
            };
            InsertBefore(m, nativeStart, code);
            Instruction log = o.Single(i => i.OpCode == OpCodes.Ldstr && ((string)i.Operand).StartsWith("Successfull:", StringComparison.Ordinal));
            Instruction returnStart = o.Last(i => i.OpCode == OpCodes.Ret).Previous;
            InsertBefore(m, log, new[] { Instruction.Create(OpCodes.Ldarg, testRunParam), Instruction.Create(OpCodes.Brfalse, returnStart) });
        }
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchSec4DiagAttempt(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 3 || !m.Parameters[0].ParameterType.Name.EndsWith("IVciDevice", StringComparison.Ordinal) ||
            !m.ReturnType.FullName.EndsWith("BoolResultObject", StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected native VCI initialization signature.");
        Delta d = new Delta(m); VariableDefinition scope = Local(m, module.TypeSystem.Object);
        InsertBefore(m, d.Original[0], new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg, m.Parameters[0]),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "BeginSec4DiagAttempt")), Instruction.Create(OpCodes.Stloc, scope)
        });
        ObserveReturns(d, value => new[] {
            Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Ldloc, value),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "CompleteSec4DiagAttempt"))
        });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Call, Hook(module, helper, "EndSec4DiagAttempt")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchSec4DiagProof(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        VariableDefinition handler = m.Body.Variables.FirstOrDefault(v => v.VariableType.FullName.EndsWith("ISec4DiagHandler", StringComparison.Ordinal));
        if (m.ReturnType.MetadataType != MetadataType.Boolean || m.Parameters.Count != 1 || handler == null)
            throw new InvalidDataException("Unexpected native authentication proof context.");
        Delta d = new Delta(m);
        ObserveReturns(d, value => new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg, m.Parameters[0]),
            Instruction.Create(OpCodes.Ldloc, handler), Instruction.Create(OpCodes.Ldloc, value),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "ObserveSec4DiagProof"))
        });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }

    private static Delta PatchSec4DiagOuter(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 3 || !m.Parameters[0].ParameterType.IsByReference ||
            !m.ReturnType.FullName.EndsWith("BoolResultObject", StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected native outer authentication signature.");
        Delta d = new Delta(m);
        MethodDefinition getEcu = m.DeclaringType.Methods.Single(x => x.Name == "get_EcuKom");
        if (getEcu.Body.Instructions.Count != 3 || getEcu.Body.Instructions[0].OpCode != OpCodes.Ldarg_0 ||
            getEcu.Body.Instructions[1].OpCode != OpCodes.Ldfld || getEcu.Body.Instructions[2].OpCode != OpCodes.Ret)
            throw new InvalidDataException("Native current VCI context getter changed.");
        Instruction[] retries = d.Original.Where(i => Calls(i, "HandleVCI") && ((MethodReference)i.Operand).FullName == m.FullName).ToArray();
        if (retries.Length < 1) throw new InvalidDataException("Unexpected native authentication retry sites.");
        VariableDefinition scope = Local(m, module.TypeSystem.Object);
        InsertBefore(m, d.Original[0], new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg, m.Parameters[0]), Instruction.Create(OpCodes.Ldind_Ref),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "BeginSec4DiagOuter")), Instruction.Create(OpCodes.Stloc, scope)
        });
        foreach (Instruction retry in retries)
            InsertBefore(m, retry, new[] { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Call, Hook(module, helper, "AllowSec4DiagRetry")) });
        ObserveReturns(d, value => new[] {
            Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, getEcu),
            Instruction.Create(OpCodes.Ldloc, value), Instruction.Create(OpCodes.Call, Hook(module, helper, "ObserveSec4DiagFinal"))
        });
        Finally(d, new[] { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Call, Hook(module, helper, "EndSec4DiagOuter")) });
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }


    private static Delta PatchPsdzAosSec4Diag(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        Delta d = new Delta(m); Instruction[] o = d.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);
        Instruction oss = o.First(i => Calls(i, "get_IsOssModeActive"));
        Instruction send = o.Single(i => Calls(i, "SendDataToBackend"));
        Instruction build = o.Single(i => Calls(i, "BuildRequestModelForPSdZInAos"));
        Instruction create = o.Single(i => Calls(i, "CreateS29CertificateInstallCertificatesAndWriteToFileForAos"));
        VariableDefinition respLocal = GetStoredLocal(m, send.Next);
        if (respLocal == null) throw new InvalidDataException("Unexpected AOS PSdZ Sec4Diag response local.");

        int buildIdx = Array.IndexOf(o, build);
        VariableDefinition handlerLocal = null, vinLocal = null;
        for (int n = buildIdx - 1; n >= Math.Max(0, buildIdx - 4); n--) {
            VariableDefinition v = GetLoadedLocal(m, o[n]);
            if (v != null && v.VariableType.Name.EndsWith("ISec4DiagHandler", StringComparison.Ordinal)) { handlerLocal = v; break; }
            if (v != null && v.VariableType.FullName == "System.String" && vinLocal == null) vinLocal = v;
        }
        if (handlerLocal == null || vinLocal == null)
            throw new InvalidDataException("Cannot identify handler/VIN locals in RegisterCallbackAndPassCertificatesToPsdz.");

        int ossBranchIdx = Array.IndexOf(o, oss) + 1;
        if (ossBranchIdx <= 0 || ossBranchIdx >= o.Length || o[ossBranchIdx].OpCode.FlowControl != FlowControl.Cond_Branch)
            throw new InvalidDataException("Unexpected OSS check branch in RegisterCallbackAndPassCertificatesToPsdz.");
        int removeStart = ossBranchIdx + 1;
        int removeEnd = Array.IndexOf(o, send.Next) + 1;
        Instruction consume = o[removeEnd];
        if (stacks[consume] != 0) throw new InvalidDataException("Unexpected stack state before AOS Sec4Diag consumer.");

        TypeReference wrapperType = respLocal.VariableType;
        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        List<Instruction> code = new List<Instruction> {
            Instruction.Create(OpCodes.Ldloc, handlerLocal),
            Instruction.Create(OpCodes.Ldloc, vinLocal),
            Instruction.Create(OpCodes.Callvirt, (MethodReference)build.Operand),
            Instruction.Create(OpCodes.Ldloc, handlerLocal),
            Instruction.Create(OpCodes.Ldloc, vinLocal),
            Instruction.Create(OpCodes.Ldstr, "S29"),
            Instruction.Create(OpCodes.Ldtoken, wrapperType),
            Instruction.Create(OpCodes.Call, getTypeFromHandle),
            Instruction.Create(OpCodes.Call, Hook(module, helper, "ReceiveSec4Diag")),
            Instruction.Create(OpCodes.Castclass, wrapperType),
            Instruction.Create(OpCodes.Stloc, respLocal),
            Instruction.Create(OpCodes.Br, consume)
        };
        InsertBefore(m, o[removeStart], code);
        RemoveRange(d, removeStart, removeEnd);
        ExpandBranches(m); d.VerifyNativeProjection(); return d;
    }


    private static List<Delta> PatchSecureCoding(ModuleDefinition module, TypeDefinition helper,
        MethodDefinition calcMethod, MethodDefinition stateHandle, MethodDefinition actionMethod)
    {
        List<Delta> deltas = new List<Delta>();
        deltas.Add(PatchSecureCodingLogic(module, helper, calcMethod));
        deltas.Add(PatchCalculateNcdStateHandle(module, helper, stateHandle));
        deltas.Add(PatchRequestOnlineNcdAction(module, helper, actionMethod));
        return deltas;
    }

    private static Delta PatchSecureCodingLogic(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (!m.Body.Instructions.Any(i => Calls(i, "GetBackendServiceUrl")) ||
            !m.Body.Instructions.Any(i => Calls(i, "TryCalculateNcdAtUrl")))
            throw new InvalidOperationException("Unexpected CalculateAndSignNcd body.");
        if (m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected exception handlers in CalculateAndSignNcd.");
        GenericInstanceType retGen = m.ReturnType as GenericInstanceType;
        if (retGen == null || !retGen.ElementType.Name.StartsWith("BoolResultObject`1", StringComparison.Ordinal) || retGen.GenericArguments.Count != 1)
            throw new InvalidOperationException("Unexpected CalculateAndSignNcd return type.");
        FieldDefinition sessionField = FindFieldInHierarchy(m.DeclaringType, new[] { "session" }, "ProgrammingSession");
        if (sessionField == null) throw new InvalidOperationException("SecureCodingLogic.session missing.");

        TypeReference responseType = retGen.GenericArguments[0];
        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "ReceiveSecureCodingReply");

        Delta delta = new Delta(m) { FullReplacement = true };
        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstOriginal = m.Body.Instructions[0];
        InsertBefore(m, firstOriginal, new[] {
            il.Create(OpCodes.Ldarg_1),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, module.ImportReference(sessionField)),
            il.Create(OpCodes.Ldtoken, module.ImportReference(responseType)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Ldtoken, module.ImportReference(m.ReturnType)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Castclass, module.ImportReference(m.ReturnType)),
            il.Create(OpCodes.Ret)
        });
        RemoveRange(delta, 0, delta.Original.Length);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchCalculateNcdStateHandle(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (!m.Body.Instructions.Any(i => Calls(i, "RequestOnlineNcdCalculation")) ||
            !m.Body.Instructions.Any(i => Calls(i, "CreateUserMessage")) ||
            !m.Body.Instructions.Any(i => Calls(i, "RequestOfflineNcdCalculation")) ||
            !m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected CalculateNCDState.Handle body.");
        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        int callIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "RequestOnlineNcdCalculation")) { callIdx = i; break; }
        }
        if (callIdx < 0) throw new InvalidOperationException("CalculateNCDState request call missing.");

        int okBranchIdx = -1;
        for (int i = callIdx + 1; i < Math.Min(callIdx + 6, o.Length); i++) {
            if (o[i].OpCode == OpCodes.Brtrue || o[i].OpCode == OpCodes.Brtrue_S) { okBranchIdx = i; break; }
        }
        if (okBranchIdx < 0 || okBranchIdx + 1 >= o.Length)
            throw new InvalidOperationException("CalculateNCDState result branch missing.");

        Instruction popupStart = o[okBranchIdx + 1];
        Instruction postLoopCheck = (Instruction)o[okBranchIdx].Operand;
        Instruction leaveTarget = null;
        int postIdx = Array.IndexOf(o, postLoopCheck);
        if (postIdx >= 0) {
            for (int i = postIdx + 1; i < Math.Min(postIdx + 6, o.Length); i++) {
                if (o[i].OpCode == OpCodes.Brtrue || o[i].OpCode == OpCodes.Brtrue_S) {
                    Instruction candidate = o[i].Operand as Instruction;
                    if (candidate != null && (candidate.OpCode == OpCodes.Leave || candidate.OpCode == OpCodes.Leave_S)) {
                        leaveTarget = candidate;
                        break;
                    }
                }
            }
        }
        if (leaveTarget == null) throw new InvalidOperationException("CalculateNCDState exit leave missing.");

        MethodReference hook = Hook(module, helper, "ConsumeSecureCodingAborted");
        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstNew = il.Create(OpCodes.Ldarg_1);
        InsertBefore(m, popupStart, new[] {
            firstNew,
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brtrue, leaveTarget)
        });
        RedirectBranches(delta, popupStart, firstNew);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchRequestOnlineNcdAction(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (!m.Body.Instructions.Any(i => Calls(i, "RequestOnlineNcdCalculation")) ||
            !m.Body.Instructions.Any(i => Calls(i, "NotifyQuestion")))
            throw new InvalidOperationException("Unexpected RequestOnlineNcdCalculationAndDisplayResult body.");
        FieldDefinition sessionField = FindFieldInHierarchy(m.DeclaringType, new[] { "session" }, "ProgrammingSession");
        if (sessionField == null) throw new InvalidOperationException("RequestOnlineNcdCalculationAction.session missing.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        int callIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "RequestOnlineNcdCalculation")) { callIdx = i; break; }
        }
        int okBranchIdx = -1;
        for (int i = callIdx + 1; i < Math.Min(callIdx + 6, o.Length); i++) {
            if (o[i].OpCode == OpCodes.Brtrue || o[i].OpCode == OpCodes.Brtrue_S) { okBranchIdx = i; break; }
        }
        if (okBranchIdx < 0 || okBranchIdx + 1 >= o.Length)
            throw new InvalidOperationException("RequestOnlineNcdCalculationAction branch missing.");

        Instruction popupStart = o[okBranchIdx + 1];
        Instruction doneTarget = (Instruction)o[okBranchIdx].Operand;
        MethodReference hook = Hook(module, helper, "ConsumeSecureCodingAborted");
        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstNew = il.Create(OpCodes.Ldarg_0);
        InsertBefore(m, popupStart, new[] {
            firstNew,
            il.Create(OpCodes.Ldfld, module.ImportReference(sessionField)),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brtrue, doneTarget)
        });
        RedirectBranches(delta, popupStart, firstNew);
        FinalizeDelta(delta);
        return delta;
    }

    private static List<Delta> PatchEcuValidation(ModuleDefinition module, TypeDefinition helper,
        MethodDefinition checkServer, MethodDefinition retrieve, MethodDefinition executeIpb)
    {
        List<Delta> deltas = new List<Delta>();
        deltas.Add(PatchCheckEcuValidationServer(module, checkServer));
        deltas.Add(PatchRetrieveEcuValidationCertificates(module, helper, retrieve));
        if (executeIpb != null) {
            Delta ipbDelta = PatchExecuteIpbEcuValidation(module, helper, executeIpb);
            if (ipbDelta != null) deltas.Add(ipbDelta);
        }
        return deltas;
    }

    private static Delta PatchExecuteIpbEcuValidation(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        int callIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "ExecuteEcuValidationViaBusinessServiceProgrammes")) {
                if (callIdx >= 0) throw new InvalidOperationException("Multiple ExecuteEcuValidationViaBusinessServiceProgrammes calls.");
                callIdx = i;
            }
        }
        if (callIdx < 0) {
            if (o.Any(i => Calls(i, "AutomaticRenewValidation") || Calls(i, "CheckECUValidationStatus")))
                throw new InvalidOperationException("ExecuteIPBEcuValidation missing ExecuteEcuValidationViaBusinessServiceProgrammes fallback.");
            return null;
        }
        if (callIdx < 2 || callIdx + 1 >= o.Length ||
            o[callIdx - 2].OpCode != OpCodes.Ldarg_0 ||
            o[callIdx + 1].OpCode != OpCodes.Br)
            throw new InvalidOperationException("Unexpected ExecuteIPBEcuValidation fallback layout.");
        VariableDefinition sessLocal = GetLoadedLocal(m, o[callIdx - 1]);
        if (sessLocal == null || !sessLocal.VariableType.Name.EndsWith("ProgrammingSession", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected session local in ExecuteIPBEcuValidation.");

        Instruction origCallStart = o[callIdx - 2];
        Instruction storeTarget = (Instruction)o[callIdx + 1].Operand;
        MethodReference hook = Hook(module, helper, "ConsumeEcuValidationAborted");
        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstNew = il.Create(OpCodes.Ldloc, sessLocal);
        InsertBefore(m, origCallStart, new[] {
            firstNew,
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brfalse, origCallStart),
            il.Create(OpCodes.Ldc_I4_0),
            il.Create(OpCodes.Br, storeTarget)
        });
        RedirectBranches(delta, origCallStart, firstNew);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchCheckEcuValidationServer(ModuleDefinition module, MethodDefinition m)
    {
        MethodReference isOnlineCall = m.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "IsBackendServerOnline");
        MethodReference setOnlineCall = m.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "set_IsValidationServerOnline");
        if (isOnlineCall == null || setOnlineCall == null)
            throw new InvalidOperationException("Unexpected CheckECUValidationServer body.");
        if (m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected exception handlers in CheckECUValidationServer.");

        TypeDefinition broDef = isOnlineCall.ReturnType.Resolve();
        MethodDefinition successGetter = broDef == null ? null : broDef.Methods.FirstOrDefault(x => x.Name == "get_SuccessResult" && x.Parameters.Count == 0);
        if (successGetter == null) throw new InvalidOperationException("BoolResultObject.SuccessResult not found.");

        Delta delta = new Delta(m) { FullReplacement = true };
        ILProcessor il = m.Body.GetILProcessor();
        InsertBefore(m, m.Body.Instructions[0], new[] {
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Call, module.ImportReference(successGetter)),
            il.Create(OpCodes.Call, module.ImportReference(setOnlineCall)),
            il.Create(OpCodes.Ret)
        });
        RemoveRange(delta, 0, delta.Original.Length);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchRetrieveEcuValidationCertificates(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (!m.Body.Instructions.Any(i => Calls(i, "GetBackendServiceUrl")) ||
            !m.Body.Instructions.Any(i => Calls(i, "PostJsonRequestToServer")))
            throw new InvalidOperationException("Unexpected RetrieveCertificatesFromServer body.");
        if (m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected exception handlers in RetrieveCertificatesFromServer.");
        GenericInstanceType retGen = m.ReturnType as GenericInstanceType;
        if (retGen == null || !retGen.ElementType.Name.StartsWith("BoolResultObject`1", StringComparison.Ordinal) ||
            retGen.GenericArguments.Count != 1 || retGen.GenericArguments[0].FullName != "System.String")
            throw new InvalidOperationException("Unexpected RetrieveCertificatesFromServer return type.");
        FieldDefinition sessionField = FindFieldInHierarchy(m.DeclaringType, new[] { "session" }, "ProgrammingSession");
        if (sessionField == null) throw new InvalidOperationException("ECUValidationService.session missing.");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "ReceiveEcuValidationReply");

        Delta delta = new Delta(m) { FullReplacement = true };
        ILProcessor il = m.Body.GetILProcessor();
        InsertBefore(m, m.Body.Instructions[0], new[] {
            il.Create(OpCodes.Ldarg_1),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, module.ImportReference(sessionField)),
            il.Create(OpCodes.Ldtoken, module.ImportReference(m.ReturnType)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Castclass, module.ImportReference(m.ReturnType)),
            il.Create(OpCodes.Ret)
        });
        RemoveRange(delta, 0, delta.Original.Length);
        FinalizeDelta(delta);
        return delta;
    }

    private static List<Delta> PatchFscImport(ModuleDefinition module, TypeDefinition helper,
        MethodDefinition dlRep, MethodDefinition dlNew, MethodDefinition checkState, MethodDefinition startMgr,
        MethodDefinition getByAppNoFromAll, MethodDefinition refreshRefurbish, MethodDefinition retrieveActualHandle,
        MethodDefinition huShowAfterStart, MethodDefinition huRefreshRef)
    {
        MethodReference getSwtRep = dlRep.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "GetSWTCodes");
        GenericInstanceType listIfscType = getSwtRep == null ? null : (getSwtRep.ReturnType as GenericInstanceType);
        if (listIfscType == null || listIfscType.GenericArguments.Count != 1)
            throw new InvalidOperationException("Unexpected FscImportService.DownloadRepFsc signature.");
        TypeReference ifscTypeRef = listIfscType.GenericArguments[0];

        List<Delta> deltas = new List<Delta>();
        deltas.Add(PatchDownloadFsc(module, helper, dlRep, "TryCollectRepFscFromWatch", true, listIfscType, ifscTypeRef));
        deltas.Add(PatchDownloadFsc(module, helper, dlNew, "ReceiveNewFscViaAuth", false, listIfscType, ifscTypeRef));
        deltas.Add(PatchCheckFscImportState(module, helper, checkState, ifscTypeRef));
        deltas.Add(PatchFscImportStart(module, helper, startMgr));
        if (getByAppNoFromAll != null)
            deltas.Add(PatchGetFscCodeByAppNoFromAll(module, helper, getByAppNoFromAll, listIfscType, ifscTypeRef));
        if (refreshRefurbish != null)
            deltas.Add(PatchRefreshRefurbishFscCodesInCache(module, helper, refreshRefurbish, listIfscType, ifscTypeRef));
        if (retrieveActualHandle != null)
            deltas.Add(PatchRetrieveActualSwtEnablingCodesHandle(module, helper, retrieveActualHandle, listIfscType, ifscTypeRef));
        if (huShowAfterStart != null)
            deltas.Add(PatchActivateHeadUnitShowPageAfterStart(module, helper, huShowAfterStart));
        if (huRefreshRef != null)
            deltas.Add(PatchActivateHeadUnitRefreshRefurbishCache(module, helper, huRefreshRef));
        return deltas;
    }

    private static Delta PatchActivateHeadUnitShowPageAfterStart(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        FieldDefinition sessField = FindFieldInHierarchy(m.DeclaringType, new[] { "programmingSession", "session" }, "ProgrammingSession");
        if (sessField == null) throw new InvalidOperationException("ActivateHeadUnitManager.programmingSession missing.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        int manualIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "ShowChooseDirectoryPageManual")) {
                if (manualIdx >= 0) throw new InvalidOperationException("Multiple ShowChooseDirectoryPageManual calls.");
                manualIdx = i;
            }
        }
        if (manualIdx < 1 || manualIdx + 1 >= o.Length ||
            o[manualIdx - 1].OpCode != OpCodes.Ldarg_0 ||
            o[manualIdx + 1].OpCode != OpCodes.Ret)
            throw new InvalidOperationException("Unexpected ActivateHeadUnitManager.ShowPageAfterStart layout.");

        Instruction callStart = o[manualIdx - 1];
        Instruction retInstr = o[manualIdx + 1];
        MethodReference hook = Hook(module, helper, "ConsumeFscAborted");
        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstNew = il.Create(OpCodes.Ldarg_0);
        InsertBefore(m, callStart, new[] {
            firstNew,
            il.Create(OpCodes.Ldfld, module.ImportReference(sessField)),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brtrue, retInstr)
        });
        RedirectBranches(delta, callStart, firstNew);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchActivateHeadUnitRefreshRefurbishCache(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        FieldDefinition sessField = FindFieldInHierarchy(m.DeclaringType, new[] { "programmingSession", "session" }, "ProgrammingSession");
        if (sessField == null) throw new InvalidOperationException("ActivateHeadUnitManager.programmingSession missing.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        int showIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "ShowStartChooseDirectoryPage")) {
                if (showIdx >= 0) throw new InvalidOperationException("Multiple ShowStartChooseDirectoryPage calls.");
                showIdx = i;
            }
        }
        int brtrueIdx = -1;
        for (int i = showIdx - 1; i >= 1; i--) {
            if ((o[i].OpCode == OpCodes.Brtrue || o[i].OpCode == OpCodes.Brtrue_S) && Calls(o[i - 1], "IsNullOrEmpty")) {
                brtrueIdx = i;
                break;
            }
        }
        if (showIdx < 0 || brtrueIdx < 1 || brtrueIdx + 1 >= showIdx)
            throw new InvalidOperationException("Unexpected ActivateHeadUnitManager.RefreshRefurbishFscCache layout.");
        Instruction tryStart = o[brtrueIdx + 1];
        if (!delta.Handlers.Any(h => h.HandlerType == ExceptionHandlerType.Catch && h.TryStart == tryStart))
            throw new InvalidOperationException("Unexpected exception handler boundary in RefreshRefurbishFscCache.");

        Instruction skipTarget = (Instruction)o[brtrueIdx].Operand;
        MethodReference hook = Hook(module, helper, "ConsumeFscAborted");
        ILProcessor il = m.Body.GetILProcessor();
        InsertAfter(m, o[brtrueIdx], new[] {
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, module.ImportReference(sessField)),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brtrue, skipTarget)
        });
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchGetFscCodeByAppNoFromAll(ModuleDefinition module, TypeDefinition helper, MethodDefinition m,
        GenericInstanceType listIfscType, TypeReference ifscTypeRef)
    {
        if (m.Parameters.Count != 2 ||
            m.Parameters[0].ParameterType.FullName != "System.String" ||
            m.Parameters[1].ParameterType.FullName != "System.String" ||
            m.ReturnType.FullName != ifscTypeRef.FullName)
            throw new InvalidOperationException("Unexpected GetFscCodeByAppNoFromAll signature.");
        if (m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected exception handlers in GetFscCodeByAppNoFromAll.");
        MethodReference evalCodeCall = m.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "EvaluateFscCode");
        if (evalCodeCall == null || !m.Body.Instructions.Any(i => Calls(i, "GetSWTCodes")))
            throw new InvalidOperationException("Unexpected GetFscCodeByAppNoFromAll body.");
        FieldDefinition sessionField = FindFieldInHierarchy(m.DeclaringType, new[] { "session" }, "ProgrammingSession");
        if (sessionField == null) throw new InvalidOperationException("FscImportService.session missing.");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "ReceiveSingleFsc");

        Delta delta = new Delta(m) { FullReplacement = true };
        m.Body.Instructions.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        m.Body.InitLocals = false;
        ILProcessor il = m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, module.ImportReference(sessionField));
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef));
        il.Emit(OpCodes.Call, getTypeFromHandle);
        il.Emit(OpCodes.Call, hook);
        il.Emit(OpCodes.Castclass, module.ImportReference(listIfscType));
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, module.ImportReference(evalCodeCall));
        il.Emit(OpCodes.Ret);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchRefreshRefurbishFscCodesInCache(ModuleDefinition module, TypeDefinition helper, MethodDefinition m,
        GenericInstanceType listIfscType, TypeReference ifscTypeRef)
    {
        if (m.Parameters.Count != 3 ||
            m.Parameters[0].ParameterType.FullName != "System.String" ||
            m.Parameters[1].ParameterType.FullName != "System.String" ||
            m.Parameters[2].ParameterType.FullName != "System.String" ||
            m.ReturnType.FullName != "System.String")
            throw new InvalidOperationException("Unexpected RefreshRefurbishFscCodesInCache signature.");
        if (m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected exception handlers in RefreshRefurbishFscCodesInCache.");
        MethodReference writeCacheCall = m.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "WriteSWTCache");
        if (writeCacheCall == null || !m.Body.Instructions.Any(i => Calls(i, "GetRefurbishFscCode")))
            throw new InvalidOperationException("Unexpected RefreshRefurbishFscCodesInCache body.");
        FieldDefinition sessionField = FindFieldInHierarchy(m.DeclaringType, new[] { "session" }, "ProgrammingSession");
        if (sessionField == null) throw new InvalidOperationException("FscImportService.session missing.");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "RefreshRefurbishFsc");
        MethodReference isNullOrEmpty = module.ImportReference(typeof(string).GetMethod("IsNullOrEmpty", new[] { typeof(string) }));
        MethodReference collectionCount = module.ImportReference(typeof(System.Collections.ICollection).GetProperty("Count").GetGetMethod());

        Delta delta = new Delta(m) { FullReplacement = true };
        m.Body.Instructions.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        VariableDefinition objVar = Local(m, module.TypeSystem.Object);
        VariableDefinition errVar = Local(m, module.TypeSystem.String);
        ILProcessor il = m.Body.GetILProcessor();
        Instruction retLabel = il.Create(OpCodes.Ldloc, errVar);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, module.ImportReference(sessionField));
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef));
        il.Emit(OpCodes.Call, getTypeFromHandle);
        il.Emit(OpCodes.Ldloca, objVar);
        il.Emit(OpCodes.Call, hook);
        il.Emit(OpCodes.Stloc, errVar);
        il.Emit(OpCodes.Ldloc, errVar);
        il.Emit(OpCodes.Call, isNullOrEmpty);
        il.Emit(OpCodes.Brfalse, retLabel);
        il.Emit(OpCodes.Ldloc, objVar);
        il.Emit(OpCodes.Brfalse, retLabel);
        il.Emit(OpCodes.Ldloc, objVar);
        il.Emit(OpCodes.Castclass, module.ImportReference(typeof(System.Collections.ICollection)));
        il.Emit(OpCodes.Callvirt, collectionCount);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ble, retLabel);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, objVar);
        il.Emit(OpCodes.Castclass, module.ImportReference(listIfscType));
        il.Emit(OpCodes.Call, module.ImportReference(writeCacheCall));
        il.Append(retLabel);
        il.Emit(OpCodes.Ret);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchRetrieveActualSwtEnablingCodesHandle(ModuleDefinition module, TypeDefinition helper, MethodDefinition m,
        GenericInstanceType listIfscType, TypeReference ifscTypeRef)
    {
        if (m.Parameters.Count != 1 || !m.Parameters[0].ParameterType.Name.EndsWith("ProgrammingSession", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected RetrieveActualSwtEnablingCodesState.Handle signature.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;

        int repIdx = -1;
        for (int i = 3; i < o.Length - 2; i++) {
            if (o[i].OpCode == OpCodes.Ldstr && Equals(o[i].Operand, "REP") &&
                Calls(o[i + 1], "GetSWTCodes") &&
                Calls(o[i + 2], "set_RepEnablingCodes") &&
                IsLdarg(o[i - 2], m, 0) &&
                Calls(o[i - 1], "get_SwtProcessor")) {
                repIdx = i;
                break;
            }
        }
        if (repIdx < 3)
            throw new InvalidOperationException("Cannot locate REP SWT code lookup in RetrieveActualSwtEnablingCodesState.Handle.");

        Instruction tryStart = o[repIdx - 3];
        if (!delta.Handlers.Any(h => h.HandlerType == ExceptionHandlerType.Catch && h.TryStart == tryStart))
            throw new InvalidOperationException("Unexpected inner exception handler around REP lookup in RetrieveActualSwtEnablingCodesState.Handle.");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "TryCollectRepFscFromWatch");
        ILProcessor il = m.Body.GetILProcessor();

        InsertBefore(m, o[repIdx - 2], new[] {
            il.Create(OpCodes.Ldnull),
            il.Create(OpCodes.Ldarg_1),
            il.Create(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Castclass, module.ImportReference(listIfscType))
        });
        RemoveRange(delta, repIdx - 2, repIdx + 2);
        FinalizeDelta(delta);
        return delta;
    }

    private static List<Delta> PatchKdsOffline(ModuleDefinition module, TypeDefinition helper, MethodDefinition legacy, MethodDefinition modern)
    {
        FieldDefinition sessionField = FindFieldInHierarchy(legacy != null ? legacy.DeclaringType : modern.DeclaringType, new[] { "session" }, "ProgrammingSession");
        FieldDefinition interactionField = FindFieldInHierarchy(legacy != null ? legacy.DeclaringType : modern.DeclaringType, new[] { "interactionService" }, "IInteractionService");
        if (sessionField == null || interactionField == null)
            throw new InvalidOperationException("ComponentTheftProtectionInteraction fields missing.");

        AssemblyNameReference coreRef = module.AssemblyReferences.FirstOrDefault(r => String.Equals(r.Name, "RheingoldCoreFramework", StringComparison.OrdinalIgnoreCase));
        if (coreRef == null) throw new InvalidOperationException("Missing RheingoldCoreFramework reference.");
        AssemblyDefinition coreAsm = module.AssemblyResolver.Resolve(coreRef);
        TypeDefinition canceledType = coreAsm == null ? null : FindType(coreAsm.MainModule, "BMW.Rheingold.CoreFramework.UserCanceledException");
        MethodDefinition canceledCtor0 = canceledType == null ? null : canceledType.Methods.FirstOrDefault(x => x.IsConstructor && !x.IsStatic && x.Parameters.Count == 0);
        MethodDefinition canceledCtor1 = canceledType == null ? null : canceledType.Methods.FirstOrDefault(x => x.IsConstructor && !x.IsStatic && x.Parameters.Count == 1 && x.Parameters[0].ParameterType.FullName == "System.String");
        if (canceledType == null || (canceledCtor0 == null && canceledCtor1 == null))
            throw new InvalidOperationException("UserCanceledException constructor missing.");

        MethodReference receiveHook = Hook(module, helper, "ReceiveKdsOfflineReplyPath");
        MethodReference releaseHook = Hook(module, helper, "ReleaseOwnedKdsReplyFile");
        List<Delta> deltas = new List<Delta>();

        if (legacy != null) {
            if (legacy.Parameters.Count != 1 ||
                !legacy.Parameters[0].ParameterType.Name.EndsWith("IInteractionService", StringComparison.Ordinal) ||
                legacy.ReturnType.FullName != "System.Void")
                throw new InvalidOperationException("Unexpected ShowWindowAndRunKdsOffline signature.");
            if (legacy.Body.HasExceptionHandlers)
                throw new InvalidOperationException("Unexpected exception handlers in ShowWindowAndRunKdsOffline.");
            MethodReference svcCtor = legacy.Body.Instructions.Where(i => i.OpCode == OpCodes.Newobj)
                .Select(i => i.Operand as MethodReference)
                .FirstOrDefault(mr => mr != null && mr.DeclaringType.FullName == "BMW.Rheingold.Programming.Common.ComponentTheftProtectionService" && mr.Parameters.Count == 1);
            MethodReference procCall = legacy.Body.Instructions.Select(i => i.Operand as MethodReference)
                .FirstOrDefault(mr => mr != null && mr.Name == "ComponentTheftProtectionOfflineProcessor" && mr.Parameters.Count == 1);
            MethodReference showMsgCall = legacy.Body.Instructions.Select(i => i.Operand as MethodReference)
                .FirstOrDefault(mr => mr != null && mr.Name == "ShowRegisteredMessage" && mr.Parameters.Count == 1);
            TypeReference interactionConcrete = legacy.Body.Instructions.Where(i => i.OpCode == OpCodes.Castclass)
                .Select(i => i.Operand as TypeReference)
                .FirstOrDefault(tr => tr != null && tr.Name == "InteractionService");
            if (!legacy.Body.Instructions.Any(i => Calls(i, "InteractionWizardController", "Start")) ||
                svcCtor == null || procCall == null || showMsgCall == null)
                throw new InvalidOperationException("Unexpected ShowWindowAndRunKdsOffline body.");

            Delta d = new Delta(legacy) { FullReplacement = true };
            legacy.Body.Instructions.Clear();
            legacy.Body.ExceptionHandlers.Clear();
            legacy.Body.Variables.Clear();
            VariableDefinition zipVar = Local(legacy, module.TypeSystem.String);
            VariableDefinition resVar = Local(legacy, module.ImportReference(procCall.ReturnType));
            ILProcessor il = legacy.Body.GetILProcessor();

            Instruction tryStart = il.Create(OpCodes.Ldarg_0);
            Instruction finallyStart = il.Create(OpCodes.Ldloc, zipVar);
            Instruction epilogue = il.Create(OpCodes.Ret);

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            if (interactionConcrete != null) il.Emit(OpCodes.Castclass, module.ImportReference(interactionConcrete));
            il.Emit(OpCodes.Stfld, module.ImportReference(interactionField));

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, module.ImportReference(sessionField));
            il.Emit(OpCodes.Call, receiveHook);
            il.Emit(OpCodes.Stloc, zipVar);
            il.Emit(OpCodes.Ldloc, zipVar);
            il.Emit(OpCodes.Brtrue, tryStart);
            if (canceledCtor0 != null) {
                il.Emit(OpCodes.Newobj, module.ImportReference(canceledCtor0));
            } else {
                il.Emit(OpCodes.Ldstr, "Authentication cancelled");
                il.Emit(OpCodes.Newobj, module.ImportReference(canceledCtor1));
            }
            il.Emit(OpCodes.Throw);

            il.Append(tryStart);
            il.Emit(OpCodes.Ldfld, module.ImportReference(sessionField));
            il.Emit(OpCodes.Newobj, module.ImportReference(svcCtor));
            il.Emit(OpCodes.Ldloc, zipVar);
            il.Emit(OpCodes.Callvirt, module.ImportReference(procCall));
            il.Emit(OpCodes.Stloc, resVar);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, resVar);
            il.Emit(OpCodes.Call, module.ImportReference(showMsgCall));
            il.Emit(OpCodes.Leave, epilogue);

            il.Append(finallyStart);
            il.Emit(OpCodes.Call, releaseHook);
            il.Emit(OpCodes.Endfinally);

            il.Append(epilogue);
            legacy.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) {
                TryStart = tryStart,
                TryEnd = finallyStart,
                HandlerStart = finallyStart,
                HandlerEnd = epilogue
            });
            FinalizeDelta(d);
            deltas.Add(d);
        }

        if (modern != null) {
            if (modern.Parameters.Count != 3 ||
                !modern.Parameters[0].ParameterType.Name.EndsWith("IInteractionService", StringComparison.Ordinal) ||
                modern.Parameters[1].ParameterType.FullName != "System.Int32" ||
                modern.Parameters[2].ParameterType.FullName != "System.Int32" ||
                modern.ReturnType.Name != "KdsCollectionResult")
                throw new InvalidOperationException("Unexpected ShowWindowAndRunNewAndImprovedKdsOffline signature.");
            if (modern.Body.HasExceptionHandlers)
                throw new InvalidOperationException("Unexpected exception handlers in ShowWindowAndRunNewAndImprovedKdsOffline.");
            MethodReference svcCtor = modern.Body.Instructions.Where(i => i.OpCode == OpCodes.Newobj)
                .Select(i => i.Operand as MethodReference)
                .FirstOrDefault(mr => mr != null && mr.DeclaringType.FullName == "BMW.Rheingold.Programming.Common.ComponentTheftProtectionService" && mr.Parameters.Count == 1);
            MethodReference procCall = modern.Body.Instructions.Select(i => i.Operand as MethodReference)
                .FirstOrDefault(mr => mr != null && mr.Name == "ComponentTheftProtectionOfflineNewAndImprovedProcessor" && mr.Parameters.Count == 3);
            if (!modern.Body.Instructions.Any(i => Calls(i, "InteractionWizardController", "Start")) ||
                svcCtor == null || procCall == null)
                throw new InvalidOperationException("Unexpected ShowWindowAndRunNewAndImprovedKdsOffline body.");

            Delta d = new Delta(modern) { FullReplacement = true };
            modern.Body.Instructions.Clear();
            modern.Body.ExceptionHandlers.Clear();
            modern.Body.Variables.Clear();
            VariableDefinition zipVar = Local(modern, module.TypeSystem.String);
            VariableDefinition retVar = Local(modern, module.ImportReference(modern.ReturnType));
            ILProcessor il = modern.Body.GetILProcessor();

            Instruction tryStart = il.Create(OpCodes.Ldarg_0);
            Instruction finallyStart = il.Create(OpCodes.Ldloc, zipVar);
            Instruction epilogue = il.Create(OpCodes.Ldloc, retVar);

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, module.ImportReference(interactionField));

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, module.ImportReference(sessionField));
            il.Emit(OpCodes.Call, receiveHook);
            il.Emit(OpCodes.Stloc, zipVar);
            il.Emit(OpCodes.Ldloc, zipVar);
            il.Emit(OpCodes.Brtrue, tryStart);
            if (canceledCtor0 != null) {
                il.Emit(OpCodes.Newobj, module.ImportReference(canceledCtor0));
            } else {
                il.Emit(OpCodes.Ldstr, "Authentication cancelled");
                il.Emit(OpCodes.Newobj, module.ImportReference(canceledCtor1));
            }
            il.Emit(OpCodes.Throw);

            il.Append(tryStart);
            il.Emit(OpCodes.Ldfld, module.ImportReference(sessionField));
            il.Emit(OpCodes.Newobj, module.ImportReference(svcCtor));
            il.Emit(OpCodes.Ldloc, zipVar);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Callvirt, module.ImportReference(procCall));
            il.Emit(OpCodes.Stloc, retVar);
            il.Emit(OpCodes.Leave, epilogue);

            il.Append(finallyStart);
            il.Emit(OpCodes.Call, releaseHook);
            il.Emit(OpCodes.Endfinally);

            il.Append(epilogue);
            il.Emit(OpCodes.Ret);
            modern.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) {
                TryStart = tryStart,
                TryEnd = finallyStart,
                HandlerStart = finallyStart,
                HandlerEnd = epilogue
            });
            FinalizeDelta(d);
            deltas.Add(d);
        }

        return deltas;
    }

    private static List<Delta> PatchHddNavFsc(ModuleDefinition module, TypeDefinition helper,
        MethodDefinition dlFsc, MethodDefinition getMaps, MethodDefinition getFscs)
    {
        FieldDefinition logicField = FindFieldInHierarchy(dlFsc.DeclaringType, new[] { "logic" }, "ILogic");
        if (logicField == null) throw new InvalidOperationException("HddFscHandler.logic field missing.");

        if (dlFsc.Parameters.Count != 2 ||
            dlFsc.Parameters[0].ParameterType.Name != "TypeResourceIndicatorDto" ||
            dlFsc.Parameters[1].ParameterType.Name != "HddCard" ||
            dlFsc.ReturnType.FullName != "System.Void")
            throw new InvalidOperationException("Unexpected HddFscHandler.DownloadFsc signature.");
        if (!dlFsc.Body.Instructions.Any(i => Calls(i, "GetFSCList")) ||
            !dlFsc.Body.Instructions.Any(i => Calls(i, "ConvertToIFSCProvided")))
            throw new InvalidOperationException("Unexpected HddFscHandler.DownloadFsc body.");

        Delta dlDelta = new Delta(dlFsc) { FullReplacement = true };
        dlFsc.Body.Instructions.Clear();
        dlFsc.Body.ExceptionHandlers.Clear();
        dlFsc.Body.Variables.Clear();
        dlFsc.Body.InitLocals = false;
        ILProcessor dlIl = dlFsc.Body.GetILProcessor();
        dlIl.Emit(OpCodes.Ldarg_0);
        dlIl.Emit(OpCodes.Ldfld, module.ImportReference(logicField));
        dlIl.Emit(OpCodes.Ldarg_1);
        dlIl.Emit(OpCodes.Ldarg_2);
        dlIl.Emit(OpCodes.Call, Hook(module, helper, "ReceiveHddCardFsc"));
        dlIl.Emit(OpCodes.Ret);
        FinalizeDelta(dlDelta);

        return new List<Delta> {
            dlDelta,
            PatchHddGetIFscProvidedListCall(module, helper, getMaps, logicField),
            PatchHddGetIFscProvidedListCall(module, helper, getFscs, logicField)
        };
    }

    private static Delta PatchHddGetIFscProvidedListCall(ModuleDefinition module, TypeDefinition helper, MethodDefinition m, FieldDefinition logicField)
    {
        if (m.Parameters.Count != 2 ||
            m.Parameters[0].ParameterType.FullName != "System.String" ||
            m.Parameters[1].ParameterType.FullName != "System.String[]")
            throw new InvalidOperationException("Unexpected " + m.Name + " signature.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;

        int callIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "SwtProcessorV3Service", "GetIFscProvidedList")) {
                if (callIdx >= 0) throw new InvalidOperationException("Multiple GetIFscProvidedList calls in " + m.Name + ".");
                callIdx = i;
            }
        }
        if (callIdx < 6 ||
            o[callIdx - 6].OpCode != OpCodes.Ldarg_0 ||
            o[callIdx - 5].OpCode != OpCodes.Ldfld || ((FieldReference)o[callIdx - 5].Operand).Name != logicField.Name ||
            o[callIdx - 4].OpCode != OpCodes.Newobj || !Calls(o[callIdx - 4], "SWTProcessorV3Impl", ".ctor") ||
            o[callIdx - 3].OpCode != OpCodes.Newobj || !Calls(o[callIdx - 3], "SwtProcessorV3Service", ".ctor") ||
            !IsLdarg(o[callIdx - 2], m, 0) ||
            !IsLdarg(o[callIdx - 1], m, 1))
            throw new InvalidOperationException("Unexpected GetIFscProvidedList sequence in " + m.Name + ".");

        GenericInstanceType listIfscType = ((MethodReference)o[callIdx].Operand).ReturnType as GenericInstanceType;
        if (listIfscType == null || listIfscType.GenericArguments.Count != 1)
            throw new InvalidOperationException("Unexpected GetIFscProvidedList return type in " + m.Name + ".");
        TypeReference ifscTypeRef = listIfscType.GenericArguments[0];

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "CollectHddNavFscFromWatch");
        ILProcessor il = m.Body.GetILProcessor();

        Instruction firstNew = il.Create(OpCodes.Ldarg_0);
        InsertBefore(m, o[callIdx - 6], new[] {
            firstNew,
            il.Create(OpCodes.Ldfld, module.ImportReference(logicField)),
            il.Create(OpCodes.Ldarg_1),
            il.Create(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Castclass, module.ImportReference(listIfscType))
        });
        RedirectBranches(delta, o[callIdx - 6], firstNew);
        RemoveRange(delta, callIdx - 6, callIdx + 1);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchDownloadFsc(ModuleDefinition module, TypeDefinition helper, MethodDefinition m,
        string hookName, bool isRepFsc, GenericInstanceType listIfscType, TypeReference ifscTypeRef)
    {
        MethodReference evalCall = m.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "EvaluateFscs");
        MethodReference writeCacheCall = isRepFsc
            ? m.Body.Instructions.Select(i => i.Operand as MethodReference).FirstOrDefault(mr => mr != null && mr.Name == "WriteSWTCache")
            : null;
        if (evalCall == null || !m.Body.Instructions.Any(i => Calls(i, "GetSWTCodes")) || (isRepFsc && writeCacheCall == null))
            throw new InvalidOperationException("Unexpected " + m.Name + " body.");
        if (m.Body.HasExceptionHandlers)
            throw new InvalidOperationException("Unexpected exception handlers in " + m.Name + ".");
        FieldDefinition sessionField = FindFieldInHierarchy(m.DeclaringType, new[] { "session" }, "ProgrammingSession");
        if (sessionField == null) throw new InvalidOperationException("FscImportService.session missing.");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, hookName);

        Delta delta = new Delta(m) { FullReplacement = true };
        ILProcessor il = m.Body.GetILProcessor();
        if (isRepFsc) {
            VariableDefinition listVar = m.Body.Variables.Count > 0 && m.Body.Variables[0].VariableType.FullName == listIfscType.FullName
                ? m.Body.Variables[0]
                : new VariableDefinition(module.ImportReference(listIfscType));
            if (!m.Body.Variables.Contains(listVar)) {
                m.Body.Variables.Add(listVar);
                m.Body.InitLocals = true;
            }
            InsertBefore(m, m.Body.Instructions[0], new[] {
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, module.ImportReference(sessionField)),
                il.Create(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef)),
                il.Create(OpCodes.Call, getTypeFromHandle),
                il.Create(OpCodes.Call, hook),
                il.Create(OpCodes.Castclass, module.ImportReference(listIfscType)),
                il.Create(OpCodes.Stloc, listVar),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldloc, listVar),
                il.Create(OpCodes.Ldc_I4_1),
                il.Create(OpCodes.Call, module.ImportReference(evalCall)),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldloc, listVar),
                il.Create(OpCodes.Call, module.ImportReference(writeCacheCall)),
                il.Create(OpCodes.Ret)
            });
        } else {
            InsertBefore(m, m.Body.Instructions[0], new[] {
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, module.ImportReference(sessionField)),
                il.Create(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef)),
                il.Create(OpCodes.Call, getTypeFromHandle),
                il.Create(OpCodes.Call, hook),
                il.Create(OpCodes.Castclass, module.ImportReference(listIfscType)),
                il.Create(OpCodes.Ldc_I4_0),
                il.Create(OpCodes.Call, module.ImportReference(evalCall)),
                il.Create(OpCodes.Ret)
            });
        }
        RemoveRange(delta, 0, delta.Original.Length);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchCheckFscImportState(ModuleDefinition module, TypeDefinition helper,
        MethodDefinition m, TypeReference ifscTypeRef)
    {
        if (!m.Body.Instructions.Any(i => Calls(i, "ShowImportNewItemsPage")) ||
            !m.Body.Instructions.Any(i => Calls(i, "ShowImportManualPage")) ||
            !m.Body.Instructions.Any(i => Calls(i, "Validate")) ||
            !m.Body.Instructions.Any(i => Calls(i, "FillTalWithFsc")) ||
            !m.Body.Instructions.Any(i => Calls(i, "CheckIbac")))
            throw new InvalidOperationException("Unexpected CheckFscImportState body.");

        FieldDefinition svcField = FindFieldInHierarchy(m.DeclaringType, new[] { "service" }, "FscImportService");
        FieldDefinition sessField = FindFieldInHierarchy(m.DeclaringType, new[] { "programmingSession", "session" }, "ProgrammingSession");
        MethodReference setStateCall = m.Body.Instructions.Select(i => i.Operand as MethodReference)
            .FirstOrDefault(mr => mr != null && mr.Name == "set_State");
        if (svcField == null || sessField == null || setStateCall == null)
            throw new InvalidOperationException("FscImportManager fields missing.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;

        int newItemsIdx = -1;
        int manualIdx = -1;
        int validateIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "ShowImportNewItemsPage") && newItemsIdx < 0) newItemsIdx = i;
            else if (Calls(o[i], "ShowImportManualPage") && manualIdx < 0) manualIdx = i;
            else if (Calls(o[i], "Validate") && validateIdx < 0) validateIdx = i;
        }
        if (newItemsIdx < 1 || manualIdx < 1 || validateIdx < 2 ||
            o[newItemsIdx - 1].OpCode != OpCodes.Ldarg_0 ||
            o[manualIdx - 1].OpCode != OpCodes.Ldarg_0 ||
            newItemsIdx + 1 >= o.Length || manualIdx + 1 >= o.Length ||
            (o[newItemsIdx + 1].OpCode != OpCodes.Br && o[newItemsIdx + 1].OpCode != OpCodes.Br_S) ||
            (o[manualIdx + 1].OpCode != OpCodes.Br && o[manualIdx + 1].OpCode != OpCodes.Br_S))
            throw new InvalidOperationException("Unexpected CheckFscImportState switch layout.");

        Instruction completedLabel = null;
        for (int i = validateIdx - 1; i >= 0; i--) {
            if (o[i].OpCode == OpCodes.Ldarg_0) { completedLabel = o[i]; break; }
        }
        if (completedLabel == null) throw new InvalidOperationException("CheckFscImportState completed target missing.");

        Instruction leaveTarget = (Instruction)o[newItemsIdx + 1].Operand;
        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "HandleInteractiveFscImport");
        ILProcessor il = m.Body.GetILProcessor();

        Instruction firstAfterLdarg = il.Create(OpCodes.Dup);
        Instruction abortTarget = il.Create(OpCodes.Ldarg_0);
        InsertAfter(m, o[newItemsIdx - 1], new[] {
            firstAfterLdarg,
            il.Create(OpCodes.Ldfld, module.ImportReference(svcField)),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, module.ImportReference(sessField)),
            il.Create(OpCodes.Ldtoken, module.ImportReference(ifscTypeRef)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brfalse, abortTarget),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldc_I4_5),
            il.Create(OpCodes.Call, module.ImportReference(setStateCall)),
            il.Create(OpCodes.Br, completedLabel),
            abortTarget,
            il.Create(OpCodes.Ldc_I4_4),
            il.Create(OpCodes.Call, module.ImportReference(setStateCall)),
            il.Create(OpCodes.Br, leaveTarget)
        });
        InsertAfter(m, o[manualIdx - 1], new[] {
            il.Create(OpCodes.Br, firstAfterLdarg)
        });
        RemoveRange(delta, newItemsIdx, newItemsIdx + 2);
        RemoveRange(delta, manualIdx, manualIdx + 2);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchFscImportStart(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (!m.Body.Instructions.Any(i => Calls(i, "DownloadRepFsc")) ||
            !m.Body.Instructions.Any(i => Calls(i, "CheckFscImportState")) ||
            !m.Body.Instructions.Any(i => Calls(i, "InteractionWizardController", "Start")))
            throw new InvalidOperationException("Unexpected FscImportManager.Start body.");
        FieldDefinition sessField = FindFieldInHierarchy(m.DeclaringType, new[] { "programmingSession", "session" }, "ProgrammingSession");
        if (sessField == null) throw new InvalidOperationException("FscImportManager.programmingSession missing.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        int startCallIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "InteractionWizardController", "Start")) { startCallIdx = i; break; }
        }
        int beqIdx = -1;
        for (int i = startCallIdx - 1; i >= 0; i--) {
            if (o[i].OpCode == OpCodes.Beq || o[i].OpCode == OpCodes.Beq_S) { beqIdx = i; break; }
        }
        if (beqIdx < 0 || beqIdx + 1 >= o.Length)
            throw new InvalidOperationException("FscImportManager.Start state check missing.");

        Instruction wizardStart = o[beqIdx + 1];
        Instruction skipTarget = (Instruction)o[beqIdx].Operand;
        MethodReference hook = Hook(module, helper, "ConsumeFscAborted");
        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstNew = il.Create(OpCodes.Ldarg_0);
        InsertBefore(m, wizardStart, new[] {
            firstNew,
            il.Create(OpCodes.Ldfld, module.ImportReference(sessField)),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brtrue, skipTarget)
        });
        RedirectBranches(delta, wizardStart, firstNew);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchVehicleOrderDownload(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 0 || m.ReturnType.MetadataType != MetadataType.Boolean || !m.HasBody)
            throw new InvalidOperationException("Unexpected VehicleOrderImportManager.DownloadVo signature.");
        FieldDefinition sessField = FindFieldInHierarchy(m.DeclaringType, new[] { "programmingSession", "session" }, "ProgrammingSession");
        if (sessField == null)
            throw new InvalidOperationException("VehicleOrderImportManager.programmingSession field missing.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);

        int callIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "ServiceStateLayer2Processor", "GetServiceStateLayer2Update")) {
                if (callIdx >= 0) throw new InvalidOperationException("Multiple GetServiceStateLayer2Update calls in DownloadVo.");
                callIdx = i;
            }
        }
        if (callIdx < 2 || callIdx + 1 >= o.Length)
            throw new InvalidOperationException("Missing ServiceStateLayer2Processor.GetServiceStateLayer2Update call in DownloadVo.");
        VariableDefinition dtoLocal = GetStoredLocal(m, o[callIdx + 1]);
        TypeReference dtoType = ((MethodReference)o[callIdx].Operand).ReturnType;
        if (dtoLocal == null || dtoType == null || !dtoType.Name.EndsWith("VehicleStateLayerDto", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected VehicleStateLayerDto local in DownloadVo.");

        int removeStart = FindStatementStart(o, stacks, callIdx, delta.Handlers);
        bool hasCtor = false;
        for (int i = removeStart; i < callIdx; i++) {
            if (o[i].OpCode == OpCodes.Newobj && Calls(o[i], "ServiceStateLayer2Processor", ".ctor")) {
                hasCtor = true;
                break;
            }
        }
        if (!hasCtor)
            throw new InvalidOperationException("Missing ServiceStateLayer2Processor constructor anchor in DownloadVo.");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "ReceiveVehicleOrderDto");
        ILProcessor il = m.Body.GetILProcessor();

        Instruction firstNew = il.Create(OpCodes.Ldarg_0);
        InsertBefore(m, o[removeStart], new[] {
            firstNew,
            il.Create(OpCodes.Ldfld, module.ImportReference(sessField)),
            il.Create(OpCodes.Ldtoken, module.ImportReference(dtoType)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Castclass, module.ImportReference(dtoType))
        });
        RedirectBranches(delta, o[removeStart], firstNew);
        RemoveRange(delta, removeStart, callIdx + 1);
        ExpandBranches(m);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchZgwRepairSsl2Fetch(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 1 || !m.HasBody || !m.Parameters[0].ParameterType.Name.EndsWith("IVehicle", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected " + m.Name + " signature.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);

        int callIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (Calls(o[i], "ServiceStateLayer2Processor", "GetServiceStateLayer2Update")) {
                if (callIdx >= 0) throw new InvalidOperationException("Multiple GetServiceStateLayer2Update calls in " + m.Name + ".");
                callIdx = i;
            }
        }
        if (callIdx < 2 || callIdx + 1 >= o.Length)
            throw new InvalidOperationException("Missing ServiceStateLayer2Processor.GetServiceStateLayer2Update call in " + m.Name + ".");
        VariableDefinition dtoLocal = GetStoredLocal(m, o[callIdx + 1]);
        TypeReference dtoType = ((MethodReference)o[callIdx].Operand).ReturnType;
        if (dtoLocal == null || dtoType == null || !dtoType.Name.EndsWith("VehicleStateLayerDto", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected VehicleStateLayerDto local in " + m.Name + ".");

        int removeStart = FindStatementStart(o, stacks, callIdx, delta.Handlers);
        bool hasCtor = false;
        bool hasVin = false;
        for (int i = removeStart; i < callIdx; i++) {
            if (o[i].OpCode == OpCodes.Newobj && Calls(o[i], "ServiceStateLayer2Processor", ".ctor")) hasCtor = true;
            if (Calls(o[i], "get_VIN17")) hasVin = true;
        }
        if (!hasCtor || !hasVin)
            throw new InvalidOperationException("Missing ServiceStateLayer2Processor/VIN17 anchors in " + m.Name + ".");

        MethodReference getTypeFromHandle = module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle", new[] { typeof(RuntimeTypeHandle) }));
        MethodReference hook = Hook(module, helper, "ReceiveZgwRescueDto");
        ILProcessor il = m.Body.GetILProcessor();

        Instruction firstNew = il.Create(OpCodes.Ldarg_1);
        InsertBefore(m, o[removeStart], new[] {
            firstNew,
            il.Create(OpCodes.Ldtoken, module.ImportReference(dtoType)),
            il.Create(OpCodes.Call, getTypeFromHandle),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Castclass, module.ImportReference(dtoType))
        });
        RedirectBranches(delta, o[removeStart], firstNew);
        RemoveRange(delta, removeStart, callIdx + 1);
        ExpandBranches(m);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchZgwOfflineModeGate(MethodDefinition m)
    {
        if (m.Parameters.Count != 0 || !m.HasBody)
            throw new InvalidOperationException("Unexpected HandleZgwRepair signature.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;
        Dictionary<Instruction, int> stacks = ComputeStackMap(m);

        int onlineStrIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (o[i].OpCode == OpCodes.Ldstr && String.Equals(o[i].Operand as string, "BMW.Rheingold.OnlineMode", StringComparison.Ordinal)) {
                if (onlineStrIdx >= 0) throw new InvalidOperationException("Multiple OnlineMode strings in HandleZgwRepair.");
                onlineStrIdx = i;
            }
        }
        if (onlineStrIdx < 0 || !stacks.ContainsKey(o[onlineStrIdx]) || stacks[o[onlineStrIdx]] != 0)
            throw new InvalidOperationException("Missing BMW.Rheingold.OnlineMode gate in HandleZgwRepair.");

        int cfgCallIdx = -1;
        for (int i = onlineStrIdx + 1; i < Math.Min(onlineStrIdx + 4, o.Length); i++) {
            if (Calls(o[i], "ConfigSettings", "getConfigStringAsBoolean")) {
                cfgCallIdx = i;
                break;
            }
        }
        if (cfgCallIdx < 0 || cfgCallIdx + 1 >= o.Length ||
            (o[cfgCallIdx + 1].OpCode != OpCodes.Brtrue && o[cfgCallIdx + 1].OpCode != OpCodes.Brtrue_S))
            throw new InvalidOperationException("Unexpected OnlineMode branch in HandleZgwRepair.");

        bool hasOfflineMsg = o.Any(i => i.OpCode == OpCodes.Ldstr && String.Equals(i.Operand as string, "#ZgwRepairOfflineMode.Title", StringComparison.Ordinal));
        bool hasStartPlan = o.Any(i => Calls(i, "StartSpecialPlan"));
        if (!hasOfflineMsg || !hasStartPlan)
            throw new InvalidOperationException("Missing HandleZgwRepair offline/plan anchors.");

        ILProcessor il = m.Body.GetILProcessor();
        Instruction firstNew = il.Create(OpCodes.Ldc_I4_1);
        InsertBefore(m, o[onlineStrIdx], new[] { firstNew });
        RedirectBranches(delta, o[onlineStrIdx], firstNew);
        RemoveRange(delta, onlineStrIdx, cfgCallIdx + 1);
        ExpandBranches(m);
        FinalizeDelta(delta);
        return delta;
    }

    private static Delta PatchConnectionManagerBuildILevel(ModuleDefinition module, TypeDefinition helper, MethodDefinition m)
    {
        if (m.Parameters.Count != 0 || m.ReturnType.FullName != "System.String" || !m.HasBody)
            throw new InvalidOperationException("Unexpected ConnectionManager.GetBauIStufe signature.");

        ExpandBranches(m);
        Delta delta = new Delta(m);
        Instruction[] o = delta.Original;

        int keyStrIdx = -1;
        for (int i = 0; i < o.Length; i++) {
            if (o[i].OpCode == OpCodes.Ldstr && String.Equals(o[i].Operand as string, "BMW.Rheingold.Programming.BuildILevel", StringComparison.Ordinal)) {
                if (keyStrIdx >= 0) throw new InvalidOperationException("Multiple BuildILevel keys in GetBauIStufe.");
                keyStrIdx = i;
            }
        }
        if (keyStrIdx < 0)
            throw new InvalidOperationException("Missing BMW.Rheingold.Programming.BuildILevel anchor in GetBauIStufe.");

        int cfgCallIdx = -1;
        for (int i = keyStrIdx + 1; i < Math.Min(keyStrIdx + 4, o.Length); i++) {
            if (Calls(o[i], "ConfigSettings", "getConfigString")) {
                cfgCallIdx = i;
                break;
            }
        }
        if (cfgCallIdx < 0 || cfgCallIdx + 1 >= o.Length)
            throw new InvalidOperationException("Missing ConfigSettings.getConfigString anchor in GetBauIStufe.");

        VariableDefinition buildLocal = GetStoredLocal(m, o[cfgCallIdx + 1]);
        if (buildLocal == null || buildLocal.VariableType.FullName != "System.String")
            throw new InvalidOperationException("Unexpected BuildILevel local in GetBauIStufe.");

        MethodReference getVehicleRef = o.Where(i => Calls(i, "get_Vehicle")).Select(i => (MethodReference)i.Operand).FirstOrDefault();
        if (getVehicleRef == null)
            throw new InvalidOperationException("Missing get_Vehicle anchor in GetBauIStufe.");

        MethodReference hook = Hook(module, helper, "ResolveRescueBuildILevel");
        ILProcessor il = m.Body.GetILProcessor();
        InsertAfter(m, o[cfgCallIdx + 1], new[] {
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Callvirt, getVehicleRef),
            il.Create(OpCodes.Ldloc, buildLocal),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Stloc, buildLocal)
        });
        ExpandBranches(m);
        FinalizeDelta(delta);
        return delta;
    }

    private static bool IsNotImplementedStub(MethodDefinition m)
    {
        if (m == null || !m.HasBody) return false;
        Instruction[] active = m.Body.Instructions.Where(i => i.OpCode != OpCodes.Nop).ToArray();
        if (active.Length == 2 &&
            active[0].OpCode == OpCodes.Newobj &&
            active[0].Operand is MethodReference &&
            ((MethodReference)active[0].Operand).DeclaringType.FullName == "System.NotImplementedException" &&
            active[1].OpCode == OpCodes.Throw)
            return true;
        if (active.Length == 3 &&
            active[0].OpCode == OpCodes.Ldstr &&
            active[1].OpCode == OpCodes.Newobj &&
            active[1].Operand is MethodReference &&
            ((MethodReference)active[1].Operand).DeclaringType.FullName == "System.NotImplementedException" &&
            active[2].OpCode == OpCodes.Throw)
            return true;
        return false;
    }

    private static Delta PatchFastaNopMacAddress(MethodDefinition m)
    {
        if (m.Parameters.Count != 0 || m.ReturnType.FullName != "System.String")
            throw new InvalidOperationException("Unsupported Fasta2ServiceNop.get_MacAddressForRequests signature.");
        Delta d = new Delta(m) { FullReplacement = true };
        m.Body.Instructions.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        ILProcessor il = m.Body.GetILProcessor();
        il.Append(Instruction.Create(OpCodes.Ldstr, "000000000000"));
        il.Append(Instruction.Create(OpCodes.Ret));
        d.VerifyNativeProjection();
        return d;
    }

    private static Delta PatchFastaNopVoid(MethodDefinition m)
    {
        if (m.ReturnType.MetadataType != MetadataType.Void)
            throw new InvalidOperationException("Unsupported Fasta2ServiceNop void stub return type: " + m.Name);
        Delta d = new Delta(m) { FullReplacement = true };
        m.Body.Instructions.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        ILProcessor il = m.Body.GetILProcessor();
        il.Append(Instruction.Create(OpCodes.Ret));
        d.VerifyNativeProjection();
        return d;
    }

    private static FieldDefinition FindFieldInHierarchy(TypeDefinition type, string[] preferredNames, string typeSuffix)
    {
        for (TypeDefinition cur = type; cur != null; cur = cur.BaseType != null ? cur.BaseType.Resolve() : null) {
            FieldDefinition byName = null;
            for (int i = 0; i < preferredNames.Length && byName == null; i++) {
                byName = cur.Fields.FirstOrDefault(f => f.Name == preferredNames[i]);
            }
            if (byName != null) return byName;
            List<FieldDefinition> byType = cur.Fields.Where(f => f.FieldType.Name.EndsWith(typeSuffix, StringComparison.Ordinal)).ToList();
            if (byType.Count == 1) return byType[0];
        }
        return null;
    }

    private static void FinalizeDelta(Delta delta)
    {
        if (!delta.FullReplacement && delta.Removed.Count > 0)
            CheckNoExternalBranchesInto(delta, delta.Removed);
        delta.VerifyNativeProjection();
    }

    internal static string Fingerprint(MethodDefinition m)
    {
        if (!m.HasBody) return "no-body:" + m.Attributes + ":" + m.ImplAttributes;
        return Hash(Encoding.UTF8.GetBytes(FingerprintText(m)));
    }

    internal static string FingerprintText(MethodDefinition m)
    {
        if (!m.HasBody) return "no-body:" + m.Attributes + ":" + m.ImplAttributes;
        Instruction[] body = m.Body.Instructions.ToArray();
        Dictionary<Instruction, int> indices = body.Select((i, n) => new { i, n }).ToDictionary(x => x.i, x => x.n);
        Func<Instruction, string> target = i => i == null ? "end" : indices[i].ToString(CultureInfo.InvariantCulture);
        StringBuilder text = new StringBuilder(m.Attributes + ":" + m.ImplAttributes + ":" + m.Body.InitLocals);
        foreach (VariableDefinition v in m.Body.Variables) text.Append("\nlocal:").Append(v.VariableType.FullName);
        foreach (Instruction i in body) {
            string opName = Code(i.OpCode);
            string operand;
            VariableDefinition lv = GetLoadedLocal(m, i);
            VariableDefinition sv = lv == null ? GetStoredLocal(m, i) : null;
            if (lv != null && (i.OpCode == OpCodes.Ldloc || i.OpCode == OpCodes.Ldloc_S || i.OpCode == OpCodes.Ldloc_0 || i.OpCode == OpCodes.Ldloc_1 || i.OpCode == OpCodes.Ldloc_2 || i.OpCode == OpCodes.Ldloc_3)) {
                opName = "Ldloc";
                operand = "local:" + lv.Index;
            } else if (sv != null) {
                opName = "Stloc";
                operand = "local:" + sv.Index;
            } else {
                operand = i.Operand is Instruction ? target((Instruction)i.Operand) :
                    i.Operand is Instruction[] ? String.Join(",", ((Instruction[])i.Operand).Select(target)) :
                    i.Operand is VariableDefinition ? "local:" + ((VariableDefinition)i.Operand).Index :
                    i.Operand is ParameterDefinition ? "arg:" + ((ParameterDefinition)i.Operand).Index :
                    i.Operand is MemberReference ? ((MemberReference)i.Operand).FullName : Convert.ToString(i.Operand, CultureInfo.InvariantCulture);
            }
            text.Append('\n').Append(opName).Append(':').Append(operand);
        }
        foreach (ExceptionHandler h in m.Body.ExceptionHandlers)
            text.Append("\nEH:").Append(h.HandlerType).Append(':').Append(target(h.TryStart)).Append(':').Append(target(h.TryEnd)).Append(':')
                .Append(target(h.HandlerStart)).Append(':').Append(target(h.HandlerEnd)).Append(':').Append(target(h.FilterStart)).Append(':')
                .Append(h.CatchType == null ? "" : h.CatchType.FullName);
        return text.ToString();
    }

    private static int FixedCount(string behaviour)
    {
        if (behaviour == "Pop0" || behaviour == "Push0") return 0;
        if (behaviour == "PopAll") return -1;
        return behaviour.Split('_').Length;
    }

    private static string[] Resources(ModuleDefinition m)
    {
        return m.Resources.Select(r => r.Name + ":" + r.Attributes + ":" + r.ResourceType + ":" + (r is EmbeddedResource ? Hash(((EmbeddedResource)r).GetResourceData()) : r.ToString())).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    }

    private static int Main(string[] args)
    {
        try {
            if (args.Length != 5) throw new ArgumentException("Expected five staging arguments.");
            string output = Path.GetFullPath(args[1]).TrimEnd(Path.DirectorySeparatorChar);
            if (Path.GetFileName(output) != "dist" || !File.Exists(Path.Combine(Path.GetDirectoryName(output), @"src\ManualAuth.cs")))
                throw new InvalidOperationException("Output must be the source workspace's independent dist directory.");
            PatchExecutionReport report;
            int rc = PatchInstalledFiles(args, out report);
            if (rc == 0) {
                string evidence = Path.Combine(Path.GetDirectoryName(output), "evidence");
                Directory.CreateDirectory(evidence);
                File.WriteAllText(Path.Combine(evidence, "patch-verification.json"),
                    new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
            }
            return rc;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static int PatchInstalledFiles(string[] args)
    {
        PatchExecutionReport report;
        return PatchInstalledFiles(args, out report);
    }

    internal static int PatchInstalledFiles(string[] args, out PatchExecutionReport report)
    {
        report = new PatchExecutionReport();
        try {
            if (args.Length != 5) throw new ArgumentException("Usage: PatchTool <original-bin> <stage-directory> <support-dll> <dependency-bin> <session-source>");
            string input = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
            if (String.Equals(input.TrimEnd(Path.DirectorySeparatorChar), output.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Patch output must be separate from its original input.");

            DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(input);
            resolver.AddSearchDirectory(Path.GetFullPath(args[3]));
            resolver.AddSearchDirectory(Path.GetDirectoryName(args[2]));
            ReaderParameters reader = new ReaderParameters { AssemblyResolver = resolver, InMemory = true, ReadSymbols = false };

            string[] assemblyFiles = { "RheingoldVehicleCommunication.dll", "RheingoldProgramming.dll", "RheingoldSessionController.dll", "RheingoldFASTA.dll" };
            Dictionary<string, ModuleDefinition> modules = new Dictionary<string, ModuleDefinition>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Dictionary<string, string>> beforeFingerprints = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string[]> beforeResources = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string[]> beforeRefs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<Delta>> moduleDeltas = new Dictionary<string, List<Delta>>(StringComparer.OrdinalIgnoreCase);

            using (ModuleDefinition helperModule = ModuleDefinition.ReadModule(args[2], reader)) {
                TypeDefinition helper = Types(helperModule.Types).Single(t => t.FullName == EntryType);
                try {
                    foreach (string name in assemblyFiles) {
                        string candidate = name == "RheingoldSessionController.dll" ? Path.GetFullPath(args[4]) : Path.Combine(input, name);
                        string path = File.Exists(candidate) ? candidate : Path.Combine(Path.GetFullPath(args[3]), name);
                        if (!File.Exists(path)) continue;
                        ModuleDefinition mod = ModuleDefinition.ReadModule(path, reader);
                        if (mod.AssemblyReferences.Any(r => r.Name == "Bridge.IstaManualAuth")) {
                            mod.Dispose();
                            throw new InvalidDataException("An existing SFA adapter must be restored before patching.");
                        }
                        modules[name] = mod;
                        beforeFingerprints[name] = Types(mod.Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName, m => Fingerprint(m));
                        beforeResources[name] = Resources(mod);
                        beforeRefs[name] = mod.AssemblyReferences.Select(r => r.FullName).OrderBy(s => s, StringComparer.Ordinal).ToArray();
                        moduleDeltas[name] = new List<Delta>();
                    }

                    ApplyCapability(report, "SecureTokenAuto", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition gen = FindType(prog, "BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeTokenGenerator");
                        if (gen == null) return "NotPresent";
                        MethodDefinition retrieve = gen.Methods.FirstOrDefault(m => m.Name == "RetrieveSfaResponseFromServer" && m.Parameters.Count == 3 && m.HasBody);
                        MethodDefinition getEcu = gen.Methods.FirstOrDefault(m => m.Name == "GetSecureTokensForEcu" && m.Parameters.Count == 3 && m.HasBody);
                        MethodDefinition fetch = gen.Methods.FirstOrDefault(m => m.Name == "FetchCalculationOfSecureTokensOffline" && m.Parameters.Count == 3 && m.HasBody);
                        if (retrieve == null && getEcu == null && fetch == null) return "NotPresent";
                        if (retrieve == null || getEcu == null || fetch == null) throw new InvalidDataException("Incomplete SecureTokenAuto methods.");
                        var deltas = new[] {
                            PatchDirectSfaTransport(prog, helper, retrieve),
                            PatchGetSecureTokensForEcu(prog, helper, getEcu),
                            PatchFetch(prog, helper, fetch)
                        };
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "SecureTokenManual", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition mgr = FindType(prog, "BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManualManager");
                        TypeDefinition resMgr = FindType(prog, "BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManager");
                        if (mgr == null && resMgr == null) return "NotPresent";
                        if (mgr == null || resMgr == null) {
                            bool hasMgr = mgr != null && mgr.Methods.Any(m => m.HasBody && (m.Name == "SaveRequestToFile" || m.Name == "StartFullManualProcedure" || m.Name == "ImportTokenResponseJson"));
                            bool hasRes = resMgr != null && resMgr.Methods.Any(m => m.Name == "ImportTokenResponse" && m.Parameters.Count == 0 && m.HasBody);
                            if (!hasMgr && !hasRes) return "NotPresent";
                            throw new InvalidDataException("Incomplete SecureTokenManual types.");
                        }
                        MethodDefinition[] saves = mgr.Methods.Where(m => m.Name == "SaveRequestToFile" && m.HasBody &&
                            m.Body.Instructions.Any(i => Calls(i, "ShowWindow")) &&
                            m.Body.Instructions.Any(i => Calls(i, "Copy") && ((MethodReference)i.Operand).DeclaringType.FullName == "System.IO.File")).ToArray();
                        MethodDefinition manualProc = mgr.Methods.FirstOrDefault(m => m.Name == "StartFullManualProcedure" && m.HasBody);
                        MethodDefinition import = mgr.Methods.FirstOrDefault(m => m.Name == "ImportTokenResponseJson" && m.Parameters.Count == 2 && m.HasBody);
                        MethodDefinition tokenResult = resMgr.Methods.FirstOrDefault(m => m.Name == "ImportTokenResponse" && m.Parameters.Count == 0 && m.HasBody);
                        if (saves.Length == 0 && manualProc == null && import == null && tokenResult == null) return "NotPresent";
                        if (saves.Length == 0 || manualProc == null || import == null || tokenResult == null)
                            throw new InvalidDataException("Incomplete SecureTokenManual methods.");
                        List<Delta> deltas = new List<Delta>();
                        foreach (MethodDefinition s in saves) deltas.Add(PatchSave(prog, helper, s));
                        deltas.Add(PatchManualProcedure(prog, helper, manualProc));
                        deltas.Add(PatchImport(prog, helper, import));
                        deltas.Add(PatchTokenResult(prog, helper, tokenResult));
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "SfaPackage", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition sfa = FindType(prog, "BMW.Rheingold.Programming.Common.SfaService");
                        TypeDefinition plan = FindType(prog, "BMW.Rheingold.Programming.ProgrammingEngine.States.RetrieveTargetSFADataState");
                        if (sfa == null && plan == null) return "NotPresent";
                        if (sfa == null || plan == null) {
                            bool hasSfa = sfa != null && sfa.Methods.Any(m => m.Name == "TryRetrieveSecureTokensFromServer" && m.HasBody);
                            bool hasPlan = plan != null && plan.Methods.Any(m => m.Name == "Handle" && m.Parameters.Count == 1 && m.HasBody);
                            if (!hasSfa && !hasPlan) return "NotPresent";
                            throw new InvalidDataException("Incomplete SfaPackage types.");
                        }
                        MethodDefinition retrieve = sfa.Methods.FirstOrDefault(m => m.Name == "TryRetrieveSecureTokensFromServer" && m.HasBody);
                        MethodDefinition handle = plan.Methods.FirstOrDefault(m => m.Name == "Handle" && m.Parameters.Count == 1 && m.HasBody);
                        if (retrieve == null && handle == null) return "NotPresent";
                        if (retrieve == null || handle == null) throw new InvalidDataException("Incomplete SfaPackage methods.");
                        List<Delta> deltas = new List<Delta> {
                            PatchSfaTransport(prog, helper, retrieve),
                            PatchSfaPlanning(prog, helper, handle)
                        };
                        MethodDefinition online = sfa.Methods.FirstOrDefault(m => m.Name == "IsSecureFeatureActivationServerOnline" && m.HasBody);
                        if (online != null) deltas.Add(PatchSfaOnlineCheck(prog, online));
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "ProgrammingProtection", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition svc = FindType(prog, "BMW.Rheingold.Programming.Common.SecureEcuModeService");
                        if (svc == null) return "NotPresent";
                        MethodDefinition gen = svc.Methods.FirstOrDefault(m => m.Name == "GenerateProgrammingProtectionTokenRequestFile" && m.Parameters.Count == 2 && m.HasBody);
                        MethodDefinition imp = svc.Methods.FirstOrDefault(m => m.Name == "ImportProgrammingProtectionTokens" && m.Parameters.Count == 1 && m.HasBody);
                        MethodDefinition post = svc.Methods.FirstOrDefault(m => m.Name == "PostEcuProgrammingProtectionTokenRequest" && m.HasBody);
                        if (gen == null && imp == null && post == null) return "NotPresent";
                        if (gen == null || imp == null || post == null) throw new InvalidDataException("Incomplete ProgrammingProtection methods.");
                        var deltas = new[] {
                            PatchProtectionScope(prog, helper, gen, true),
                            PatchProtectionScope(prog, helper, imp, false),
                            PatchProtectionTransport(prog, helper, post)
                        };
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "Sec4DiagDiagnostic", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition vc, sc;
                        modules.TryGetValue("RheingoldVehicleCommunication.dll", out vc);
                        modules.TryGetValue("RheingoldSessionController.dll", out sc);
                        TypeDefinition ecu = vc != null ? FindType(vc, "BMW.Rheingold.VehicleCommunication.ECUKom") : null;
                        TypeDefinition logic = sc != null ? FindType(sc, "BMW.Rheingold.RheingoldSessionController.Logic") : null;
                        if (ecu == null && logic == null) return "NotPresent";
                        if (ecu == null || logic == null) {
                            bool hasEcuSec4 = ecu != null && ecu.Methods.Any(m => m.HasBody &&
                                (m.Name == "RequestCaAndSubCACertificates" || m.Name == "RequestCertificate" || m.Name == "HandleS29Authentication" ||
                                 (m.Name == "CheckAuthentificationState" && m.Parameters.Count == 1 &&
                                  m.Body.Instructions.Any(i => Calls(i, "get_Sec4DiagHandler") ||
                                      (i.Operand is string && ((string)i.Operand).IndexOf("SEC4DIAG", StringComparison.OrdinalIgnoreCase) >= 0)))));
                            bool hasLogicSec4 = logic != null &&
                                logic.Methods.Any(m => m.Name == "HandleVCI" && m.Parameters.Count == 3 && m.HasBody) &&
                                logic.Methods.Any(m => m.Name == "HandleVCIDevice" && m.HasBody && m.Body.Instructions.Any(i => Calls(i, "InitVCI")));
                            if (!hasEcuSec4 && !hasLogicSec4) return "NotPresent";
                            throw new InvalidDataException("Incomplete Sec4DiagDiagnostic types.");
                        }
                        MethodDefinition ca = ecu.Methods.FirstOrDefault(m => m.Name == "RequestCaAndSubCACertificates" && m.HasBody);
                        MethodDefinition s29 = ecu.Methods.FirstOrDefault(m => m.Name == "RequestCertificate" && m.HasBody);
                        MethodDefinition handleS29 = ecu.Methods.FirstOrDefault(m => m.Name == "HandleS29Authentication" && m.HasBody);
                        MethodDefinition initVci = ecu.Methods.FirstOrDefault(m => m.Name == "InitVCI" && m.Parameters.Count == 3 && m.HasBody);
                        MethodDefinition checkAuth = ecu.Methods.FirstOrDefault(m => m.Name == "CheckAuthentificationState" && m.Parameters.Count == 1 && m.HasBody);
                        MethodDefinition handleVci = logic.Methods.FirstOrDefault(m => m.Name == "HandleVCI" && m.Parameters.Count == 3 && m.HasBody);
                        if (ca == null && s29 == null && handleS29 == null) {
                            bool hasSec4Proof = checkAuth != null && checkAuth.Body.Instructions.Any(i =>
                                Calls(i, "get_Sec4DiagHandler") ||
                                (i.Operand is string && ((string)i.Operand).IndexOf("SEC4DIAG", StringComparison.OrdinalIgnoreCase) >= 0));
                            if (hasSec4Proof)
                                throw new InvalidDataException("Incomplete Sec4DiagDiagnostic methods: CheckAuthentificationState references Sec4Diag without certificate request methods.");
                            return "NotPresent";
                        }
                        if (ca == null || s29 == null || handleS29 == null || initVci == null || checkAuth == null || handleVci == null)
                            throw new InvalidDataException("Incomplete Sec4DiagDiagnostic methods.");
                        var vcDeltas = new[] {
                            PatchSec4Diag(vc, helper, ca),
                            PatchSec4Diag(vc, helper, s29),
                            PatchHandleS29OfflineGuard(handleS29),
                            PatchSec4DiagAttempt(vc, helper, initVci),
                            PatchSec4DiagProof(vc, helper, checkAuth)
                        };
                        var scDelta = PatchSec4DiagOuter(sc, helper, handleVci);
                        moduleDeltas["RheingoldVehicleCommunication.dll"].AddRange(vcDeltas);
                        moduleDeltas["RheingoldSessionController.dll"].Add(scDelta);
                        foreach (Delta d in vcDeltas) methods.Add("RheingoldVehicleCommunication.dll::" + d.Method.FullName);
                        methods.Add("RheingoldSessionController.dll::" + scDelta.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "Sec4DiagPsdzAos", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition conn = FindType(prog, "BMW.Rheingold.Programming.ConnectionManager");
                        if (conn == null) return "NotPresent";
                        MethodDefinition reg = conn.Methods.FirstOrDefault(m => m.Name == "RegisterCallbackAndPassCertificatesToPsdz" && m.HasBody);
                        if (reg == null) return "NotPresent";
                        if (!reg.Body.Instructions.Any(i => Calls(i, "BuildRequestModelForPSdZInAos"))) {
                            if (reg.Body.Instructions.Any(i => Calls(i, "SendDataToBackend")))
                                throw new InvalidDataException("Missing BuildRequestModelForPSdZInAos anchor while SendDataToBackend is present.");
                            return "NotPresent";
                        }
                        Delta d = PatchPsdzAosSec4Diag(prog, helper, reg);
                        moduleDeltas["RheingoldProgramming.dll"].Add(d);
                        methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "SecureCoding", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition logic = FindType(prog, "BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic");
                        if (logic == null) return "NotPresent";
                        MethodDefinition calc = logic.Methods.FirstOrDefault(m => m.Name == "CalculateAndSignNcd" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.String" && m.HasBody);
                        if (calc == null) {
                            if (logic.Methods.Any(m => m.Name == "CalculateAndSignNcd" && m.HasBody))
                                throw new InvalidOperationException("Unsupported SecureCodingLogic.CalculateAndSignNcd signature.");
                            return "NotPresent";
                        }
                        TypeDefinition stateType = FindType(prog, "BMW.Rheingold.Programming.ProgrammingEngine.States.CalculateNCDState");
                        MethodDefinition stateHandle = stateType == null ? null : stateType.Methods.FirstOrDefault(m => m.Name == "Handle" && m.Parameters.Count == 1 && m.HasBody);
                        TypeDefinition actionType = FindType(prog, "BMW.Rheingold.Programming.Controller.SecureCoding.Actions.RequestOnlineNcdCalculationAction");
                        MethodDefinition actionMethod = actionType == null ? null : actionType.Methods.FirstOrDefault(m => m.Name == "RequestOnlineNcdCalculationAndDisplayResult" && m.Parameters.Count == 0 && m.HasBody);
                        if (stateHandle == null || actionMethod == null)
                            throw new InvalidOperationException("SecureCoding callers missing.");
                        List<Delta> deltas = PatchSecureCoding(prog, helper, calc, stateHandle, actionMethod);
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "EcuValidation", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition evs = FindType(prog, "BMW.Rheingold.Programming.Common.ECUValidationService");
                        if (evs == null) return "NotPresent";
                        MethodDefinition checkServer = evs.Methods.FirstOrDefault(m => m.Name == "CheckECUValidationServer" && m.Parameters.Count == 0 && m.HasBody);
                        MethodDefinition retrieve = evs.Methods.FirstOrDefault(m => m.Name == "RetrieveCertificatesFromServer" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.String" && m.HasBody);
                        if (checkServer == null && retrieve == null) {
                            if (evs.Methods.Any(m => m.HasBody && (m.Name == "CheckECUValidationServer" || m.Name == "RetrieveCertificatesFromServer")))
                                throw new InvalidOperationException("Unsupported ECUValidationService method signatures.");
                            return "NotPresent";
                        }
                        if (checkServer == null || retrieve == null)
                            throw new InvalidOperationException("ECUValidationService methods incomplete.");
                        TypeDefinition progSvc = FindType(prog, "BMW.Rheingold.Programming.ProgrammingService");
                        MethodDefinition ipb = progSvc == null ? null : progSvc.Methods.FirstOrDefault(m => m.Name == "ExecuteIPBEcuValidation" && m.HasBody);
                        List<Delta> deltas = PatchEcuValidation(prog, helper, checkServer, retrieve, ipb);
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "FscImport", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition fscSvc = FindType(prog, "BMW.Rheingold.Programming.Common.FscImportService");
                        TypeDefinition fscMgr = FindType(prog, "BMW.Rheingold.Programming.Controller.FscImportManager");
                        if (fscSvc == null && fscMgr == null) return "NotPresent";
                        if (fscSvc == null || fscMgr == null) {
                            bool hasSvc = fscSvc != null && fscSvc.Methods.Any(m => m.HasBody && (m.Name == "DownloadRepFsc" || m.Name == "DownloadNewFsc"));
                            bool hasMgr = fscMgr != null && fscMgr.Methods.Any(m => m.HasBody && m.Name == "CheckFscImportState");
                            if (!hasSvc && !hasMgr) return "NotPresent";
                            throw new InvalidOperationException("Incomplete FscImport types.");
                        }
                        MethodDefinition dlRep = fscSvc.Methods.FirstOrDefault(m => m.Name == "DownloadRepFsc" && m.Parameters.Count == 0 && m.HasBody);
                        MethodDefinition dlNew = fscSvc.Methods.FirstOrDefault(m => m.Name == "DownloadNewFsc" && m.Parameters.Count == 0 && m.HasBody);
                        if (dlRep == null && dlNew == null) {
                            if (fscSvc.Methods.Any(m => m.HasBody && (m.Name == "DownloadRepFsc" || m.Name == "DownloadNewFsc")))
                                throw new InvalidOperationException("Unsupported FscImportService method signatures.");
                            return "NotPresent";
                        }
                        MethodDefinition checkState = fscMgr.Methods.FirstOrDefault(m => m.Name == "CheckFscImportState" && m.Parameters.Count == 0 && m.HasBody);
                        MethodDefinition startMgr = fscMgr.Methods.FirstOrDefault(m => m.Name == "Start" && m.Parameters.Count == 3 && m.HasBody);
                        if (dlRep == null || dlNew == null || checkState == null || startMgr == null)
                            throw new InvalidOperationException("FscImport methods incomplete.");
                        MethodDefinition getByAppNo = fscSvc.Methods.FirstOrDefault(m => m.Name == "GetFscCodeByAppNoFromAll" && m.HasBody);
                        MethodDefinition refreshRef = fscSvc.Methods.FirstOrDefault(m => m.Name == "RefreshRefurbishFscCodesInCache" && m.HasBody);
                        TypeDefinition retActualState = FindType(prog, "BMW.Rheingold.Programming.ProgrammingEngine.States.RetrieveActualSwtEnablingCodesState");
                        MethodDefinition retActualHandle = retActualState == null ? null : retActualState.Methods.FirstOrDefault(m => m.Name == "Handle" && m.HasBody);
                        TypeDefinition activateHu = FindType(prog, "BMW.Rheingold.Programming.Controller.ActivateHeadUnitManager");
                        MethodDefinition huShowAfterStart = activateHu == null ? null : activateHu.Methods.FirstOrDefault(m => m.Name == "ShowPageAfterStart" && m.Parameters.Count == 0 && m.HasBody);
                        if (huShowAfterStart == null && activateHu != null && activateHu.Methods.Any(m => m.Name == "ShowPageAfterStart" && m.HasBody))
                            throw new InvalidOperationException("Unsupported ActivateHeadUnitManager.ShowPageAfterStart signature.");
                        MethodDefinition huRefreshRef = activateHu == null ? null : activateHu.Methods.FirstOrDefault(m => m.Name == "RefreshRefurbishFscCache" && m.Parameters.Count == 2 && m.HasBody);
                        if (huRefreshRef == null && activateHu != null && activateHu.Methods.Any(m => m.Name == "RefreshRefurbishFscCache" && m.HasBody))
                            throw new InvalidOperationException("Unsupported ActivateHeadUnitManager.RefreshRefurbishFscCache signature.");
                        List<Delta> deltas = PatchFscImport(prog, helper, dlRep, dlNew, checkState, startMgr, getByAppNo, refreshRef, retActualHandle, huShowAfterStart, huRefreshRef);
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "KdsOffline", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition kdsUi = FindType(prog, "BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction");
                        if (kdsUi == null) return "NotPresent";
                        MethodDefinition legacy = kdsUi.Methods.FirstOrDefault(m => m.Name == "ShowWindowAndRunKdsOffline" && m.HasBody);
                        MethodDefinition modern = kdsUi.Methods.FirstOrDefault(m => m.Name == "ShowWindowAndRunNewAndImprovedKdsOffline" && m.HasBody);
                        if (legacy == null && modern == null) return "NotPresent";
                        List<Delta> deltas = PatchKdsOffline(prog, helper, legacy, modern);
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "HddNavFsc", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition hdd = FindType(prog, "BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler");
                        if (hdd == null) return "NotPresent";
                        MethodDefinition dlFsc = hdd.Methods.FirstOrDefault(m => m.Name == "DownloadFsc" && m.HasBody);
                        MethodDefinition getMaps = hdd.Methods.FirstOrDefault(m => m.Name == "GetNavigationMapsForExistingFSCs" && m.HasBody);
                        MethodDefinition getFscs = hdd.Methods.FirstOrDefault(m => m.Name == "GetNavigationFCSs" && m.HasBody);
                        if (dlFsc == null && getMaps == null && getFscs == null) return "NotPresent";
                        if (dlFsc == null || getMaps == null || getFscs == null)
                            throw new InvalidOperationException("HddFscHandler methods incomplete.");
                        List<Delta> deltas = PatchHddNavFsc(prog, helper, dlFsc, getMaps, getFscs);
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "VehicleOrderOffline", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition voMgr = FindType(prog, "BMW.Rheingold.Programming.Controller.VehicleOrderImportManager");
                        if (voMgr == null) return "NotPresent";
                        MethodDefinition downloadVo = voMgr.Methods.FirstOrDefault(m => m.Name == "DownloadVo" && m.Parameters.Count == 0 && m.ReturnType.MetadataType == MetadataType.Boolean && m.HasBody);
                        if (downloadVo == null) {
                            if (voMgr.Methods.Any(m => m.Name == "DownloadVo" && m.HasBody))
                                throw new InvalidOperationException("Unsupported VehicleOrderImportManager.DownloadVo signature.");
                            return "NotPresent";
                        }
                        Delta d = PatchVehicleOrderDownload(prog, helper, downloadVo);
                        moduleDeltas["RheingoldProgramming.dll"].Add(d);
                        methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "ZgwOfflineRescue", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition prog;
                        if (!modules.TryGetValue("RheingoldProgramming.dll", out prog)) return "NotPresent";
                        TypeDefinition zgwSvc = FindType(prog, "BMW.Rheingold.Programming.Common.ZgwRepairService");
                        TypeDefinition errHandler = FindType(prog, "BMW.Rheingold.Programming.Controller.ProgrammingErrorHandler");
                        MethodDefinition getSvk = zgwSvc == null ? null : zgwSvc.Methods.FirstOrDefault(m => m.Name == "GetSvkFromWebservice" && m.Parameters.Count == 1 && m.HasBody);
                        MethodDefinition getEcuList = zgwSvc == null ? null : zgwSvc.Methods.FirstOrDefault(m => m.Name == "GetEcuListFromWebService" && m.Parameters.Count == 1 && m.HasBody);
                        MethodDefinition handleZgw = errHandler == null ? null : errHandler.Methods.FirstOrDefault(m => m.Name == "HandleZgwRepair" && m.Parameters.Count == 0 && m.HasBody);
                        if (getSvk == null && getEcuList == null && handleZgw == null) {
                            bool anyDrifted = (zgwSvc != null && zgwSvc.Methods.Any(m => m.HasBody && (m.Name == "GetSvkFromWebservice" || m.Name == "GetEcuListFromWebService"))) ||
                                              (errHandler != null && errHandler.Methods.Any(m => m.HasBody && m.Name == "HandleZgwRepair"));
                            if (anyDrifted)
                                throw new InvalidOperationException("Unsupported ZgwOfflineRescue method signatures.");
                            return "NotPresent";
                        }
                        if (getSvk == null || getEcuList == null || handleZgw == null)
                            throw new InvalidOperationException("ZgwOfflineRescue methods incomplete.");
                        List<Delta> deltas = new List<Delta> {
                            PatchZgwRepairSsl2Fetch(prog, helper, getSvk),
                            PatchZgwRepairSsl2Fetch(prog, helper, getEcuList),
                            PatchZgwOfflineModeGate(handleZgw)
                        };
                        TypeDefinition connMgr = FindType(prog, "BMW.Rheingold.Programming.ConnectionManager");
                        MethodDefinition getBau = connMgr == null ? null : connMgr.Methods.FirstOrDefault(m => m.Name == "GetBauIStufe" && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.String" && m.HasBody);
                        if (getBau == null && connMgr != null && connMgr.Methods.Any(m => m.Name == "GetBauIStufe" && m.HasBody))
                            throw new InvalidOperationException("Unsupported ConnectionManager.GetBauIStufe signature.");
                        if (getBau != null && getBau.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && String.Equals(i.Operand as string, "BMW.Rheingold.Programming.BuildILevel", StringComparison.Ordinal))) {
                            deltas.Add(PatchConnectionManagerBuildILevel(prog, helper, getBau));
                        }
                        moduleDeltas["RheingoldProgramming.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldProgramming.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    ApplyCapability(report, "FastaOfflineGuard", modules, moduleDeltas, delegate(List<string> methods) {
                        ModuleDefinition fasta;
                        if (!modules.TryGetValue("RheingoldFASTA.dll", out fasta)) return "NotPresent";
                        TypeDefinition nop = FindType(fasta, "BMW.Rheingold.FASTA.Fasta2ServiceNop");
                        if (nop == null) return "NotPresent";
                        List<Delta> deltas = new List<Delta>();
                        foreach (MethodDefinition m in nop.Methods) {
                            if (!IsNotImplementedStub(m)) continue;
                            if (m.Name == "get_MacAddressForRequests") {
                                deltas.Add(PatchFastaNopMacAddress(m));
                            } else if (m.Name == "UpdateProtocolTypeItemToPerformed") {
                                if (m.Parameters.Count != 1)
                                    throw new InvalidOperationException("Unsupported Fasta2ServiceNop.UpdateProtocolTypeItemToPerformed signature.");
                                deltas.Add(PatchFastaNopVoid(m));
                            } else if (m.Name == "ProtocolOnlinePatch") {
                                deltas.Add(PatchFastaNopVoid(m));
                            }
                        }
                        if (deltas.Count == 0) return "NotPresent";
                        moduleDeltas["RheingoldFASTA.dll"].AddRange(deltas);
                        foreach (Delta d in deltas) methods.Add("RheingoldFASTA.dll::" + d.Method.FullName);
                        return "Applied";
                    });

                    if (report.modules.Any(m => m.status == "Unsupported")) {
                        string failed = String.Join("; ", report.modules.Where(m => m.status == "Unsupported").Select(m => m.id + ": " + m.reason).ToArray());
                        report.ok = false; report.error = "Unsupported ISTA integration structure: " + failed;
                        Console.Error.WriteLine(report.error);
                        return 1;
                    }
                    if (!report.modules.Any(m => m.status == "Applied")) {
                        report.ok = false; report.error = "No compatible SFA integration modules were found.";
                        Console.Error.WriteLine(report.error);
                        return 1;
                    }

                    Directory.CreateDirectory(output);
                    foreach (KeyValuePair<string, ModuleDefinition> entry in modules) {
                        string name = entry.Key;
                        ModuleDefinition mod = entry.Value;
                        List<Delta> changes = moduleDeltas[name];
                        if (changes.Count == 0) continue;

                        string staged = Path.Combine(output, name);
                        mod.Write(staged, new WriterParameters { WriteSymbols = false });
                        using (ModuleDefinition written = ModuleDefinition.ReadModule(staged, reader)) {
                            Dictionary<string, MethodDefinition> methods = Types(written.Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
                            Dictionary<string, string> before = beforeFingerprints[name];
                            if (methods.Count != before.Count) throw new InvalidDataException("Method inventory changed in " + name);
                            foreach (KeyValuePair<string, string> original in before) {
                                Delta changed = changes.SingleOrDefault(d => d.Method.FullName == original.Key);
                                string actualFp = Fingerprint(methods[original.Key]);
                                string expectedFp = changed == null ? original.Value : changed.PatchedHash;
                                if (actualFp != expectedFp) {
                                    string actualText = FingerprintText(methods[original.Key]);
                                    string expText = changed == null ? "" : changed.PatchedText;
                                    string[] al = actualText.Split('\n'), el = expText.Split('\n');
                                    string diff = "";
                                    for (int li = 0; li < Math.Max(al.Length, el.Length); li++) {
                                        string a1 = li < al.Length ? al[li] : "<EOF>";
                                        string e1 = li < el.Length ? el[li] : "<EOF>";
                                        if (a1 != e1) { diff = "line " + li + " exp=[" + e1 + "] act=[" + a1 + "]"; break; }
                                    }
                                    throw new InvalidDataException("Serialized IL differs: " + original.Key + " " + diff);
                                }
                                if (changed != null) VerifyStack(methods[original.Key]);
                            }
                            if (!beforeResources[name].SequenceEqual(Resources(written)) || written.Assembly.Name.FullName != mod.Assembly.Name.FullName ||
                                !beforeRefs[name].SequenceEqual(written.AssemblyReferences.Where(r => r.Name != "Bridge.IstaManualAuth").Select(r => r.FullName).OrderBy(s => s, StringComparer.Ordinal)))
                                throw new InvalidDataException("Assembly resources/identity/native references changed in " + name);
                        }
                        report.patchedAssemblies.Add(name);
                        foreach (Delta d in changes) {
                            report.modifiedMethods.Add(new {
                                assembly = name,
                                method = d.Method.FullName,
                                originalBodyFingerprint = beforeFingerprints[name][d.Method.FullName],
                                originalInstructions = d.Original.Length,
                                retainedNativeInstructions = d.FullReplacement ? 0 : d.Original.Length - d.Removed.Count,
                                removedProducerInstructions = d.FullReplacement ? d.Original.Length : d.Removed.Count,
                                originalLocals = d.Locals.Length,
                                originalExceptionHandlers = d.Handlers.Length,
                                finallyAdded = d.ReturnLocal != null,
                                verifiedStackMaximum = d.MaxStack,
                                patchedBodyFingerprint = d.PatchedHash
                            });
                        }
                        Console.WriteLine(name + ": unchanged native methods=" + (beforeFingerprints[name].Count - changes.Count) +
                            ", verified modified methods=" + changes.Count + ", original resources/identity/references preserved");
                    }
                    report.ok = true;
                    return 0;
                }
                finally {
                    foreach (ModuleDefinition m in modules.Values) m.Dispose();
                }
            }
        }
        catch (Exception error) {
            report.ok = false;
            report.error = error.Message;
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void ApplyCapability(PatchExecutionReport report, string id,
        Dictionary<string, ModuleDefinition> modules, Dictionary<string, List<Delta>> moduleDeltas,
        Func<List<string>, string> apply)
    {
        ModulePatchSummary summary = new ModulePatchSummary { id = id };
        try {
            summary.status = apply(summary.methods);
        }
        catch (Exception ex) {
            summary.status = "Unsupported";
            summary.reason = ex.Message;
        }
        report.modules.Add(summary);
    }
}
