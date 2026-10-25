using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.PE;

namespace Bridge.SfaPatch
{
    internal sealed partial class NativeSettingsRules
    {
        private readonly int[] locations;
        internal int[] RegistryLocations { get { return (int[])locations.Clone(); } }
        internal string Identity { get; private set; }
        internal NativeSettingsRules(int[] registryLocations,string identity)
        {
            if(registryLocations==null || registryLocations.Length==0 || registryLocations.Length>3 || registryLocations.Distinct().Count()!=registryLocations.Length || registryLocations.Any(x=>x<0 || x>2) || String.IsNullOrEmpty(identity)) throw new InvalidDataException("认证设置读取规则不完整。");
            locations=(int[])registryLocations.Clone();Identity=identity;
        }
        private const string Failure="无法确认此安装的认证设置读取规则，未修改设置。";
        private static readonly Dictionary<string,int[]> Proven=new Dictionary<string,int[]>(StringComparer.Ordinal);
        private static readonly object ProofGate=new object();
        private static string Hash(byte[] bytes) { using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant(); }
        internal static string Identify(byte[] gui,byte[] core,byte[] programming)
        {
            foreach(byte[] bytes in new[]{gui,core,programming}) if(bytes==null || bytes.Length<128 || bytes.Length>128*1024*1024) throw new InvalidDataException(Failure);
            return Hash(Encoding.ASCII.GetBytes(Hash(gui)+"|"+Hash(core)+"|"+Hash(programming)));
        }
        internal static NativeSettingsRules Discover(byte[] gui,byte[] core,byte[] programming)
        {
            try {
                string identity=Identify(gui,core,programming);
                lock(ProofGate) {int[] previous;if(Proven.TryGetValue(identity,out previous))return new NativeSettingsRules(previous,identity);}
                using(var host=ModuleDefMD.Load(gui)) using(var settings=ModuleDefMD.Load(core)) using(var consumers=ModuleDefMD.Load(programming)) {
                    Require(host.Machine==Machine.AMD64 && !host.Is32BitRequired,"Unsupported host architecture");
                    int[] locations;
                    if(HasPlainConsumers(consumers))locations=new Reader(host,settings,consumers,false).Read();
                    else {
                        var coreResources=new ProtectedResources(settings);var programmingResources=new ProtectedResources(consumers);
                        ProtectedSemanticNormalizer.Apply(settings,coreResources);ProtectedSemanticNormalizer.Apply(consumers,programmingResources);
                        locations=new Reader(host,settings,consumers,true,coreResources).Read();
                    }
                    lock(ProofGate) {if(Proven.Count>=8)Proven.Clear();Proven[identity]=(int[])locations.Clone();}
                    return new NativeSettingsRules(locations,identity);
                }
            } catch(InvalidDataException error) { if(error.Message==Failure) throw; throw new InvalidDataException(Failure,error); }
            catch(Exception error) { throw new InvalidDataException(Failure,error); }
        }
        private static void Require(bool condition,string reason) { if(!condition) throw new InvalidDataException(reason); }
        private static bool HasPlainConsumers(ModuleDefMD module)
        {
            return module.GetTypes().SelectMany(t=>t.Methods).Any(m=>m.HasBody && m.Body.Instructions.Any(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion"));
        }

        // Contracts describe the entire admitted reader CFG, including exceptions.
        // They bind current metadata roles; names, tokens, offsets and versions are not identities.
        private sealed class Reader
        {
            private const string Ignore="BMW.Rheingold.IGNORE.REGKEYS";
            private static readonly string[] Keys={"BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion","BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation"};
            private readonly ModuleDefMD host,core,programming;
            private readonly bool protectedShape;
            private readonly HashSet<MethodDef> protectionBoundaries=new HashSet<MethodDef>();
            private readonly List<MethodDef> coreMethods;
            private readonly Dictionary<string,List<MethodDef>> methodIndex;
            private readonly Dictionary<string,List<FieldDef>> fieldIndex;
            private readonly Dictionary<IMethod,MethodDef> methodCache=new Dictionary<IMethod,MethodDef>();
            private readonly Dictionary<IField,FieldDef> fieldCache=new Dictionary<IField,FieldDef>();
            private readonly Dictionary<MethodDef,string> methods=new Dictionary<MethodDef,string>();
            private readonly Dictionary<FieldDef,string> fields=new Dictionary<FieldDef,string>();
            private readonly Dictionary<string,string> types=new Dictionary<string,string>(StringComparer.Ordinal);
            private MethodDef boolean,resolver,registry,setup,initializer,add,store,ignoreSetter;
            private FieldDef ignore,master,current;
            private TypeDef valueType;
            private readonly List<string> paths=new List<string>();

            internal Reader(ModuleDefMD gui,ModuleDefMD settings,ModuleDefMD consumers,bool encoded,ProtectedResources resources=null)
            {
                host=gui;core=settings;programming=consumers;protectedShape=encoded;
                if(resources!=null) {protectionBoundaries.UnionWith(resources.BoundaryMethods);protectionBoundaries.UnionWith(resources.ProvenSupportMethods);}
                coreMethods=core.GetTypes().SelectMany(t=>t.Methods).ToList();
                Require(coreMethods.Count>0 && coreMethods.Count<=100000,"Method budget");
                methodIndex=coreMethods.GroupBy(m=>m.FullName,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.Ordinal);
                fieldIndex=core.GetTypes().SelectMany(t=>t.Fields).GroupBy(f=>f.FullName,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.Ordinal);
            }
            private static List<Instruction> Body(MethodDef method)
            {
                Require(method!=null && method.HasBody && method.Body.Instructions.Count>0 && method.Body.Instructions.Count<=10000,"Missing or oversized method body");
                method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();
                return method.Body.Instructions.Where(i=>i.OpCode!=OpCodes.Nop).ToList();
            }
            private MethodDef Resolve(IMethod reference)
            {
                if(reference==null || reference.MethodSig==null) return null;
                var direct=reference as MethodDef;if(direct!=null) return direct.Module==core?direct:null;
                MethodDef cached;if(methodCache.TryGetValue(reference,out cached))return cached;
                var name=reference.DeclaringType==null?null:reference.DeclaringType.DefinitionAssembly;
                if(!SameCore(name)) return null;
                List<MethodDef> found;MethodDef result=null;
                if(methodIndex.TryGetValue(reference.FullName,out found)) {Require(found.Count<=1,"Ambiguous method reference");result=found[0];}
                methodCache.Add(reference,result);return result;
            }
            private FieldDef Resolve(IField reference)
            {
                if(reference==null || reference.FieldSig==null) return null;
                var direct=reference as FieldDef;if(direct!=null) return direct.Module==core?direct:null;
                FieldDef cached;if(fieldCache.TryGetValue(reference,out cached))return cached;
                var name=reference.DeclaringType==null?null:reference.DeclaringType.DefinitionAssembly;
                if(!SameCore(name)) return null;
                List<FieldDef> found;FieldDef result=null;
                if(fieldIndex.TryGetValue(reference.FullName,out found)) {Require(found.Count<=1,"Ambiguous field reference");result=found[0];}
                fieldCache.Add(reference,result);return result;
            }
            private bool SameCore(IAssembly assembly)
            {
                return assembly!=null && core.Assembly!=null && assembly.Name==core.Assembly.Name && assembly.Version==core.Assembly.Version && assembly.Culture==core.Assembly.Culture && PublicKeyBase.TokenEquals(assembly.PublicKeyOrToken,core.Assembly.PublicKeyOrToken);
            }
            private static bool Sig(IMethod method,bool isStatic,string result,params string[] parameters)
            {
                return method!=null && method.MethodSig!=null && method.MethodSig.HasThis!=isStatic && method.MethodSig.RetType.FullName==result && method.MethodSig.Params.Select(p=>p.FullName).SequenceEqual(parameters);
            }
            private List<MethodDef> Calls(MethodDef source) { return Body(source).Select(i=>Resolve(i.Operand as IMethod)).Where(m=>m!=null).Distinct().ToList(); }
            private static MethodDef One(IEnumerable<MethodDef> candidates,string reason) { var items=candidates.Distinct().ToList();Require(items.Count==1,reason);return items[0]; }
            private MethodDef Role(string name,MethodDef method) { Require(method!=null,"Missing method role "+name);string previous;if(methods.TryGetValue(method,out previous)) Require(previous==name,"Aliased method roles");else methods.Add(method,name);return method; }
            private FieldDef Field(string name,FieldDef field) { Require(field!=null,"Missing field role "+name);string previous;if(fields.TryGetValue(field,out previous)) Require(previous==name,"Aliased field roles");else fields.Add(field,name);return field; }
            private static bool External(IMethod reference,string type,string name)
            {
                return reference!=null && reference.DeclaringType!=null && reference.DeclaringType.FullName==type && reference.Name==name;
            }
            private static int[] LocationIds(IEnumerable<string> sourcePaths)
            {
                var result=new List<int>();
                foreach(string path in sourcePaths) {
                    int location=path==@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\BMWGroup\ISPI\Rheingold"?0:path==@"HKEY_LOCAL_MACHINE\SOFTWARE\BMWGroup\ISPI\Rheingold"?1:path==@"HKEY_CURRENT_USER\SOFTWARE\BMWGroup\ISPI\Rheingold"?2:-1;
                    Require(location>=0,"Unsupported registry location");result.Add(location);
                }
                Require(result.Count>=1 && result.Count<=3 && result.Distinct().Count()==result.Count,"Ambiguous registry precedence");return result.ToArray();
            }
            private MethodDef FindConsumerReader()
            {
                var selected=new List<MethodDef>();var hits=new int[Keys.Length];
                int budget=0;
                foreach(var method in programming.GetTypes().SelectMany(t=>t.Methods)) {
                    if(!method.HasBody) continue;
                    Require(++budget<=100000,"Consumer method budget");
                    // Read only candidates here; macro normalization is needed only for SFA consumers.
                    if(!method.Body.Instructions.Any(i=>i.OpCode==OpCodes.Ldstr && Array.IndexOf(Keys,i.Operand as string)>=0)) continue;
                    var instructions=Body(method);
                    var reachable=Reachable(method);
                    for(int index=0;index<instructions.Count;index++) {
                        int key=Array.IndexOf(Keys,instructions[index].Operand as string);
                        if(instructions[index].OpCode!=OpCodes.Ldstr || key<0) continue;
                        Require(reachable.Contains(instructions[index]) && index+2<instructions.Count && instructions[index+1].OpCode==OpCodes.Ldc_I4 && (int)instructions[index+1].Operand==0 && instructions[index+2].OpCode==OpCodes.Call,"Unsupported SFA key consumer");
                        MethodDef target=Resolve(instructions[index+2].Operand as IMethod);
                        Require(target!=null && Sig(target,true,"System.Boolean","System.String","System.Boolean"),"SFA consumer does not bind supplied Core");
                        selected.Add(target);hits[key]++;
                    }
                }
                Require(hits.All(n=>n>0),"Missing SFA consumers");return One(selected,"SFA keys use different readers");
            }
            private static HashSet<Instruction> Reachable(MethodDef method)
            {
                var all=method.Body.Instructions;var set=new HashSet<Instruction>();var queue=new Queue<Instruction>();queue.Enqueue(all[0]);
                foreach(var handler in method.Body.ExceptionHandlers) {queue.Enqueue(handler.HandlerStart);if(handler.FilterStart!=null)queue.Enqueue(handler.FilterStart);}
                while(queue.Count>0) {
                    var instruction=queue.Dequeue();if(instruction==null || !set.Add(instruction))continue;
                    var branch=instruction.Operand as Instruction;if(branch!=null)queue.Enqueue(branch);
                    var branches=instruction.Operand as IList<Instruction>;if(branches!=null)foreach(var target in branches)queue.Enqueue(target);
                    int index=all.IndexOf(instruction);
                    if(instruction.OpCode.FlowControl!=FlowControl.Branch && instruction.OpCode.FlowControl!=FlowControl.Return && instruction.OpCode.FlowControl!=FlowControl.Throw && index+1<all.Count) queue.Enqueue(all[index+1]);
                }
                return set;
            }
            internal int[] Read()
            {
                boolean=Role("bool",FindConsumerReader());
                string text=protectedShape?"System.Object":"System.String";
                resolver=Role("resolver",One(Calls(boolean).Where(m=>Sig(m,true,"System.String",text,text,"System.Boolean")),"Missing bool resolver"));
                registry=Role("registry",One(Calls(resolver).Where(m=>Sig(m,true,"System.String",text,text,"System.Boolean") && Body(m).Any(i=>External(i.Operand as IMethod,"Microsoft.Win32.Registry","GetValue"))),"Missing registry helper"));
                add=Role("add",One(Calls(boolean).Where(m=>Sig(m,true,"System.Void","System.String","System.Object")),"Missing cache key registration"));
                store=Role("store",One(Calls(boolean).Where(m=>Sig(m,true,"System.Void",text,"System.Object","System.Boolean")),"Missing cache value storage"));
                Role("unittest",One(Calls(boolean).Where(m=>Sig(m,true,"System.Boolean")),"Missing context getter"));
                var loaded=Body(resolver).Select(i=>Resolve(i.Operand as IField)).Where(f=>f!=null).Distinct().ToList();
                ignore=Field("ignore",loaded.Single(f=>f.FieldSig.Type.FullName=="System.Nullable`1<System.Boolean>"));
                master=Field("master",loaded.Single(f=>f.FieldSig.Type.FullName=="System.Boolean"));
                current=Field("current",loaded.Single(f=>f.FieldSig.Type is GenericInstSig && ((GenericInstSig)f.FieldSig.Type).GenericType.FullName=="System.Collections.Concurrent.ConcurrentDictionary`2"));
                var dictionary=(GenericInstSig)current.FieldSig.Type;
                Require(dictionary.GenericArguments.Count==2 && dictionary.GenericArguments[0].FullName=="System.String","Unsupported cache type");
                valueType=core.GetTypes().Single(t=>t.FullName==dictionary.GenericArguments[1].FullName);types[valueType.FullName]="$V";
                BindValueMethods();
                initializer=boolean.DeclaringType.FindStaticConstructor();Require(initializer!=null,"Missing master initialization");
                setup=Role("setup",One(boolean.DeclaringType.Methods.Where(m=>Sig(m,true,"System.Void","System.Collections.Generic.IDictionary`2<System.String,System.String>") && m.HasBody && Body(m).Any(i=>i.OpCode==OpCodes.Stsfld && Resolve(i.Operand as IField)==master)),"Missing worker setup"));
                BindSupportingRoles();
                if(protectedShape)BindProtectedInitialization();
                foreach(var pair in methods.ToArray()) {
                    string contract;
                    if(protectedShape && ProtectedContracts.TryGetValue(pair.Value,out contract))Match(pair.Key,contract);
                    else if(Contracts.TryGetValue(pair.Value,out contract))Match(pair.Key,contract);
                }
                BindUnusedIgnoreSetter();
                ValidateInitialization();ValidateFieldWriters();ValidateContextBoundaries();
                return LocationIds(paths);
            }
            private void BindValueMethods()
            {
                foreach(var entry in new[]{new {Role="getValue",Source=resolver,Return="System.Object",Args=new string[0]},new {Role="setOrigin",Source=registry,Return="System.Void",Args=new[]{"System.String"}},new {Role="setDefault",Source=add,Return="System.Void",Args=new[]{"System.Object"}},new {Role="valueCtor",Source=add,Return="System.Void",Args=new[]{"System.Object","System.String"}}})
                    Role(entry.Role,One(Calls(entry.Source).Where(m=>m.DeclaringType==valueType && Sig(m,false,entry.Return,entry.Args)),"Missing value accessor "+entry.Role));
                var calls=Calls(store).Where(m=>m.DeclaringType==valueType).ToList();
                Role("setValue",One(calls.Where(m=>Sig(m,false,"System.Void","System.Object")),"Missing value setter"));
                Role("getOrigin",One(calls.Where(m=>Sig(m,false,"System.String")),"Missing origin getter"));
                Role("getDefault",One(calls.Where(m=>Sig(m,false,"System.Object") && methods.All(p=>p.Key!=m)),"Missing default getter"));
                Role("getLogged",One(calls.Where(m=>Sig(m,false,"System.Boolean")),"Missing logged getter"));
                Role("setLogged",One(calls.Where(m=>Sig(m,false,"System.Void","System.Boolean")),"Missing logged setter"));
            }
            private void BindSupportingRoles()
            {
                string text=protectedShape?"System.Object":"System.String";
                Role("log",One(Calls(store).Where(m=>Sig(m,true,"System.Void",text,text,"System.Object[]")),"Missing log boundary"));
                Role("obfuscate",One(Calls(store).Where(m=>Sig(m,true,"System.String","System.String","System.Object")),"Missing log value boundary"));
                Role("warning",One(Calls(registry).Where(m=>Sig(m,true,"System.Void","System.String","System.String","System.Object[]")),"Missing warning boundary"));
                Role("error",One(Calls(resolver).Where(m=>Sig(m,true,"System.Void","System.String","System.Exception")),"Missing error boundary"));
                Role("stringReader",One(Calls(setup).Where(m=>Sig(m,true,"System.String","System.String")),"Missing setup string reader"));
                Role("stringSetter",One(Calls(setup).Where(m=>Sig(m,true,"System.Void","System.String")),"Missing setup string setter"));
            }
            private void BindProtectedInitialization()
            {
                Role("initializer",initializer);
                foreach(var called in Calls(initializer)) {
                    if(methods.ContainsKey(called))continue;
                    TypeDef result=called.MethodSig.RetType.ToTypeDefOrRef()==null?null:core.GetTypes().FirstOrDefault(t=>t.FullName==called.MethodSig.RetType.FullName);
                    if(result!=null && result.BaseType!=null && result.BaseType.FullName=="System.Enum") {types[result.FullName]="$Operation";Role("operation",called);}
                    else if(Sig(called,true,"System.Void") && (protectionBoundaries.Contains(called) || PureNoOp(called)))Role("startup"+methods.Count,called);
                    else throw new InvalidDataException("Unsupported protected initializer boundary: "+called.FullName);
                }
                foreach(var method in methods.Keys.ToArray())foreach(var called in Calls(method))if(!methods.ContainsKey(called) && Sig(called,true,"System.Void") && (protectionBoundaries.Contains(called) || PureNoOp(called)))Role("startup"+methods.Count,called);
            }
            private static bool PureNoOp(MethodDef method)
            {
                if(!Sig(method,true,"System.Void") || !method.HasBody || method.Body.ExceptionHandlers.Count!=0)return false;
                method.Body.SimplifyMacros(method.Parameters);method.Body.SimplifyBranches();
                var instructions=method.Body.Instructions;var seen=new HashSet<Instruction>();int index=0;
                while(index<instructions.Count) {
                    var instruction=instructions[index];if(!seen.Add(instruction))return false;
                    if(instruction.OpCode==OpCodes.Ret)return true;
                    if(instruction.OpCode==OpCodes.Br) {index=instructions.IndexOf(instruction.Operand as Instruction);if(index<0)return false;}
                    else if(instruction.OpCode==OpCodes.Nop)index++;
                    else return false;
                }
                return false;
            }
            private string TypeName(string name)
            {
                foreach(var pair in types.OrderByDescending(p=>p.Key.Length)) name=name.Replace(pair.Key,pair.Value);return name;
            }
            private string MethodName(IMethod method)
            {
                MethodDef definition=Resolve(method);string role;
                if(definition!=null) {Require(methods.TryGetValue(definition,out role),"Unexpected internal call in reader contract");return "@"+role;}
                Require(method!=null && method.MethodSig!=null,"Invalid external call");VerifyFrameworkType(method.DeclaringType);
                VerifySignatureType(method.MethodSig.RetType);foreach(var argument in method.MethodSig.Params)VerifySignatureType(argument);
                return TypeName(method.FullName);
            }
            private void VerifySignatureType(TypeSig signature)
            {
                Require(signature!=null,"Missing signature type");
                if(signature.ElementType==ElementType.Var || signature.ElementType==ElementType.MVar)return;
                var generic=signature as GenericInstSig;
                if(generic!=null) {VerifySignatureType(generic.GenericType);foreach(var argument in generic.GenericArguments)VerifySignatureType(argument);return;}
                if(signature.Next!=null) {VerifySignatureType(signature.Next);return;}
                var type=signature.ToTypeDefOrRef();if(type==null)return;
                if(types.ContainsKey(type.FullName))Require(SameCore(type.DefinitionAssembly),"Foreign native signature type");
                else VerifyFrameworkType(type);
            }
            private string FieldName(IField field)
            {
                FieldDef definition=Resolve(field);string role;
                if(definition!=null) {
                    if(!fields.TryGetValue(definition,out role)) {role="aux"+fields.Count;fields.Add(definition,role);}
                    return "@"+role+":"+TypeName(definition.FieldSig.Type.FullName);
                }
                Require(field!=null,"Invalid field reference");VerifyFrameworkType(field.DeclaringType);return TypeName(field.FullName);
            }
            private static void VerifyFrameworkType(ITypeDefOrRef type)
            {
                var assembly=type==null?null:type.DefinitionAssembly;
                Require(assembly!=null && (assembly.Name=="mscorlib" || assembly.Name=="System" || assembly.Name=="System.Core" || assembly.Name=="System.Configuration"),"Unknown framework boundary");
                string token=assembly.PublicKeyOrToken==null?"":assembly.PublicKeyOrToken.Token.ToString();
                Require(token=="b77a5c561934e089" || token=="b03f5f7f11d50a3a","Unknown framework identity");
            }
            private static int Position(MethodDef method,List<Instruction> instructions,Instruction target)
            {
                if(target==null) return instructions.Count;
                int index=method.Body.Instructions.IndexOf(target);Require(index>=0,"Invalid branch target");
                while(index<method.Body.Instructions.Count && method.Body.Instructions[index].OpCode==OpCodes.Nop)index++;
                if(index==method.Body.Instructions.Count)return instructions.Count;
                int result=instructions.IndexOf(method.Body.Instructions[index]);Require(result>=0,"Invalid branch mapping");return result;
            }
            private void Match(MethodDef method,string contract)
            {
                var instructions=Body(method);var locals=new Dictionary<int,int>();var actual=new List<string>();
                foreach(var instruction in instructions) {
                    string operand="";object raw=instruction.Operand;
                    if(raw is Instruction) operand="B"+Position(method,instructions,(Instruction)raw);
                    else if(raw is Local) {int slot=((Local)raw).Index;if(!locals.ContainsKey(slot))locals.Add(slot,locals.Count);operand="L"+locals[slot];}
                    else if(raw is Parameter)operand="A"+((Parameter)raw).Index;
                    else if(raw is IField && ((IField)raw).FieldSig!=null)operand=FieldName((IField)raw);
                    else if(raw is IMethod)operand=MethodName((IMethod)raw);
                    else if(raw is ITypeDefOrRef) {var type=(ITypeDefOrRef)raw;if(!types.ContainsKey(type.FullName))VerifyFrameworkType(type);operand=TypeName(type.FullName);}
                    else if(raw is string) {
                        string text=(string)raw;
                        if(text.StartsWith("HKEY_",StringComparison.Ordinal)) {LocationIds(new[]{text});operand="@path";if(method==resolver)paths.Add(text);else throw new InvalidDataException("Unexpected registry literal");}
                        else operand=text==Ignore || text=="true" || text=="BMW.Rheingold.OnlineMode"?text:"@text";
                    }
                    else if(raw!=null)operand=Convert.ToString(raw,System.Globalization.CultureInfo.InvariantCulture);
                    actual.Add(instruction.OpCode.Name+(operand.Length==0?"":" "+operand));
                }
                foreach(var handler in method.Body.ExceptionHandlers) {
                    Require(handler.FilterStart==null,"Unsupported exception filter");
                    if(handler.CatchType!=null)VerifyFrameworkType(handler.CatchType);
                    actual.Add("EH "+handler.HandlerType+" "+Position(method,instructions,handler.TryStart)+" "+Position(method,instructions,handler.TryEnd)+" "+Position(method,instructions,handler.HandlerStart)+" "+Position(method,instructions,handler.HandlerEnd)+(handler.CatchType==null?"":" "+TypeName(handler.CatchType.FullName)));
                }
                string[] expected=contract.Trim().Replace("\r","").Split('\n');
                if(method==resolver && !protectedShape)expected=RegistryContract(expected,paths.Count);
                Require(actual.SequenceEqual(expected),"Reader contract changed: "+methods[method]);
            }
            private static string[] RegistryContract(string[] template,int sources)
            {
                Require(sources>=1 && sources<=3,"Unsupported registry source count");
                if(sources==2)return template;
                int instructionCount=Array.FindIndex(template,s=>s.StartsWith("EH ",StringComparison.Ordinal));
                if(instructionCount<0)instructionCount=template.Length;
                int first=Array.IndexOf(template,"ldstr @path"),second=Array.IndexOf(template,"ldstr @path",first+1);
                Require(first>=0 && second-first==7,"Invalid source contract");
                var rows=template.Take(instructionCount).Select((s,n)=>new KeyValuePair<int,string>(n,s)).ToList();
                if(sources==1)rows.RemoveRange(first,second-first);
                else rows.InsertRange(second,template.Skip(first).Take(second-first).Select(s=>new KeyValuePair<int,string>(-1,s)));
                Func<int,int> map=old=>{int found=rows.FindIndex(r=>r.Key>=old);return found<0?rows.Count:found;};
                var result=new List<string>();
                foreach(var row in rows) {
                    int separator=row.Value.IndexOf(' '),target;
                    string operand=separator<0?"":row.Value.Substring(separator+1);
                    bool branch=operand.Length>1 && operand[0]=='B' && Int32.TryParse(operand.Substring(1),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out target);
                    result.Add(branch?row.Value.Substring(0,separator+2)+map(Int32.Parse(operand.Substring(1),System.Globalization.CultureInfo.InvariantCulture)):row.Value);
                }
                foreach(string handler in template.Skip(instructionCount)) {
                    var words=handler.Split(' ');for(int index=2;index<=5;index++)words[index]=map(Int32.Parse(words[index],System.Globalization.CultureInfo.InvariantCulture)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    result.Add(String.Join(" ",words));
                }
                return result.ToArray();
            }
            private void ValidateInitialization()
            {
                if(protectedShape) {Require(methods[initializer]=="initializer" && ProtectedContracts.ContainsKey("initializer"),"Missing protected initialization contract");return;}
                var instructions=Body(initializer);
                int lastWrite=0;
                foreach(var field in new[]{master,current}) {
                    var writes=instructions.Select((i,n)=>new {Instruction=i,Index=n}).Where(x=>x.Instruction.OpCode==OpCodes.Stsfld && Resolve(x.Instruction.Operand as IField)==field).ToList();
                    Require(writes.Count==1 && writes[0].Index>0,"Ambiguous master initialization");
                    var preceding=instructions[writes[0].Index-1];
                    if(field==master) Require(preceding.OpCode==OpCodes.Ldc_I4 && (int)preceding.Operand==1,"Master is not initialized true");
                    else Require(preceding.OpCode==OpCodes.Newobj && ((IMethod)preceding.Operand).MethodSig.Params.Count==0 && ((IMethod)preceding.Operand).DeclaringType.FullName==current.FieldSig.Type.FullName,"Cache is not freshly initialized");
                    Require(writes[0].Index<8,"Unsupported initial field setup");
                    lastWrite=Math.Max(lastWrite,writes[0].Index);
                }
                Require(!initializer.Body.ExceptionHandlers.Any(h=>Position(initializer,instructions,h.TryStart)<=lastWrite),"Guarded master initialization");
                for(int index=0;index<=lastWrite;index++) Require(instructions[index].OpCode==OpCodes.Ldc_I4 || instructions[index].OpCode==OpCodes.Stsfld || instructions[index].OpCode==OpCodes.Newobj,"Conditional master initialization");
                foreach(var field in new[]{ignore,master,current})Require(field.IsStatic && !field.IsLiteral && !field.HasConstant && (field.InitialValue==null || field.InitialValue.Length==0),"Invalid state fields");
            }
            private void BindUnusedIgnoreSetter()
            {
                var setters=coreMethods.Where(m=>m!=resolver && m.HasBody && m.Body.Instructions.Any(i=>i.OpCode==OpCodes.Stsfld && Resolve(i.Operand as IField)==ignore)).ToList();
                if(setters.Count==0)return;
                ignoreSetter=Role("ignoreSetter",One(setters,"Unexpected IGNORE writers"));
                Require(Sig(ignoreSetter,true,"System.Void","System.Nullable`1<System.Boolean>"),"Unsupported IGNORE setter");
                Match(ignoreSetter,"ldarg A0\nstsfld @ignore:System.Nullable`1<System.Boolean>\nret");
                foreach(var module in new[]{host,core,programming}) foreach(var method in module.GetTypes().SelectMany(t=>t.Methods)) {
                    if(!method.HasBody)continue;
                    Require(!method.Body.Instructions.Any(i=>Resolve(i.Operand as IMethod)==ignoreSetter),"Explicit IGNORE override in supplied modules");
                }
            }
            private void ValidateFieldWriters()
            {
                foreach(var method in new[]{host,core,programming}.SelectMany(m=>m.GetTypes()).SelectMany(t=>t.Methods)) {
                    if(!method.HasBody)continue;
                    foreach(var instruction in method.Body.Instructions) {
                        if(instruction.OpCode!=OpCodes.Stsfld && instruction.OpCode!=OpCodes.Ldsflda)continue;
                        FieldDef field=Resolve(instruction.Operand as IField);
                        if(field==ignore) Require(method==resolver || (instruction.OpCode==OpCodes.Stsfld && method==ignoreSetter),"Unexpected IGNORE mutation or address escape");
                        if(field==master) Require(instruction.OpCode==OpCodes.Stsfld && (method==initializer || method==setup),"Unexpected master mutation or address escape");
                        if(field==current) Require(instruction.OpCode==OpCodes.Stsfld && method==initializer,"Unexpected cache replacement or address escape");
                    }
                }
            }
            private void ValidateContextBoundaries()
            {
                var seen=new HashSet<MethodDef>();var pending=new Queue<MethodDef>();
                foreach(var method in Calls(initializer))pending.Enqueue(method);
                foreach(var method in methods.Where(p=>!Contracts.ContainsKey(p.Value) && p.Value!="ignoreSetter").Select(p=>p.Key))pending.Enqueue(method);
                while(pending.Count>0) {
                    var method=pending.Dequeue();if(!seen.Add(method))continue;
                    Require(method!=setup,"Worker context transition during master read");
                    if(!method.HasBody)continue;
                    foreach(var called in Calls(method))pending.Enqueue(called);
                    Require(seen.Count<=100000,"Context call graph budget");
                }
            }
        }
    }
}
// BEGIN GENERATED REVIEWED CIL CONTRACTS
namespace Bridge.SfaPatch
{
    internal sealed partial class NativeSettingsRules
    {
        private static readonly Dictionary<string,string> Contracts=new Dictionary<string,string>(StringComparer.Ordinal) {
            {"bool",@"
call @unittest
brfalse B11
ldarg A0
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B11
ldarg A0
ldstr BMW.Rheingold.OnlineMode
callvirt System.Boolean System.String::Equals(System.String)
brfalse B11
ldc.i4 0
ret
ldarg A0
ldarg A1
box System.Boolean
call @add
ldarg A0
ldnull
ldc.i4 1
call @resolver
stloc L0
ldloc L0
brfalse B36
ldloc L0
ldstr true
ldc.i4 5
call System.Int32 System.String::Compare(System.String,System.String,System.StringComparison)
ldc.i4 0
ceq
stloc L1
ldarg A0
ldloc L1
box System.Boolean
ldc.i4 0
call @store
ldloc L1
ret
ldarg A1
ret
"},
            {"resolver",@"
ldsflda @ignore:System.Nullable`1<System.Boolean>
call System.Boolean System.Nullable`1<System.Boolean>::get_HasValue()
brtrue B11
ldc.i4 0
newobj System.Void System.Nullable`1<System.Boolean>::.ctor(System.Boolean)
stsfld @ignore:System.Nullable`1<System.Boolean>
ldstr BMW.Rheingold.IGNORE.REGKEYS
ldc.i4 0
call @bool
newobj System.Void System.Nullable`1<System.Boolean>::.ctor(System.Boolean)
stsfld @ignore:System.Nullable`1<System.Boolean>
ldsflda @ignore:System.Nullable`1<System.Boolean>
call System.Boolean System.Nullable`1<System.Boolean>::get_Value()
brtrue B54
ldsfld @master:System.Boolean
brtrue B37
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt System.Boolean System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::ContainsKey(System.String)
brtrue B22
ldarg A1
br B35
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
brfalse B34
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
call System.Globalization.CultureInfo System.Globalization.CultureInfo::get_InvariantCulture()
call System.String System.Convert::ToString(System.Object,System.IFormatProvider)
br B35
ldnull
stloc L0
leave B95
ldstr @path
ldarg A0
ldarg A2
call @registry
dup
brtrue B48
pop
ldstr @path
ldarg A0
ldarg A2
call @registry
stloc L1
ldloc L1
brfalse B54
ldloc L1
stloc L0
leave B95
call System.Collections.Specialized.NameValueCollection System.Configuration.ConfigurationManager::get_AppSettings()
ldarg A0
callvirt System.String System.Collections.Specialized.NameValueCollection::get_Item(System.String)
stloc L2
ldloc L2
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B71
ldarg A2
brfalse B68
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldstr @text
callvirt @setOrigin
ldloc L2
stloc L0
leave B95
leave B87
stloc L3
ldstr @text
ldstr @text
ldc.i4 2
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldloc L3
stelem.ref
call @warning
leave B87
leave B93
stloc L4
ldstr @text
ldloc L4
call @error
leave B93
ldarg A1
ret
ldloc L0
ret
EH Catch 54 72 72 87 System.Exception
EH Catch 0 88 88 93 System.Exception
"},
            {"registry",@"
ldarg A0
ldarg A1
ldnull
call System.Object Microsoft.Win32.Registry::GetValue(System.String,System.String,System.Object)
stloc L0
ldloc L0
brfalse B69
ldsfld System.String System.String::Empty
stloc L1
ldloc L0
isinst System.String
stloc L2
ldloc L2
brfalse B29
ldloc L2
stloc L1
ldloc L1
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B29
ldarg A2
brfalse B26
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A1
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A0
callvirt @setOrigin
ldloc L1
stloc L3
leave B89
ldloc L0
isinst System.String[]
stloc L4
ldloc L4
brfalse B69
ldloc L4
stloc L5
ldc.i4 0
stloc L6
br B51
ldloc L5
ldloc L6
ldelem.ref
stloc L7
ldloc L1
ldloc L7
call System.String System.String::Concat(System.String,System.String)
stloc L1
ldloc L6
ldc.i4 1
add
stloc L6
ldloc L6
ldloc L5
ldlen
conv.i4
blt B39
ldloc L1
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B69
ldarg A2
brfalse B66
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A1
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A0
callvirt @setOrigin
ldloc L1
stloc L3
leave B89
ldnull
stloc L3
leave B89
stloc L8
ldstr @text
ldstr @text
ldc.i4 2
newarr System.Object
dup
ldc.i4 0
ldarg A1
stelem.ref
dup
ldc.i4 1
ldloc L8
stelem.ref
call @warning
ldnull
stloc L3
leave B89
ldloc L3
ret
EH Catch 0 72 72 89 System.Exception
"},
            {"add",@"
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt System.Boolean System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::ContainsKey(System.String)
brfalse B10
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A1
callvirt @setDefault
ret
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
ldarg A1
ldnull
newobj @valueCtor
callvirt System.Void System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::set_Item(System.String,$V)
ret
"},
            {"store",@"
ldarg A2
brfalse B41
ldarg A1
brtrue B9
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
brtrue B24
ldarg A1
brfalse B196
ldarg A1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
callvirt System.Boolean System.Object::Equals(System.Object)
brtrue B196
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B196
ldstr @text
ldstr @text
ldc.i4 2
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
stelem.ref
call @log
ret
ldarg A1
brtrue B91
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
brfalse B196
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B196
ldstr @text
ldstr @text
ldc.i4 4
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldarg A0
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
call @obfuscate
stelem.ref
dup
ldc.i4 2
ldarg A0
ldarg A1
call @obfuscate
stelem.ref
dup
ldc.i4 3
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
stelem.ref
call @log
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A1
callvirt @setValue
ret
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getLogged
brtrue B196
ldarg A1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getDefault
callvirt System.Boolean System.Object::Equals(System.Object)
brtrue B196
ldarg A0
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getDefault
call @obfuscate
stloc L0
ldarg A0
ldarg A1
call @obfuscate
stloc L1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A1
callvirt @setValue
ldloc L0
ldloc L1
ldc.i4 5
call System.Int32 System.String::Compare(System.String,System.String,System.StringComparison)
brfalse B153
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brfalse B153
ldstr @text
ldstr @text
ldc.i4 3
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldloc L0
stelem.ref
dup
ldc.i4 2
ldloc L1
stelem.ref
call @log
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldc.i4 1
callvirt @setLogged
ret
ldarg A1
isinst System.Boolean
brfalse B161
ldloc L0
ldloc L1
ldc.i4 5
call System.Int32 System.String::Compare(System.String,System.String,System.StringComparison)
brfalse B196
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B196
ldstr @text
ldstr @text
ldc.i4 4
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldloc L0
stelem.ref
dup
ldc.i4 2
ldloc L1
stelem.ref
dup
ldc.i4 3
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
stelem.ref
call @log
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldc.i4 1
callvirt @setLogged
ret
"},
            {"unittest",@"
ldsfld @aux3:System.Boolean
ret
"},
            {"getValue",@"
ldarg A0
ldfld @aux4:System.Object
ret
"},
            {"setOrigin",@"
ldarg A0
ldarg A1
stfld @aux5:System.String
ret
"},
            {"setDefault",@"
ldarg A0
ldfld @aux6:System.Object
ldarg A1
call System.Boolean System.Object::Equals(System.Object,System.Object)
brtrue B11
ldarg A0
ldarg A1
stfld @aux6:System.Object
ldarg A0
ldc.i4 0
call @setLogged
ret
"},
            {"valueCtor",@"
ldarg A0
call System.Void System.Object::.ctor()
ldarg A0
ldarg A1
call @setValue
ldarg A0
ldarg A2
call @setOrigin
ret
"},
            {"setValue",@"
ldarg A0
ldarg A1
stfld @aux4:System.Object
ret
"},
            {"getOrigin",@"
ldarg A0
ldfld @aux5:System.String
ret
"},
            {"getDefault",@"
ldarg A0
ldfld @aux6:System.Object
ret
"},
            {"getLogged",@"
ldarg A0
ldfld @aux7:System.Boolean
ret
"},
            {"setLogged",@"
ldarg A0
ldarg A1
stfld @aux7:System.Boolean
ret
"},
            {"setup",@"
ldc.i4 0
stsfld @master:System.Boolean
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
callvirt System.Void System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::Clear()
ldarg A0
callvirt System.Collections.Generic.IEnumerator`1<System.Collections.Generic.KeyValuePair`2<System.String,System.String>> System.Collections.Generic.IEnumerable`1<System.Collections.Generic.KeyValuePair`2<System.String,System.String>>::GetEnumerator()
stloc L0
br B16
ldloc L0
callvirt System.Collections.Generic.KeyValuePair`2<System.String,System.String> System.Collections.Generic.IEnumerator`1<System.Collections.Generic.KeyValuePair`2<System.String,System.String>>::get_Current()
stloc L1
ldloca L1
call System.String System.Collections.Generic.KeyValuePair`2<System.String,System.String>::get_Key()
ldloca L1
call System.String System.Collections.Generic.KeyValuePair`2<System.String,System.String>::get_Value()
call @add
ldloc L0
callvirt System.Boolean System.Collections.IEnumerator::MoveNext()
brtrue B8
leave B25
ldloc L0
brfalse B24
ldloc L0
callvirt System.Void System.IDisposable::Dispose()
endfinally
ldstr @text
ldc.i4 0
call @bool
stsfld @aux8:System.Boolean
ldstr @text
ldc.i4 0
call @bool
stsfld @aux9:System.Boolean
ldstr @text
call @stringReader
call @stringSetter
ret
EH Finally 7 20 20 25
"}
        };
    }
}
