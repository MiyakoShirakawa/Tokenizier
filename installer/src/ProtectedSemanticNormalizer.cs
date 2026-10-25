using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace Bridge.SfaPatch
{
    // This representation is consumed only by the static reader verifier, never written as an assembly.
    internal static class ProtectedSemanticNormalizer
    {
        private static bool Same(IMethod method,MethodDef target)
        {
            if(method==null || target==null) return false;
            if(Object.ReferenceEquals(method,target)) return true;
            IAssembly assembly=method.DeclaringType.DefinitionAssembly;
            return assembly!=null && target.Module.Assembly!=null && assembly.FullName==target.Module.Assembly.FullName && method.FullName==target.FullName;
        }
        private static void Fail(string reason) {throw new InvalidDataException("Protected reader normalization rejected: "+reason);}
        private static HashSet<Instruction> Entries(MethodDef method)
        {
            var result=new HashSet<Instruction>();
            foreach(var instruction in method.Body.Instructions) {
                var single=instruction.Operand as Instruction;if(single!=null) result.Add(single);
                var many=instruction.Operand as IList<Instruction>;if(many!=null)foreach(var target in many) result.Add(target);
            }
            foreach(var handler in method.Body.ExceptionHandlers) foreach(var boundary in new[]{handler.TryStart,handler.TryEnd,handler.HandlerStart,handler.HandlerEnd,handler.FilterStart}) if(boundary!=null) result.Add(boundary);
            return result;
        }
        private static bool Unary(Code code)
        {
            return code==Code.Not || code==Code.Neg || code.ToString().StartsWith("Conv_",StringComparison.Ordinal);
        }
        private static bool Binary(Code code)
        {
            return code==Code.Add || code==Code.Sub || code==Code.Mul || code==Code.Xor || code==Code.And || code==Code.Or || code==Code.Shl || code==Code.Shr || code==Code.Shr_Un || code==Code.Div || code==Code.Div_Un || code==Code.Rem || code==Code.Rem_Un;
        }
        private static bool PureEffect(Instruction instruction,out int pops,out int pushes)
        {
            Code code=instruction.OpCode.Code;pops=0;pushes=0;
            if(code==Code.Nop)return true;
            if(code==Code.Ldc_I4 || code==Code.Ldc_I8 || code==Code.Ldsfld) {pushes=1;return true;}
            if(code==Code.Ldfld || Unary(code)) {pops=1;pushes=1;return true;}
            if(Binary(code)) {pops=2;pushes=1;return true;}
            return false;
        }
        private static int Previous(IList<Instruction> instructions,int position)
        {
            for(int index=position-1;index>=0;index--)if(instructions[index].OpCode!=OpCodes.Nop)return index;
            return -1;
        }
        private static void VerifyInvoker(ModuleDefMD module,FieldDef field,IMethod reference)
        {
            IAssembly assembly=reference.DeclaringType.DefinitionAssembly;
            if(assembly==null || module.Assembly==null || assembly.FullName!=module.Assembly.FullName)Fail("proxy forwarding resolves outside its input assembly");
            MethodDef definition=reference as MethodDef;
            if(definition==null)definition=module.GetTypes().SelectMany(t=>t.Methods).SingleOrDefault(m=>m.FullName==reference.FullName);
            if(definition==null || definition.Module!=module || !definition.HasBody)Fail("missing proxy forwarding body");
            definition.Body.SimplifyMacros(definition.Parameters);definition.Body.SimplifyBranches();
            var body=new List<Instruction>();var visited=new HashSet<Instruction>();var all=definition.Body.Instructions;
            int cursor=0;
            while(cursor<all.Count) {
                Instruction instruction=all[cursor];if(!visited.Add(instruction))Fail("proxy forwarding cycle");
                if(instruction.OpCode==OpCodes.Br) {cursor=all.IndexOf(instruction.Operand as Instruction);if(cursor<0)Fail("proxy branch target");continue;}
                if(instruction.OpCode!=OpCodes.Nop)body.Add(instruction);
                if(instruction.OpCode==OpCodes.Ret)break;
                cursor++;
            }
            int arguments=reference.MethodSig.Params.Count;
            if(definition.Body.ExceptionHandlers.Count!=0 || body.Count!=arguments+2)Fail("proxy forwarding contains extra operations: "+definition.FullName+" / "+String.Join(",",body.Select(i=>i.OpCode.Name)));
            for(int index=0;index<arguments;index++) {
                var argument=body[index].Operand as Parameter;
                if(body[index].OpCode!=OpCodes.Ldarg || argument==null || argument.Index!=(index==0?arguments-1:index-1))Fail("proxy forwarding changes argument order");
            }
            var invoke=body[arguments].Operand as IMethod;
            if(body[arguments].OpCode!=OpCodes.Callvirt || invoke==null || invoke.Name!="Invoke" || invoke.DeclaringType.FullName!=field.FieldSig.Type.FullName || invoke.MethodSig==null || !invoke.MethodSig.HasThis || invoke.MethodSig.Params.Count!=arguments-1 || invoke.MethodSig.RetType.FullName!=reference.MethodSig.RetType.FullName || body[arguments+1].OpCode!=OpCodes.Ret)Fail("proxy forwarding is not delegate Invoke");
            IAssembly invokeAssembly=invoke.DeclaringType.DefinitionAssembly;
            if(invokeAssembly==null || invokeAssembly.FullName!=module.Assembly.FullName)Fail("delegate Invoke resolves outside its input assembly");
            for(int index=0;index<arguments-1;index++)if(invoke.MethodSig.Params[index].FullName!=reference.MethodSig.Params[index].FullName)Fail("proxy forwarding changes parameter types");
        }
        private static void PruneUnreachable(MethodDef method)
        {
            var instructions=method.Body.Instructions;var reachable=new HashSet<Instruction>();var pending=new Queue<Instruction>();pending.Enqueue(instructions[0]);
            foreach(var handler in method.Body.ExceptionHandlers) {if(handler.HandlerStart!=null)pending.Enqueue(handler.HandlerStart);if(handler.FilterStart!=null)pending.Enqueue(handler.FilterStart);}
            while(pending.Count>0) {
                Instruction instruction=pending.Dequeue();if(!reachable.Add(instruction))continue;
                Instruction target=instruction.Operand as Instruction;if(target!=null)pending.Enqueue(target);
                var targets=instruction.Operand as IList<Instruction>;if(targets!=null)foreach(var item in targets)pending.Enqueue(item);
                int index=instructions.IndexOf(instruction);
                if(instruction.OpCode.FlowControl!=FlowControl.Branch && instruction.OpCode.FlowControl!=FlowControl.Return && instruction.OpCode.FlowControl!=FlowControl.Throw && index+1<instructions.Count)pending.Enqueue(instructions[index+1]);
            }
            foreach(var instruction in instructions)if(!reachable.Contains(instruction)) {instruction.OpCode=OpCodes.Nop;instruction.Operand=null;}
        }
        private static object Constant(IList<Instruction> instructions,int first,int last,ProtectedResources resources)
        {
            var stack=new List<object>();
            Func<object> pop=delegate {if(stack.Count==0) {Fail("constant stack underflow");return null;}object value=stack[stack.Count-1];stack.RemoveAt(stack.Count-1);return value;};
            for(int index=first;index<last;index++) {
                var instruction=instructions[index];Code code=instruction.OpCode.Code;
                if(code==Code.Nop)continue;
                if(code==Code.Ldc_I4 || code==Code.Ldc_I8)stack.Add(instruction.Operand);
                else if(code==Code.Ldsfld)stack.Add(instruction.Operand as IField);
                else if(code==Code.Ldfld) {
                    IField root=pop() as IField;int? value=resources.IntegerValue(root,instruction.Operand as IField);
                    if(!value.HasValue)Fail("unproven constant field");stack.Add(value.Value);
                }
                else if(Unary(code)) {object value=pop();stack.Add(code==Code.Neg || code==Code.Not?ProtectedCilEvaluator.Unary(code,value):ProtectedCilEvaluator.ConvertValue(code,value,8));}
                else if(Binary(code)) {object right=pop(),left=pop();stack.Add(ProtectedCilEvaluator.Binary(code,left,right));}
                else Fail("non-pure string index");
            }
            if(stack.Count!=1 || !(stack[0] is int))Fail("string index is not one Int32");
            return stack[0];
        }
        private static bool StringCall(MethodDef method,int call,ProtectedResources resources,HashSet<Instruction> entries)
        {
            var instructions=method.Body.Instructions;
            if(instructions[call].OpCode!=OpCodes.Call || !Same(instructions[call].Operand as IMethod,resources.StringDecoder))return false;
            int needed=1,first=call;
            for(int index=call-1;index>=0;index--) {
                int pops,pushes;if(!PureEffect(instructions[index],out pops,out pushes) || pushes>needed)Fail("string index crosses an unproven producer");
                needed=needed-pushes+pops;first=index;
                if(needed==0)break;
            }
            if(needed!=0)Fail("missing string index");
            for(int index=first+1;index<=call;index++)if(entries.Contains(instructions[index]))Fail("branch enters a constant string expression");
            int offset=(int)Constant(instructions,first,call,resources);
            string value=resources.DecodeString(offset);
            for(int index=first;index<call;index++) {instructions[index].OpCode=OpCodes.Nop;instructions[index].Operand=null;}
            instructions[call].OpCode=OpCodes.Ldstr;instructions[call].Operand=value;return true;
        }
        private static void Normalize(MethodDef method,ProtectedResources resources)
        {
            method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();
            PruneUnreachable(method);
            var instructions=method.Body.Instructions;var entries=Entries(method);
            for(int index=0;index<instructions.Count;index++)StringCall(method,index,resources,entries);
            for(int index=0;index<instructions.Count;index++) {
                var instruction=instructions[index];int previous=Previous(instructions,index);
                if(instruction.OpCode==OpCodes.Ldfld && previous>=0 && instructions[previous].OpCode==OpCodes.Ldsfld) {
                    int? value=resources.IntegerValue(instructions[previous].Operand as IField,instruction.Operand as IField);
                    if(value.HasValue) {
                        if(entries.Contains(instruction))Fail("branch enters an instance constant load");
                        instructions[previous].OpCode=OpCodes.Nop;instructions[previous].Operand=null;
                        instruction.OpCode=OpCodes.Ldc_I4;instruction.Operand=value.Value;
                    }
                }
                if(instruction.OpCode!=OpCodes.Call || previous<0 || instructions[previous].OpCode!=OpCodes.Ldsfld)continue;
                var field=instructions[previous].Operand as FieldDef;
                ProtectedResources.ProxyTarget target;
                if(field==null || !resources.DelegateTargets.TryGetValue(field,out target))continue;
                var invoker=instruction.Operand as IMethod;
                if(invoker==null || invoker.DeclaringType.FullName!=field.DeclaringType.FullName || invoker.MethodSig==null || invoker.MethodSig.HasThis || invoker.MethodSig.Params.Count==0 || invoker.MethodSig.Params[invoker.MethodSig.Params.Count-1].FullName!=field.FieldSig.Type.FullName)Fail("unexpected delegate invoker");
                VerifyInvoker(method.Module as ModuleDefMD,field,invoker);
                if(entries.Contains(instruction))Fail("branch enters a proxy invocation");
                instructions[previous].OpCode=OpCodes.Nop;instructions[previous].Operand=null;
                instruction.OpCode=target.CallVirtual?OpCodes.Callvirt:OpCodes.Call;instruction.Operand=target.Target;
            }
        }
        internal static void Apply(ModuleDefMD module,ProtectedResources resources)
        {
            var protectedTypes=new HashSet<TypeDef>(resources.DelegateTargets.Keys.Select(f=>f.DeclaringType));
            protectedTypes.Add(resources.StringDecoder.DeclaringType);
            foreach(var root in resources.IntegerRoots.Keys)protectedTypes.Add(root.DeclaringType);
            int count=0;
            foreach(var method in module.GetTypes().Where(t=>!protectedTypes.Contains(t)).SelectMany(t=>t.Methods)) {
                if(!method.HasBody)continue;
                if(++count>100000)Fail("method budget");
                Normalize(method,resources);
            }
        }
    }
}
