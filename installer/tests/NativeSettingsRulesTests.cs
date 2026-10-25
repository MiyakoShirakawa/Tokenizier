using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.PE;
using Bridge.SfaPatch;

internal static class NativeSettingsFixture
{
    internal sealed class Inputs
    {
        internal string GuiPath,CorePath,ProgrammingPath;
        internal byte[] Gui,Core,Programming;
    }

    private static string Workspace()
    {
        foreach(string start in new[]{Environment.CurrentDirectory,AppDomain.CurrentDomain.BaseDirectory})
            for(string cursor=Path.GetFullPath(start);cursor!=null;cursor=Path.GetDirectoryName(cursor))
                if(Directory.Exists(Path.Combine(cursor,"analysis/ista-settings-discovery-feasibility-20261025"))) return cursor;
        throw new InvalidDataException("Set SFA_TEST_GUI, SFA_TEST_CORE and SFA_TEST_PROGRAMMING to offline input files.");
    }

    private static string InputPath(string name,string relative)
    {
        string value=Environment.GetEnvironmentVariable(name);
        if(String.IsNullOrEmpty(value)) value=Path.Combine(Workspace(),relative);
        if(!File.Exists(value)) throw new FileNotFoundException("Missing offline fixture input: "+name,value);
        return Path.GetFullPath(value);
    }

    internal static Inputs Read()
    {
        var result=new Inputs {
            GuiPath=InputPath("SFA_TEST_GUI","outputs/ista-installer-static-20261024/original/TesterGui/bin/Release/ISTAGUI.exe"),
            CorePath=InputPath("SFA_TEST_CORE","outputs/ista-installer-static-20261024/original/TesterGui/bin/Release/RheingoldCoreFramework.dll"),
            ProgrammingPath=InputPath("SFA_TEST_PROGRAMMING","IstaManualAuth/staging/20261021-native-json-adapter/inputs/originals/RheingoldProgramming.dll")
        };
        result.Gui=File.ReadAllBytes(result.GuiPath);result.Core=File.ReadAllBytes(result.CorePath);result.Programming=File.ReadAllBytes(result.ProgrammingPath);
        return result;
    }

    internal static void Write(string bin)
    {
        string destination=Path.GetFullPath(bin),temporaryRoot=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!destination.StartsWith(temporaryRoot,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Offline fixture destination must be inside the temporary directory.");
        Inputs input=Read();Directory.CreateDirectory(bin);
        File.WriteAllBytes(Path.Combine(bin,"ISTAGUI.exe"),input.Gui);
        File.WriteAllBytes(Path.Combine(bin,"RheingoldCoreFramework.dll"),input.Core);
        File.WriteAllBytes(Path.Combine(bin,"RheingoldProgramming.dll"),input.Programming);
    }

    internal static NativeSettingsRules ReadRules()
    {
        Inputs input=Read();return NativeSettingsRules.Discover(input.Gui,input.Core,input.Programming);
    }
}

internal static class NativeSettingsRulesTests
{
    private const string CoreType="BMW.Rheingold.CoreFramework.ConfigSettings";
    private const string KeyA="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion";
    private const string KeyB="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation";
    private static readonly List<object> Records=new List<object>();
    private static int count;

    private static string Hash(byte[] bytes)
    {
        using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }

    private static void Check(bool passed,string label)
    {
        Records.Add(new {name=label,passed=passed});
        if(!passed) throw new InvalidOperationException(label);
        count++;Console.WriteLine("PASS "+label);
    }

    private static MethodDef Method(ModuleDef module,string name)
    {
        return module.Find(CoreType,false).Methods.Single(m=>m.Name==name && (name!="getConfigStringAsBoolean" || m.MethodSig.Params.Count==2));
    }

    private static bool Calls(Instruction instruction,string declaringType,string methodName)
    {
        var method=instruction.Operand as IMethod;
        return method!=null && method.DeclaringType.FullName==declaringType && method.Name==methodName;
    }

    private static byte[] Rewrite(byte[] bytes,Action<ModuleDefMD> edit)
    {
        using(var module=ModuleDefMD.Load(bytes)) {
            edit(module);
            using(var output=new MemoryStream()) {module.Write(output);return output.ToArray();}
        }
    }

