using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;

internal static class InstallerPatcher
{
    private static bool Framework(AssemblyNameReference reference)
    {return reference.Name=="mscorlib" || reference.Name=="System" || reference.Name.StartsWith("System.",StringComparison.Ordinal) ||
        reference.Name=="WindowsBase" || reference.Name=="PresentationCore" || reference.Name=="PresentationFramework";}

    private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> source)
    {foreach(TypeDefinition type in source) {yield return type;foreach(TypeDefinition nested in Types(type.NestedTypes)) yield return nested;}}

    private static int Main(string[] args)
    {
        try {
            if(args.Length!=3) throw new ArgumentException("Usage: NativePatchTool <installed-bin> <output-directory> <helper-template>");
            string installed=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]),template=Path.GetFullPath(args[2]);
            if(String.Equals(installed.TrimEnd(Path.DirectorySeparatorChar),output.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Patch output must be separate from the installation.");
            Directory.CreateDirectory(output);
            DefaultAssemblyResolver resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(installed);resolver.AddSearchDirectory(Path.GetDirectoryName(template));
            resolver.AddSearchDirectory(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
            ReaderParameters reader=new ReaderParameters {InMemory=true,ReadSymbols=false,AssemblyResolver=resolver};
            using(ModuleDefinition gui=ModuleDefinition.ReadModule(Path.Combine(installed,"ISTAGUI.exe"),reader)) {
                if(gui.Assembly==null) throw new InvalidDataException("Missing ISTA application metadata.");
            }
            foreach(IGrouping<string,string[]> group in NativeContract.Routes.GroupBy(r=>r[0])) {
                using(ModuleDefinition original=ModuleDefinition.ReadModule(Path.Combine(installed,group.Key),reader)) {
                    MethodDefinition[] methods=Types(original.Types).SelectMany(t=>t.Methods).ToArray();
                    foreach(string[] route in group) {
                        MethodDefinition[] matched=methods.Where(m=>m.FullName==route[1] && m.HasBody).ToArray();
                        if(matched.Length!=1) throw new InvalidDataException("Unrecognized native integration signature: "+route[1]);
                        // A version label cannot prove that skipping the original chooser/transport is still valid.
                        if(PatchTool.Fingerprint(matched[0])!=route[2]) throw new InvalidDataException("Unrecognized native integration structure: "+route[1]);
                    }
                }
            }
            string helper=Path.Combine(output,"Bridge.IstaManualAuth.dll");
            using(ModuleDefinition module=ModuleDefinition.ReadModule(template,reader)) {
                if(!module.Assembly.Name.HasPublicKey || (module.Attributes&ModuleAttributes.StrongNameSigned)==0)
                    throw new InvalidDataException("Adapter template must have a strong-name identity.");
                bool changed=false;
                foreach(AssemblyNameReference reference in module.AssemblyReferences.Where(r=>!Framework(r))) {
                    string path=Path.Combine(installed,reference.Name+".dll");
                    if(reference.Name=="QRCoder") path=Path.Combine(Path.GetDirectoryName(template),"QRCoder.dll");
                    using(ModuleDefinition actual=ModuleDefinition.ReadModule(path,reader)) {
                        if(!reference.PublicKeyToken.SequenceEqual(actual.Assembly.Name.PublicKeyToken)) throw new InvalidDataException("Dependency identity differs: "+reference.Name);
                        if(reference.Version!=actual.Assembly.Name.Version) {
                            reference.Version=actual.Assembly.Name.Version;changed=true;
                        }
                    }
                }
                if(changed) {
                    // Rewriting a signed template invalidates its signature. Native imports bind to this output identity.
                    CspParameters options=new CspParameters {KeyNumber=2,Flags=CspProviderFlags.CreateEphemeralKey};
                    using(RSACryptoServiceProvider key=new RSACryptoServiceProvider(2048,options)) {
                        key.PersistKeyInCsp=false;
                        byte[] blob=key.ExportCspBlob(true);
                        try {module.Write(helper,new WriterParameters {WriteSymbols=false,StrongNameKeyBlob=blob});}
                        finally {Array.Clear(blob,0,blob.Length);}
                    }
                } else File.Copy(template,helper,false);
            }
            using(ModuleDefinition module=ModuleDefinition.ReadModule(helper,reader)) {
                foreach(TypeReference type in module.GetTypeReferences()) {
                    AssemblyNameReference scope=type.Scope as AssemblyNameReference;
                    if(scope!=null && !Framework(scope) && type.Resolve()==null) throw new InvalidDataException("Missing adapter type: "+type.FullName);
                }
                foreach(MemberReference member in module.GetMemberReferences()) {
                    TypeReference declaring=member.DeclaringType;
                    while(declaring is TypeSpecification) declaring=((TypeSpecification)declaring).ElementType;
                    AssemblyNameReference scope=declaring.Scope as AssemblyNameReference;
                    if(scope==null || Framework(scope) || scope.Name==module.Assembly.Name.Name) continue;
                    MethodReference method=member as MethodReference;FieldReference field=member as FieldReference;
                    if(method!=null && method.Resolve()==null || field!=null && field.Resolve()==null) throw new InvalidDataException("Missing adapter member: "+member.FullName);
                }
            }
            int result=PatchTool.PatchInstalledFiles(new[] {installed,output,helper,installed,Path.Combine(installed,"RheingoldSessionController.dll")});
            if(result!=0) return result;
            File.Copy(Path.Combine(Path.GetDirectoryName(template),"QRCoder.dll"),Path.Combine(output,"QRCoder.dll"),false);
            return 0;
        } catch(Exception error) {Console.Error.WriteLine(error.Message);return 1;}
    }
}
