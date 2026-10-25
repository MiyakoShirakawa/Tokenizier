using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace Bridge.SfaPatch
{
    // Evaluates admitted IL against caller-owned data models, never through the CLR.
    internal sealed class ProtectedCilEvaluator
    {
        internal delegate bool CallModel(IMethod method,object[] arguments,bool newObject,out object result);
        internal delegate bool FieldModel(IField field,object instance,bool write,ref object value);
        internal CallModel ModelCall {get;set;}
        internal FieldModel ModelField {get;set;}
        internal Func<MethodDef,bool> AllowMethod {get;set;}
        internal Func<IMethod,MethodDef> ResolveMethod {get;set;}
        internal Func<IField,FieldDef> ResolveField {get;set;}
        internal Func<ITypeDefOrRef,object,bool?> ModelTypeTest {get;set;}
        internal long MaximumSteps=50000000;
        internal long MaximumAllocationBytes=64*1024*1024;
        internal int MaximumDepth=64;
        internal int PointerSize=8;
        internal long Steps {get;private set;}
        internal long AllocatedBytes {get;private set;}
        private int depth;
        private static readonly object Uninitialized=new object();
        private readonly Dictionary<Array,ITypeDefOrRef> arrayElements=new Dictionary<Array,ITypeDefOrRef>();

        internal sealed class ObjectValue
        {
            internal readonly TypeDef Type;
            internal readonly Dictionary<IField,object> Fields=new Dictionary<IField,object>();
            internal ObjectValue(TypeDef type) {Type=type;}
        }
        internal sealed class TokenValue
        {
            internal readonly object Operand;
            internal TokenValue(object operand) {Operand=operand;}
        }
        internal sealed class NativeInteger
        {
            internal readonly ulong Bits;
            internal readonly int Width;
            internal NativeInteger(ulong bits,int width) {Width=width;Bits=width==4?(uint)bits:bits;}
        }
        private sealed class BoxValue
        {
            internal object Value;
            internal readonly ITypeDefOrRef Type;
            internal BoxValue(ITypeDefOrRef type,object value) {Type=type;Value=value;}
        }
        internal abstract class Reference
        {
            internal abstract object Value {get;set;}
        }
        private sealed class SlotReference : Reference
        {
            private readonly object[] values;
            private readonly int index;
            internal SlotReference(object[] values,int index) {this.values=values;this.index=index;}
            internal override object Value {get {if(Object.ReferenceEquals(values[index],Uninitialized))throw Error("uninitialized slot");return values[index];} set {values[index]=value;}}
        }
        private sealed class ElementReference : Reference
        {
            private readonly ProtectedCilEvaluator evaluator;
            private readonly Array array;
            private readonly int index;
            internal ElementReference(ProtectedCilEvaluator evaluator,Array array,int index) {this.evaluator=evaluator;this.array=array;this.index=index;}
            internal override object Value {get {return Normalize(array.GetValue(index));} set {evaluator.StoreArray(array,index,value);}}
        }
        private sealed class FieldReference : Reference
        {
            private readonly ProtectedCilEvaluator evaluator;
            private readonly IField field;
            private readonly object instance;
            internal FieldReference(ProtectedCilEvaluator evaluator,IField field,object instance) {this.evaluator=evaluator;this.field=field;this.instance=instance;}
            internal override object Value {get {return evaluator.ReadField(field,instance);} set {evaluator.WriteField(field,instance,value);}}
        }
        private sealed class BoxReference : Reference
        {
            private readonly BoxValue box;
            internal BoxReference(BoxValue value) {box=value;}
            internal override object Value {get {return box.Value;} set {box.Value=value;}}
        }
        internal sealed class FinallyContinuation
        {
            internal readonly Queue<int> Handlers=new Queue<int>();
            internal int Target;
        }
        internal sealed class Frame
        {
            internal readonly MethodDef Method;
            internal readonly object[] Arguments;
            internal readonly object[] Locals;
            internal readonly List<object> Stack=new List<object>();
            internal readonly Dictionary<Instruction,int> Indices=new Dictionary<Instruction,int>();
            internal int Pc;
            internal bool Completed;
            internal object ReturnValue;
            internal readonly Stack<FinallyContinuation> continuations=new Stack<FinallyContinuation>();
            internal Frame(MethodDef method,object[] arguments,object[] locals)
            {
                Method=method;Arguments=arguments;Locals=locals;
                for(int index=0;index<method.Body.Instructions.Count;index++) Indices.Add(method.Body.Instructions[index],index);
            }
            internal object Pop() {if(Stack.Count==0) throw Error("IL stack underflow");object result=Stack[Stack.Count-1];Stack.RemoveAt(Stack.Count-1);return result;}
            internal object Peek() {if(Stack.Count==0) throw Error("IL stack underflow");return Stack[Stack.Count-1];}
            internal void Push(object value) {if(Object.ReferenceEquals(value,Uninitialized))throw Error("uninitialized local");if(Stack.Count>=1024) throw Error("IL stack budget");Stack.Add(Normalize(value));}
            internal int Position(Instruction instruction) {int index;if(instruction==null || !Indices.TryGetValue(instruction,out index)) throw Error("Invalid IL target");return index;}
            internal int EndPosition(Instruction instruction) {return instruction==null?Method.Body.Instructions.Count:Position(instruction);}
        }
        private static InvalidDataException Error(string message) {return new InvalidDataException("Static CIL evaluation rejected: "+message);}
        internal void ChargeAllocation(long bytes)
        {
            if(bytes<0 || bytes>MaximumAllocationBytes-AllocatedBytes) throw Error("allocation budget");AllocatedBytes+=bytes;
        }
        internal Frame CreateFrame(MethodDef method,object[] arguments)
        {
            if(method==null || !method.HasBody || method.Body.Instructions.Count==0 || method.Body.Instructions.Count>100000) throw Error("missing or oversized method");
            if(arguments==null || method.MethodSig==null || arguments.Length!=method.MethodSig.Params.Count+(method.MethodSig.HasThis?1:0)) throw Error("argument count");
            method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();
            object[] locals=new object[method.Body.Variables.Count];
            for(int index=0;index<locals.Length;index++) locals[index]=method.Body.InitLocals?DefaultValue(method.Body.Variables[index].Type,PointerSize):Uninitialized;
            return new Frame(method,(object[])arguments.Clone(),locals);
        }
        internal object Evaluate(MethodDef method,params object[] arguments)
        {
            if(depth>=MaximumDepth) throw Error("recursion budget");
            depth++;
            try {Frame frame=CreateFrame(method,arguments);while(!frame.Completed) Step(frame);return frame.ReturnValue;}
            finally {depth--;}
        }
        internal void Step(Frame frame)
        {
            if(frame==null || frame.Completed || frame.Pc<0 || frame.Pc>=frame.Method.Body.Instructions.Count) throw Error("invalid frame position");
            if(Steps>=MaximumSteps) throw Error("instruction budget");Steps++;
            Instruction instruction=frame.Method.Body.Instructions[frame.Pc++];Code code=instruction.OpCode.Code;
            object a,b;int index;Array array;Reference reference;
            switch(code) {
                case Code.Nop: break;
                case Code.Ldc_I4: frame.Push((int)instruction.Operand);break;
                case Code.Ldc_I8: frame.Push((long)instruction.Operand);break;
                case Code.Ldc_R4: frame.Push((float)instruction.Operand);break;
                case Code.Ldc_R8: frame.Push((double)instruction.Operand);break;
                case Code.Ldnull: frame.Push(null);break;
                case Code.Ldstr: frame.Push(String.Intern((string)instruction.Operand));break;
                case Code.Dup: frame.Push(frame.Peek());break;
                case Code.Pop: frame.Pop();break;
                case Code.Ldarg: frame.Push(frame.Arguments[Argument(instruction,frame)]);break;
                case Code.Starg: frame.Arguments[Argument(instruction,frame)]=frame.Pop();break;
                case Code.Ldarga: frame.Push(new SlotReference(frame.Arguments,Argument(instruction,frame)));break;
                case Code.Ldloc: frame.Push(frame.Locals[Local(instruction,frame)]);break;
                case Code.Stloc: frame.Locals[Local(instruction,frame)]=frame.Pop();break;
                case Code.Ldloca: frame.Push(new SlotReference(frame.Locals,Local(instruction,frame)));break;
                case Code.Add: case Code.Sub: case Code.Mul: case Code.Div: case Code.Div_Un: case Code.Rem: case Code.Rem_Un:
                case Code.And: case Code.Or: case Code.Xor: case Code.Shl: case Code.Shr: case Code.Shr_Un:
                case Code.Ceq: case Code.Cgt: case Code.Cgt_Un: case Code.Clt: case Code.Clt_Un:
                case Code.Add_Ovf: case Code.Add_Ovf_Un: case Code.Sub_Ovf: case Code.Sub_Ovf_Un: case Code.Mul_Ovf: case Code.Mul_Ovf_Un:
                    b=frame.Pop();a=frame.Pop();frame.Push(Binary(code,a,b));break;
                case Code.Neg: case Code.Not: a=frame.Pop();frame.Push(Unary(code,a));break;
                case Code.Conv_I1: case Code.Conv_U1: case Code.Conv_I2: case Code.Conv_U2: case Code.Conv_I4: case Code.Conv_U4:
                case Code.Conv_I8: case Code.Conv_U8: case Code.Conv_I: case Code.Conv_U: case Code.Conv_R4: case Code.Conv_R8: case Code.Conv_R_Un:
                case Code.Conv_Ovf_I1: case Code.Conv_Ovf_I1_Un: case Code.Conv_Ovf_U1: case Code.Conv_Ovf_U1_Un:
                case Code.Conv_Ovf_I2: case Code.Conv_Ovf_I2_Un: case Code.Conv_Ovf_U2: case Code.Conv_Ovf_U2_Un:
                case Code.Conv_Ovf_I4: case Code.Conv_Ovf_I4_Un: case Code.Conv_Ovf_U4: case Code.Conv_Ovf_U4_Un:
                case Code.Conv_Ovf_I8: case Code.Conv_Ovf_I8_Un: case Code.Conv_Ovf_U8: case Code.Conv_Ovf_U8_Un:
                case Code.Conv_Ovf_I: case Code.Conv_Ovf_I_Un: case Code.Conv_Ovf_U: case Code.Conv_Ovf_U_Un:
                    frame.Push(ConvertValue(code,frame.Pop(),PointerSize));break;
                case Code.Br: frame.Pc=frame.Position((Instruction)instruction.Operand);break;
                case Code.Brtrue: if(Truth(frame.Pop())) frame.Pc=frame.Position((Instruction)instruction.Operand);break;
                case Code.Brfalse: if(!Truth(frame.Pop())) frame.Pc=frame.Position((Instruction)instruction.Operand);break;
                case Code.Beq: case Code.Bne_Un: case Code.Bge: case Code.Bge_Un: case Code.Bgt: case Code.Bgt_Un:
                case Code.Ble: case Code.Ble_Un: case Code.Blt: case Code.Blt_Un:
                    b=frame.Pop();a=frame.Pop();if(CompareBranch(code,a,b)) frame.Pc=frame.Position((Instruction)instruction.Operand);break;
                case Code.Switch:
                    index=I4(frame.Pop());var targets=instruction.Operand as IList<Instruction>;
                    if(targets==null) throw Error("invalid switch table");if(index>=0 && index<targets.Count) frame.Pc=frame.Position(targets[index]);break;
                case Code.Newarr:
                    index=ArrayIndex(frame.Pop());ChargeAllocation(checked(24L+8L*index));array=NewArray((ITypeDefOrRef)instruction.Operand,index);arrayElements.Add(array,(ITypeDefOrRef)instruction.Operand);frame.Push(array);break;
                case Code.Ldlen: array=ArrayValue(frame.Pop());frame.Push(new NativeInteger((ulong)array.Length,PointerSize));break;
                case Code.Ldelem_I1: case Code.Ldelem_U1: case Code.Ldelem_I2: case Code.Ldelem_U2: case Code.Ldelem_I4: case Code.Ldelem_U4:
                case Code.Ldelem_I8: case Code.Ldelem_I: case Code.Ldelem_R4: case Code.Ldelem_R8: case Code.Ldelem_Ref: case Code.Ldelem:
                    index=ArrayIndex(frame.Pop());array=ArrayValue(frame.Pop());frame.Push(LoadElement(code,array,index));break;
                case Code.Stelem_I1: case Code.Stelem_I2: case Code.Stelem_I4: case Code.Stelem_I8: case Code.Stelem_I:
                case Code.Stelem_R4: case Code.Stelem_R8: case Code.Stelem_Ref: case Code.Stelem:
                    a=frame.Pop();index=ArrayIndex(frame.Pop());array=ArrayValue(frame.Pop());ValidateArrayOpcode(code,array);StoreArray(array,index,a);break;
                case Code.Ldelema:
                    index=ArrayIndex(frame.Pop());array=ArrayValue(frame.Pop());if(index>=array.Length) throw Error("array index");frame.Push(new ElementReference(this,array,index));break;
                case Code.Ldsfld: frame.Push(ReadField((IField)instruction.Operand,null));break;
                case Code.Stsfld: WriteField((IField)instruction.Operand,null,frame.Pop());break;
                case Code.Ldfld: frame.Push(ReadField((IField)instruction.Operand,Dereference(frame.Pop())));break;
                case Code.Stfld: a=frame.Pop();b=Dereference(frame.Pop());if(b==null)throw Error("null field receiver");WriteField((IField)instruction.Operand,b,a);break;
                case Code.Ldsflda: frame.Push(new FieldReference(this,(IField)instruction.Operand,null));break;
                case Code.Ldflda: a=Dereference(frame.Pop());if(a==null)throw Error("null field receiver");frame.Push(new FieldReference(this,(IField)instruction.Operand,a));break;
                case Code.Ldind_I1: case Code.Ldind_U1: case Code.Ldind_I2: case Code.Ldind_U2: case Code.Ldind_I4: case Code.Ldind_U4:
                case Code.Ldind_I8: case Code.Ldind_I: case Code.Ldind_R4: case Code.Ldind_R8: case Code.Ldind_Ref: case Code.Ldobj:
                    reference=RequireReference(frame.Pop());frame.Push(LoadIndirect(code,reference.Value));break;
                case Code.Stind_I1: case Code.Stind_I2: case Code.Stind_I4: case Code.Stind_I8: case Code.Stind_I: case Code.Stind_R4: case Code.Stind_R8: case Code.Stind_Ref: case Code.Stobj:
                    a=frame.Pop();RequireReference(frame.Pop()).Value=StoreIndirect(code,a);break;
                case Code.Initobj: RequireReference(frame.Pop()).Value=DefaultValue(((ITypeDefOrRef)instruction.Operand).ToTypeSig(),PointerSize);break;
                case Code.Ldtoken: frame.Push(new TokenValue(instruction.Operand));break;
                case Code.Isinst: a=frame.Pop();frame.Push(IsInstance((ITypeDefOrRef)instruction.Operand,a)?a:null);break;
                case Code.Castclass: a=frame.Pop();if(a!=null && !IsInstance((ITypeDefOrRef)instruction.Operand,a)) throw Error("invalid modeled cast");frame.Push(a);break;
                case Code.Box: ChargeAllocation(24);frame.Push(new BoxValue((ITypeDefOrRef)instruction.Operand,frame.Pop()));break;
                case Code.Unbox: a=frame.Pop();if(!(a is BoxValue))throw Error("invalid modeled unbox");frame.Push(new BoxReference((BoxValue)a));break;
                case Code.Unbox_Any: a=frame.Pop();frame.Push(a is BoxValue?((BoxValue)a).Value:a);break;
                case Code.Call: case Code.Callvirt: case Code.Newobj: Call(frame,(IMethod)instruction.Operand,code);break;
                case Code.Leave: Leave(frame,frame.Pc-1,frame.Position((Instruction)instruction.Operand));break;
                case Code.Endfinally: EndFinally(frame);break;
                case Code.Ret:
                    bool returns=frame.Method.MethodSig.RetType.ElementType!=ElementType.Void;
                    frame.ReturnValue=returns?frame.Pop():null;if(frame.Stack.Count!=0)throw Error("nonempty return stack");frame.Completed=true;break;
                default: throw Error("unsupported opcode "+instruction.OpCode.Name);
            }
        }
        private static int Argument(Instruction instruction,Frame frame)
        {
            var parameter=instruction.Operand as Parameter;int index=parameter==null?-1:parameter.Index;
            if(index<0 || index>=frame.Arguments.Length)throw Error("argument index");return index;
        }
        private static int Local(Instruction instruction,Frame frame)
        {
            var local=instruction.Operand as Local;int index=local==null?-1:local.Index;
            if(index<0 || index>=frame.Locals.Length)throw Error("local index");return index;
        }
        private void Call(Frame frame,IMethod reference,Code code)
        {
            if(reference==null || reference.MethodSig==null || reference.MethodSig.ParamsAfterSentinel!=null && reference.MethodSig.ParamsAfterSentinel.Count!=0)throw Error("invalid call signature");
            bool constructor=code==Code.Newobj;int count=reference.MethodSig.Params.Count+(!constructor && reference.MethodSig.HasThis?1:0);
            object[] arguments=new object[count];for(int index=count-1;index>=0;index--)arguments[index]=frame.Pop();
            if(code==Code.Callvirt && count>0 && Dereference(arguments[0])==null)throw Error("null virtual receiver");
            object result;
            if(ModelCall!=null && ModelCall(reference,arguments,constructor,out result)) {if(constructor || reference.MethodSig.RetType.ElementType!=ElementType.Void)frame.Push(result);return;}
            if(!constructor && reference.DeclaringType.FullName=="System.Object" && reference.Name==".ctor" && TrustedCoreType(reference.DeclaringType) && reference.MethodSig.Params.Count==0) return;
            MethodDef method=reference as MethodDef;
            if(method==null && ResolveMethod!=null)method=ResolveMethod(reference);
            if(method==null && reference.DeclaringType!=null && frame.Method.Module.Assembly!=null && reference.DeclaringType.DefinitionAssembly!=null && reference.DeclaringType.DefinitionAssembly.FullName==frame.Method.Module.Assembly.FullName)
                method=frame.Method.Module.GetTypes().SelectMany(type=>type.Methods).SingleOrDefault(candidate=>candidate.FullName==reference.FullName);
            if(method==null || AllowMethod==null || !AllowMethod(method))throw Error("unmodeled call "+reference.FullName);
            if(constructor) {
                ChargeAllocation(32L+16L*method.DeclaringType.Fields.Count);
                var instance=new ObjectValue(method.DeclaringType);object[] ctorArgs=new object[arguments.Length+1];ctorArgs[0]=instance;Array.Copy(arguments,0,ctorArgs,1,arguments.Length);
                Evaluate(method,ctorArgs);frame.Push(instance);
            } else {result=Evaluate(method,arguments);if(method.MethodSig.RetType.ElementType!=ElementType.Void)frame.Push(result);}
        }
        private IField CanonicalField(IField field)
        {
            if(field==null)throw Error("invalid field");if(field is FieldDef)return field;
            FieldDef definition=ResolveField==null?null:ResolveField(field);return definition??field;
        }
        private object ReadField(IField operand,object instance)
        {
            IField field=CanonicalField(operand);object value=null;
            if(ModelField!=null && ModelField(field,instance,false,ref value))return Normalize(value);
            FieldDef definition=field as FieldDef;
            if(instance==null) {
                if(definition!=null && definition.IsLiteral && definition.HasConstant)return Normalize(definition.Constant.Value);
                throw Error("unknown static field "+field.FullName);
            }
            var objectValue=instance as ObjectValue;if(objectValue==null)throw Error("unmodeled field receiver");
            ValidateInstanceField(definition,objectValue);
            if(!objectValue.Fields.TryGetValue(field,out value))value=DefaultValue(field.FieldSig.Type,PointerSize);
            return Normalize(value);
        }
        private void WriteField(IField operand,object instance,object value)
        {
            IField field=CanonicalField(operand);if(ModelField!=null && ModelField(field,instance,true,ref value))return;
            var objectValue=instance as ObjectValue;if(objectValue==null)throw Error("unmodeled field write "+field.FullName);
            ValidateInstanceField(field as FieldDef,objectValue);
            objectValue.Fields[field]=Normalize(value);
        }
        private static void ValidateInstanceField(FieldDef field,ObjectValue instance)
        {
            if(field==null || field.IsStatic)throw Error("invalid instance field");
            for(TypeDef type=instance.Type;type!=null;type=type.BaseType as TypeDef)if(type==field.DeclaringType)return;
            throw Error("instance field owner mismatch");
        }
        private static bool TrustedCoreType(ITypeDefOrRef type)
        {
            if(type==null || type.DefinitionAssembly==null || type.DefinitionAssembly.Name!="mscorlib")return false;
            var token=type.DefinitionAssembly.PublicKeyOrToken;return token!=null && token.Token!=null && token.Token.ToString()=="b77a5c561934e089";
        }
        internal static object DefaultValue(TypeSig type,int pointerSize=8)
        {
            if(type==null)throw Error("unknown local type");
            switch(type.ElementType) {
                case ElementType.Boolean: case ElementType.Char: case ElementType.I1: case ElementType.U1: case ElementType.I2: case ElementType.U2: case ElementType.I4: case ElementType.U4:return 0;
                case ElementType.I8: case ElementType.U8:return 0L;
                case ElementType.R4:return 0f;
                case ElementType.R8:return 0d;
                case ElementType.I:case ElementType.U:return new NativeInteger(0,pointerSize);
                case ElementType.String: case ElementType.Object: case ElementType.Class: case ElementType.Array: case ElementType.SZArray: case ElementType.ByRef:return null;
                case ElementType.GenericInst:if(!type.IsValueType)return null;throw Error("unknown generic value type default "+type.FullName);
                case ElementType.ValueType: throw Error("unknown value type default "+type.FullName);
                default: throw Error("unsupported default type "+type.FullName);
            }
        }
        private bool IsInstance(ITypeDefOrRef type,object value)
        {
            if(value==null)return false;
            if(ModelTypeTest!=null) {bool? modeled=ModelTypeTest(type,value);if(modeled.HasValue)return modeled.Value;}
            if(TrustedCoreType(type)) {
                if(type.FullName=="System.Byte[]")return value is byte[];
                if(type.FullName=="System.String[]")return value is string[];
                if(type.FullName=="System.Object")return true;
                if(type.FullName=="System.String")return value is string;
                if(type.FullName=="System.Array")return value is Array;
            }
            var own=value as ObjectValue;if(own!=null) {
                for(TypeDef current=own.Type;current!=null;) {
                    if(current==type || current.FullName==type.FullName && current.DefinitionAssembly.FullName==type.DefinitionAssembly.FullName)return true;
                    current=current.BaseType as TypeDef;
                }
                return false;
            }
            throw Error("unmodeled type test "+type.FullName);
        }
        private static Array NewArray(ITypeDefOrRef type,int size)
        {
            if(!TrustedCoreType(type)) {
                TypeDef own=type as TypeDef;if(own!=null && !own.IsValueType)return new object[size];
                throw Error("unknown array element type "+type.FullName);
            }
            switch(type.FullName) {
                case "System.Byte":return new byte[size];case "System.SByte":return new sbyte[size];case "System.Int16":return new short[size];case "System.UInt16":return new ushort[size];
                case "System.Int32":return new int[size];case "System.UInt32":return new uint[size];case "System.Int64":return new long[size];case "System.UInt64":return new ulong[size];
                case "System.Char":return new char[size];case "System.Boolean":return new bool[size];case "System.Single":return new float[size];case "System.Double":return new double[size];
                case "System.String":return new string[size];case "System.Object":return new object[size];
                case "System.Type":case "System.Reflection.FieldInfo":case "System.Reflection.MethodInfo":case "System.Reflection.MethodBase":case "System.Reflection.ParameterInfo":case "System.Reflection.AssemblyName":return new object[size];
                default:throw Error("unsupported array type "+type.FullName);
            }
        }
        private static Array ArrayValue(object value) {var array=value as Array;if(array==null || array.Rank!=1)throw Error("invalid modeled array");return array;}
        private static int ArrayIndex(object value)
        {
            long index=value is NativeInteger?unchecked((long)((NativeInteger)value).Bits):value is long?(long)value:I4(value);
            if(index<0 || index>Int32.MaxValue)throw Error("array index range");return (int)index;
        }
        private static object LoadElement(Code code,Array array,int index)
        {
            if(index>=array.Length)throw Error("array index");ValidateArrayOpcode(code,array);object value=Normalize(array.GetValue(index));
            switch(code) {
                case Code.Ldelem_I1:return unchecked((int)(sbyte)I4(value));case Code.Ldelem_U1:return unchecked((int)(byte)I4(value));
                case Code.Ldelem_I2:return unchecked((int)(short)I4(value));case Code.Ldelem_U2:return unchecked((int)(ushort)I4(value));default:return value;
            }
        }
        private static void ValidateArrayOpcode(Code code,Array array)
        {
            bool valid;
            switch(code) {
                case Code.Ldelem_I1:case Code.Ldelem_U1:case Code.Stelem_I1:valid=array is byte[] || array is sbyte[] || array is bool[];break;
                case Code.Ldelem_I2:case Code.Ldelem_U2:case Code.Stelem_I2:valid=array is short[] || array is ushort[] || array is char[];break;
                case Code.Ldelem_I4:case Code.Ldelem_U4:case Code.Stelem_I4:valid=array is int[] || array is uint[];break;
                case Code.Ldelem_I8:case Code.Stelem_I8:valid=array is long[] || array is ulong[];break;
                case Code.Ldelem_R4:case Code.Stelem_R4:valid=array is float[];break;
                case Code.Ldelem_R8:case Code.Stelem_R8:valid=array is double[];break;
                case Code.Ldelem_Ref:case Code.Stelem_Ref:valid=array is object[];break;
                default:throw Error("unsupported typed array opcode");
            }
            if(!valid)throw Error("array opcode element width mismatch");
        }
        private static void SetArray(Array array,int index,object value)
        {
            if(index<0 || index>=array.Length)throw Error("array index");
            if(array is byte[])((byte[])array)[index]=unchecked((byte)I4(value));else if(array is sbyte[])((sbyte[])array)[index]=unchecked((sbyte)I4(value));
            else if(array is short[])((short[])array)[index]=unchecked((short)I4(value));else if(array is ushort[])((ushort[])array)[index]=unchecked((ushort)I4(value));
            else if(array is char[])((char[])array)[index]=unchecked((char)I4(value));else if(array is bool[])((bool[])array)[index]=I4(value)!=0;
            else if(array is int[])((int[])array)[index]=I4(value);else if(array is uint[])((uint[])array)[index]=unchecked((uint)I4(value));
            else if(array is long[])((long[])array)[index]=I8(value);else if(array is ulong[])((ulong[])array)[index]=unchecked((ulong)I8(value));
            else if(array is float[])((float[])array)[index]=(float)Floating(value);else if(array is double[])((double[])array)[index]=Floating(value);
            else array.SetValue(value,index);
        }
        private void StoreArray(Array array,int index,object value)
        {
            if(array is object[] && value!=null) {
                if(IsInteger(value) || IsFloat(value))throw Error("unboxed primitive in reference array");
                ITypeDefOrRef element;
                if(arrayElements.TryGetValue(array,out element)) {if(!IsInstance(element,value))throw Error("reference array element type mismatch");}
            }
            SetArray(array,index,value);
        }
        private static Reference RequireReference(object value) {var reference=value as Reference;if(reference==null)throw Error("invalid managed reference");return reference;}
        private static object Dereference(object value) {var reference=value as Reference;return reference==null?value:reference.Value;}
        private static object LoadIndirect(Code code,object value)
        {
            switch(code) {
                case Code.Ldind_I1:return unchecked((int)(sbyte)I4(value));case Code.Ldind_U1:return unchecked((int)(byte)I4(value));
                case Code.Ldind_I2:return unchecked((int)(short)I4(value));case Code.Ldind_U2:return unchecked((int)(ushort)I4(value));default:return Normalize(value);
            }
        }
        private static object StoreIndirect(Code code,object value)
        {
            switch(code) {case Code.Stind_I1:return unchecked((int)(byte)I4(value));case Code.Stind_I2:return unchecked((int)(ushort)I4(value));default:return Normalize(value);}
        }
        internal static object Normalize(object value)
        {
            if(value is byte)return (int)(byte)value;if(value is sbyte)return (int)(sbyte)value;if(value is short)return (int)(short)value;if(value is ushort)return (int)(ushort)value;
            if(value is char)return (int)(char)value;if(value is bool)return (bool)value?1:0;if(value is uint)return unchecked((int)(uint)value);if(value is ulong)return unchecked((long)(ulong)value);return value;
        }
        private static int I4(object value) {value=Normalize(value);if(value is int)return (int)value;var native=value as NativeInteger;if(native!=null)return unchecked((int)native.Bits);throw Error("expected int32");}
        private static long I8(object value) {value=Normalize(value);if(value is long)return (long)value;if(value is int)return (int)value;var native=value as NativeInteger;if(native!=null)return unchecked((long)native.Bits);throw Error("expected integer");}
        private static bool IsInteger(object value) {value=Normalize(value);return value is int || value is long || value is NativeInteger;}
        private static bool IsFloat(object value) {return value is float || value is double;}
        private static int Width(object value) {return value is long?64:value is NativeInteger?((NativeInteger)value).Width*8:32;}
        private static ulong Unsigned(object value) {return Width(value)==32?unchecked((uint)I4(value)):unchecked((ulong)I8(value));}
        private static double Floating(object value) {if(value is double)return (double)value;if(value is float)return (float)value;return I8(value);}
        internal static bool Truth(object value)
        {
            value=Normalize(value);if(value==null)return false;if(value is int)return (int)value!=0;if(value is long)return (long)value!=0;if(value is NativeInteger)return ((NativeInteger)value).Bits!=0;
            if(IsFloat(value))throw Error("floating branch truth");return true;
        }
        internal static object Unary(Code code,object value)
        {
            if(IsFloat(value) && code==Code.Neg)return -Floating(value);
            if(!IsInteger(value))throw Error("noninteger unary operation");
            ulong bits=Unsigned(value);ulong result=code==Code.Not?~bits:code==Code.Neg?unchecked(0UL-bits):throwUnary();
            return IntegerResult(value,null,result);
        }
        private static ulong throwUnary() {throw Error("unsupported unary operation");}
        private static object IntegerResult(object left,object right,ulong value)
        {
            NativeInteger native=left as NativeInteger??right as NativeInteger;if(native!=null)return new NativeInteger(value,native.Width);
            return left is long || right is long?(object)unchecked((long)value):unchecked((int)value);
        }
        internal static object Binary(Code code,object left,object right)
        {
            left=Normalize(left);right=Normalize(right);
            if(code==Code.Ceq && (!IsInteger(left) || !IsInteger(right)) && !IsFloat(left) && !IsFloat(right))return Object.ReferenceEquals(left,right)?1:0;
            if((code==Code.Cgt_Un || code==Code.Clt_Un) && !IsInteger(left) && !IsInteger(right) && !IsFloat(left) && !IsFloat(right) && (left==null || right==null))return code==Code.Cgt_Un?(left!=null?1:0):(right!=null?1:0);
            if(IsFloat(left) || IsFloat(right)) {
                double a=Floating(left),b=Floating(right);bool unordered=Double.IsNaN(a)||Double.IsNaN(b);
                switch(code) {case Code.Add:return a+b;case Code.Sub:return a-b;case Code.Mul:return a*b;case Code.Div:return a/b;case Code.Rem:return a%b;
                    case Code.Ceq:return !unordered && a==b?1:0;case Code.Cgt:return !unordered && a>b?1:0;case Code.Cgt_Un:return unordered || a>b?1:0;case Code.Clt:return !unordered && a<b?1:0;case Code.Clt_Un:return unordered || a<b?1:0;default:throw Error("unsupported floating operation");}
            }
            if(!IsInteger(left) || !IsInteger(right))throw Error("noninteger binary operation");
            bool shift=code==Code.Shl || code==Code.Shr || code==Code.Shr_Un;
            if(!shift && Width(left)!=Width(right) && !(left is NativeInteger) && !(right is NativeInteger))throw Error("mismatched integer widths");
            int width=Width(left);ulong ua=Unsigned(left),ub=Unsigned(right),result;
            NativeInteger native=left as NativeInteger??right as NativeInteger;
            if(!shift && native!=null) {
                if(left is long || right is long || left is NativeInteger && ((NativeInteger)left).Width!=native.Width || right is NativeInteger && ((NativeInteger)right).Width!=native.Width)throw Error("native integer width mismatch");
                width=native.Width*8;
                ua=left is NativeInteger?((NativeInteger)left).Bits:unchecked((ulong)(long)I4(left));
                ub=right is NativeInteger?((NativeInteger)right).Bits:unchecked((ulong)(long)I4(right));
                if(width==32) {ua=(uint)ua;ub=(uint)ub;}
            }
            long sa=width==32?unchecked((int)ua):unchecked((long)ua),sb=!shift && native!=null?(width==32?unchecked((int)ub):unchecked((long)ub)):Width(right)==32?I4(right):I8(right);
            switch(code) {
                case Code.Add:result=unchecked(ua+ub);break;case Code.Sub:result=unchecked(ua-ub);break;case Code.Mul:result=unchecked(ua*ub);break;
                case Code.And:result=ua&ub;break;case Code.Or:result=ua|ub;break;case Code.Xor:result=ua^ub;break;
                case Code.Shl:result=ua<<(I4(right)&(width-1));break;case Code.Shr:result=unchecked((ulong)(sa>>(I4(right)&(width-1))));break;case Code.Shr_Un:result=ua>>(I4(right)&(width-1));break;
                case Code.Div:case Code.Rem:
                    if(sb==0 || sb==-1 && sa==(width==32?Int32.MinValue:Int64.MinValue))throw Error("integer division fault");result=unchecked((ulong)(code==Code.Div?sa/sb:sa%sb));break;
                case Code.Div_Un:case Code.Rem_Un:if(ub==0)throw Error("integer division fault");result=code==Code.Div_Un?ua/ub:ua%ub;break;
                case Code.Ceq:return ua==ub?1:0;case Code.Cgt:return sa>sb?1:0;case Code.Cgt_Un:return ua>ub?1:0;case Code.Clt:return sa<sb?1:0;case Code.Clt_Un:return ua<ub?1:0;
                case Code.Add_Ovf:case Code.Sub_Ovf:case Code.Mul_Ovf:
                    try {if(width==32)result=unchecked((uint)(code==Code.Add_Ovf?checked((int)sa+(int)sb):code==Code.Sub_Ovf?checked((int)sa-(int)sb):checked((int)sa*(int)sb)));else result=unchecked((ulong)(code==Code.Add_Ovf?checked(sa+sb):code==Code.Sub_Ovf?checked(sa-sb):checked(sa*sb)));}catch(OverflowException){throw Error("checked integer overflow");}break;
                case Code.Add_Ovf_Un:case Code.Sub_Ovf_Un:case Code.Mul_Ovf_Un:
                    try {result=code==Code.Add_Ovf_Un?checked(ua+ub):code==Code.Sub_Ovf_Un?checked(ua-ub):checked(ua*ub);if(width==32 && result>UInt32.MaxValue)throw new OverflowException();}catch(OverflowException){throw Error("checked integer overflow");}break;
                default:throw Error("unsupported binary operation");
            }
            return IntegerResult(left,shift?null:right,result);
        }
        internal static bool CompareBranch(Code code,object left,object right)
        {
            if(code==Code.Beq)return I4(Binary(Code.Ceq,left,right))!=0;
            if(code==Code.Bne_Un)return I4(Binary(Code.Ceq,left,right))==0;
            switch(code) {
                case Code.Bgt:return I4(Binary(Code.Cgt,left,right))!=0;case Code.Bgt_Un:return I4(Binary(Code.Cgt_Un,left,right))!=0;
                case Code.Blt:return I4(Binary(Code.Clt,left,right))!=0;case Code.Blt_Un:return I4(Binary(Code.Clt_Un,left,right))!=0;
                case Code.Bge:return !(IsFloat(left)||IsFloat(right))?I4(Binary(Code.Clt,left,right))==0:!Double.IsNaN(Floating(left)) && !Double.IsNaN(Floating(right)) && Floating(left)>=Floating(right);
                case Code.Ble:return !(IsFloat(left)||IsFloat(right))?I4(Binary(Code.Cgt,left,right))==0:!Double.IsNaN(Floating(left)) && !Double.IsNaN(Floating(right)) && Floating(left)<=Floating(right);
                case Code.Bge_Un:return I4(Binary(Code.Clt,left,right))==0 && (!IsInteger(left) || !IsInteger(right)) || IsInteger(left)&&IsInteger(right)&&Unsigned(left)>=Unsigned(right);
                case Code.Ble_Un:return I4(Binary(Code.Cgt,left,right))==0 && (!IsInteger(left) || !IsInteger(right)) || IsInteger(left)&&IsInteger(right)&&Unsigned(left)<=Unsigned(right);
                default:throw Error("unsupported conditional branch");
            }
        }
        internal static object ConvertValue(Code code,object value,int pointerSize)
        {
            if(pointerSize!=4 && pointerSize!=8)throw Error("pointer size");value=Normalize(value);
            if(code==Code.Conv_R_Un)return (double)Unsigned(value);
            if(code==Code.Conv_R4)return (float)Floating(value);if(code==Code.Conv_R8)return Floating(value);
            if(IsFloat(value))return FloatToInteger(code,Floating(value),pointerSize);
            if(!IsInteger(value))throw Error("noninteger conversion");
            ulong bits=Unsigned(value);long signed=Width(value)==32?I4(value):I8(value);
            switch(code) {
                case Code.Conv_I1:return (int)unchecked((sbyte)bits);case Code.Conv_U1:return (int)unchecked((byte)bits);case Code.Conv_I2:return (int)unchecked((short)bits);case Code.Conv_U2:return (int)unchecked((ushort)bits);
                case Code.Conv_I4:case Code.Conv_U4:return unchecked((int)bits);case Code.Conv_I8:return signed;case Code.Conv_U8:return unchecked((long)bits);
                case Code.Conv_I:return new NativeInteger(unchecked((ulong)signed),pointerSize);case Code.Conv_U:return new NativeInteger(bits,pointerSize);
            }
            string name=code.ToString();if(!name.StartsWith("Conv_Ovf_",StringComparison.Ordinal))throw Error("unsupported conversion");
            bool unsignedInput=name.EndsWith("_Un",StringComparison.Ordinal);string target=name.Substring(9);if(unsignedInput)target=target.Substring(0,target.Length-3);
            decimal number=unsignedInput?(decimal)bits:(decimal)signed;
            decimal minimum,maximum;bool unsignedTarget=target.StartsWith("U",StringComparison.Ordinal);int width=target.Length==1?pointerSize*8:Int32.Parse(target.Substring(1))*8;
            if(unsignedTarget) {minimum=0;maximum=width==64?(decimal)UInt64.MaxValue:(decimal)((1UL<<width)-1);} else {minimum=width==64?(decimal)Int64.MinValue:-(decimal)(1L<<(width-1));maximum=width==64?(decimal)Int64.MaxValue:(decimal)((1L<<(width-1))-1);}
            if(number<minimum || number>maximum)throw Error("checked conversion overflow");
            ulong converted=number<0?unchecked((ulong)(long)number):(ulong)number;
            if(target.Length==1)return new NativeInteger(converted,pointerSize);
            if(width==64)return unchecked((long)converted);
            return unsignedTarget?unchecked((int)converted):width==8?(int)unchecked((sbyte)converted):width==16?(int)unchecked((short)converted):unchecked((int)converted);
        }
        private static object FloatToInteger(Code code,double value,int pointerSize)
        {
            if(Double.IsNaN(value) || Double.IsInfinity(value))throw Error("nonfinite integer conversion");
            string target=code.ToString();
            if(target.StartsWith("Conv_Ovf_",StringComparison.Ordinal))target=target.Substring(9);
            else if(target.StartsWith("Conv_",StringComparison.Ordinal))target=target.Substring(5);
            else throw Error("unsupported float conversion");
            if(target.EndsWith("_Un",StringComparison.Ordinal))target=target.Substring(0,target.Length-3);
            bool unsigned=target.StartsWith("U",StringComparison.Ordinal);int width=target.Length==1?pointerSize*8:Int32.Parse(target.Substring(1))*8;
            if(width!=8 && width!=16 && width!=32 && width!=64)throw Error("unsupported conversion width");
            ulong encoding=unchecked((ulong)BitConverter.DoubleToInt64Bits(value));bool negative=(encoding>>63)!=0;
            int exponent=(int)((encoding>>52)&0x7ff)-1023;ulong mantissa=(encoding&0xfffffffffffffUL)|0x10000000000000UL;
            if(exponent>63)throw Error("floating conversion range");
            ulong magnitude=exponent<0?0:exponent>=52?mantissa<<(exponent-52):mantissa>>(52-exponent);
            if(unsigned) {if(negative && magnitude!=0 || width<64 && magnitude>((1UL<<width)-1))throw Error("floating conversion range");}
            else {ulong limit=1UL<<(width-1);if(negative?magnitude>limit:magnitude>=limit)throw Error("floating conversion range");}
            ulong bits=negative?unchecked(0UL-magnitude):magnitude;
            if(target.Length==1)return new NativeInteger(bits,pointerSize);
            if(width==64)return unchecked((long)bits);
            return unsigned?unchecked((int)bits):width==8?(int)unchecked((sbyte)bits):width==16?(int)unchecked((short)bits):unchecked((int)bits);
        }
        private static void Leave(Frame frame,int source,int target)
        {
            frame.Stack.Clear();var continuation=new FinallyContinuation {Target=target};
            foreach(var handler in frame.Method.Body.ExceptionHandlers.Where(h=>h.HandlerType==ExceptionHandlerType.Finally && frame.Position(h.TryStart)<=source && source<frame.EndPosition(h.TryEnd) && !(frame.Position(h.TryStart)<=target && target<frame.EndPosition(h.TryEnd))).OrderBy(h=>frame.EndPosition(h.TryEnd)-frame.Position(h.TryStart)))continuation.Handlers.Enqueue(frame.Position(handler.HandlerStart));
            if(continuation.Handlers.Count==0) {frame.Pc=target;return;}
            frame.continuations.Push(continuation);frame.Pc=continuation.Handlers.Dequeue();
        }
        private static void EndFinally(Frame frame)
        {
            if(frame.continuations.Count==0)throw Error("endfinally without leave");var continuation=frame.continuations.Peek();
            if(continuation.Handlers.Count>0)frame.Pc=continuation.Handlers.Dequeue();else {frame.continuations.Pop();frame.Pc=continuation.Target;}
        }
    }
}