    private static NativeSettingsRules Accept(byte[] gui,byte[] core,byte[] programming,int[] locations,string label)
    {
        NativeSettingsRules rules=NativeSettingsRules.Discover(gui,core,programming);
        Check(rules!=null && rules.RegistryLocations.SequenceEqual(locations),label);
        Check(!String.IsNullOrEmpty(rules.Identity),label+" input identity");
        return rules;
    }

    private static void Reject(byte[] gui,byte[] core,byte[] programming,string label)
    {
        bool rejected=false;
        try {NativeSettingsRules.Discover(gui,core,programming);} catch(InvalidDataException) {rejected=true;}
        Check(rejected,label);
    }

    private static void DifferentRuleOrReject(byte[] gui,byte[] core,byte[] programming,int[] locations,string label)
    {
        bool correct=false;
        try {correct=NativeSettingsRules.Discover(gui,core,programming).RegistryLocations.SequenceEqual(locations);} catch(InvalidDataException) {correct=true;}
        Check(correct,label);
    }

    private static void RenameSettings(ModuleDefMD core,ModuleDefMD programming)
    {
        var targets=core.GetTypes().Where(t=>t.FullName==CoreType || t.FullName=="BMW.Rheingold.CoreFramework.ConfigValue").ToArray();
        var names=new Dictionary<string,string>();
        var memberNames=new Dictionary<string,string>();
        foreach(var type in targets) {
            names[type.FullName]="Anonymous_"+type.MDToken.Rid;
            foreach(var method in type.Methods.Where(m=>!m.IsConstructor)) memberNames[method.FullName]="Member_"+method.MDToken.Rid;
            foreach(var field in type.Fields) memberNames[field.FullName]="Field_"+field.MDToken.Rid;
        }
        foreach(var module in new[]{core,programming}) {
            foreach(var member in module.GetMemberRefs()) {
                string next;if(memberNames.TryGetValue(member.FullName,out next)) member.Name=next;
            }
            foreach(var reference in module.GetTypeRefs()) {
                string next;if(names.TryGetValue(reference.FullName,out next)) {reference.Namespace="Fixture.Native";reference.Name=next;}
            }
        }
        foreach(var type in targets) {
            foreach(var method in type.Methods) {string next;if(memberNames.TryGetValue(method.FullName,out next)) method.Name=next;}
            foreach(var field in type.Fields) {string next;if(memberNames.TryGetValue(field.FullName,out next)) field.Name=next;}
            string name=names[type.FullName];type.Namespace="Fixture.Native";type.Name=name;
        }
    }

    private static void Reorder(ModuleDefMD module)
    {
        var types=module.Types.Skip(1).Reverse().ToArray();
        foreach(var type in types) module.Types.Remove(type);
        foreach(var type in types) module.Types.Add(type);
        foreach(var type in module.GetTypes()) {
            var methods=type.Methods.Reverse().ToArray();type.Methods.Clear();foreach(var method in methods)type.Methods.Add(method);
            var fields=type.Fields.Reverse().ToArray();type.Fields.Clear();foreach(var field in fields)type.Fields.Add(field);
        }
    }

    private static byte[] Written(ModuleDef module)
    {
        using(var output=new MemoryStream()) {module.Write(output);return output.ToArray();}
    }

    private static byte[] GuiVersion(NativeSettingsFixture.Inputs input)
    {
        byte[] bytes=(byte[])input.Gui.Clone();
        string current=FileVersionInfo.GetVersionInfo(input.GuiPath).FileVersion;
        string replacement=new String(current.Select(c=>Char.IsDigit(c)?'1':c).ToArray());
        byte[] oldText=System.Text.Encoding.Unicode.GetBytes(current),newText=System.Text.Encoding.Unicode.GetBytes(replacement);
        int textChanges=0,fixedChanges=0;
        for(int offset=0;offset+oldText.Length<=bytes.Length;offset++) {
            if(!oldText.Select((value,index)=>bytes[offset+index]==value).All(equal=>equal)) continue;
            Array.Copy(newText,0,bytes,offset,newText.Length);textChanges++;offset+=oldText.Length-1;
        }
        for(int offset=0;offset+24<=bytes.Length;offset++) {
            if(BitConverter.ToUInt32(bytes,offset)!=0xfeef04bd) continue;
            foreach(int field in new[]{8,12,16,20}) Array.Copy(BitConverter.GetBytes((uint)0x00010001),0,bytes,offset+field,4);
            fixedChanges++;
        }
        Check(current!=replacement && textChanges>0 && fixedChanges>0,"fixture changes GUI file-version strings and fixed resource values");
        return bytes;
    }

