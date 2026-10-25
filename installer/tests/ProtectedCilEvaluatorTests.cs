using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Web.Script.Serialization;
using Bridge.SfaPatch;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using DOp=dnlib.DotNet.Emit.OpCodes;
using EOp=System.Reflection.Emit.OpCodes;
using DInstruction=dnlib.DotNet.Emit.Instruction;
using ExceptionHandler=dnlib.DotNet.Emit.ExceptionHandler;

internal static class ProtectedCilEvaluatorTests
{
    private static readonly ModuleDefUser Module=new ModuleDefUser("PureVmFixture");
    private static readonly TypeDefUser Type=new TypeDefUser("Fixture","Code",Module.CorLibTypes.Object.TypeDefOrRef);
    private static readonly Dictionary<string,dnlib.DotNet.Emit.OpCode> DCode=typeof(DOp).GetFields(BindingFlags.Public|BindingFlags.Static).Where(f=>f.FieldType==typeof(dnlib.DotNet.Emit.OpCode)).Select(f=>(dnlib.DotNet.Emit.OpCode)f.GetValue(null)).ToDictionary(o=>o.Name,StringComparer.Ordinal);
    private static readonly Dictionary<string,System.Reflection.Emit.OpCode> ECode=typeof(EOp).GetFields(BindingFlags.Public|BindingFlags.Static).Where(f=>f.FieldType==typeof(System.Reflection.Emit.OpCode)).Select(f=>(System.Reflection.Emit.OpCode)f.GetValue(null)).ToDictionary(o=>o.Name,StringComparer.Ordinal);
    private static int checks;
    private static void Check(bool value,string reason) {if(!value)throw new Exception(reason);checks++;}
    private static MethodDef Method(TypeSig result,params TypeSig[] arguments)
    {
        var method=new MethodDefUser("f"+checks,MethodSig.CreateStatic(result,arguments),dnlib.DotNet.MethodImplAttributes.IL|dnlib.DotNet.MethodImplAttributes.Managed,dnlib.DotNet.MethodAttributes.Public|dnlib.DotNet.MethodAttributes.Static);
        method.Body=new CilBody {InitLocals=true};Type.Methods.Add(method);return method;
    }
    private static void Add(MethodDef method,params DInstruction[] instructions) {foreach(var instruction in instructions)method.Body.Instructions.Add(instruction);}
    private static void MustReject(Action action,string reason) {bool rejected=false;try {action();}catch(InvalidDataException){rejected=true;}Check(rejected,reason);}
    private static string Value(object value) {if(value is ProtectedCilEvaluator.NativeInteger)return ((ProtectedCilEvaluator.NativeInteger)value).Bits.ToString();return value==null?"null":value.GetType().FullName+":"+value;}
    private static void Numeric()
    {
        string[] operations={"add","sub","mul","div","div.un","rem","rem.un","and","or","xor","shl","shr","shr.un","ceq","cgt","cgt.un","clt","clt.un","add.ovf","add.ovf.un","sub.ovf","sub.ovf.un","mul.ovf","mul.ovf.un"};
        foreach(bool wide in new[]{false,true}) foreach(string operation in operations) foreach(long left in wide?new[]{0L,1L,-1L,Int64.MinValue,Int64.MaxValue}:new[]{0L,1L,-1L,(long)Int32.MinValue,(long)Int32.MaxValue}) foreach(long right in wide?new[]{0L,1L,-1L,Int64.MinValue,Int64.MaxValue}:new[]{0L,1L,-1L,(long)Int32.MinValue,(long)Int32.MaxValue}) {
            bool shift=operation=="shl" || operation=="shr" || operation=="shr.un",comparison=operation=="ceq" || operation.StartsWith("cgt",StringComparison.Ordinal) || operation.StartsWith("clt",StringComparison.Ordinal);
            TypeSig result=wide&&!comparison?Module.CorLibTypes.Int64:Module.CorLibTypes.Int32;
            MethodDef method=Method(result);Add(method,wide?DInstruction.Create(DOp.Ldc_I8,left):DInstruction.Create(DOp.Ldc_I4,(int)left),wide&&!shift?DInstruction.Create(DOp.Ldc_I8,right):DInstruction.Create(DOp.Ldc_I4,unchecked((int)right)),DInstruction.Create(DCode[operation]),DInstruction.Create(DOp.Ret));
            var dynamic=new DynamicMethod("pure",typeof(object),System.Type.EmptyTypes);ILGenerator il=dynamic.GetILGenerator();
            if(wide)il.Emit(EOp.Ldc_I8,left);else il.Emit(EOp.Ldc_I4,(int)left);
            if(wide&&!shift)il.Emit(EOp.Ldc_I8,right);else il.Emit(EOp.Ldc_I4,unchecked((int)right));
            il.Emit(ECode[operation]);il.Emit(EOp.Box,wide&&!comparison?typeof(long):typeof(int));il.Emit(EOp.Ret);
            object expected=null,actual=null;bool clrFault=false,vmFault=false;
            try {expected=((Func<object>)dynamic.CreateDelegate(typeof(Func<object>)))();}catch(ArithmeticException){clrFault=true;}
            try {actual=new ProtectedCilEvaluator().Evaluate(method);}catch(InvalidDataException){vmFault=true;}
            Check(clrFault==vmFault && (clrFault || Value(actual)==Value(expected)),operation+" "+wide+" "+left+" "+right+" actual="+Value(actual)+" expected="+Value(expected));
        }
        foreach(string operation in new[]{"conv.i1","conv.u1","conv.i2","conv.u2","conv.i4","conv.u4","conv.i8","conv.u8"}) foreach(int number in new[]{0,1,-1,255,65535,Int32.MinValue,Int32.MaxValue}) {
            bool wide=operation.EndsWith("8",StringComparison.Ordinal);MethodDef method=Method(wide?Module.CorLibTypes.Int64:Module.CorLibTypes.Int32);Add(method,DInstruction.Create(DOp.Ldc_I4,number),DInstruction.Create(DCode[operation]),DInstruction.Create(DOp.Ret));
            var dynamic=new DynamicMethod("conversion",typeof(object),System.Type.EmptyTypes);var il=dynamic.GetILGenerator();il.Emit(EOp.Ldc_I4,number);il.Emit(ECode[operation]);il.Emit(EOp.Box,wide?typeof(long):typeof(int));il.Emit(EOp.Ret);
            object expected=((Func<object>)dynamic.CreateDelegate(typeof(Func<object>)))();object actual=new ProtectedCilEvaluator().Evaluate(method);Check(Value(actual)==Value(expected),operation+" "+number);
        }
        foreach(uint number in new[]{0U,1U,0x80000000U,UInt32.MaxValue}) {
            MethodDef method=Method(Module.CorLibTypes.UInt32);Add(method,DInstruction.Create(DOp.Ldc_I4,unchecked((int)number)),DInstruction.Create(DOp.Conv_R_Un),DInstruction.Create(DOp.Conv_R8),DInstruction.Create(DOp.Conv_U4),DInstruction.Create(DOp.Ret));
            Check((int)new ProtectedCilEvaluator().Evaluate(method)==unchecked((int)number),"proxy uint floating roundtrip "+number);
        }
    }
    private static void ObjectsAndBounds()
    {
        Check(ProtectedCilEvaluator.Truth(""),"empty string is a non-null reference");Check(!ProtectedCilEvaluator.Truth(null),"null is false");
        var truth=Method(Module.CorLibTypes.Int32,Module.CorLibTypes.String);var fail=DInstruction.Create(DOp.Ldc_I4_0);Add(truth,DInstruction.Create(DOp.Ldarg_0),DInstruction.Create(DOp.Brfalse,fail),DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Ret),fail,DInstruction.Create(DOp.Ret));
        Check((int)new ProtectedCilEvaluator().Evaluate(truth,"")==1,"IL empty reference branch");Check((int)new ProtectedCilEvaluator().Evaluate(truth,new object[]{null})==0,"IL null branch");
        var array=Method(Module.CorLibTypes.Int32);Add(array,DInstruction.Create(DOp.Ldc_I4_2),DInstruction.Create(DOp.Newarr,Module.CorLibTypes.Byte.TypeDefOrRef),DInstruction.Create(DOp.Dup),DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Ldc_I4,511),DInstruction.Create(DOp.Stelem_I1),DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Ldelem_U1),DInstruction.Create(DOp.Ret));
        Check((int)new ProtectedCilEvaluator().Evaluate(array)==255,"byte array truncates element value");
        var bounded=new ProtectedCilEvaluator {MaximumAllocationBytes=25};MustReject(delegate {bounded.Evaluate(array);},"array allocation budget");
        var loop=Method(Module.CorLibTypes.Void);var branch=DInstruction.Create(DOp.Nop);branch.OpCode=DOp.Br;branch.Operand=branch;Add(loop,branch);MustReject(delegate {new ProtectedCilEvaluator {MaximumSteps=10}.Evaluate(loop);},"instruction budget");
        var recursive=Method(Module.CorLibTypes.Void);Add(recursive,DInstruction.Create(DOp.Call,recursive),DInstruction.Create(DOp.Ret));var recursiveVm=new ProtectedCilEvaluator {MaximumDepth=4,AllowMethod=delegate(MethodDef method){return method==recursive;}};MustReject(delegate {recursiveVm.Evaluate(recursive);},"recursion budget");
        var unknown=Method(Module.CorLibTypes.Void);var external=new MemberRefUser(Module,"unknown",MethodSig.CreateStatic(Module.CorLibTypes.Void),new TypeRefUser(Module,"Other","External",Module.CorLibTypes.AssemblyRef));Add(unknown,DInstruction.Create(DOp.Call,external),DInstruction.Create(DOp.Ret));MustReject(delegate {new ProtectedCilEvaluator().Evaluate(unknown);},"unknown call");
        var bad=Method(Module.CorLibTypes.Void);Add(bad,DInstruction.Create(DOp.Localloc),DInstruction.Create(DOp.Ret));MustReject(delegate {new ProtectedCilEvaluator().Evaluate(bad);},"unknown opcode");
        var staticField=new FieldDefUser("unknown",new FieldSig(Module.CorLibTypes.Int32),dnlib.DotNet.FieldAttributes.Static);Type.Fields.Add(staticField);var fieldReader=Method(Module.CorLibTypes.Int32);Add(fieldReader,DInstruction.Create(DOp.Ldsfld,staticField),DInstruction.Create(DOp.Ret));MustReject(delegate {new ProtectedCilEvaluator().Evaluate(fieldReader);},"unknown static value");
        var captured=new Dictionary<IField,object>();var fieldVm=new ProtectedCilEvaluator();fieldVm.ModelField=delegate(IField field,object instance,bool write,ref object value){if(field!=staticField)return false;if(write){captured[field]=value;return true;}return captured.TryGetValue(field,out value);};captured[staticField]=42;Check((int)fieldVm.Evaluate(fieldReader)==42,"explicit field model");
        var local=Method(Module.CorLibTypes.Int32);local.Body.InitLocals=false;local.Body.Variables.Add(new Local(Module.CorLibTypes.Int32));Add(local,DInstruction.Create(DOp.Ldloc_0),DInstruction.Create(DOp.Ret));MustReject(delegate {new ProtectedCilEvaluator().Evaluate(local);},"uninitialized local is unknown");
        var referenceMethod=Method(Module.CorLibTypes.Int32);referenceMethod.Body.Variables.Add(new Local(Module.CorLibTypes.Int32));Add(referenceMethod,DInstruction.Create(DOp.Ldloca,referenceMethod.Body.Variables[0]),DInstruction.Create(DOp.Ldc_I4,17),DInstruction.Create(DOp.Stind_I4),DInstruction.Create(DOp.Ldloc_0),DInstruction.Create(DOp.Ret));Check((int)new ProtectedCilEvaluator().Evaluate(referenceMethod)==17,"managed reference writes local");
        var finallyMethod=Method(Module.CorLibTypes.Int32);finallyMethod.Body.Variables.Add(new Local(Module.CorLibTypes.Int32));var handler=DInstruction.Create(DOp.Ldloc_0);var target=DInstruction.Create(DOp.Ldloc_0);var start=DInstruction.Create(DOp.Ldc_I4,5);Add(finallyMethod,start,DInstruction.Create(DOp.Stloc_0),DInstruction.Create(DOp.Leave,target),handler,DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Add),DInstruction.Create(DOp.Stloc_0),DInstruction.Create(DOp.Endfinally),target,DInstruction.Create(DOp.Ret));finallyMethod.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally){TryStart=start,TryEnd=handler,HandlerStart=handler,HandlerEnd=target});Check((int)new ProtectedCilEvaluator().Evaluate(finallyMethod)==6,"normal leave executes finally");
    }
    private static void AdditionalBoundaries()
    {
        var dictionary=new GenericInstSig(new ClassSig(new TypeRefUser(Module,"System.Collections.Generic","Dictionary`2",Module.CorLibTypes.AssemblyRef)),Module.CorLibTypes.Int32,Module.CorLibTypes.Int32);
        Check(ProtectedCilEvaluator.DefaultValue(dictionary)==null,"generic reference locals default to null");
        var nullable=new GenericInstSig(new ValueTypeSig(new TypeRefUser(Module,"System","Nullable`1",Module.CorLibTypes.AssemblyRef)),Module.CorLibTypes.Int32);
        MustReject(delegate{ProtectedCilEvaluator.DefaultValue(nullable);},"unknown value-type local is not silently zero");
        foreach(string operation in new[]{"conv.i8","conv.u8"})foreach(double number in operation=="conv.i8"?new[]{0d,-1d,-9223372036854775808d,9223372036854774784d,9007199254740994d}:new[]{0d,1d,9223372036854775808d,18446744073709549568d}) {
            var method=Method(Module.CorLibTypes.Int64);Add(method,DInstruction.Create(DOp.Ldc_R8,number),DInstruction.Create(DCode[operation]),DInstruction.Create(DOp.Ret));
            var dynamic=new DynamicMethod("exactDouble",typeof(object),System.Type.EmptyTypes);var il=dynamic.GetILGenerator();il.Emit(EOp.Ldc_R8,number);il.Emit(ECode[operation]);il.Emit(EOp.Box,typeof(long));il.Emit(EOp.Ret);
            object expected=((Func<object>)dynamic.CreateDelegate(typeof(Func<object>)))();Check(Value(new ProtectedCilEvaluator().Evaluate(method))==Value(expected),"exact IEEE conversion "+operation+" "+number);
        }
        foreach(long left in new[]{-1L,Int64.MinValue,Int64.MaxValue})foreach(int right in new[]{-1,0,1,Int32.MinValue}) {
            object actual=ProtectedCilEvaluator.Binary(Code.Add,new ProtectedCilEvaluator.NativeInteger(unchecked((ulong)left),8),right);
            Check(((ProtectedCilEvaluator.NativeInteger)actual).Bits==unchecked((ulong)(left+right)),"native int32 addition sign extends");
        }
        var badArray=Method(Module.CorLibTypes.Int32);Add(badArray,DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Newarr,Module.CorLibTypes.Byte.TypeDefOrRef),DInstruction.Create(DOp.Ldc_I4_0),DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Stelem_I4),DInstruction.Create(DOp.Ldc_I4_0),DInstruction.Create(DOp.Ret));MustReject(delegate{new ProtectedCilEvaluator().Evaluate(badArray);},"array element width mismatch");
        var pointerType=new TypeRefUser(Module,"System","Type",Module.CorLibTypes.AssemblyRef);var getType=new MemberRefUser(Module,"GetTypeFromHandle",MethodSig.CreateStatic(new ClassSig(pointerType),new ValueTypeSig(new TypeRefUser(Module,"System","RuntimeTypeHandle",Module.CorLibTypes.AssemblyRef))),pointerType);
        var array=Method(Module.CorLibTypes.Object);Add(array,DInstruction.Create(DOp.Ldc_I4_1),DInstruction.Create(DOp.Newarr,pointerType),DInstruction.Create(DOp.Dup),DInstruction.Create(DOp.Ldc_I4_0),DInstruction.Create(DOp.Ldtoken,Module.CorLibTypes.Int32.TypeDefOrRef),DInstruction.Create(DOp.Call,getType),DInstruction.Create(DOp.Stelem_Ref),DInstruction.Create(DOp.Ldc_I4_0),DInstruction.Create(DOp.Ldelem_Ref),DInstruction.Create(DOp.Ret));
        var model=new ProtectedCilEvaluator();model.ModelCall=delegate(IMethod method,object[] arguments,bool ctor,out object result){result=null;if(method!=getType)return false;result=((ProtectedCilEvaluator.TokenValue)arguments[0]).Operand;return true;};model.ModelTypeTest=delegate(ITypeDefOrRef expected,object value){return expected.FullName=="System.Type"?(bool?)(value is ITypeDefOrRef):null;};Check(Object.ReferenceEquals(model.Evaluate(array),Module.CorLibTypes.Int32.TypeDefOrRef),"metadata reference array uses validated model types");
    }
    private static int Main(string[] args)
    {
        try {new AssemblyDefUser("PureVmFixture",new Version(1,0,0,0)).Modules.Add(Module);Module.Types.Add(Type);Numeric();ObjectsAndBounds();AdditionalBoundaries();string result=new JavaScriptSerializer().Serialize(new {scope="Pure synthetic IL, CLR reference execution uses only generated test methods; no vendor assembly loaded",passed=true,assertions=checks});Console.WriteLine(result);if(args.Length>0)File.WriteAllText(args[0],result);return 0;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
