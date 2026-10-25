using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace Bridge.SfaPatch
{
    internal sealed class ProtectedResources
    {
        internal sealed class ProxyTarget
        {
            internal IMethod Target;
            internal bool CallVirtual;
        }
        internal readonly Dictionary<FieldDef,ProxyTarget> DelegateTargets=new Dictionary<FieldDef,ProxyTarget>();
        internal readonly Dictionary<FieldDef,Dictionary<FieldDef,int>> IntegerRoots=new Dictionary<FieldDef,Dictionary<FieldDef,int>>();
        internal readonly Dictionary<FieldDef,MethodDef> IntegerInitializers=new Dictionary<FieldDef,MethodDef>();
        internal readonly HashSet<MethodDef> BoundaryMethods=new HashSet<MethodDef>();
        internal readonly HashSet<MethodDef> ProvenSupportMethods=new HashSet<MethodDef>();
        internal MethodDef StringDecoder {get;private set;}
        internal string StringEntryShape {get;private set;}
        private readonly ModuleDefMD module;
        private readonly ProtectedCilEvaluator evaluator=new ProtectedCilEvaluator();
        private readonly Dictionary<FieldDef,object> staticFields=new Dictionary<FieldDef,object>();
        private readonly HashSet<TypeDef> initializing=new HashSet<TypeDef>();
        private readonly HashSet<TypeDef> initialized=new HashSet<TypeDef>();
        private readonly Dictionary<FieldDef,List<MethodDef>> writers=new Dictionary<FieldDef,List<MethodDef>>();
        private readonly HashSet<FieldDef> addressed=new HashSet<FieldDef>();
        private readonly Dictionary<IMethod,bool> frameworkSignatures=new Dictionary<IMethod,bool>();
        private readonly HashSet<MethodDef> evaluatedMethods=new HashSet<MethodDef>();
        private MethodDef flowInitializer;
        private int flowHits;
        private byte[] strings;
        private readonly Dictionary<int,string> stringTable=new Dictionary<int,string>();
        private readonly Dictionary<FieldDef,string> stringEntryRoles=new Dictionary<FieldDef,string>();

        internal ProtectedResources(ModuleDefMD input)
        {
            if(input==null) throw new InvalidDataException("Missing protected input.");module=input;
            evaluator.MaximumSteps=300000000;evaluator.MaximumAllocationBytes=64*1024*1024;
            evaluator.AllowMethod=delegate(MethodDef method){bool allowed=method.Module==module && method.HasBody;if(allowed)evaluatedMethods.Add(method);return allowed;};
            evaluator.ResolveMethod=ResolveMethod;evaluator.ResolveField=ResolveField;
            evaluator.ModelCall=Call;evaluator.ModelField=Field;evaluator.ModelTypeTest=TypeTest;
            IndexWrites();DiscoverStrings();DiscoverProxies();DiscoverIntegers();AuditBoundaries();
        }
        internal int? IntegerValue(IField root,IField instanceField)
        {
            FieldDef r=ResolveField(root),f=ResolveField(instanceField);Dictionary<FieldDef,int> values;int result;
            return r!=null && f!=null && IntegerRoots.TryGetValue(r,out values) && values.TryGetValue(f,out result)?(int?)result:null;
        }
        internal string DecodeString(int offset)
        {
            string value;if(!stringTable.TryGetValue(offset,out value)) throw new InvalidDataException("Invalid protected string offset.");return value;
        }
        internal bool CanModelSupportCall(MethodDef method)
        {
            if(method==null || method.Module!=module || BoundaryMethods.Contains(method)) return false;
            if(CompletionGuard(method)) {ProvenSupportMethods.Add(method);return true;}
            return ProvenSupportMethods.Contains(method);
        }
        private static void Require(bool condition,string reason) {if(!condition) throw new InvalidDataException("Protected resource analysis rejected: "+reason);}
        private MethodDef ResolveMethod(IMethod method)
        {
            MethodDef direct=method as MethodDef;if(direct!=null) return direct.Module==module?direct:null;
            if(method==null || method.DeclaringType==null || method.DeclaringType.DefinitionAssembly==null || module.Assembly==null || method.DeclaringType.DefinitionAssembly.FullName!=module.Assembly.FullName) return null;
            return module.GetTypes().SelectMany(t=>t.Methods).SingleOrDefault(m=>m.FullName==method.FullName);
        }
        private FieldDef ResolveField(IField field)
        {
            FieldDef direct=field as FieldDef;if(direct!=null) return direct.Module==module?direct:null;
            if(field==null || field.DeclaringType==null || field.DeclaringType.DefinitionAssembly==null || module.Assembly==null || field.DeclaringType.DefinitionAssembly.FullName!=module.Assembly.FullName) return null;
            return module.GetTypes().SelectMany(t=>t.Fields).SingleOrDefault(f=>f.FullName==field.FullName);
        }
        private static bool Bcl(ITypeDefOrRef type)
        {
            if(type==null || type.DefinitionAssembly==null || !(type.DefinitionAssembly.Name=="mscorlib" || type.DefinitionAssembly.Name=="System.Core" && type.FullName=="System.Security.Cryptography.AesCryptoServiceProvider")) return false;
            return type.DefinitionAssembly.PublicKeyOrToken!=null && type.DefinitionAssembly.PublicKeyOrToken.Token.ToString()=="b77a5c561934e089";
        }
        private static bool Is(IMethod method,string type,string name) {return method!=null && method.DeclaringType!=null && method.DeclaringType.FullName==type && method.Name==name && Bcl(method.DeclaringType);}
        private static readonly Dictionary<string,Type> FrameworkTypes=new Dictionary<string,Type> {
            {"System.Object",typeof(object)},{"System.String",typeof(string)},{"System.Type",typeof(Type)},
            {"System.Reflection.Assembly",typeof(System.Reflection.Assembly)},{"System.Reflection.AssemblyName",typeof(System.Reflection.AssemblyName)},
            {"System.Reflection.Module",typeof(System.Reflection.Module)},{"System.ModuleHandle",typeof(ModuleHandle)},
            {"System.Reflection.MemberInfo",typeof(System.Reflection.MemberInfo)},{"System.Reflection.MethodBase",typeof(System.Reflection.MethodBase)},
            {"System.Reflection.MethodInfo",typeof(System.Reflection.MethodInfo)},{"System.Reflection.FieldInfo",typeof(System.Reflection.FieldInfo)},
            {"System.Reflection.ParameterInfo",typeof(System.Reflection.ParameterInfo)},{"System.Delegate",typeof(Delegate)},
            {"System.Reflection.Emit.DynamicMethod",typeof(System.Reflection.Emit.DynamicMethod)},{"System.Reflection.Emit.ILGenerator",typeof(System.Reflection.Emit.ILGenerator)},
            {"System.IO.BinaryReader",typeof(BinaryReader)},{"System.IO.MemoryStream",typeof(MemoryStream)},{"System.IO.Stream",typeof(Stream)},
            {"System.Array",typeof(Array)},{"System.BitConverter",typeof(BitConverter)},{"System.Text.Encoding",typeof(Encoding)},
            {"System.Runtime.CompilerServices.RuntimeHelpers",typeof(System.Runtime.CompilerServices.RuntimeHelpers)},
            {"System.Threading.Monitor",typeof(System.Threading.Monitor)},
            {"System.Security.Cryptography.RSACryptoServiceProvider",typeof(System.Security.Cryptography.RSACryptoServiceProvider)},
            {"System.Collections.SortedList",typeof(System.Collections.SortedList)},{"System.Collections.Hashtable",typeof(System.Collections.Hashtable)},
            {"System.Collections.Generic.Dictionary`2<System.Int32,System.Int32>",typeof(Dictionary<int,int>)},
            {"System.Collections.Generic.List`1<System.Int32>",typeof(List<int>)},{"System.Collections.Generic.List`1<System.String>",typeof(List<string>)},
            {"System.Diagnostics.Debugger",typeof(System.Diagnostics.Debugger)},{"System.Diagnostics.StackFrame",typeof(System.Diagnostics.StackFrame)},
            {"System.Exception",typeof(Exception)},{"System.Math",typeof(Math)},{"System.Activator",typeof(Activator)},
            {"System.Runtime.Remoting.ObjectHandle",typeof(System.Runtime.Remoting.ObjectHandle)},{"System.IO.File",typeof(File)},{"System.IO.FileStream",typeof(FileStream)},
            {"System.Security.Cryptography.CryptoConfig",typeof(System.Security.Cryptography.CryptoConfig)},{"System.Security.Cryptography.HashAlgorithm",typeof(System.Security.Cryptography.HashAlgorithm)},
            {"System.Security.Cryptography.SymmetricAlgorithm",typeof(System.Security.Cryptography.SymmetricAlgorithm)},{"System.Security.Cryptography.SHA1",typeof(System.Security.Cryptography.SHA1)},
            {"System.Security.Cryptography.AesCryptoServiceProvider",typeof(System.Security.Cryptography.AesCryptoServiceProvider)},{"System.Security.Cryptography.AsymmetricAlgorithm",typeof(System.Security.Cryptography.AsymmetricAlgorithm)},
            {"System.Security.Cryptography.CryptoStream",typeof(System.Security.Cryptography.CryptoStream)},{"System.Security.Cryptography.MD5CryptoServiceProvider",typeof(System.Security.Cryptography.MD5CryptoServiceProvider)},
            {"System.Security.Cryptography.RijndaelManaged",typeof(System.Security.Cryptography.RijndaelManaged)}
        };
        private static readonly HashSet<string> BootstrapApis=new HashSet<string>(@"
System.Boolean System.IO.File::Exists(System.String)
System.Boolean System.Security.Cryptography.CryptoConfig::get_AllowOnlyFipsAlgorithms()
System.Boolean System.Security.Cryptography.RSACryptoServiceProvider::VerifyHash(System.Byte[],System.String,System.Byte[])
System.Byte[] System.IO.BinaryReader::ReadBytes(System.Int32)
System.Byte[] System.IO.MemoryStream::ToArray()
System.Byte[] System.Security.Cryptography.HashAlgorithm::get_Hash()
System.Byte[] System.Security.Cryptography.HashAlgorithm::TransformFinalBlock(System.Byte[],System.Int32,System.Int32)
System.Int32 System.IO.Stream::Read(System.Byte[],System.Int32,System.Int32)
System.Int32 System.Security.Cryptography.HashAlgorithm::TransformBlock(System.Byte[],System.Int32,System.Int32,System.Byte[],System.Int32)
System.Int32 System.String::get_Length()
System.Int64 System.IO.Stream::get_Length()
System.Int64 System.IO.Stream::get_Position()
System.Int64 System.Math::Min(System.Int64,System.Int64)
System.IO.Stream System.IO.BinaryReader::get_BaseStream()
System.IO.Stream System.Reflection.Assembly::GetManifestResourceStream(System.String)
System.Object System.Runtime.Remoting.ObjectHandle::Unwrap()
System.Reflection.Assembly System.Type::get_Assembly()
System.Reflection.AssemblyName System.Reflection.Assembly::GetName()
System.Runtime.Remoting.ObjectHandle System.Activator::CreateInstance(System.String,System.String)
System.Security.Cryptography.ICryptoTransform System.Security.Cryptography.SymmetricAlgorithm::CreateDecryptor(System.Byte[],System.Byte[])
System.Security.Cryptography.SHA1 System.Security.Cryptography.SHA1::Create()
System.String System.Reflection.Assembly::get_Location()
System.String System.Reflection.AssemblyName::get_Name()
System.String System.Security.Cryptography.CryptoConfig::MapNameToOID(System.String)
System.String System.String::Concat(System.String,System.String)
System.String System.Text.Encoding::GetString(System.Byte[])
System.Text.Encoding System.Text.Encoding::get_UTF8()
System.Type System.Type::GetTypeFromHandle(System.RuntimeTypeHandle)
System.UInt16 System.IO.BinaryReader::ReadUInt16()
System.UInt32 System.IO.BinaryReader::ReadUInt32()
System.Void System.Array::Reverse(System.Array)
System.Void System.Exception::.ctor(System.String)
System.Void System.IO.BinaryReader::.ctor(System.IO.Stream)
System.Void System.IO.BinaryReader::Close()
System.Void System.IO.FileStream::.ctor(System.String,System.IO.FileMode,System.IO.FileAccess,System.IO.FileShare)
System.Void System.IO.MemoryStream::.ctor()
System.Void System.IO.Stream::Close()
System.Void System.IO.Stream::set_Position(System.Int64)
System.Void System.IO.Stream::Write(System.Byte[],System.Int32,System.Int32)
System.Void System.Object::.ctor()
System.Void System.Security.Cryptography.AesCryptoServiceProvider::.ctor()
System.Void System.Security.Cryptography.AsymmetricAlgorithm::FromXmlString(System.String)
System.Void System.Security.Cryptography.CryptoStream::.ctor(System.IO.Stream,System.Security.Cryptography.ICryptoTransform,System.Security.Cryptography.CryptoStreamMode)
System.Void System.Security.Cryptography.CryptoStream::FlushFinalBlock()
System.Void System.Security.Cryptography.MD5CryptoServiceProvider::.ctor()
System.Void System.Security.Cryptography.RijndaelManaged::.ctor()
System.Void System.Security.Cryptography.RSACryptoServiceProvider::.ctor()
System.Void System.Security.Cryptography.RSACryptoServiceProvider::set_UseMachineKeyStore(System.Boolean)
System.Void System.Security.Cryptography.SymmetricAlgorithm::set_Mode(System.Security.Cryptography.CipherMode)
".Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);
        private void AuditBoundaries()
        {
            foreach(var root in BoundaryMethods) {
                var pending=new Queue<MethodDef>();var seen=new HashSet<MethodDef>();pending.Enqueue(root);bool verifies=false,readsAssembly=false;int budget=0;
                while(pending.Count>0) {
                    MethodDef method=pending.Dequeue();if(!seen.Add(method))continue;
                    Require(seen.Count<=256 && method.Module==module && method.HasBody,"unknown protection boundary body");
                    method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();var all=method.Body.Instructions;var reachable=Reachable(method);
                    foreach(var instruction in reachable) {
                        Require(++budget<=100000 && instruction.OpCode!=OpCodes.Calli && instruction.OpCode!=OpCodes.Jmp && instruction.OpCode!=OpCodes.Cpblk && instruction.OpCode!=OpCodes.Initblk && instruction.OpCode!=OpCodes.Localloc,"unbounded protection boundary");
                        if(instruction.OpCode==OpCodes.Stsfld || instruction.OpCode==OpCodes.Stfld) {FieldDef field=ResolveField(instruction.Operand as IField);Require(field!=null && (field.DeclaringType==StringDecoder.DeclaringType || field.DeclaringType.DeclaringType==StringDecoder.DeclaringType) && new[]{"System.Boolean","System.Security.Cryptography.RSACryptoServiceProvider","System.IO.BinaryReader"}.Contains(field.FieldSig.Type.FullName),"protection boundary writes outside its state");}
                        if(instruction.OpCode==OpCodes.Ldsflda || instruction.OpCode==OpCodes.Ldflda) {FieldDef field=ResolveField(instruction.Operand as IField);Require(field!=null && (field.DeclaringType==StringDecoder.DeclaringType || field.DeclaringType.DeclaringType==StringDecoder.DeclaringType),"protection boundary exposes foreign state");}
                        if(instruction.OpCode.OperandType!=OperandType.InlineMethod) continue;
                        var reference=instruction.Operand as IMethod;MethodDef local=ResolveMethod(reference);if(local!=null) {pending.Enqueue(local);continue;}
                        Require(reference!=null && BootstrapApis.Contains(reference.FullName) && FrameworkSignature(reference),"unsupported protection boundary API: "+(reference==null?"null":reference.FullName));
                        if(Is(reference,"System.Security.Cryptography.RSACryptoServiceProvider","VerifyHash")) verifies=true;
                        if(Is(reference,"System.Reflection.Assembly","get_Location")) readsAssembly=true;
                        int index=all.IndexOf(instruction);
                        if(Is(reference,"System.IO.FileStream",".ctor")) Require(index>=3 && all[index-3].OpCode==OpCodes.Ldc_I4 && (int)all[index-3].Operand==(int)FileMode.Open && all[index-2].OpCode==OpCodes.Ldc_I4 && (int)all[index-2].Operand==(int)FileAccess.Read && all[index-1].OpCode==OpCodes.Ldc_I4,"protection boundary opens a writable file");
                        if(Is(reference,"System.Activator","CreateInstance")) {
                            Require(index>=2 && all[index-2].OpCode==OpCodes.Ldstr && all[index-1].OpCode==OpCodes.Ldstr && (string)all[index-1].Operand=="System.Security.Cryptography.AesCryptoServiceProvider","unknown protection activation target");
                            var assembly=new System.Reflection.AssemblyName((string)all[index-2].Operand);Require(assembly.Name=="System.Core" && String.IsNullOrEmpty(assembly.CultureName) && BitConverter.ToString(assembly.GetPublicKeyToken()).Replace("-","").ToLowerInvariant()=="b77a5c561934e089","unknown protection activation assembly");
                        }
                    }
                }
                Require(verifies && readsAssembly,"unproved protection startup boundary");
            }
        }
        private static HashSet<Instruction> Reachable(MethodDef method)
        {
            var all=method.Body.Instructions;var pending=new Queue<Instruction>();var seen=new HashSet<Instruction>();pending.Enqueue(all[0]);foreach(var handler in method.Body.ExceptionHandlers) {pending.Enqueue(handler.HandlerStart);if(handler.FilterStart!=null)pending.Enqueue(handler.FilterStart);}
            while(pending.Count>0) {var instruction=pending.Dequeue();if(instruction==null || !seen.Add(instruction))continue;if(instruction.Operand is Instruction)pending.Enqueue((Instruction)instruction.Operand);var list=instruction.Operand as IList<Instruction>;if(list!=null)foreach(var target in list)pending.Enqueue(target);int index=all.IndexOf(instruction);if(instruction.OpCode.FlowControl!=FlowControl.Branch && instruction.OpCode.FlowControl!=FlowControl.Return && instruction.OpCode.FlowControl!=FlowControl.Throw && index+1<all.Count)pending.Enqueue(all[index+1]);}
            return seen;
        }
        private static string ReflectionTypeName(Type type)
        {
            if(type.IsByRef) return ReflectionTypeName(type.GetElementType())+"&";
            if(type.IsArray) return ReflectionTypeName(type.GetElementType())+"[]";
            if(type.IsGenericParameter) return (type.DeclaringMethod==null?"!":"!!")+type.GenericParameterPosition;
            if(type.IsGenericType) return type.GetGenericTypeDefinition().FullName+"<"+String.Join(",",type.GetGenericArguments().Select(ReflectionTypeName).ToArray())+">";
            return type.FullName;
        }
        private static string SignatureName(TypeSig type,GenericInstSig declaring)
        {
            var variable=type as GenericVar;
            if(variable!=null && declaring!=null && variable.Number<declaring.GenericArguments.Count) return declaring.GenericArguments[(int)variable.Number].FullName;
            if(type is ByRefSig) return SignatureName(type.Next,declaring)+"&";
            if(type is SZArraySig) return SignatureName(type.Next,declaring)+"[]";
            return type.FullName;
        }
        private bool FrameworkSignature(IMethod method)
        {
            if(method==null || method.MethodSig==null || !Bcl(method.DeclaringType) || method.MethodSig.ExplicitThis || method.MethodSig.ParamsAfterSentinel!=null && method.MethodSig.ParamsAfterSentinel.Count!=0) return false;
            bool cached;if(frameworkSignatures.TryGetValue(method,out cached)) return cached;
            Type actual;if(!FrameworkTypes.TryGetValue(method.DeclaringType.FullName,out actual)) return false;
            var specification=method.DeclaringType as TypeSpec;var arguments=specification==null?null:specification.TypeSig as GenericInstSig;
            string result=SignatureName(method.MethodSig.RetType,arguments);string[] parameters=method.MethodSig.Params.Select(p=>SignatureName(p,arguments)).ToArray();
            var flags=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Instance;
            IEnumerable<System.Reflection.MethodBase> methods=method.Name==".ctor"?actual.GetConstructors(flags).Cast<System.Reflection.MethodBase>():actual.GetMethods(flags).Where(m=>m.Name==method.Name.String).Cast<System.Reflection.MethodBase>();
            bool matched=methods.Any(m=>m.IsStatic!=method.MethodSig.HasThis && (m.IsGenericMethod?m.GetGenericArguments().Length:0)==method.MethodSig.GenParamCount && (m is System.Reflection.ConstructorInfo?"System.Void":ReflectionTypeName(((System.Reflection.MethodInfo)m).ReturnType))==result && m.GetParameters().Select(p=>ReflectionTypeName(p.ParameterType)).SequenceEqual(parameters));
            frameworkSignatures[method]=matched;return matched;
        }
        private void IndexWrites()
        {
            foreach(var method in module.GetTypes().SelectMany(t=>t.Methods)) if(method.HasBody) foreach(var instruction in method.Body.Instructions) {
                FieldDef field=ResolveField(instruction.Operand as IField);if(field==null) continue;
                if(instruction.OpCode==OpCodes.Stsfld || instruction.OpCode==OpCodes.Stfld) {List<MethodDef> list;if(!writers.TryGetValue(field,out list)) writers.Add(field,list=new List<MethodDef>());if(!list.Contains(method)) list.Add(method);}
                if(instruction.OpCode==OpCodes.Ldsflda || instruction.OpCode==OpCodes.Ldflda) addressed.Add(field);
            }
        }
        private void DiscoverStrings()
        {
            var candidates=module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.IsStatic && m.HasBody && m.MethodSig.RetType.FullName=="System.String" && m.MethodSig.Params.Count==1 && m.MethodSig.Params[0].ElementType==ElementType.I4 && m.Body.Instructions.Any(i=>Is(i.Operand as IMethod,"System.Reflection.Assembly","GetManifestResourceStream")) && m.Body.Instructions.Any(i=>Is(i.Operand as IMethod,"System.Text.Encoding","get_Unicode"))).ToList();
            Require(candidates.Count==1,"ambiguous string entry");StringDecoder=candidates[0];
            var instructions=StringDecoder.Body.Instructions;
            var resourceNames=new List<string>();
            for(int i=1;i<instructions.Count;i++) if(Is(instructions[i].Operand as IMethod,"System.Reflection.Assembly","GetManifestResourceStream")) {Require(instructions[i-1].OpCode==OpCodes.Ldstr,"indirect string resource name");resourceNames.Add((string)instructions[i-1].Operand);}
            Require(resourceNames.Count==1,"ambiguous string resource");
            var decoders=instructions.Select(i=>ResolveMethod(i.Operand as IMethod)).Where(m=>m!=null && m.IsStatic && m.MethodSig.RetType.ElementType==ElementType.Void && m.MethodSig.Params.Count==2 && m.MethodSig.Params[0].FullName=="System.Object" && m.MethodSig.Params[1].ElementType==ElementType.I4).Distinct().ToList();
            Require(decoders.Count==1,"ambiguous byte decoder");
            ProveOffsetIndependence(decoders[0]);
            var outputs=instructions.Select(i=>ResolveField(i.Operand as IField)).Where(f=>f!=null && f.IsStatic && f.FieldSig.Type.FullName=="System.Byte[]").Distinct().ToList();
            Require(outputs.Count==1,"ambiguous decoded string buffer");
            StringEntryShape=EntryShape(StringDecoder,decoders[0],resourceNames[0]);
            Require(StringEntryShape==StringEntryContract,"unrecognized string entry control flow");
            EnsureInitialized(StringDecoder.DeclaringType);
            foreach(var role in stringEntryRoles) {
                Require(!addressed.Contains(role.Key),"escaped string cache field");
                object initial;Require(staticFields.TryGetValue(role.Key,out initial),"unproved string cache initialization");
                if(role.Value=="System.Byte[]") Require(initial is byte[] && ((byte[])initial).Length==0,"string buffer bypasses resource decoder");
                if(role.Value=="System.Reflection.Assembly") Require(Object.ReferenceEquals(initial,module),"foreign initial string assembly");
                if(role.Value=="System.Object") Require(initial!=null,"missing string cache lock");
                if(role.Value=="System.Int32") Require(initial is int && (int)initial==0,"unknown string caller counter");
                if(role.Value.StartsWith("System.Collections.Generic.List`1<",StringComparison.Ordinal)) Require(initial==null,"prepopulated string cache");
            }
            byte[] raw=Resource(resourceNames[0]);evaluator.Evaluate(decoders[0],new MemoryStream(raw,false),0);
            foreach(var role in stringEntryRoles) {List<MethodDef> mutations;Require(writers.TryGetValue(role.Key,out mutations) && mutations.All(m=>m==StringDecoder || m==decoders[0] || m==StringDecoder.DeclaringType.FindStaticConstructor() || evaluatedMethods.Contains(m)),"mutable string cache field");}
            object value;Require(staticFields.TryGetValue(outputs[0],out value) && value is byte[],"missing decoder output");strings=(byte[])value;
            int cursor=0;
            while(cursor<strings.Length) {
                Require(cursor<=strings.Length-4,"truncated string record");int length=BitConverter.ToInt32(strings,cursor);Require(length>=0 && (length&1)==0 && length<=strings.Length-cursor-4,"invalid string record");
                stringTable.Add(cursor,Encoding.Unicode.GetString(strings,cursor+4,length));cursor=checked(cursor+4+length);
            }
            Require(stringTable.Count>0,"empty string resource");
        }
        private static void ProveOffsetIndependence(MethodDef decoder)
        {
            decoder.Body.SimplifyMacros(decoder.Parameters);decoder.Body.SimplifyBranches();var instructions=decoder.Body.Instructions;
            for(int i=0;i<instructions.Count;i++) {
                var argument=instructions[i].Operand as Parameter;if(argument==null || argument.Index!=1) continue;
                Require(instructions[i].OpCode==OpCodes.Ldarg && i+2<instructions.Count && instructions[i+1].OpCode==OpCodes.Ldc_I4 && (int)instructions[i+1].Operand==-1 && instructions[i+2].OpCode==OpCodes.Bne_Un,"string decoder depends on requested offset");
            }
        }
        private string EntryShape(MethodDef method,MethodDef decoder,string resource)
        {
            method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();
            var body=method.Body.Instructions.Where(i=>i.OpCode!=OpCodes.Nop).ToList();
            Func<Instruction,int> position=delegate(Instruction target) {
                if(target==null) return body.Count;int index=method.Body.Instructions.IndexOf(target);Require(index>=0,"invalid string branch");while(index<method.Body.Instructions.Count && method.Body.Instructions[index].OpCode==OpCodes.Nop)index++;return index==method.Body.Instructions.Count?body.Count:body.IndexOf(method.Body.Instructions[index]);
            };
            var roles=new Dictionary<FieldDef,string>();var lines=new List<string>();
            lines.Add("INIT "+method.Body.InitLocals);
            lines.Add("LOCALS "+String.Join("|",method.Body.Variables.Select(v=>v.Type.FullName).ToArray()));
            foreach(var instruction in body) {
                object operand=instruction.Operand;string argument="";
                if(operand is Instruction) argument="B"+position((Instruction)operand);
                else if(operand is IList<Instruction>) argument=String.Join(",",((IList<Instruction>)operand).Select(i=>"B"+position(i)).ToArray());
                else if(operand is Local) argument="L"+method.Body.Variables.IndexOf((Local)operand);
                else if(operand is Parameter) argument="A"+((Parameter)operand).Index;
                else if(instruction.OpCode.OperandType==OperandType.InlineMethod) {
                    var reference=(IMethod)operand;MethodDef local=ResolveMethod(reference);
                    if(local==decoder) argument="@decode";
                    else if(local!=null) {Require(NoOp(local),"unproved string entry support");ProvenSupportMethods.Add(local);argument="@noop";}
                    else {Require(FrameworkSignature(reference),"unknown string entry API");argument=reference.FullName;}
                } else if(instruction.OpCode.OperandType==OperandType.InlineField) {
                    FieldDef field=ResolveField((IField)operand);Require(field!=null && field.IsStatic && field.DeclaringType==method.DeclaringType,"foreign string cache field");
                    string role=field.FieldSig.Type.FullName;
                    Require(new[]{"System.Byte[]","System.Reflection.Assembly","System.Object","System.Int32","System.Collections.Generic.List`1<System.String>","System.Collections.Generic.List`1<System.Int32>"}.Contains(role),"unknown string cache role");
                    if(!roles.ContainsKey(field)) {Require(!roles.Values.Contains(role),"aliased string cache roles");roles.Add(field,role);stringEntryRoles.Add(field,role);}
                    argument="@"+role;
                } else if(operand is ITypeDefOrRef) {var type=(ITypeDefOrRef)operand;Require(Bcl(type),"foreign string entry type");argument=type.FullName;}
                else if(operand is string) argument=(string)operand==resource?"@resource":"\""+operand+"\"";
                else if(operand!=null) argument=Convert.ToString(operand,System.Globalization.CultureInfo.InvariantCulture);
                lines.Add(instruction.OpCode.Name+(argument.Length==0?"":" "+argument));
            }
            foreach(var handler in method.Body.ExceptionHandlers) {if(handler.CatchType!=null) Require(Bcl(handler.CatchType),"foreign string catch type");lines.Add("EH "+handler.HandlerType+" "+position(handler.TryStart)+" "+position(handler.TryEnd)+" "+position(handler.HandlerStart)+" "+position(handler.HandlerEnd)+" "+position(handler.FilterStart)+" "+(handler.CatchType==null?"":handler.CatchType.FullName));}
            return String.Join("\n",lines.ToArray()).TrimEnd();
        }
        private static bool NoOp(MethodDef method)
        {
            if(!method.IsStatic || !method.HasBody || method.MethodSig.Params.Count!=0 || method.MethodSig.RetType.ElementType!=ElementType.Void || method.Body.ExceptionHandlers.Count!=0) return false;
            var seen=new HashSet<Instruction>();Instruction current=method.Body.Instructions[0];
            while(current!=null && seen.Add(current)) {
                if(current.OpCode==OpCodes.Ret) return true;
                if(current.OpCode==OpCodes.Br || current.OpCode==OpCodes.Br_S) {current=current.Operand as Instruction;continue;}
                if(current.OpCode!=OpCodes.Nop) return false;int index=method.Body.Instructions.IndexOf(current);current=index+1<method.Body.Instructions.Count?method.Body.Instructions[index+1]:null;
            }
            return false;
        }
        private byte[] Resource(string name)
        {
            var resources=module.Resources.OfType<EmbeddedResource>().Where(r=>r.Name==name).ToList();Require(resources.Count==1,"missing or ambiguous resource");var reader=resources[0].CreateReader();Require(reader.Length<=16*1024*1024,"resource budget");evaluator.ChargeAllocation(reader.Length);return reader.ToArray();
        }
        private void EnsureInitialized(TypeDef type)
        {
            if(initialized.Contains(type) || initializing.Contains(type)) return;
            initializing.Add(type);
            try {MethodDef ctor=type.FindStaticConstructor();if(ctor!=null) evaluator.Evaluate(ctor);initialized.Add(type);}
            finally {initializing.Remove(type);}
        }
        private bool Field(IField reference,object instance,bool write,ref object value)
        {
            FieldDef field=ResolveField(reference);
            if(field==null) {
                if(reference!=null && reference.DeclaringType!=null && Bcl(reference.DeclaringType)) {
                    if(reference.DeclaringType.FullName=="System.String" && reference.Name=="Empty") {Require(!write && reference.FieldSig!=null && reference.FieldSig.Type.FullName=="System.String","invalid BCL string field");value="";return true;}
                    if(reference.DeclaringType.FullName=="System.IntPtr" && reference.Name=="Zero") {Require(!write && reference.FieldSig!=null && reference.FieldSig.Type.FullName=="System.IntPtr","invalid BCL pointer field");value=new ProtectedCilEvaluator.NativeInteger(0,8);return true;}
                    if(reference.DeclaringType.FullName=="System.Reflection.Emit.OpCodes") {Require(!write && reference.FieldSig!=null && reference.FieldSig.Type.FullName=="System.Reflection.Emit.OpCode" && typeof(System.Reflection.Emit.OpCodes).GetField(reference.Name.String,System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static)!=null,"invalid opcode field");value=reference.Name.String;return true;}
                }
                return false;
            }
            if(!field.IsStatic) return false;
            if(write) {staticFields[field]=value;return true;}
            EnsureInitialized(field.DeclaringType);
            if(staticFields.TryGetValue(field,out value)) return true;
            Require(initializing.Contains(field.DeclaringType) || (!writers.ContainsKey(field) && !addressed.Contains(field)),"unknown static field value");
            value=Default(field.FieldSig.Type);return true;
        }
        private static object Default(TypeSig type)
        {
            switch(type.ElementType) {case ElementType.Boolean:case ElementType.I1:case ElementType.U1:case ElementType.I2:case ElementType.U2:case ElementType.I4:case ElementType.U4:return 0;case ElementType.I8:case ElementType.U8:return 0L;case ElementType.R4:return 0f;case ElementType.R8:return 0d;default:return null;}
        }
        // Complete admitted string-cache CFG; role names bind current metadata.
        private const string StringEntryContract=@"INIT True
LOCALS System.Reflection.MethodBase|System.Boolean|System.String|System.Reflection.AssemblyName[]|System.Int32|System.Reflection.AssemblyName|System.Object|System.Boolean|System.Int32|System.String|System.Byte[]|System.String
ldsfld @System.Byte[]
ldlen
brtrue B12
newobj System.Void System.Collections.Generic.List`1<System.String>::.ctor()
stsfld @System.Collections.Generic.List`1<System.String>
newobj System.Void System.Collections.Generic.List`1<System.Int32>::.ctor()
stsfld @System.Collections.Generic.List`1<System.Int32>
ldsfld @System.Reflection.Assembly
ldstr @resource
callvirt System.IO.Stream System.Reflection.Assembly::GetManifestResourceStream(System.String)
ldarg A0
call @decode
ldsfld @System.Int32
ldc.i4 75
bge B68
ldc.i4 1
newobj System.Void System.Diagnostics.StackFrame::.ctor(System.Int32)
callvirt System.Reflection.MethodBase System.Diagnostics.StackFrame::GetMethod()
stloc L0
ldsfld @System.Reflection.Assembly
ldloc L0
callvirt System.Type System.Reflection.MemberInfo::get_DeclaringType()
callvirt System.Reflection.Assembly System.Type::get_Assembly()
call System.Boolean System.Reflection.Assembly::op_Inequality(System.Reflection.Assembly,System.Reflection.Assembly)
brfalse B64
ldc.i4 0
stloc L1
ldloc L0
callvirt System.Type System.Reflection.MemberInfo::get_DeclaringType()
callvirt System.Reflection.Assembly System.Type::get_Assembly()
callvirt System.Reflection.AssemblyName System.Reflection.Assembly::GetName()
callvirt System.String System.Reflection.AssemblyName::get_Name()
stloc L2
ldsfld @System.Reflection.Assembly
callvirt System.Reflection.AssemblyName[] System.Reflection.Assembly::GetReferencedAssemblies()
stloc L3
ldc.i4 0
stloc L4
br B55
ldloc L3
ldloc L4
ldelem.ref
stloc L5
ldloc L2
ldloc L5
callvirt System.String System.Reflection.AssemblyName::get_Name()
call System.Boolean System.String::op_Equality(System.String,System.String)
brfalse B51
ldc.i4 1
stloc L1
br B60
ldloc L4
ldc.i4 1
add
stloc L4
ldloc L4
ldloc L3
ldlen
conv.i4
blt B39
ldloc L1
brtrue B64
newobj System.Void System.Exception::.ctor()
throw
ldsfld @System.Int32
ldc.i4 1
add
stsfld @System.Int32
ldsfld @System.Object
stloc L6
ldc.i4 0
stloc L7
ldloc L6
ldloca L7
call System.Void System.Threading.Monitor::Enter(System.Object,System.Boolean&)
ldsfld @System.Byte[]
ldarg A0
call System.Int32 System.BitConverter::ToInt32(System.Byte[],System.Int32)
stloc L8
ldloc L8
ldsfld @System.Collections.Generic.List`1<System.Int32>
callvirt System.Int32 System.Collections.Generic.List`1<System.Int32>::get_Count()
bge B93
ldsfld @System.Collections.Generic.List`1<System.Int32>
ldloc L8
callvirt System.Int32 System.Collections.Generic.List`1<System.Int32>::get_Item(System.Int32)
ldarg A0
bne.un B93
ldsfld @System.Collections.Generic.List`1<System.String>
ldloc L8
callvirt System.String System.Collections.Generic.List`1<System.String>::get_Item(System.Int32)
stloc L9
leave B141
call @noop
ldloc L8
newarr System.Byte
stloc L10
ldsfld @System.Byte[]
ldarg A0
ldc.i4 4
add
ldloc L10
ldc.i4 0
ldloc L8
call System.Void System.Array::Copy(System.Array,System.Int32,System.Array,System.Int32,System.Int32)
call System.Text.Encoding System.Text.Encoding::get_Unicode()
ldloc L10
ldc.i4 0
ldloc L10
ldlen
conv.i4
callvirt System.String System.Text.Encoding::GetString(System.Byte[],System.Int32,System.Int32)
stloc L11
ldsfld @System.Collections.Generic.List`1<System.String>
ldloc L11
callvirt System.Void System.Collections.Generic.List`1<System.String>::Add(System.String)
ldsfld @System.Collections.Generic.List`1<System.Int32>
ldarg A0
callvirt System.Void System.Collections.Generic.List`1<System.Int32>::Add(System.Int32)
ldsfld @System.Collections.Generic.List`1<System.String>
callvirt System.Int32 System.Collections.Generic.List`1<System.String>::get_Count()
ldc.i4 1
sub
call System.Byte[] System.BitConverter::GetBytes(System.Int32)
ldc.i4 0
ldsfld @System.Byte[]
ldarg A0
ldc.i4 4
call System.Void System.Array::Copy(System.Array,System.Int32,System.Array,System.Int32,System.Int32)
ldloc L11
stloc L9
leave B141
pop
leave B139
ldloc L7
brfalse B138
ldloc L6
call System.Void System.Threading.Monitor::Exit(System.Object)
endfinally
ldstr """"
ret
ldloc L9
ret
EH Catch 93 132 132 134 143 System.Object
EH Finally 72 134 134 139 143";
        private sealed class Emitter
        {
            internal IMethod Target;
            internal readonly List<string> Operations=new List<string>();
            internal object[] Parameters;
            internal object ReturnType,Owner;
        }
        private void DiscoverProxies()
        {
            var candidates=module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody && m.IsStatic && m.MethodSig.Params.Count==1 && m.MethodSig.Params[0].FullName=="System.RuntimeTypeHandle" && m.Body.Instructions.Any(i=>Is(i.Operand as IMethod,"System.Delegate","CreateDelegate")) && m.Body.Instructions.Any(i=>Is(i.Operand as IMethod,"System.Reflection.Module","ResolveMethod")) && m.Body.Instructions.Any(i=>Is(i.Operand as IMethod,"System.Reflection.Assembly","GetManifestResourceStream"))).ToList();
            Require(candidates.Count==1,"ambiguous delegate initializer");
            var delegates=module.GetTypes().Where(t=>t.BaseType!=null && t.BaseType.FullName=="System.MulticastDelegate" && t.Fields.Any(f=>f.IsStatic && f.FieldSig.Type.FullName==t.FullName)).ToList();
            Require(delegates.Count>0 && delegates.Count<=10000,"delegate inventory");
            EnsureInitialized(candidates[0].DeclaringType);
            foreach(var type in delegates) evaluator.Evaluate(candidates[0],type);
            Require(DelegateTargets.Count>0,"no proven delegate bindings");
        }
        private void DiscoverIntegers()
        {
            foreach(var type in module.GetTypes().Where(t=>t.Fields.Count(f=>!f.IsStatic && f.FieldSig.Type.ElementType==ElementType.I4)>=8 && t.Fields.Where(f=>!f.IsStatic).All(f=>f.FieldSig.Type.ElementType==ElementType.I4))) {
                foreach(var root in type.Fields.Where(f=>f.IsStatic && f.FieldSig.Type.FullName==type.FullName)) {
                    List<MethodDef> assigned;
                    if(!writers.TryGetValue(root,out assigned) || assigned.Count!=1 || addressed.Contains(root)) continue;
                    MethodDef initialization=assigned[0];MethodDef cctor=type.FindStaticConstructor();
                    if(!initialization.IsStatic || initialization.MethodSig.Params.Count!=0 || initialization.MethodSig.RetType.ElementType!=ElementType.Void || cctor==null || !cctor.Body.Instructions.Any(i=>Object.ReferenceEquals(ResolveMethod(i.Operand as IMethod),initialization))) continue;
                    ProveInitializerFlow(cctor,initialization);
                    initializing.Add(type);
                    try {evaluator.Evaluate(initialization);initialized.Add(type);}
                    finally {initializing.Remove(type);}
                    object instance;
                    if(!staticFields.TryGetValue(root,out instance)) continue;
                    var model=instance as ProtectedCilEvaluator.ObjectValue;if(model==null || model.Type!=type) continue;
                    var values=new Dictionary<FieldDef,int>();
                    foreach(var entry in model.Fields) {
                        FieldDef field=ResolveField(entry.Key);if(field==null || field.IsStatic || field.FieldSig.Type.ElementType!=ElementType.I4 || !(entry.Value is int)) continue;
                        List<MethodDef> mutations;
                        Require(writers.TryGetValue(field,out mutations) && mutations.All(m=>m==initialization || m.IsInstanceConstructor && m.DeclaringType==type) && !addressed.Contains(field),"mutable dispatcher constant");
                        values.Add(field,(int)entry.Value);
                    }
                    if(values.Count>0) {IntegerRoots.Add(root,values);IntegerInitializers.Add(root,initialization);}
                }
            }
        }
        private static object Unwrap(object value)
        {
            var reference=value as ProtectedCilEvaluator.Reference;if(reference!=null) return reference.Value;
            var token=value as ProtectedCilEvaluator.TokenValue;return token==null?value:token.Operand;
        }
        private TypeDef TypeDefinition(object value)
        {
            value=Unwrap(value);TypeDef type=value as TypeDef;if(type!=null) return type;
            var signature=value as TypeSig;if(signature!=null) return signature.ToTypeDefOrRef().ResolveTypeDef();
            var reference=value as ITypeDefOrRef;return reference==null?null:reference.ResolveTypeDef();
        }
        private TypeSig TypeSignature(object value)
        {
            value=Unwrap(value);var signature=value as TypeSig;if(signature!=null) return signature;
            var reference=value as ITypeDefOrRef;Require(reference!=null,"missing metadata type");return reference.ToTypeSig();
        }
        private bool IsValueType(object value)
        {
            TypeSig signature=TypeSignature(value);
            if(signature.IsValueType) return true;
            string name=signature.FullName;
            return new[]{"System.DateTime","System.TimeSpan","System.Guid","System.Decimal","System.Reflection.Emit.OpCode","System.IntPtr","System.UIntPtr"}.Contains(name);
        }
        private ProxyTarget Binding(object delegateType,IMethod target,bool virtualCall)
        {
            TypeDef type=TypeDefinition(delegateType);Require(type!=null && type.BaseType!=null && type.BaseType.FullName=="System.MulticastDelegate","binding is not delegate metadata");
            MethodDef invoke=type.FindMethod("Invoke");Require(invoke!=null && target!=null && target.MethodSig!=null,"missing delegate signature");
            int needed=target.MethodSig.Params.Count+(target.MethodSig.HasThis?1:0);Require(invoke.MethodSig.Params.Count==needed,"delegate argument count");
            Require((invoke.MethodSig.RetType.ElementType==ElementType.Void)==(target.MethodSig.RetType.ElementType==ElementType.Void),"delegate return contract");
            return new ProxyTarget {Target=target,CallVirtual=virtualCall};
        }
        private void ProveInitializerFlow(MethodDef cctor,MethodDef initialization)
        {
            Require(cctor.Body.ExceptionHandlers.Count==0,"conditional constant initialization");
            flowInitializer=initialization;flowHits=0;
            try {
                var frame=evaluator.CreateFrame(cctor,new object[0]);int steps=0;
                while(!frame.Completed) {
                    Require(++steps<=10000,"constant initializer flow budget");Code code=frame.Method.Body.Instructions[frame.Pc].OpCode.Code;
                    Require(code!=Code.Ldsfld && code!=Code.Ldsflda && code!=Code.Ldfld && code!=Code.Ldflda && code!=Code.Stsfld && code!=Code.Stfld && code!=Code.Newobj && code!=Code.Ldloca && code!=Code.Ldarga,"runtime state affects constant initialization");
                    evaluator.Step(frame);
                }
                Require(flowHits==1,"constant initializer is not unconditional");
            } finally {flowInitializer=null;flowHits=0;}
        }
        private bool Call(IMethod method,object[] input,bool construct,out object value)
        {
            value=null;
            MethodDef local=ResolveMethod(method);
            if(flowInitializer!=null) {
                Require(!construct && local!=null && local.IsStatic && local.MethodSig.Params.Count==0 && local.MethodSig.RetType.ElementType==ElementType.Void && local.HasBody,"runtime dependency in initializer flow");
                if(local==flowInitializer) flowHits++;
                else if(CompletionGuard(local)) ProvenSupportMethods.Add(local);
                else {Require(local.DeclaringType==StringDecoder.DeclaringType,"unknown protection initialization boundary");BoundaryMethods.Add(local);}
                return true;
            }
            if(!construct && local!=null && CompletionGuard(local)) {ProvenSupportMethods.Add(local);return true;}
            if(method==null || method.DeclaringType==null || !Bcl(method.DeclaringType)) return false;
            Require(FrameworkSignature(method),"unknown framework method signature");
            object[] args=input.Select(Unwrap).ToArray();string type=method.DeclaringType.FullName,name=method.Name;
            if(type=="System.Object" && name==".ctor" && method.MethodSig.Params.Count==0) {if(construct)value=new object();return true;}
            if(type=="System.Type") {
                if(name=="GetTypeFromHandle") {value=args[0];return true;}
                if(name=="get_Assembly" || name=="get_Module") {ITypeDefOrRef metadata=args[0] as ITypeDefOrRef;Require(metadata!=null && metadata.Module==module && metadata.DefinitionAssembly!=null && metadata.DefinitionAssembly.FullName==module.Assembly.FullName,"foreign assembly context");value=module;return true;}
                if(name=="GetFields") {TypeDef target=TypeDefinition(args[0]);Require(target!=null && target.Module==module && target.Fields.Count<=10000 && (int)args[1]==(int)(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.GetField),"foreign reflected type or unsupported field selection");evaluator.ChargeAllocation(8L*target.Fields.Count);value=target.Fields.Where(f=>f.IsStatic && !f.IsPublic).Cast<object>().ToArray();return true;}
                if(name=="GetGenericArguments") {TypeDef target=TypeDefinition(args[0]);Require(target!=null && target.GenericParameters.Count==0,"generic delegate type");value=new object[0];return true;}
                if(name=="get_IsValueType") {value=IsValueType(args[0]);return true;}
                if(name=="MakeByRefType") {value=new ByRefSig(TypeSignature(args[0]));return true;}
            }
            if(type=="System.Reflection.Assembly") {
                if(name=="GetManifestResourceStream") {Require(Object.ReferenceEquals(args[0],module),"foreign resource assembly");value=new MemoryStream(Resource((string)args[1]),false);return true;}
                if(name=="GetName") {Require(Object.ReferenceEquals(args[0],module),"foreign assembly name");value=module.Assembly;return true;}
                if(name=="GetModules") {Require(Object.ReferenceEquals(args[0],module),"foreign module list");value=new object[]{module};return true;}
                if(name=="get_EntryPoint") {Require(Object.ReferenceEquals(args[0],module),"foreign entrypoint");value=module.ManagedEntryPoint;return true;}
            }
            if(type=="System.Reflection.AssemblyName") {
                var assembly=args[0] as AssemblyDef;Require(assembly==module.Assembly,"foreign assembly metadata");
                if(name=="GetPublicKeyToken") {evaluator.ChargeAllocation(assembly.PublicKeyToken.Data.Length);value=(byte[])assembly.PublicKeyToken.Data.Clone();return true;}
                if(name=="get_Name") {value=assembly.Name.String;return true;}
            }
            if(type=="System.Reflection.Module") {
                Require(Object.ReferenceEquals(args[0],module),"foreign module handle");
                if(name=="get_ModuleHandle") {value=module;return true;}
                if(name=="ResolveMethod") {Require(args.Length==4 && args[2] is object[] && args[3] is object[] && ((object[])args[2]).Length==0 && ((object[])args[3]).Length==0,"unsupported generic method resolution");value=module.ResolveToken(unchecked((uint)(int)args[1])) as IMethod;Require(value!=null,"invalid method token");return true;}
            }
            if(type=="System.ModuleHandle") {
                Require(Object.ReferenceEquals(args[0],module),"foreign cached module handle");
                if(name=="GetRuntimeTypeHandleFromMetadataToken" || name=="GetRuntimeFieldHandleFromMetadataToken") {value=module.ResolveToken(unchecked((uint)(int)args[1]));Require(value!=null,"invalid metadata handle token");return true;}
            }
            if(type=="System.Reflection.MemberInfo") {
                if(name=="get_MetadataToken") {var item=args[0] as IMDTokenProvider;Require(item!=null,"missing metadata token");value=unchecked((int)item.MDToken.Raw);return true;}
                if(name=="get_DeclaringType") {var member=args[0] as IMethod;Require(member!=null,"missing method declaring type");value=member.DeclaringType;return true;}
            }
            if(type=="System.Reflection.MethodBase") {
                var target=args[0] as IMethod;Require(target!=null,"missing method metadata");
                if(name=="get_IsStatic") {value=!target.MethodSig.HasThis;return true;}
                if(name=="GetParameters") {Require(target.MethodSig.Params.Count<=128,"parameter budget");evaluator.ChargeAllocation(8L*target.MethodSig.Params.Count);value=target.MethodSig.Params.Cast<object>().ToArray();return true;}
            }
            if(type=="System.Reflection.ParameterInfo" && name=="get_ParameterType") {value=args[0];return true;}
            if(type=="System.Reflection.MethodInfo") {
                if(name=="op_Equality") {value=Object.ReferenceEquals(args[0],args[1]);return true;}
                if(name=="get_ReturnType") {value=((IMethod)args[0]).MethodSig.RetType;return true;}
            }
            if(type=="System.Reflection.FieldInfo") {
                var field=args[0] as FieldDef;Require(field!=null && field.Module==module,"missing reflected field");
                if(name=="get_FieldType") {value=field.FieldSig.Type;return true;}
                if(name=="SetValue") {Require(args[1]==null && args[2] is ProxyTarget,"unsupported reflected field write");var binding=(ProxyTarget)args[2];DelegateTargets[field]=binding;staticFields[field]=binding;return true;}
            }
            if(type=="System.Delegate" && name=="CreateDelegate") {Require(args.Length==2 && args[1] is IMethod && !((IMethod)args[1]).MethodSig.HasThis,"unsupported static delegate binding");value=Binding(args[0],(IMethod)args[1],false);return true;}
            if(type=="System.Reflection.Emit.DynamicMethod") {
                if(construct && name==".ctor") {Require(args.Length==5 && args[0] is string && (string)args[0]=="" && args[2] is object[] && Convert.ToInt32(args[4])==1,"dynamic method signature");value=new Emitter {Parameters=(object[])args[2],ReturnType=args[1],Owner=args[3]};return true;}
                var emit=args[0] as Emitter;Require(emit!=null,"missing symbolic emitter");
                if(name=="GetILGenerator") {value=emit;return true;}
                if(name=="CreateDelegate") {
                    Require(emit.Target!=null,"missing emitted target");int count=emit.Parameters.Length;
                    Require(TypeDefinition(emit.Owner)==TypeDefinition(args[1]) && TypeSignature(emit.ReturnType).FullName==emit.Target.MethodSig.RetType.FullName,"emitted delegate identity");
                    int receiver=emit.Target.MethodSig.HasThis?1:0;
                    Require(count==emit.Target.MethodSig.Params.Count+receiver,"emitted parameter count");
                    for(int i=0;i<emit.Target.MethodSig.Params.Count;i++) Require(TypeSignature(emit.Parameters[i+receiver]).FullName==emit.Target.MethodSig.Params[i].FullName,"emitted parameter type");
                    if(receiver!=0) Require(TypeSignature(emit.Parameters[0]).FullName==(IsValueType(emit.Target.DeclaringType)?new ByRefSig(TypeSignature(emit.Target.DeclaringType)).FullName:"System.Object"),"emitted receiver type");
                    var expected=new List<string>();for(int i=0;i<count;i++) expected.Add(i<4?"Ldarg_"+i:"Ldarg_S:"+i);expected.Add("Tailcall");bool virtualCall=emit.Operations.Count>count+1 && emit.Operations[count+1]=="Callvirt";expected.Add(virtualCall?"Callvirt":"Call");expected.Add("Ret");Require(expected.SequenceEqual(emit.Operations),"unsupported emitted delegate body");
                    value=Binding(args[1],emit.Target,virtualCall);return true;
                }
            }
            if(type=="System.Reflection.Emit.ILGenerator" && name=="Emit") {
                var emit=args[0] as Emitter;Require(emit!=null && args[1] is string,"invalid symbolic emit");string opcode=(string)args[1];
                if(args.Length==3) {if(args[2] is IMethod) {Require(opcode=="Call" || opcode=="Callvirt","unexpected emitted method");emit.Target=(IMethod)args[2];}else {Require(opcode=="Ldarg_S" && args[2] is int,"unexpected emitted operand");opcode+=":"+args[2];}}
                Require(emit.Operations.Count<132,"emitted instruction budget");evaluator.ChargeAllocation(16);emit.Operations.Add(opcode);return true;
            }
            if(type=="System.IO.BinaryReader") {
                if(construct && name==".ctor") {Require(args.Length==1 && args[0] is Stream,"reader constructor");value=new BinaryReader((Stream)args[0]);return true;}
                var reader=args[0] as BinaryReader;Require(reader!=null,"missing owned reader");
                if(name=="get_BaseStream") {value=reader.BaseStream;return true;}
                if(name=="ReadBytes") {int count=(int)args[1];Require(count>=0 && count<=reader.BaseStream.Length-reader.BaseStream.Position,"reader allocation bounds");evaluator.ChargeAllocation(count);value=reader.ReadBytes(count);return true;}
                if(name=="ReadInt32") {value=reader.ReadInt32();return true;}
                if(name=="ReadUInt32") {value=unchecked((int)reader.ReadUInt32());return true;}
                if(name=="Close" || name=="Dispose") {reader.Close();return true;}
            }
            if(type=="System.IO.MemoryStream" && construct && name==".ctor") {Require(args.Length==1 && args[0] is byte[],"memory stream constructor");value=new MemoryStream((byte[])args[0],false);return true;}
            if(type=="System.IO.Stream") {
                var stream=args[0] as Stream;Require(stream!=null,"missing owned stream");
                if(name=="get_Length") {value=stream.Length;return true;}
                if(name=="set_Position") {stream.Position=Convert.ToInt64(args[1]);return true;}
                if(name=="Close" || name=="Dispose") {stream.Close();return true;}
            }
            if(type=="System.Array") {
                if(name=="Reverse") {Require(args.Length==1 && args[0] is Array,"array reverse");Array.Reverse((Array)args[0]);return true;}
                if(name=="Copy") {Require(args.Length==5,"array copy");Array.Copy((Array)args[0],(int)args[1],(Array)args[2],(int)args[3],(int)args[4]);return true;}
            }
            if(type=="System.Runtime.CompilerServices.RuntimeHelpers" && name=="InitializeArray") {
                var field=args[1] as FieldDef;Require(args[0] is Array && field!=null && field.HasFieldRVA && field.InitialValue!=null,"array initializer metadata");Array array=(Array)args[0];Require(Buffer.ByteLength(array)==field.InitialValue.Length,"array initializer length");Buffer.BlockCopy(field.InitialValue,0,array,0,field.InitialValue.Length);return true;
            }
            if(type=="System.Threading.Monitor") {if(name=="Enter") {if(input.Length==2) {var reference=input[1] as ProtectedCilEvaluator.Reference;Require(reference!=null,"monitor reference");reference.Value=1;}return true;}if(name=="Exit") return true;}
            if(type=="System.Security.Cryptography.RSACryptoServiceProvider" && name=="set_UseMachineKeyStore") return true;
            if(type=="System.Collections.SortedList" || type=="System.Collections.Hashtable") {if(construct && name==".ctor") {value=new object();return true;}}
            if(type=="System.Collections.Generic.Dictionary`2<System.Int32,System.Int32>") {
                if(construct && name==".ctor") {value=new Dictionary<int,int>();return true;}
                var dictionary=args[0] as Dictionary<int,int>;Require(dictionary!=null,"missing owned dictionary");if(name=="Add") {
                    Require(dictionary.Count<10000 && module.ResolveToken(unchecked((uint)(int)args[1])) is FieldDef && module.ResolveToken(unchecked((uint)((int)args[2]&0x3fffffff))) is IMethod,"invalid proxy table record");
                    evaluator.ChargeAllocation(48);dictionary.Add((int)args[1],(int)args[2]);return true;
                }if(name=="get_Item") {value=dictionary[(int)args[1]];return true;}
            }
            return false;
        }
        private bool CompletionGuard(MethodDef method)
        {
            if(!method.IsStatic || !method.HasBody || method.MethodSig.Params.Count!=0 || method.MethodSig.RetType.ElementType!=ElementType.Void || method.Body.ExceptionHandlers.Count!=0) return false;
            method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();
            var instructions=new List<Instruction>();var pending=new Queue<Instruction>();var seen=new HashSet<Instruction>();var all=method.Body.Instructions;
            pending.Enqueue(all[0]);
            while(pending.Count>0) {
                var item=pending.Dequeue();if(!seen.Add(item)) continue;
                if(item.OpCode!=OpCodes.Nop && item.OpCode!=OpCodes.Br) instructions.Add(item);
                if(item.Operand is Instruction) pending.Enqueue((Instruction)item.Operand);
                int index=all.IndexOf(item);
                if(item.OpCode.FlowControl!=FlowControl.Branch && item.OpCode.FlowControl!=FlowControl.Return && item.OpCode.FlowControl!=FlowControl.Throw && index+1<all.Count) pending.Enqueue(all[index+1]);
            }
            instructions=instructions.OrderBy(i=>all.IndexOf(i)).ToList();
            if(instructions.Count!=6 || instructions[0].OpCode!=OpCodes.Call || !Is(instructions[0].Operand as IMethod,"System.Diagnostics.Debugger","get_IsAttached") || !FrameworkSignature(instructions[0].Operand as IMethod) || instructions[1].OpCode!=OpCodes.Brfalse || instructions[1].Operand!=instructions[5] || instructions[2].OpCode!=OpCodes.Ldstr || instructions[3].OpCode!=OpCodes.Newobj || !Is(instructions[3].Operand as IMethod,"System.Exception",".ctor") || !FrameworkSignature(instructions[3].Operand as IMethod) || instructions[4].OpCode!=OpCodes.Throw || instructions[5].OpCode!=OpCodes.Ret) return false;
            // Only the successful completion path is relevant to constants read after initialization.
            return true;
        }
        private bool? TypeTest(ITypeDefOrRef type,object value)
        {
            if(!Bcl(type)) return null;
            if(type.FullName=="System.Type") return value is ITypeDefOrRef || value is TypeSig;
            if(type.FullName=="System.Reflection.FieldInfo") return value is IField;
            if(type.FullName=="System.Reflection.ParameterInfo") return value is TypeSig;
            if(type.FullName=="System.Reflection.AssemblyName") return value is AssemblyDef;
            if(type.FullName=="System.Reflection.Module") return Object.ReferenceEquals(value,module);
            if(type.FullName=="System.Reflection.MethodBase") return value is IMethod;
            if(type.FullName=="System.Reflection.MethodInfo") return value is IMethod;
            if(type.FullName=="System.Delegate") return value is ProxyTarget;
            if(type.FullName=="System.Reflection.Assembly") return Object.ReferenceEquals(value,module);
            if(type.FullName=="System.IO.Stream") return value is Stream;
            return null;
        }
    }
}