    private static void Retarget(CilBody body,Instruction previous,Instruction next)
    {
        foreach(var instruction in body.Instructions) {
            if(Object.ReferenceEquals(instruction.Operand,previous)) instruction.Operand=next;
            var targets=instruction.Operand as IList<Instruction>;
            if(targets!=null) for(int index=0;index<targets.Count;index++) if(Object.ReferenceEquals(targets[index],previous)) targets[index]=next;
        }
        foreach(var handler in body.ExceptionHandlers) {
            if(handler.TryStart==previous) handler.TryStart=next;if(handler.TryEnd==previous)handler.TryEnd=next;
            if(handler.HandlerStart==previous)handler.HandlerStart=next;if(handler.HandlerEnd==previous)handler.HandlerEnd=next;
            if(handler.FilterStart==previous)handler.FilterStart=next;
        }
    }

    private static void PositiveMutations(NativeSettingsFixture.Inputs input)
    {
        NativeSettingsRules original=Accept(input.Gui,input.Core,input.Programming,new[]{1,2},"ordinary original raw input");
        byte[] rewritten=Rewrite(input.Core,delegate(ModuleDefMD module){});
        Accept(input.Gui,rewritten,input.Programming,new[]{1,2},"rewritten raw Core retains reader semantics");
        byte[] versioned=Rewrite(input.Core,delegate(ModuleDefMD module) {module.Assembly.Version=new Version(29,17,91,8);});
        string assemblyName;using(var module=ModuleDefMD.Load(input.Core)) assemblyName=module.Assembly.Name;
        Action<ModuleDefMD> rebind=delegate(ModuleDefMD module) {foreach(var reference in module.GetAssemblyRefs().Where(a=>a.Name==assemblyName)) reference.Version=new Version(29,17,91,8);};
        byte[] versionedProgramming=Rewrite(input.Programming,rebind),versionedGui=Rewrite(GuiVersion(input),rebind);
        NativeSettingsRules changed=Accept(versionedGui,versioned,versionedProgramming,new[]{1,2},"arbitrary assembly and GUI file versions accepted by behavior");
        Check(original.Identity!=changed.Identity,"input identity changes after metadata changes");

        using(var core=ModuleDefMD.Load(input.Core)) using(var programming=ModuleDefMD.Load(input.Programming)) {
            RenameSettings(core,programming);
            Check(!core.GetTypes().Any(t=>t.FullName==CoreType) && programming.GetMemberRefs().Any(m=>m.DeclaringType.FullName.StartsWith("Fixture.Native.Anonymous_",StringComparison.Ordinal)),"fixture renames definitions and cross-assembly references");
            int references=0;
            foreach(var member in programming.GetMemberRefs().Where(m=>m.IsMethodRef && m.DeclaringType.FullName.StartsWith("Fixture.Native.Anonymous_",StringComparison.Ordinal))) {
                var type=core.GetTypes().Single(t=>t.FullName==member.DeclaringType.FullName);
                if(!type.Methods.Any(m=>m.Name==member.Name && new SigComparer().Equals(m.MethodSig,member.MethodSig))) throw new InvalidDataException("Renamed fixture method reference is not self-consistent.");
                references++;
            }
            Check(references>0,"renamed fixture cross-assembly method references remain self-consistent");
            Accept(input.Gui,Written(core),Written(programming),new[]{1,2},"renamed native types methods and fields retain semantics");
        }

        uint before,after;
        using(var core=ModuleDefMD.Load(input.Core)) {
            before=Method(core,"GetConfigStringInternal").MDToken.Raw;Reorder(core);rewritten=Written(core);
        }
        using(var core=ModuleDefMD.Load(rewritten)) after=Method(core,"GetConfigStringInternal").MDToken.Raw;
        Check(before!=after,"fixture actually reassigns metadata method tokens");
        Accept(input.Gui,rewritten,input.Programming,new[]{1,2},"reordered native metadata tokens retain semantics");

        byte[] oneSource=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var method=Method(module,"GetConfigStringInternal");var body=method.Body.Instructions;
            int first=body.ToList().FindIndex(i=>i.OpCode==OpCodes.Ldstr && ((string)i.Operand).StartsWith("HKEY_",StringComparison.Ordinal));
            Instruction next=body[first+7];Retarget(method.Body,body[first],next);
            for(int index=0;index<7;index++)body.RemoveAt(first);
            method.Body.SimplifyBranches();
        });
        Accept(input.Gui,oneSource,input.Programming,new[]{2},"single registry source discovered from changed native CFG");

