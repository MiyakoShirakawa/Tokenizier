using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Bridge.SfaPatch;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

internal static class ProtectedSettingsRulesTests
{
    private sealed class Inputs
    {
        internal string Root;
        internal byte[] Gui,Core,Programming;
    }
    private static readonly List<object> Records=new List<object>();
    private static int count;
    private static bool vendorLoaded;
    private static string Hash(byte[] bytes) {using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    private static void Check(bool value,string label) {Records.Add(new {name=label,passed=value});if(!value)throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    private static void Reject(Action action,string label) {bool rejected=false;try {action();}catch(InvalidDataException){rejected=true;}Check(rejected,label);}
    private static Inputs Read()
    {
        string root=Environment.GetEnvironmentVariable("SFA_TEST_PROTECTED_ROOT");
        if(String.IsNullOrEmpty(root)) foreach(string start in new[]{Environment.CurrentDirectory,AppDomain.CurrentDomain.BaseDirectory}) {
            for(string cursor=Path.GetFullPath(start);cursor!=null;cursor=Path.GetDirectoryName(cursor)) {
                string candidate=Path.Combine(cursor,"IstaManualAuth/analysis/ista-45530-spcl");if(Directory.Exists(candidate)){root=candidate;break;}
            }
            if(root!=null)break;
        }
        if(root==null)throw new InvalidDataException("Set SFA_TEST_PROTECTED_ROOT to offline protected inputs.");
        return new Inputs {Root=Path.GetFullPath(root),Gui=File.ReadAllBytes(Path.Combine(root,"ISTAGUI.exe")),Core=File.ReadAllBytes(Path.Combine(root,"RheingoldCoreFramework.dll")),Programming=File.ReadAllBytes(Path.Combine(root,"RheingoldProgramming.dll"))};
    }
    private static bool Bcl(IMethod method,string type,string name) {return method!=null && method.DeclaringType!=null && method.DeclaringType.FullName==type && method.Name==name;}
    private static byte[] Write(ModuleDef module)
    {
        foreach(var method in module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody))method.Body.KeepOldMaxStack=true;
        var options=new ModuleWriterOptions(module) {Logger=DummyLogger.NoThrowInstance};options.MetadataOptions.Flags=MetadataFlags.PreserveAll;
        using(var output=new MemoryStream()){module.Write(output,options);return output.ToArray();}
    }
    private static byte[] Rewrite(byte[] bytes,Action<ModuleDefMD> mutation) {using(var module=ModuleDefMD.Load(bytes)){mutation(module);return Write(module);}}
    private static void Accept(Inputs inputs,byte[] gui,byte[] core,byte[] programming,string label)
    {
        var rules=NativeSettingsRules.Discover(gui,core,programming);
        Check(rules.RegistryLocations.SequenceEqual(new[]{0,1,2}),label);
        Check(rules.Identity==NativeSettingsRules.Identify(gui,core,programming),label+" binds exact inputs");
    }
    private static MethodDef BooleanReader(ModuleDefMD core,ProtectedResources resources)
    {
        var compareFields=new HashSet<FieldDef>(resources.DelegateTargets.Where(p=>Bcl(p.Value.Target,"System.String","Compare")).Select(p=>p.Key));
        return core.GetTypes().SelectMany(t=>t.Methods).Single(m=>m.IsStatic && m.HasBody && m.MethodSig.RetType.ElementType==ElementType.Boolean && m.MethodSig.Params.Count==2 && m.MethodSig.Params[0].ElementType==ElementType.String && m.MethodSig.Params[1].ElementType==ElementType.Boolean && m.Body.Instructions.Any(i=>compareFields.Contains(i.Operand as FieldDef)));
    }
    private static TypeDef Settings(ModuleDefMD core,out FieldDef ignore)
    {
        var resources=new ProtectedResources(core);MethodDef boolean=BooleanReader(core,resources);
        MethodDef resolver=boolean.Body.Instructions.Select(i=>i.Operand as MethodDef).Where(m=>m!=null && m.IsStatic && m.MethodSig.RetType.ElementType==ElementType.String && m.MethodSig.Params.Count==3 && m.MethodSig.Params[2].ElementType==ElementType.Boolean).Distinct().Single();
        ignore=resolver.Body.Instructions.Select(i=>i.Operand as FieldDef).Where(f=>f!=null && f.FieldSig.Type.FullName=="System.Nullable`1<System.Boolean>").Distinct().Single();return boolean.DeclaringType;
    }
    private static List<MethodDef> BoundaryClosure(ModuleDefMD module,ProtectedResources resources)
    {
        var pending=new Queue<MethodDef>(resources.BoundaryMethods);var seen=new HashSet<MethodDef>();
        while(pending.Count>0){var method=pending.Dequeue();if(!seen.Add(method))continue;foreach(var instruction in method.Body.Instructions){var local=instruction.Operand as MethodDef;if(local!=null && local.Module==module)pending.Enqueue(local);}}
        return seen.ToList();
    }
    private static Instruction ProxySite(ModuleDefMD module,ProtectedResources resources,out FieldDef field,out MethodDef invoker)
    {
        var excluded=new HashSet<TypeDef>(resources.DelegateTargets.Keys.Select(f=>f.DeclaringType));excluded.Add(resources.StringDecoder.DeclaringType);foreach(var root in resources.IntegerRoots.Keys)excluded.Add(root.DeclaringType);
        foreach(var method in module.GetTypes().Where(t=>!excluded.Contains(t)).SelectMany(t=>t.Methods).Where(m=>m.HasBody)){var body=method.Body.Instructions;for(int index=1;index<body.Count;index++){
            field=body[index-1].Operand as FieldDef;invoker=body[index].Operand as MethodDef;
            if(body[index-1].OpCode==OpCodes.Ldsfld && body[index].OpCode==OpCodes.Call && field!=null && resources.DelegateTargets.ContainsKey(field) && invoker!=null && invoker.DeclaringType==field.DeclaringType)return body[index];
        }}field=null;invoker=null;throw new InvalidDataException("No protected proxy callsite fixture.");
    }
    private static int Offset(byte[] bytes,uint rva)
    {
        int pe=BitConverter.ToInt32(bytes,0x3c),table=pe+24+BitConverter.ToUInt16(bytes,pe+20),sections=BitConverter.ToUInt16(bytes,pe+6);
        for(int index=0;index<sections;index++){int section=table+40*index;uint address=BitConverter.ToUInt32(bytes,section+12),size=BitConverter.ToUInt32(bytes,section+16);if(rva>=address && rva-address<size)return checked((int)(BitConverter.ToUInt32(bytes,section+20)+rva-address));}
        throw new InvalidDataException("Test method RVA is not file-backed.");
    }
    private static byte[] PatchOpcode(byte[] bytes,MethodDef method,Instruction instruction,OpCode opcode)
    {
        if(instruction.OpCode.Size!=1 || opcode.Size!=1 || instruction.OpCode.OperandType!=opcode.OperandType)throw new InvalidDataException("Test patch must preserve instruction size.");
        byte[] output=(byte[])bytes.Clone();int body=Offset(output,(uint)method.RVA);int header=(output[body]&3)==2?1:(BitConverter.ToUInt16(output,body)>>12)*4;
        int position=checked(body+header+(int)instruction.Offset);if(output[position]!=(byte)instruction.OpCode.Value)throw new InvalidDataException("Test opcode does not match source bytes.");output[position]=(byte)opcode.Value;return output;
    }
    private static byte[] Version(byte[] bytes,string old)
    {
        byte[] output=(byte[])bytes.Clone(),search=Encoding.Unicode.GetBytes(old),replace=Encoding.Unicode.GetBytes(new String(old.Select(c=>Char.IsDigit(c)?'2':c).ToArray()));int changed=0;
        for(int offset=0;offset+search.Length<=output.Length;offset++)if(search.Select((value,index)=>output[offset+index]==value).All(v=>v)){Array.Copy(replace,0,output,offset,replace.Length);offset+=search.Length-1;changed++;}
        for(int offset=0;offset+24<=output.Length;offset++)if(BitConverter.ToUInt32(output,offset)==0xfeef04bd){foreach(int field in new[]{8,12,16,20})Array.Copy(BitConverter.GetBytes((uint)0x00020002),0,output,offset+field,4);}
        Check(changed>0,"protected fixture file version changed");return output;
    }
    private static void ResourceCases(Inputs input)
    {
        foreach(var bytes in new[]{input.Core,input.Programming})using(var module=ModuleDefMD.Load(bytes)){
            var resources=new ProtectedResources(module);
            Check(resources.StringDecoder!=null && resources.DelegateTargets.Count>0,"protected resources recovered from raw "+module.Assembly.Name);
            Check(resources.IntegerRoots.Count>0,"protected dispatcher constants proved from raw "+module.Assembly.Name);
            ProtectedSemanticNormalizer.Apply(module,resources);Check(true,"baseline protected normalization succeeds for "+module.Assembly.Name);
            FieldDef field=resources.DelegateTargets.Keys.First();Check(resources.DelegateTargets[field].Target!=null,"delegate target has metadata identity");
            string resource=resources.StringDecoder.Body.Instructions.Select(i=>i.Operand as string).First(s=>s!=null && module.Resources.Any(r=>r.Name==s));
            module.Resources.Remove(module.Resources.Single(r=>r.Name==resource));Reject(delegate{new ProtectedResources(module);},"missing encrypted string resource rejected");
        }
        using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);var excluded=new HashSet<TypeDef>(resources.DelegateTargets.Keys.Select(f=>f.DeclaringType));excluded.Add(resources.StringDecoder.DeclaringType);foreach(var root in resources.IntegerRoots.Keys)excluded.Add(root.DeclaringType);var methods=module.GetTypes().Where(t=>!excluded.Contains(t)).SelectMany(t=>t.Methods).Where(m=>m.HasBody).ToList();FieldDef selected=null;MethodDef invoker=null;
            foreach(var method in methods){var body=method.Body.Instructions;for(int index=1;index<body.Count;index++){
                var field=body[index-1].Operand as FieldDef;var call=body[index].Operand as MethodDef;
                if(body[index-1].OpCode==OpCodes.Ldsfld && body[index].OpCode==OpCodes.Call && field!=null && resources.DelegateTargets.ContainsKey(field) && call!=null && call.DeclaringType==field.DeclaringType){selected=field;invoker=call;break;}
            }if(invoker!=null)break;}
            Check(selected!=null && invoker!=null,"proxy invoker selected from live callsite");invoker.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Ldnull));
            Reject(delegate{ProtectedSemanticNormalizer.Apply(module,resources);},"proxy invoker with extra stack operation rejected");
        }
        using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);var getter=resources.StringDecoder.Body.Instructions.First(i=>Bcl(i.Operand as IMethod,"System.Reflection.Assembly","GetManifestResourceStream"));var method=(IMethod)getter.Operand;
            getter.Operand=new MemberRefUser(module,method.Name,method.MethodSig,new TypeRefUser(module,"System.Reflection","Assembly",new AssemblyRefUser("Unknown.Framework",new Version(1,0,0,0))));
            Reject(delegate{new ProtectedResources(module);},"same-named resource API from unknown scope rejected");
        }
        using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);var entry=resources.StringDecoder;
            foreach(var instruction in entry.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()){
                int index=entry.Body.Instructions.IndexOf(instruction);entry.Body.Instructions.Insert(index,Instruction.Create(OpCodes.Pop));entry.Body.Instructions.Insert(index+1,Instruction.Create(OpCodes.Ldnull));
            }
            Reject(delegate{new ProtectedResources(module).DecodeString(0);},"string entry return semantics mutation refused");
        }
        using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);var call=resources.StringDecoder.Body.Instructions.First(i=>Bcl(i.Operand as IMethod,"System.Reflection.Assembly","GetManifestResourceStream"));var original=(IMethod)call.Operand;
            MethodSig wrong=original.MethodSig.HasThis?MethodSig.CreateInstance(module.CorLibTypes.Object,original.MethodSig.Params.ToArray()):MethodSig.CreateStatic(module.CorLibTypes.Object,original.MethodSig.Params.ToArray());call.Operand=new MemberRefUser(module,original.Name,wrong,original.DeclaringType);
            Reject(delegate{new ProtectedResources(module).DecodeString(0);},"same-named BCL resource API with invalid signature refused");
        }
        using(var module=ModuleDefMD.Load(input.Core)){
            int changed=0;foreach(var method in module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody))foreach(var call in method.Body.Instructions.Where(i=>Bcl(i.Operand as IMethod,"System.IO.BinaryReader","ReadBytes"))){var original=(IMethod)call.Operand;call.Operand=new MemberRefUser(module,original.Name,MethodSig.CreateInstance(module.CorLibTypes.Object,original.MethodSig.Params.ToArray()),original.DeclaringType);changed++;}
            Check(changed>0,"byte decoder signature fixture actually changed");
            Reject(delegate{new ProtectedResources(module);},"same-named byte decoder BCL call with invalid signature refused");
        }
        using(var module=ModuleDefMD.Load(input.Core)){
            int changed=0;foreach(var method in module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody)){var body=method.Body.Instructions;for(int index=1;index<body.Count;index++)if(Bcl(body[index].Operand as IMethod,"System.IO.BinaryReader","ReadBytes")){Code code=body[index-1].OpCode.Code;if(code!=Code.Ldarg && code!=Code.Ldarg_1 && code!=Code.Ldloc && code!=Code.Ldloc_S)continue;body[index-1].OpCode=OpCodes.Ldc_I4;body[index-1].Operand=Int32.MaxValue;changed++;}}
            Check(changed>0,"oversized decoder allocation fixture actually changed");Reject(delegate{new ProtectedResources(module);},"oversized modeled ReadBytes refused before allocation");
        }
        foreach(string mutation in new[]{"writable-file","unknown-activation","registry-write","foreign-state"})using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);var closure=BoundaryClosure(module,resources);Check(closure.Count>0,"audited boundary fixture found: "+mutation);
            if(mutation=="writable-file") {var method=closure.First(m=>m.Body.Instructions.Any(i=>Bcl(i.Operand as IMethod,"System.IO.FileStream",".ctor")));var body=method.Body.Instructions;int index=body.ToList().FindIndex(i=>Bcl(i.Operand as IMethod,"System.IO.FileStream",".ctor"));Check(body[index-2].OpCode==OpCodes.Ldc_I4,"boundary access flag selected by actual ctor call");body[index-2].Operand=(int)FileAccess.Write;}
            else if(mutation=="unknown-activation") {var method=closure.First(m=>m.Body.Instructions.Any(i=>Bcl(i.Operand as IMethod,"System.Activator","CreateInstance")));var body=method.Body.Instructions;int index=body.ToList().FindIndex(i=>Bcl(i.Operand as IMethod,"System.Activator","CreateInstance"));Check(body[index-1].OpCode==OpCodes.Ldstr,"activation type selected by actual call");body[index-1].Operand="Unknown.Component.MustNotExecute";}
            else if(mutation=="registry-write") {var method=resources.BoundaryMethods.First();var api=new MemberRefUser(module,"SetValue",MethodSig.CreateStatic(module.CorLibTypes.Void,module.CorLibTypes.String,module.CorLibTypes.String,module.CorLibTypes.Object),new TypeRefUser(module,"Microsoft.Win32","Registry",module.CorLibTypes.AssemblyRef));foreach(var instruction in new[]{Instruction.Create(OpCodes.Call,api),Instruction.Create(OpCodes.Ldstr,"never executed"),Instruction.Create(OpCodes.Ldstr,"Probe"),Instruction.Create(OpCodes.Ldstr,"HKEY_CURRENT_USER\\Software\\SfaOfflineFixture")})method.Body.Instructions.Insert(0,instruction);}
            else {var field=new FieldDefUser("ForeignFixtureState",new FieldSig(module.CorLibTypes.Boolean),dnlib.DotNet.FieldAttributes.Static|dnlib.DotNet.FieldAttributes.Private);module.GlobalType.Fields.Add(field);var method=resources.BoundaryMethods.First();method.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Stsfld,field));method.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Ldc_I4_0));}
            Reject(delegate{new ProtectedResources(module);},"unrelated bootstrap behavior refused: "+mutation);
        }
        foreach(bool inner in new[]{false,true})using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);FieldDef field;MethodDef invoker;Instruction site=ProxySite(module,resources,out field,out invoker);
            Instruction call=inner?invoker.Body.Instructions.First(i=>i.OpCode==OpCodes.Callvirt):site;var method=(IMethod)call.Operand;var type=method.DeclaringType;
            call.Operand=new MemberRefUser(module,method.Name,method.MethodSig,new TypeRefUser(module,type.Namespace,type.Name,new AssemblyRefUser("External.SameName",new Version(1,0,0,0))));
            Reject(delegate{ProtectedSemanticNormalizer.Apply(module,resources);},inner?"foreign same-name Invoke scope refused":"foreign same-name proxy invoker scope refused");
        }
    }
    private static void DiscoveryCases(Inputs input)
    {
        Accept(input,input.Gui,input.Core,input.Programming,"raw protected original settings rules");
        string version=FileVersionInfo.GetVersionInfo(Path.Combine(input.Root,"ISTAGUI.exe")).FileVersion;Accept(input,Version(input.Gui,version),input.Core,input.Programming,"arbitrary GUI display version accepted");
        byte[] rewritten=Rewrite(input.Core,delegate(ModuleDefMD module){});Accept(input,input.Gui,rewritten,input.Programming,"metadata-preserving protected rewrite accepted");
        byte[] resourceRename=Rewrite(input.Core,delegate(ModuleDefMD module){var names=module.Resources.OfType<EmbeddedResource>().Select((resource,index)=>new {Old=resource.Name.String,New="Offline.Resource."+index}).ToDictionary(p=>p.Old,p=>p.New);foreach(var method in module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody))foreach(var instruction in method.Body.Instructions)if(instruction.OpCode==OpCodes.Ldstr && names.ContainsKey((string)instruction.Operand))instruction.Operand=names[(string)instruction.Operand];foreach(var resource in module.Resources.OfType<EmbeddedResource>())resource.Name=names[resource.Name];});
        Accept(input,input.Gui,resourceRename,input.Programming,"resource names and actual references changed together");
        using(var module=ModuleDefMD.Load(input.Core)){
            var resources=new ProtectedResources(module);MethodDef reader=BooleanReader(module,resources);var compare=resources.DelegateTargets.Where(p=>Bcl(p.Value.Target,"System.String","Compare")).Select(p=>p.Key).ToList();var body=reader.Body.Instructions;
            Instruction literal=null;for(int index=0;index<body.Count-1;index++)if(body[index].OpCode==OpCodes.Ldc_I4_5 && compare.Contains(body[index+1].Operand as FieldDef)){literal=body[index];break;}
            Check(literal!=null,"boolean comparison selected through recovered delegate");byte[] changed=PatchOpcode(input.Core,reader,literal,OpCodes.Ldc_I4_3);Reject(delegate{NativeSettingsRules.Discover(input.Gui,changed,input.Programming);},"protected boolean comparison mutation refused");
            var targetTokens=new HashSet<uint>(resources.DelegateTargets.Values.Select(p=>p.Target.MDToken.Raw));uint before=reader.MDToken.Raw;MethodDef other=reader.DeclaringType.Methods.First(m=>m!=reader && !m.IsConstructor && !targetTokens.Contains(m.MDToken.Raw));Check(!targetTokens.Contains(before),"reader token does not occur in proxy ciphertext");
            uint previous=reader.Rid;reader.Rid=other.Rid;other.Rid=previous;byte[] reordered=Write(module);using(var after=ModuleDefMD.Load(reordered)){Check(after.GetTypes().SelectMany(t=>t.Methods).Single(m=>m.FullName==reader.FullName).MDToken.Raw!=before,"reader metadata token actually changed");}
            Accept(input,input.Gui,reordered,input.Programming,"self-consistent direct method token remapping accepted");
        }
        byte[] missing=Rewrite(input.Core,delegate(ModuleDefMD module){module.Resources.Clear();});Reject(delegate{NativeSettingsRules.Discover(input.Gui,missing,input.Programming);},"missing protected resources stop discovery");
        byte[] mutable=Rewrite(input.Core,delegate(ModuleDefMD module){FieldDef field;var type=Settings(module,out field);var method=new MethodDefUser("UnexpectedWriter",MethodSig.CreateStatic(module.CorLibTypes.Void),dnlib.DotNet.MethodAttributes.Static|dnlib.DotNet.MethodAttributes.Public);method.Body=new CilBody();method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldsflda,field));method.Body.Instructions.Add(Instruction.Create(OpCodes.Initobj,field.FieldSig.Type.ToTypeDefOrRef()));method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));type.Methods.Add(method);});Reject(delegate{NativeSettingsRules.Discover(input.Gui,mutable,input.Programming);},"extra IGNORE state writer refused");
        byte[] bootstrap=Rewrite(input.Core,delegate(ModuleDefMD module){FieldDef field;var type=Settings(module,out field);var initializer=type.FindStaticConstructor();var helper=new MethodDefUser("UnexpectedStartup",MethodSig.CreateStatic(module.CorLibTypes.Void),dnlib.DotNet.MethodAttributes.Static|dnlib.DotNet.MethodAttributes.Private);helper.Body=new CilBody();var api=new MemberRefUser(module,"SetValue",MethodSig.CreateStatic(module.CorLibTypes.Void,module.CorLibTypes.String,module.CorLibTypes.String,module.CorLibTypes.Object),new TypeRefUser(module,"Microsoft.Win32","Registry",module.CorLibTypes.AssemblyRef));helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr,"HKEY_CURRENT_USER\\Software\\SfaOfflineFixture"));helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr,"Probe"));helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr,"never executed"));helper.Body.Instructions.Add(Instruction.Create(OpCodes.Call,api));helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));type.Methods.Add(helper);initializer.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Call,helper));});Reject(delegate{NativeSettingsRules.Discover(input.Gui,bootstrap,input.Programming);},"protected constructor cannot admit a new Registry.SetValue bootstrap");
        Reject(delegate{NativeSettingsRules.Discover(input.Gui,new byte[]{1,2,3},input.Programming);},"malformed protected input refused");
    }
    private static void MetadataCases(Inputs input)
    {
        using(var core=ModuleDefMD.Load(input.Core))using(var programming=ModuleDefMD.Load(input.Programming)){
            FieldDef ignore;TypeDef settings=Settings(core,out ignore);var cache=settings.Fields.Select(f=>f.FieldSig.Type as GenericInstSig).First(s=>s!=null && s.GenericType.FullName=="System.Collections.Concurrent.ConcurrentDictionary`2");TypeDef value=core.GetTypes().Single(t=>t.FullName==cache.GenericArguments[1].FullName);
            var targets=new[]{settings,value};var typeNames=targets.Select((type,index)=>new {Type=type,Old=type.FullName,Name="AnonymousType"+index}).ToArray();var members=new Dictionary<string,string>(StringComparer.Ordinal);var methods=new Dictionary<MethodDef,string>();var fields=new Dictionary<FieldDef,string>();
            foreach(var type in targets){foreach(var method in type.Methods.Where(m=>!m.IsConstructor)){string name="Method"+method.MDToken.Rid;members[method.FullName]=name;methods.Add(method,name);}foreach(var field in type.Fields){string name="Field"+field.MDToken.Rid;members[field.FullName]=name;fields.Add(field,name);}}
            foreach(var module in new[]{core,programming}){
                foreach(var reference in module.GetMemberRefs()){string name;if(members.TryGetValue(reference.FullName,out name))reference.Name=name;}
                foreach(var reference in module.GetTypeRefs()){var change=typeNames.SingleOrDefault(t=>t.Old==reference.FullName);if(change!=null){reference.Namespace="Offline.Native";reference.Name=change.Name;}}
            }
            foreach(var pair in methods)pair.Key.Name=pair.Value;foreach(var pair in fields)pair.Key.Name=pair.Value;foreach(var change in typeNames){change.Type.Namespace="Offline.Native";change.Type.Name=change.Name;}
            Accept(input,input.Gui,Write(core),Write(programming),"protected settings type/member/field names and cross-module references changed together");
        }
        using(var host=ModuleDefMD.Load(input.Gui))using(var core=ModuleDefMD.Load(input.Core))using(var programming=ModuleDefMD.Load(input.Programming)){
            Version version=new Version(7,2,9,4);string name=core.Assembly.Name.String;core.Assembly.Version=version;
            foreach(var module in new[]{host,core,programming})foreach(var reference in module.GetAssemblyRefs().Where(r=>r.Name==name))reference.Version=version;
            Accept(input,Write(host),Write(core),Write(programming),"arbitrary protected Core assembly version with coherent references accepted");
        }
    }
    private static int Main(string[] args)
    {
        try {
            AppDomain.CurrentDomain.AssemblyLoad+=delegate(object sender,AssemblyLoadEventArgs e){string name=e.LoadedAssembly.GetName().Name;if(name.StartsWith("Rheingold",StringComparison.Ordinal)||name=="ISTAGUI")vendorLoaded=true;};
            Inputs input=Read();string gui=Hash(input.Gui),core=Hash(input.Core),programming=Hash(input.Programming);string mode=args.Length>1?args[1]:"all";
            if(mode=="all" || mode=="resources")ResourceCases(input);
            if(mode=="all" || mode=="discovery")DiscoveryCases(input);
            if(mode=="all" || mode=="metadata")MetadataCases(input);
            Check(!vendorLoaded,"no vendor assembly loaded into CLR");Check(Hash(File.ReadAllBytes(Path.Combine(input.Root,"ISTAGUI.exe")))==gui && Hash(File.ReadAllBytes(Path.Combine(input.Root,"RheingoldCoreFramework.dll")))==core && Hash(File.ReadAllBytes(Path.Combine(input.Root,"RheingoldProgramming.dll")))==programming,"all protected input files unchanged");
            string result=new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(new {scope="Static protected PE/CIL and resource models; mutations remain in memory; no vendor execution",passed=true,assertions=count,tests=Records});if(args.Length>0)File.WriteAllText(args[0],result);Console.WriteLine("PASS "+count+" protected assertions");return 0;
        } catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