        byte[] threeSources=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var method=Method(module,"GetConfigStringInternal");var body=method.Body.Instructions;
            int first=body.ToList().FindIndex(i=>i.OpCode==OpCodes.Ldstr && ((string)i.Operand).StartsWith("HKEY_",StringComparison.Ordinal));
            for(int index=0;index<7;index++) {
                Instruction sourceInstruction=body[first+index];
                var clone=new Instruction(sourceInstruction.OpCode,sourceInstruction.Operand);
                if(index==0)clone.Operand=@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\BMWGroup\ISPI\Rheingold";
                body.Insert(first+7+index,clone);
            }
            method.Body.SimplifyBranches();
        });
        Accept(input.Gui,threeSources,input.Programming,new[]{1,0,2},"three registry sources discovered from changed native CFG");
    }

    private static void NegativeMutations(NativeSettingsFixture.Inputs input)
    {
        byte[] changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var method=Method(module,"GetConfigStringInternal");
            var paths=method.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldstr && ((string)i.Operand).StartsWith("HKEY_",StringComparison.Ordinal)).ToArray();
            object old=paths[0].Operand;paths[0].Operand=paths[1].Operand;paths[1].Operand=old;
        });
        DifferentRuleOrReject(input.Gui,changed,input.Programming,new[]{2,1},"changed registry source order is extracted or rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var body=Method(module,"GetConfigStringInternal").Body.Instructions;
            int call=body.ToList().FindIndex(i=>Calls(i,CoreType,"GetRegistryValue"));
            body[call+2].OpCode=OpCodes.Brfalse_S;
        });
        Reject(input.Gui,changed,input.Programming,"inverted registry null branch rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var method=Method(module,"GetRegistryValue");
            var call=method.Body.Instructions.First(i=>Calls(i,"System.String","IsNullOrEmpty"));
            var previous=(IMethod)call.Operand;
            call.Operand=new MemberRefUser(module,"IsNullOrWhiteSpace",previous.MethodSig,previous.DeclaringType);
        });
        Reject(input.Gui,changed,input.Programming,"different helper empty-string semantics rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var body=Method(module,"getConfigStringAsBoolean").Body.Instructions;
            int compare=body.ToList().FindIndex(i=>Calls(i,"System.String","Compare"));
            body[compare-1].OpCode=OpCodes.Ldc_I4_3;
        });
        Reject(input.Gui,changed,input.Programming,"different bool comparison semantics rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var body=Method(module,"getConfigStringAsBoolean").Body.Instructions;
            int compare=body.ToList().FindIndex(i=>Calls(i,"System.String","Compare"));
            var stringType=new TypeRefUser(module,"System","String",module.CorLibTypes.AssemblyRef);
            body.Insert(compare-2,Instruction.Create(OpCodes.Callvirt,new MemberRefUser(module,"Trim",MethodSig.CreateInstance(module.CorLibTypes.String),stringType)));
        });
        Reject(input.Gui,changed,input.Programming,"introduced trimming transform rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var instruction=Method(module,"GetConfigStringInternal").Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="BMW.Rheingold.IGNORE.REGKEYS");
            instruction.Operand="BMW.Rheingold.IGNORE.OTHER";
        });
        Reject(input.Gui,changed,input.Programming,"different IGNORE setting rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var body=Method(module,"GetConfigStringInternal").Body.Instructions;
            int cache=body.ToList().FindIndex(i=>Calls(i,"System.Nullable`1<System.Boolean>","get_HasValue"));
            if(cache<0) cache=body.ToList().FindIndex(i=>i.Operand is IMethod && ((IMethod)i.Operand).Name=="get_HasValue");
            body[cache+1].OpCode=OpCodes.Brfalse_S;
        });
        Reject(input.Gui,changed,input.Programming,"inverted IGNORE cache initialization branch rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {Method(module,".cctor").Body.Instructions[0].OpCode=OpCodes.Ldc_I4_0;});
        Reject(input.Gui,changed,input.Programming,"different master initialization rejected");
        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {Method(module,"SetupOperation").Body.Instructions[0].OpCode=OpCodes.Ldc_I4_1;});
        Reject(input.Gui,changed,input.Programming,"different worker transition rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var type=module.Find(CoreType,false);var field=type.Fields.Single(f=>f.FieldSig.Type.FullName=="System.Nullable`1<System.Boolean>");
            var method=new MethodDefUser("ClearIgnoreOutsideReader",MethodSig.CreateStatic(module.CorLibTypes.Void),MethodAttributes.Public|MethodAttributes.Static) {Body=new CilBody()};type.Methods.Add(method);
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldsflda,field));method.Body.Instructions.Add(Instruction.Create(OpCodes.Initobj,new TypeSpecUser(field.FieldSig.Type)));method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        });
        Reject(input.Gui,changed,input.Programming,"unknown IGNORE address escape or mutation rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var type=module.Find(CoreType,false);var field=type.Fields.Single(f=>f.Name=="isMaster");
            var method=new MethodDefUser("ChangeMasterOutsideSetup",MethodSig.CreateStatic(module.CorLibTypes.Void),MethodAttributes.Public|MethodAttributes.Static) {Body=new CilBody()};type.Methods.Add(method);
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));method.Body.Instructions.Add(Instruction.Create(OpCodes.Stsfld,field));method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        });
        Reject(input.Gui,changed,input.Programming,"unknown master state writer rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var body=Method(module,"GetRegistryValue").Body.Instructions;
            var environment=new TypeRefUser(module,"System","Environment",module.CorLibTypes.AssemblyRef);
            body.Insert(0,Instruction.Create(OpCodes.Call,new MemberRefUser(module,"get_TickCount",MethodSig.CreateStatic(module.CorLibTypes.Int32),environment)));
            body.Insert(1,Instruction.Create(OpCodes.Pop));
        });
        Reject(input.Gui,changed,input.Programming,"unknown helper call rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var call=Method(module,"GetRegistryValue").Body.Instructions.First(i=>Calls(i,"System.String","IsNullOrEmpty"));
            var previous=(IMethod)call.Operand;
            var unknown=new AssemblyRefUser("UnrecognizedSettingsRuntime",new Version(1,0,0,0));
            var sameName=new TypeRefUser(module,"System","String",unknown);
            call.Operand=new MemberRefUser(module,previous.Name,previous.MethodSig,sameName);
        });
        Reject(input.Gui,changed,input.Programming,"same-name helper from unknown assembly rejected");

        changed=Rewrite(input.Core,delegate(ModuleDefMD module) {
            var instruction=Method(module,"GetRegistryValue").Body.Instructions.First(i=>i.OpCode==OpCodes.Ldsfld && ((IField)i.Operand).Name=="Empty");
            var previous=(IField)instruction.Operand;
            var unknown=new AssemblyRefUser("UnrecognizedSettingsRuntime",new Version(1,0,0,0));
            instruction.Operand=new MemberRefUser(module,previous.Name,previous.FieldSig,new TypeRefUser(module,"System","String",unknown));
        });
        Reject(input.Gui,changed,input.Programming,"same-name framework field from unknown assembly rejected");

        string coreName;using(var module=ModuleDefMD.Load(input.Core))coreName=module.Assembly.Name;
        changed=Rewrite(input.Programming,delegate(ModuleDefMD module) {
            foreach(var reference in module.GetAssemblyRefs().Where(a=>a.Name==coreName))reference.PublicKeyOrToken=new PublicKeyToken(new byte[]{1,2,3,4,5,6,7,8});
        });
        Reject(input.Gui,input.Core,changed,"same-name Core reference with different public identity rejected");

        byte[] missing=Rewrite(input.Programming,delegate(ModuleDefMD module) {
            foreach(var method in module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody))
                foreach(var instruction in method.Body.Instructions)
                    if(instruction.OpCode==OpCodes.Ldstr && (string)instruction.Operand==KeyB) instruction.Operand="Other.Configuration.Key";
        });
        Reject(input.Gui,input.Core,missing,"missing second SFA consumer rejected");

        changed=Rewrite(input.Programming,delegate(ModuleDefMD module) {
            foreach(var method in module.GetTypes().SelectMany(t=>t.Methods).Where(m=>m.HasBody)) {
                var body=method.Body.Instructions;
                for(int index=0;index+1<body.Count;index++) if(body[index].OpCode==OpCodes.Ldstr && (string)body[index].Operand==KeyA && body[index+1].IsLdcI4()) body[index+1].OpCode=OpCodes.Ldc_I4_1;
            }
        });
        Reject(input.Gui,input.Core,changed,"changed SFA consumer default rejected");

        using(var core=ModuleDefMD.Load(input.Core)) using(var programming=ModuleDefMD.Load(input.Programming)) {
            var reader=Method(core,"getConfigStringAsBoolean");
            var alternative=new MethodDefUser("AlternativeReader",reader.MethodSig,reader.ImplAttributes,reader.Attributes) {Body=reader.Body};
            reader.DeclaringType.Methods.Add(alternative);
            var type=new TypeDefUser("Fixture","AmbiguousConsumer",programming.CorLibTypes.Object.TypeDefOrRef);programming.Types.Add(type);
            var consumer=new MethodDefUser("ReadFlag",MethodSig.CreateStatic(programming.CorLibTypes.Boolean),MethodAttributes.Public|MethodAttributes.Static) {Body=new CilBody()};type.Methods.Add(consumer);
            consumer.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr,KeyA));consumer.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
            consumer.Body.Instructions.Add(Instruction.Create(OpCodes.Call,new Importer(programming).Import(alternative)));consumer.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
            Reject(input.Gui,Written(core),Written(programming),"multiple reachable bool readers rejected");
        }

        Reject(new byte[]{0x4d,0x5a},input.Core,input.Programming,"truncated GUI rejected");
        Reject(input.Gui,input.Core.Take(128).ToArray(),input.Programming,"truncated Core rejected");
        Reject(input.Gui,input.Core,input.Programming.Take(128).ToArray(),"truncated Programming rejected");
        Reject(input.Gui,new byte[input.Core.Length],input.Programming,"invalid Core metadata rejected");
        byte[] x86=Rewrite(input.Gui,delegate(ModuleDefMD module) {module.Machine=Machine.I386;module.Cor20HeaderFlags|=dnlib.DotNet.MD.ComImageFlags.Bit32Required;});
        Reject(x86,input.Core,input.Programming,"unsupported x86 host rejected");
    }

    private static void ProtectedInput(string protectedRoot)
    {
        var rules=NativeSettingsRules.Discover(File.ReadAllBytes(Path.Combine(protectedRoot,"ISTAGUI.exe")),File.ReadAllBytes(Path.Combine(protectedRoot,"RheingoldCoreFramework.dll")),File.ReadAllBytes(Path.Combine(protectedRoot,"RheingoldProgramming.dll")));
        Check(rules.RegistryLocations.SequenceEqual(new[]{0,1,2}),"protected reader registry order discovered from original metadata");
    }

    private static int Main(string[] args)
    {
        string report=args.Length>0?Path.GetFullPath(args[0]):Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"native-rules-tests.json");
        bool passed=false;
        try {
            NativeSettingsFixture.Inputs input=NativeSettingsFixture.Read();
            string[] before={Hash(input.Gui),Hash(input.Core),Hash(input.Programming)};
            PositiveMutations(input);NegativeMutations(input);
            string protectedRoot=Environment.GetEnvironmentVariable("SFA_TEST_PROTECTED_ROOT");
            if(!String.IsNullOrEmpty(protectedRoot)) ProtectedInput(protectedRoot);
            Check(before.SequenceEqual(new[]{Hash(File.ReadAllBytes(input.GuiPath)),Hash(File.ReadAllBytes(input.CorePath)),Hash(File.ReadAllBytes(input.ProgrammingPath))}),"all original offline input files unchanged");
            passed=true;Console.WriteLine("PASS "+count+" native rules binary assertions");return 0;
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
        finally {
            Directory.CreateDirectory(Path.GetDirectoryName(report));
            File.WriteAllText(report,new JavaScriptSerializer().Serialize(new {scope="Offline PE/CIL byte parsing and memory-only PE mutations; vendor assemblies never loaded or executed",passed=passed,assertions=count,tests=Records}),new System.Text.UTF8Encoding(false));
        }
    }
}
