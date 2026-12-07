using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Bridge.IstaManualAuth;
using Bridge.SfaPatch;
using Mono.Cecil;

internal static class InstallerTests
{
    private static string stage,root;
    private static int count;
    private static void Check(bool value,string label)
    {if(!value) throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    private static string Hash(string path) {return PackageWorkspace.Hash(File.ReadAllBytes(path));}
    private sealed class Payload {public string name {get;set;} public string action {get;set;} public string sha256 {get;set;} public string originalSha256 {get;set;}}
    private sealed class Package {public Payload[] files {get;set;} public Payload[] requirements {get;set;}}
    private static Package package;
    private static readonly List<string> dependencies=new List<string>();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool CreateHardLink(string fileName,string existingName,IntPtr securityAttributes);
    private static void PrepareDependencies()
    {
        string cache=Path.Combine(root,"dependencies");Directory.CreateDirectory(cache);
        Queue<string> queue=new Queue<string>();HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(Payload file in package.files.Where(f=>f.action=="replace")) queue.Enqueue(file.name);
        foreach(Payload file in package.requirements) queue.Enqueue(file.name);
        while(queue.Count>0) {
            string name=queue.Dequeue();if(!seen.Add(name)) continue;
            string source=Path.Combine(@"E:\ISTA\TesterGUI\bin\Release",name);
            if(!File.Exists(source)) continue;
            try {using(ModuleDefinition module=ModuleDefinition.ReadModule(source)) foreach(AssemblyNameReference reference in module.AssemblyReferences) queue.Enqueue(reference.Name+".dll");}
            catch(BadImageFormatException) { }
            if(package.files.Any(f=>f.name==name) || package.requirements.Any(f=>f.name==name)) continue;
            string copy=Path.Combine(cache,name);File.Copy(source,copy);dependencies.Add(copy);
        }
    }
    private static string ResolveInputsRoot()
    {
        string envInputs=Environment.GetEnvironmentVariable("ISTA_INPUTS_DIR");
        if(!String.IsNullOrWhiteSpace(envInputs) && Directory.Exists(envInputs)) return envInputs;
        return Path.Combine(stage,"inputs");
    }
    private static string Fixture()
    {
        string path=Path.Combine(root,"ISTA '中文 & $() [x] "+Guid.NewGuid().ToString("N"));
        string bin=Path.Combine(path,@"TesterGUI\bin\Release");Directory.CreateDirectory(bin);
        string inputsRoot=ResolveInputsRoot();
        foreach(Payload file in package.files.Where(f=>f.action=="replace")) {
            string original=file.name=="RheingoldSessionController.dll"?Path.Combine(inputsRoot,file.name):
                Path.Combine(inputsRoot,@"originals\"+file.name);
            File.Copy(original,Path.Combine(bin,file.name));
        }
        foreach(Payload file in package.requirements) File.Copy(Path.Combine(@"E:\ISTA\TesterGUI\bin\Release",file.name),Path.Combine(bin,file.name));
        foreach(string dependency in dependencies) {
            string destination=Path.Combine(bin,Path.GetFileName(dependency));
            if(!CreateHardLink(destination,dependency,IntPtr.Zero)) File.Copy(dependency,destination);
        }
        File.WriteAllText(Path.Combine(bin,"ISTAGUI.exe.config"),"synthetic protected configuration");
        File.WriteAllText(Path.Combine(path,"license-test.txt"),"synthetic protected file");
        return path;
    }
    private static string Bin(string path,string name) {return Path.Combine(path,@"TesterGUI\bin\Release\"+name);}
    private static string Snapshot(string path)
    {
        return String.Join("\n",Directory.GetFileSystemEntries(path,"*",SearchOption.AllDirectories).OrderBy(f=>f,StringComparer.Ordinal)
            .Select(f=>f.Substring(path.Length)+(Directory.Exists(f)?"/":":"+Hash(f))).ToArray());
    }
    private static void State(string path,bool applied)
    {
        Package journal=new JavaScriptSerializer().Deserialize<Package>(File.ReadAllText(Path.Combine(path,@"_manual-auth-backup\state.json")));
        foreach(Payload file in journal.files) {
            string target=Bin(path,file.name);
            Check(applied?Hash(target)==file.sha256:file.action=="add"?!File.Exists(target):Hash(target)==file.originalSha256,
                (applied?"installed ":"restored ")+file.name);
        }
        Check(File.ReadAllText(Bin(path,"ISTAGUI.exe.config"))=="synthetic protected configuration" &&
            File.ReadAllText(Path.Combine(path,"license-test.txt"))=="synthetic protected file","protected configuration and license fixture remain unchanged");
    }
    private static OperationResult Run(string path,string action)
    {
        string[] before=Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp"),"SFA-Patch-*");
        OperationResult result;using(InstallerEngine engine=new InstallerEngine(path)) result=engine.Execute(action);
        Check(!Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp"),"SFA-Patch-*").Except(before,StringComparer.OrdinalIgnoreCase).Any(),"temporary payload cleanup after "+action);
        Console.WriteLine("RESULT "+action+" "+result.status+" "+result.ok+" "+result.message);
        if(!result.ok && !String.IsNullOrEmpty(result.error)) Console.WriteLine("ERROR "+result.error);
        return result;
    }

    private static void ClrProbe(string path,string label)
    {
        string bin=Path.GetDirectoryName(Bin(path,"Bridge.IstaManualAuth.dll"));
        ProcessStartInfo start=new ProcessStartInfo {
            FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe"),
            Arguments="-NoLogo -NoProfile -NonInteractive -File \""+Path.Combine(stage,@"tests\Test-ClrLoad.ps1")+"\" -Bin \""+bin+
                "\" -DependencyBin \""+bin+"\" -MethodManifest \""+Path.Combine(stage,@"evidence\patch-verification.json")+"\"",
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        start.EnvironmentVariables["PSModulePath"]=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\Modules");
        using(Process process=Process.Start(start)) {
            string output=process.StandardOutput.ReadToEnd(),error=process.StandardError.ReadToEnd();process.WaitForExit();
            if(process.ExitCode!=0) throw new Exception(label+": "+error+output);
            Dictionary<string,object> result=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output);
            Dictionary<string,object> manifest=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(stage,@"evidence\patch-verification.json")));
            int expectedCount=((System.Collections.ICollection)manifest["modifiedMethods"]).Count;
            Check((bool)result["helperSignatureVerified"],label+" adapter strong-name signature is valid");
            Check(((System.Collections.ICollection)result["integrationMethodsResolved"]).Count==expectedCount,label+" all "+expectedCount+" native integration methods pass isolated CLR JIT preparation");
        }
    }

    private static void EndToEnd()
    {
        string path=Fixture(),before=Snapshot(path);
        string target=Bin(path,"RheingoldProgramming.dll");
        var acl=File.GetAccessControl(target);acl.SetAccessRuleProtection(true,true);File.SetAccessControl(target,acl);
        string permissions=File.GetAccessControl(target).GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
        OperationResult ready=Run(path,"Inspect");
        Check(ready.ok && ready.status=="Ready" && ready.canInstall && !ready.canRestore,"read-only inspection accepts the exact supported original files");
        Check(Snapshot(path)==before,"inspection performs no installation-directory writes");
        OperationResult applied=Run(path,"Apply");
        Check(applied.ok && applied.canRestore && !applied.canInstall,"single operation backs up and installs the embedded payload");State(path,true);
        Check(File.GetAccessControl(target).GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access)==permissions,"Apply preserves explicit protected target permissions");
        ClrProbe(path,"baseline generated package");
        string appliedSnapshot=Snapshot(path);
        Check(Run(path,"Apply").status=="AlreadyApplied" && Snapshot(path)==appliedSnapshot,"repeated installation makes no additional backup or target writes");
        Check(Run(path,"Inspect").status=="AlreadyApplied","installed status is detected from the verified journal and payload");
        OperationResult restored=Run(path,"Revert");
        Check(restored.ok && restored.canInstall && !restored.canRestore,"restore makes the installation available for another install");State(path,false);
        Check(File.GetAccessControl(target).GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access)==permissions,"Revert preserves explicit protected target permissions");
        string reverted=Snapshot(path);
        Check(Run(path,"Revert").status=="AlreadyReverted" && Snapshot(path)==reverted,"repeated restoration makes no target or backup changes");
        Check(Directory.Exists(Path.Combine(path,"_manual-auth-backup")),"restoration retains the verified backup");
    }

    private static void Rejections()
    {
        string unsafeRoot=Fixture();Directory.CreateDirectory(Path.Combine(unsafeRoot,"_manual-auth-backup"));
        string unchanged=Snapshot(unsafeRoot);OperationResult unsafeResult=Run(unsafeRoot,"Apply");
        Check(!unsafeResult.ok && unsafeResult.message=="备份目录权限异常，已停止操作。","installer rejects a precreated untrusted backup before applying");
        Check(Snapshot(unsafeRoot)==unchanged,"rejected backup leaves the selected tree untouched");

        foreach(string changed in new[] {"ISTAGUI.exe","RheingoldVehicleCommunication.dll","RheingoldProgramming.dll","Bridge.IstaManualAuth.dll"}) {
            string path=Fixture();File.WriteAllText(Bin(path,changed),"unsupported content");string before=Snapshot(path);
            OperationResult failed=Run(path,"Apply");
            Check(!failed.ok && !failed.canInstall && Snapshot(path)==before,"file mismatch refuses before mutation: "+changed);
            Check(!Directory.Exists(Path.Combine(path,"_manual-auth-backup")),"mismatch creates no installation backup");
        }
        string unsupported=Path.Combine(root,"not-an-installation");Directory.CreateDirectory(unsupported);
        try {new InstallerEngine(unsupported);throw new Exception("missing root accepted");}
        catch(InvalidDataException ex) {Check(Equals(ex.Data["ErrorKey"],"ErrNotIstaDir"),"missing ISTA directory classifies as ErrNotIstaDir");}
        try {new InstallerEngine(@"\\server\share\ISTA");throw new Exception("network root accepted");}
        catch(InvalidDataException ex) {Check(Equals(ex.Data["ErrorKey"],"ErrNetworkDrive"),"network path classifies as ErrNetworkDrive before filesystem probing");}
        string juncTarget=Fixture(),juncIsta=Path.Combine(root,"ista-junction");
        ProcessStartInfo jpsi=new ProcessStartInfo("cmd.exe","/c mklink /J \""+juncIsta+"\" \""+juncTarget+"\"") {CreateNoWindow=true,UseShellExecute=false};
        using(Process jp=Process.Start(jpsi)) {jp.WaitForExit();}
        try {new InstallerEngine(juncIsta);throw new Exception("junction ISTA root accepted");}
        catch(InvalidDataException ex) {Check(Equals(ex.Data["ErrorKey"],"ErrReparse"),"junction ISTA directory classifies as ErrReparse");}
        string drift=Fixture();Check(Run(drift,"Apply").ok,"prepare drift fixture");
        File.WriteAllText(Bin(drift,"Bridge.IstaManualAuth.dll"),"later external change");string snapshot=Snapshot(drift);
        Check(!Run(drift,"Revert").ok && Snapshot(drift)==snapshot,"restore refuses external changes before overwriting files");

        string watchErr;
        Check(!InstallerSettings.ValidateWatchDirectory("watchdir",true,out watchErr) && watchErr=="ErrWatchDirInvalid","ValidateWatchDirectory rejects relative paths");
        Check(!InstallerSettings.ValidateWatchDirectory("C:watchdir",true,out watchErr) && watchErr=="ErrWatchDirInvalid","ValidateWatchDirectory rejects drive-relative paths");
        Check(InstallerSettings.NormalizeWatchDirectory(@"E:\Watch\")==@"E:\Watch" && InstallerSettings.NormalizeWatchDirectory(@"E:\")==@"E:\","NormalizeWatchDirectory strips trailing separator while preserving drive root");
        string missingWatchDir=Path.Combine(root,"nonexistent-watch-dir");
        Check(!InstallerSettings.ValidateWatchDirectory(missingWatchDir,true,out watchErr) && watchErr=="ErrWatchDirMissing","ValidateWatchDirectory returns ErrWatchDirMissing when enabled for missing folder");
        Check(InstallerSettings.ValidateWatchDirectory(missingWatchDir,false,out watchErr),"ValidateWatchDirectory allows missing folder when watch is disabled");
        string realWatchTarget=Path.Combine(root,"real-watch-target");
        Directory.CreateDirectory(realWatchTarget);
        Check(InstallerSettings.ValidateWatchDirectory(realWatchTarget,true,out watchErr),"ValidateWatchDirectory accepts existing directory");
        string juncWatch=Path.Combine(root,"junc-watch-dir");
        using(Process jp=Process.Start(new ProcessStartInfo("cmd.exe","/c mklink /J \""+juncWatch+"\" \""+realWatchTarget+"\"") {CreateNoWindow=true,UseShellExecute=false})) {
            jp.WaitForExit();
            Check(jp.ExitCode==0,"created junction fixture for watch directory validation");
        }
        Check(!InstallerSettings.ValidateWatchDirectory(juncWatch,true,out watchErr) && watchErr=="ErrWatchDirReparse","ValidateWatchDirectory returns ErrWatchDirReparse for junction");

        string legacyRoot=Fixture();
        string legacyDir=Path.Combine(Bin(legacyRoot,".Bridge-SfaSettings-legacy"));
        Directory.CreateDirectory(legacyDir);
        File.WriteAllText(Path.Combine(legacyDir,"settings.json"),"{}");
        string legacySnap=Snapshot(legacyRoot);
        OperationResult legacyInspect=Run(legacyRoot,"Inspect");
        OperationResult legacyApply=Run(legacyRoot,"Apply");
        Check(!legacyInspect.ok && legacyInspect.messageKey=="ErrOtherPatch" && !legacyApply.ok && legacyApply.messageKey=="ErrOtherPatch" && Snapshot(legacyRoot)==legacySnap,
            "legacy .Bridge-SfaSettings backup refuses before mutation with ErrOtherPatch");
    }

    private static void RewriteVehicle(string path,Action<ModuleDefinition> edit)
    {
        string file=Bin(path,"RheingoldVehicleCommunication.dll"),temporary=file+".test";
        DefaultAssemblyResolver resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(Path.GetDirectoryName(file));
        resolver.AddSearchDirectory(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
        using(ModuleDefinition module=ModuleDefinition.ReadModule(file,new ReaderParameters {InMemory=true,AssemblyResolver=resolver})) {edit(module);module.Write(temporary);}
        File.Delete(file);File.Move(temporary,file);
    }

    private static void VersionAndStructure()
    {
        string path=Fixture(),gui=Bin(path,"ISTAGUI.exe");
        string oldVersion=FileVersionInfo.GetVersionInfo(gui).FileVersion,newVersion="9.99.99.99999";
        byte[] bytes=File.ReadAllBytes(gui),oldText=Encoding.Unicode.GetBytes(oldVersion),newText=Encoding.Unicode.GetBytes(newVersion);
        Check(oldText.Length==newText.Length,"synthetic version label has the original resource width");
        for(int offset=0;offset<=bytes.Length-oldText.Length;offset++) {
            bool matches=true;
            for(int n=0;n<oldText.Length;n++) if(bytes[offset+n]!=oldText[n]) {matches=false;break;}
            if(!matches) continue;
            Buffer.BlockCopy(newText,0,bytes,offset,newText.Length);offset+=newText.Length-1;
        }
        File.WriteAllBytes(gui,bytes);
        Check(FileVersionInfo.GetVersionInfo(gui).FileVersion==newVersion,"synthetic GUI version label differs from the verified baseline");
        RewriteVehicle(path,delegate(ModuleDefinition module) {
            TypeDefinition ecu=module.Types.Single(t=>t.FullName=="BMW.Rheingold.VehicleCommunication.ECUKom");
            MethodDefinition extra=new MethodDefinition("FixtureMetadataShift",Mono.Cecil.MethodAttributes.Private|Mono.Cecil.MethodAttributes.Static,module.TypeSystem.Void);
            extra.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ret));ecu.Methods.Insert(0,extra);
        });
        Dictionary<string,string> originals=package.files.Where(f=>f.action=="replace").ToDictionary(f=>f.name,f=>Hash(Bin(path,f.name)));
        Check(Run(path,"Inspect").ok,"different version label and shifted method tokens are accepted by structural matching");
        Check(Run(path,"Apply").ok,"installer generates a package from the synthetic nonbaseline native files");
        using(ModuleDefinition changed=ModuleDefinition.ReadModule(Bin(path,"RheingoldVehicleCommunication.dll")))
            Check(changed.Types.Single(t=>t.FullName=="BMW.Rheingold.VehicleCommunication.ECUKom").Methods.Single(m=>m.Name=="FixtureMetadataShift").Body.Instructions.Single().OpCode==Mono.Cecil.Cil.OpCodes.Ret,
                "unrelated native method introduced by the target build is preserved");
        Check(Run(path,"Revert").ok && originals.All(f=>Hash(Bin(path,f.Key))==f.Value),"rollback restores the exact synthetic nonbaseline originals");
        string shifted=Fixture();
        RewriteVehicle(shifted,delegate(ModuleDefinition module) {
            MethodDefinition request=module.Types.Single(t=>t.FullName=="BMW.Rheingold.VehicleCommunication.ECUKom").Methods.Single(m=>m.Name=="RequestCertificate");
            var backend=request.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SendDataToBackend");
            request.Body.GetILProcessor().InsertBefore(backend,Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Nop));
        });
        Check(Run(shifted,"Apply").ok,"harmless IL shift inside RequestCertificate is accepted by structural matching");
        ClrProbe(shifted,"shifted-IL generated package");
        Check(Run(shifted,"Revert").ok,"shifted-IL fixture rolls back cleanly");

        foreach(bool changedTransport in new[] {false,true}) {
            string unsupported=Fixture();
            RewriteVehicle(unsupported,delegate(ModuleDefinition module) {
                MethodDefinition request=module.Types.Single(t=>t.FullName=="BMW.Rheingold.VehicleCommunication.ECUKom").Methods.Single(m=>m.Name=="RequestCertificate");
                if(!changedTransport) request.Name="UnknownCertificateEntry";
                else {
                    var backend=request.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SendDataToBackend");
                    ((MethodReference)backend.Operand).Name="UnknownBackendTransport";
                }
            });
            string before=Snapshot(unsupported);OperationResult failed=Run(unsupported,"Apply");
            Check(!failed.ok && failed.modules!=null && failed.modules.Any(m=>m.id=="Sec4DiagDiagnostic" && m.status=="Unsupported") && Snapshot(unsupported)==before && !Directory.Exists(Path.Combine(unsupported,"_manual-auth-backup")),
                (changedTransport?"missing native transport anchor":"missing native integration signature")+" is refused before installation writes and returns module report");
        }
        string recovery=Fixture();Check(Run(recovery,"Apply").ok,"prepare recovery independence fixture");
        File.AppendAllText(Bin(recovery,"RheingoldCoreFramework.dll"),"synthetic external dependency change");
        Check(Run(recovery,"Revert").ok,"rollback does not depend on regenerating a package or matching a dependency version");State(recovery,false);
        string adapted=Fixture(),dependency=Bin(adapted,"RheingoldCoreFramework.dll"),rewritten=dependency+".test";
        DefaultAssemblyResolver dependencyResolver=new DefaultAssemblyResolver();dependencyResolver.AddSearchDirectory(Path.GetDirectoryName(dependency));
        dependencyResolver.AddSearchDirectory(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
        using(ModuleDefinition module=ModuleDefinition.ReadModule(dependency,new ReaderParameters {InMemory=true,AssemblyResolver=dependencyResolver})) {
            module.Assembly.Name.Version=new Version(9,8,7,6);module.Write(rewritten);
        }
        File.Delete(dependency);File.Move(rewritten,dependency);
        foreach(Payload file in package.files.Where(f=>f.action=="replace")) {
            string native=Bin(adapted,file.name),temporary=native+".test";
            using(ModuleDefinition module=ModuleDefinition.ReadModule(native,new ReaderParameters {InMemory=true,AssemblyResolver=dependencyResolver})) {
                foreach(AssemblyNameReference reference in module.AssemblyReferences.Where(r=>r.Name=="RheingoldCoreFramework")) reference.Version=new Version(9,8,7,6);
                module.Write(temporary);
            }
            File.Delete(native);File.Move(temporary,native);
        }
        Check(Run(adapted,"Apply").ok,"changed dependency version is adapted without changing trust settings");
        using(ModuleDefinition helper=ModuleDefinition.ReadModule(Bin(adapted,"Bridge.IstaManualAuth.dll"))) {
            Check(!helper.AssemblyReferences.Any(r=>r.Name=="RheingoldCoreFramework"),"helper has zero coupling to RheingoldCoreFramework");
            string[] ext=helper.AssemblyReferences.Where(r=>r.Name!="mscorlib" && r.Name!="System" && !r.Name.StartsWith("System.",StringComparison.Ordinal) &&
                r.Name!="WindowsBase" && r.Name!="PresentationCore" && r.Name!="PresentationFramework").Select(r=>r.Name).ToArray();
            Check(ext.Length==1 && ext[0]=="QRCoder","helper external reference list contains only QRCoder");
        }
        ClrProbe(adapted,"dependency-adapted generated package");
        Check(Run(adapted,"Revert").ok,"dependency-adapted package rolls back");
    }

    private static void TransactionFailures()
    {
        string path=Fixture();
        using(FileStream locked=new FileStream(Bin(path,"RheingoldSessionController.dll"),FileMode.Open,FileAccess.Read,FileShare.Read)) {
            OperationResult failed=Run(path,"Apply");
            Check(!failed.ok && failed.error.Contains("all original files were restored"),"actual target-write failure reports successful automatic rollback");
        }
        State(path,false);
        Check(!Directory.GetFiles(Path.Combine(path,@"TesterGUI\bin\Release"),".manualauth-*.tmp").Any(),"failed installation leaves no target staging files");
        Check(Run(path,"Apply").ok,"installation after successful rollback works");State(path,true);
        using(FileStream locked=new FileStream(Bin(path,"RheingoldProgramming.dll"),FileMode.Open,FileAccess.Read,FileShare.Read)) {
            OperationResult failed=Run(path,"Revert");
            Check(!failed.ok && failed.error.Contains("complete prior state was restored"),"actual restore-write failure restores the complete applied state");
        }
        State(path,true);Check(Run(path,"Revert").ok,"restore after releasing the file lock works");State(path,false);
    }

    private static void UpgradeFromPreviousBuild()
    {
        string path=Fixture();
        Check(Run(path,"Apply").ok,"prepare applied fixture for upgrade test");
        string statePath=Path.Combine(path,@"_manual-auth-backup\state.json");
        JavaScriptSerializer ser=new JavaScriptSerializer();
        Dictionary<string,object> st=ser.Deserialize<Dictionary<string,object>>(File.ReadAllText(statePath));
        string sid=(string)st["sessionId"];
        string payloadPkgPath=Path.Combine(path,@"_manual-auth-backup\"+sid+@"\payload\package.json");
        Dictionary<string,object> payloadPkg=ser.Deserialize<Dictionary<string,object>>(File.ReadAllText(payloadPkgPath));
        payloadPkg["patchId"]="0000000000000000000000000000000000000000000000000000000000000000";
        File.WriteAllText(payloadPkgPath,ser.Serialize(payloadPkg),new UTF8Encoding(false));
        st["packageSha256"]=Hash(payloadPkgPath);
        string sessionManifestPath=Path.Combine(path,@"_manual-auth-backup\"+sid+@"\manifest.json");
        File.WriteAllText(statePath,ser.Serialize(st),new UTF8Encoding(false));
        File.WriteAllText(sessionManifestPath,ser.Serialize(st),new UTF8Encoding(false));

        OperationResult inspectUpgrade=Run(path,"Inspect");
        Check(inspectUpgrade.ok && inspectUpgrade.status=="UpgradeReady" && inspectUpgrade.canInstall && inspectUpgrade.canRestore,
            "previous installer version backup is detected as UpgradeReady");
        OperationResult upgraded=Run(path,"Apply");
        Check(upgraded.ok && upgraded.status=="Applied" && upgraded.canRestore,
            "Apply upgrades seamlessly from verified previous version backup");
        ClrProbe(path,"upgraded package");
        Check(Run(path,"Revert").ok,"reverted upgraded installation cleanly");
        State(path,false);
    }

    private static void ResourcesAndIsolation()
    {
        string exe=Path.Combine(stage,@"release\ISTA离线工作台.exe");
        Assembly built=Assembly.LoadFile(exe);
        Check(built.GetManifestResourceNames().Length==PayloadCatalog.Files.Length,"production exe embeds exactly the approved resource list");
        foreach(EmbeddedFile file in PayloadCatalog.Files) {
            using(Stream input=built.GetManifestResourceStream("SfaPayload."+file.Name))
            using(MemoryStream copy=new MemoryStream()) {input.CopyTo(copy);Check(PackageWorkspace.Hash(copy.ToArray())==file.Hash,"production embedded hash: "+file.Name);}
        }
        Check(FileVersionInfo.GetVersionInfo(exe).ProductName=="ISTA离线工作台","production executable product name matches the requested name");
        string manifestProbe=Encoding.UTF8.GetString(File.ReadAllBytes(exe));
        Check(manifestProbe.Contains("requireAdministrator") && manifestProbe.Contains("dpiAware"),
            "production executable embeds elevation and system DPI awareness in its manifest");
        using(PackageWorkspace workspace=new PackageWorkspace()) {
            string file=Path.Combine(workspace.Root,"Runner.ps1");
            try {File.AppendAllText(file,"changed");throw new Exception("mutable staged script accepted");}
            catch(IOException) {Check(true,"staged script remains locked against replacement while the child runs");}
        }
        string selection=Fixture();
        using(InstallerEngine engine=new InstallerEngine(selection)) {
            bool blocked=false;try {Directory.Move(selection,selection+"-swapped");} catch(IOException) {blocked=true;}
            Check(blocked,"selected real ISTA directory cannot be rename-swapped before first action");
            Check(engine.Execute("Inspect").ok,"retained selected directory supports normal inspection");
            blocked=false;try {Directory.Move(selection,selection+"-swapped");} catch(IOException) {blocked=true;}
            Check(blocked,"selected directory remains bound between GUI actions");
        }
        Directory.Move(selection,selection+"-closed");Check(Directory.Exists(selection+"-closed"),"closing installer releases selected tree identity");
        string path=Fixture(),lockName=@"Global\BridgeMobility.SfaPatch."+PackageWorkspace.Hash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
        using(Mutex gate=new Mutex(false,lockName)) {
            gate.WaitOne();OperationResult blocked=null;
            Thread competing=new Thread(delegate() {using(InstallerEngine engine=new InstallerEngine(path)) blocked=engine.Execute("Apply");});
            competing.Start();competing.Join();gate.ReleaseMutex();
            Check(blocked!=null && !blocked.ok && !Directory.Exists(Path.Combine(path,"_manual-auth-backup")),"another installer operation cannot write concurrently to the same root");
        }
    }

    private sealed class MockWindowRegistryStore : IRegistryStore
    {
        internal readonly Dictionary<string, RegistryValueSnapshot> Data =
            new Dictionary<string, RegistryValueSnapshot>(StringComparer.OrdinalIgnoreCase);

        public bool TryGetValue(string keyName, out RegistryValueSnapshot snapshot)
        {
            RegistryValueSnapshot found;
            if (Data.TryGetValue(keyName, out found) && found != null && found.Existed) {
                snapshot = RegistryValueSnapshot.Present(found.ValueKind, found.Value);
                return true;
            }
            snapshot = RegistryValueSnapshot.Absent();
            return false;
        }

        public void SetStringValue(string keyName, string value)
        {
            Data[keyName] = RegistryValueSnapshot.Present(RegistryValueKind.String, value);
        }

        public void RestoreValue(string keyName, RegistryValueSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.Existed) {
                Data.Remove(keyName);
                return;
            }
            Data[keyName] = RegistryValueSnapshot.Present(snapshot.ValueKind, snapshot.Value);
        }
    }

    private static byte[] BuildExpiringSoonCertDer(DateTime notBeforeUtc, DateTime notAfterUtc)
    {
        using(System.Security.Cryptography.RSACryptoServiceProvider rsa = new System.Security.Cryptography.RSACryptoServiceProvider(1024)) {
            System.Security.Cryptography.RSAParameters p = rsa.ExportParameters(false);
            byte[] mod = TrimCertInt(p.Modulus);
            byte[] exp = TrimCertInt(p.Exponent);
            byte[] spki = DerSeq(DerSeq(DerTag(0x06, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), new byte[] { 0x05, 0x00 }),
                DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, DerSeq(DerTag(0x02, mod), DerTag(0x02, exp)))));
            byte[] alg = DerSeq(DerTag(0x06, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), new byte[] { 0x05, 0x00 });
            byte[] name = DerSeq(DerTag(0x31, DerSeq(DerTag(0x06, new byte[] { 0x55, 0x04, 0x03 }), DerTag(0x0C, Encoding.UTF8.GetBytes("TestCert")))));
            byte[] val = DerSeq(
                DerTag(0x17, Encoding.ASCII.GetBytes(notBeforeUtc.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "Z")),
                DerTag(0x17, Encoding.ASCII.GetBytes(notAfterUtc.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "Z")));
            byte[] tbs = DerSeq(DerTag(0x02, new byte[] { 0x01 }), alg, name, val, name, spki);
            byte[] sig = rsa.SignData(tbs, System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5"));
            return DerSeq(tbs, alg, DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, sig)));
        }
    }
    private static byte[] TrimCertInt(byte[] raw)
    {
        int start = 0; while (start < raw.Length - 1 && raw[start] == 0) start++;
        bool needZero = (raw[start] & 0x80) != 0;
        byte[] outB = new byte[(raw.Length - start) + (needZero ? 1 : 0)];
        Buffer.BlockCopy(raw, start, outB, needZero ? 1 : 0, raw.Length - start);
        return outB;
    }
    private static byte[] DerSeq(params byte[][] items) { return DerTag(0x30, ConcatBytes(items)); }
    private static byte[] DerTag(byte tag, byte[] content)
    {
        List<byte> len = new List<byte>(); int n = content.Length;
        if (n < 128) len.Add((byte)n);
        else { List<byte> t = new List<byte>(); while (n > 0) { t.Insert(0, (byte)(n & 0xFF)); n >>= 8; } len.Add((byte)(0x80 | t.Count)); len.AddRange(t); }
        byte[] r = new byte[1 + len.Count + content.Length]; r[0] = tag; len.CopyTo(r, 1);
        Buffer.BlockCopy(content, 0, r, 1 + len.Count, content.Length); return r;
    }
    private static byte[] ConcatBytes(params byte[][] parts)
    {
        int total = 0; foreach (byte[] pt in parts) total += pt.Length;
        byte[] res = new byte[total]; int off = 0;
        foreach (byte[] pt in parts) { Buffer.BlockCopy(pt, 0, res, off, pt.Length); off += pt.Length; }
        return res;
    }

    private static IEnumerable<Control> Controls(Control owner)
    {foreach(Control control in owner.Controls) {yield return control;foreach(Control nested in Controls(control)) yield return nested;}}
    private static void VerifyMnemonicsDisabled(Control owner, string context)
    {
        List<string> bad=new List<string>();
        foreach(Control c in Controls(owner)) {
            Label lbl=c as Label;
            if(lbl!=null && lbl.UseMnemonic) {
                bad.Add("Label("+(lbl.Text ?? "")+")");
            }
            ButtonBase btn=c as ButtonBase;
            if(btn!=null && btn.UseMnemonic) {
                bad.Add(btn.GetType().Name+"("+(btn.Text ?? "")+")");
            }
        }
        Check(bad.Count==0,"All Label/CheckBox/RadioButton/Button controls disable UseMnemonic ("+context+(bad.Count>0?": "+String.Join(", ",bad.ToArray()):"")+")");
    }
    private static void ForceLayoutRecursive(Control owner)
    {
        owner.PerformLayout();
        foreach(Control child in owner.Controls) {
            if(child.Visible) ForceLayoutRecursive(child);
        }
    }
    private static void VerifyAllVisibleControlsFit(Form window, string context)
    {
        ForceLayoutRecursive(window);
        List<string> failures=new List<string>();
        TextFormatFlags singleFlags=TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        foreach(Control c in Controls(window)) {
            if(!c.Visible || String.IsNullOrEmpty(c.Text)) continue;
            Button btn=c as Button;
            if(btn!=null) {
                if(btn.Text=="—" || btn.Text=="×") continue;
                Size sz=TextRenderer.MeasureText(btn.Text,btn.Font,new Size(int.MaxValue,int.MaxValue),singleFlags);
                if(sz.Width+8>btn.ClientSize.Width || sz.Height>btn.ClientSize.Height) {
                    failures.Add("Button["+btn.Text+"] need="+sz.Width+"x"+sz.Height+" avail="+btn.ClientSize.Width+"x"+btn.ClientSize.Height);
                }
                continue;
            }
            CheckBox cb=c as CheckBox;
            if(cb!=null) {
                Size sz=TextRenderer.MeasureText(cb.Text,cb.Font,new Size(int.MaxValue,int.MaxValue),singleFlags);
                Size pref=cb.GetPreferredSize(Size.Empty);
                int needH=Math.Max(sz.Height,pref.Height);
                if(sz.Width+20>cb.ClientSize.Width || needH>cb.ClientSize.Height) {
                    failures.Add("CheckBox["+cb.Text+"] need="+(sz.Width+20)+"x"+needH+" avail="+cb.ClientSize.Width+"x"+cb.ClientSize.Height);
                }
                continue;
            }
            RadioButton rb=c as RadioButton;
            if(rb!=null) {
                Size sz=TextRenderer.MeasureText(rb.Text,rb.Font,new Size(int.MaxValue,int.MaxValue),singleFlags);
                Size pref=rb.GetPreferredSize(Size.Empty);
                int needH=Math.Max(sz.Height,pref.Height);
                if(sz.Width+20>rb.ClientSize.Width || needH>rb.ClientSize.Height) {
                    failures.Add("RadioButton["+rb.Text+"] need="+(sz.Width+20)+"x"+needH+" avail="+rb.ClientSize.Width+"x"+rb.ClientSize.Height);
                }
                continue;
            }
            Label lbl=c as Label;
            if(lbl!=null) {
                if(lbl.AutoEllipsis) continue;
                if(lbl.TextAlign==ContentAlignment.TopLeft && lbl.Height>=30) continue;
                int availW=lbl.ClientSize.Width-lbl.Padding.Horizontal;
                int availH=lbl.ClientSize.Height-lbl.Padding.Vertical;
                Size sz=TextRenderer.MeasureText(lbl.Text,lbl.Font,new Size(int.MaxValue,int.MaxValue),singleFlags);
                if(sz.Width>availW || sz.Height>availH) {
                    failures.Add("Label["+lbl.Text+"] need="+sz.Width+"x"+sz.Height+" avail="+availW+"x"+availH);
                }
            }
        }
        Check(failures.Count==0,"All visible Labels/CheckBoxes/RadioButtons/Buttons fit without clipping or wrapping ("+context+(failures.Count>0?": "+String.Join("; ",failures.ToArray()):"")+")");
    }
    private static void SaveControlBitmap(Control window, string fileName)
    {
        using(Bitmap bitmap=new Bitmap(window.Width,window.Height)) {
            window.DrawToBitmap(bitmap,new Rectangle(0,0,window.Width,window.Height));
            bitmap.Save(Path.Combine(root,fileName));
        }
    }
    private sealed class MockIstaWatcher : IIstaProcessWatcher
    {
        internal bool Running = true;
        internal int Pid = 77777;
        public bool IsRunning { get { return Running; } }
        public int ProcessId { get { return Pid; } }
        public void Dispose() { }
    }
    private sealed class MockIstaLauncher : IIstaLauncher
    {
        internal MockIstaWatcher LastWatcher;
        public IIstaProcessWatcher LaunchOrAttach(string istaRoot, out string errorKey)
        {
            errorKey = null;
            LastWatcher = new MockIstaWatcher();
            return LastWatcher;
        }
    }
    private sealed class MockVciNetworkProbe : INetworkAdapterProbe
    {
        internal readonly List<EthernetAdapterInfo> Adapters = new List<EthernetAdapterInfo>();
        public IList<EthernetAdapterInfo> GetEthernetAdapters() { return Adapters; }
    }
    private sealed class MockVciSerialProbe : ISerialPortProbe
    {
        internal string[] Ports = new string[0];
        public string[] GetAvailableComPorts() { return Ports; }
    }
    private sealed class MockVciPassThruProbe : IPassThruProbe
    {
        internal readonly List<PassThruDeviceInfo> Devices = new List<PassThruDeviceInfo>();
        public IList<PassThruDeviceInfo> GetPassThruDevices() { return Devices; }
    }
    private static void VerifyCustomerCopyGate()
    {
        string saved=InstallerText.CurrentLanguage;
        try {
            string[] langs={"zh-CN","en-US","ja-JP"};
            string[] allKeys={
                "Title","TabWorkbench","TabVerify","TabPatch","TabOptimize","TabTools",
                "TabExtVci","TabExtSdp","TabExtVo","TabExtRescue",
                "LaunchIstaBtn","BagTitle","BagAddBtn","BagPasteBtn","BagExportBtn","BagDeleteBtn","BagClearAllBtn","BagOpenDirBtn","BagEmpty",
                "BagFileCount","BagImported","BagExported","BagCleared","BagDeleted","BagCountBadge","BagCertAlert","BagDetailsTitle",
                "ConfirmClearAllBags","ConfirmUnpatchedLaunch","WbPatchOn","WbPatchUpgrade","WbPatchOff","WbOptSummary",
                "RecentReqBtn","RecentReqTitle","RecentReqEmpty","ReqExportBtn","ReqCopyBtn","ReqClearBtn","ReqCopied","ReqExported",
                "ErrBagVinInvalid","ErrBagNeedVin","ErrPasteEmpty",
                "ErrIstaExeMissing","ErrIstaLaunchFailed","WbWatchOn","WbWatchOff","VerifySaveBagBtn","VerifyFileTag",
                "CapsuleExpandBtn","CapsuleRunning","CapsuleRunningVin",
                "BrowseTitle","Browse","Install","DeployOneClickBtn","DeployUpgradeBtn","CreateShortcutBtn","ShortcutCreated","Restore","Close","Checking","Applying","Reverting",
                "DeployChkOpt","DeployChkShortcut","DeployChkRestoreOpt","StatusUpgradeReady",
                "Mod_VehicleOrderOffline","Mod_ZgwOfflineRescue","Mod_FastaOfflineGuard",
                "ModApplied","ModNotPresent","ModUnsupported","OptEnetTitle","OptQuickTitle","OptDiagTitle","OptHygieneTitle","OptSingleTitle","OptBenchTitle",
                "OptEnetDesc","OptQuickDesc","OptDiagDesc","OptHygieneDesc","OptSingleDesc","OptBenchDesc",
                "OptPreset5mBtn","OptPreset10mBtn","OptPreset30mBtn",
                "OptStateOn","OptStateOff","OptStatePartial","OptApply","OptRestore","OptReadyStatus","OptNoneSelected","ErrOptBackupCorrupt","OptCorruptResetConfirm","OptApplied","OptRestored",
                "ToolWatchEnable","ToolAutoExport","ToolTimeout","ToolSaveSettings","ToolOpenDir","ToolSettingsSaved","ToolSettingsSaveFail",
                "ErrWatchDirRequired","ErrWatchDirInvalid","ErrWatchDirIsta","ErrWatchDirMissing","ErrWatchDirReparse","ToolVerifyTitle","ToolOpenFile","ToolInspectPaste",
                "VerifyPass","VerifyFail","VerifyEmpty","VerifyFileFilter","BagFileFilter","ErrIstaRunning","ErrOtherPatch","ErrBackupAcl","ErrBackupCorrupt","ErrIncompleteTx",
                "ErrRecoveryFailed","ErrApplyRestored","ErrRevertRestored","ErrFileMismatch","ErrReparse","ErrAccessDenied","ErrOptAccessDenied",
                "ErrOptFailed","ErrNotIstaDir","ErrNetworkDrive","ErrUnsupportedStructure","ErrBusy","ErrPowerShell","ErrGeneric",
                "ErrPkgPathEmpty","ErrPkgPathInvalid","ErrPkgNotFound","ErrPkgReparse","ErrPkgEmpty","ErrPkgTooLarge","ErrPkgReadFail",
                "ErrPkgPemInvalid","ErrPkgUnknownFormat","ErrPkgJsonInvalid","ErrPkgJsonSchema","ErrPkgIsRequest","ErrPkgVinConflict",
                "ErrPkgVinMissing","ErrPkgVinMismatch","ErrPkgSec4DiagVinMissing","ErrPkgSec4DiagCertMissing","ErrPkgSec4DiagChainMissing","ErrPkgSec4DiagChainEmpty",
                "ErrPkgScVinMissing","ErrPkgScNoNcd","ErrPkgScItemInvalid","ErrPkgScTargetMissing","ErrPkgScEmptyNcd","ErrPkgEcuValErrCode","ErrPkgEcuValNoItems",
                "ErrPkgStatusFail","ErrPkgTokenVinMissing","ErrPkgTokenVersion","ErrPkgTokenStatusOverall","ErrPkgTokenNoPkg",
                "ErrPkgTokenEmptyPkg","ErrPkgTokenItemInvalid","ErrPkgTokenMissingFeature","ErrPkgZipEmpty","ErrPkgZipTooMany",
                "ErrPkgZipEntryPath","ErrPkgZipEntryTooLarge","ErrPkgZipTotalTooLarge","ErrPkgZipEmptyNcd","ErrPkgZipNoNcd",
                "ErrPkgZipNoFiles","ErrPkgZipUnknownEntry","ErrPkgZipInvalid","ErrPkgZipBadUtf8","ErrPkgXmlInvalid","ErrPkgXmlAppMismatch","ErrPkgXmlUiMismatch",
                "ErrPkgFscInvalid","ErrPkgFscTooShort","ErrPkgFscNeedCert","ErrPkgFscBadSig","ErrPkgCertInvalid",
                "ErrPkgCertNotYetValid","ErrPkgCertExpired",
                "ErrPkgIbacVinRequired","ErrPkgIbacFormat","ErrPkgIbacKeyVersion","ErrPkgIbacInvalid","ErrPkgIbacOrderFormat","ErrPkgIbacOrderMismatch","ErrPkgIbacExpired",
                "WarnPkgNonZeroOverall","WarnPkgNoFpXml","WarnPkgCertSoon","WarnPkgCertUnparsed","WarnPkgIbacSoon","WarnPkgVoNoVin",
                "ErrVoEmpty","ErrVoTooLarge","ErrVoInvalid","ErrVoVinInvalid","ErrVoOptionCode",
                "ErrRescueEmpty","ErrRescueTooLarge","ErrRescueJsonInvalid","ErrRescueSchema","ErrRescueVinInvalid","ErrRescueSeriesInvalid",
                "ErrRescueTypeKeyInvalid","ErrRescueILevelInvalid","ErrRescueTargetILevelInvalid","ErrRescueEcuListInvalid","ErrRescueSvkInvalid",
                "ErrRescueFaXmlInvalid","ErrRescueFaVinMismatch","ErrRescueSvtXmlInvalid","ErrRescueAttachUnknown",
                "VciEnvTitle","VciModeLabel","VciHostLabel","VciPortLabel","VciComLabel","VciSuppressLoss","VciCheckBtn","VciApplyBtn","VciRestoreBtn",
                "VciModeUnknown","VciChecked","VciApplied","VciRestored","VciEnvModeLine","VciEnvNicLine","VciEnvComLine","VciEnvPtLine",
                "VciNoneDetected","VciReadyTag","VciMissingTag","ErrVciNeedIsta","ErrVciEdiabasMissing","ErrVciInvalidParam","ErrVciFailed",
                "SdpStatusTitle","SdpBadgeExternal","SdpBadgeBuiltin","SdpBadgeMissing","SdpStatsLine","SdpBrowseTitle","SdpBrowseBtn","SdpMountBtn","SdpRestoreBtn",
                "SdpMounted","SdpRestored","SdpCheckTitle","SdpSelectPlanBtn","SdpExportBtn","SdpPlanFilter","SdpExportFilter","SdpCheckEmpty","SdpCheckComplete","SdpCheckMissing","SdpExported",
                "SdpRepFileLbl","SdpRepKindLbl","SdpRepDirLbl","SdpRepMissingHdr","SdpRepAllReady","SdpPlanKind_TalXml","SdpPlanKind_SvtXml","SdpPlanKind_SecureCodingJson","SdpPlanKind_Unknown",
                "ErrSdpPathEmpty","ErrSdpNetworkPath","ErrSdpPathInvalid","ErrSdpDriveRoot","ErrSdpNotFound","ErrSdpReparse","ErrSdpSystemDir","ErrSdpInsideIsta","ErrSdpMissingMarkers","ErrSdpCheckFailed",
                "VoLoadBtn","VoPasteBtn","VoSaveBagBtn","VoSaveIstaBtn","VoSaveEsysBtn","VoFileFilter","VoXmlSaveFilter",
                "VoSeriesLbl","VoTypeKeyLbl","VoDateLbl","VoPaintLbl","VoUpholLbl","VoSaLbl","VoEWordLbl","VoHoWordLbl",
                "VoDiffNone","VoDiffSummary","VoFmtEsys","VoFmtIsta","VoFmtCompact","VoLoaded","VoExported","VoSavedBag",
                "RescueTitle","RescueBuildILvlLbl","RescueTargetILvlLbl","RescueEcuLbl","RescueAttachBtn","RescueClearAttachBtn","RescueAttachNone","RescueAttachStatus",
                "RescueAttachFilter","RescuePreviewLbl","RescuePrevVin","RescuePrevModel","RescuePrevBuild","RescuePrevTarget","RescuePrevEcus","RescuePrevAttach","RescuePrevReady",
                "RescueSaveBagBtn","RescueExportBtn","RescueExportFilter","RescueSavedBag","RescueExported","RescueAttachedOk",
                "PkgLabelKind","PkgLabelValid","PkgLabelVin","PkgLabelVinCheck","PkgLabelItems","PkgLabelStatus","PkgLabelTargets",
                "PkgLabelCert","PkgLabelErrors","PkgLabelWarnings","PkgValidYes","PkgValidNo","PkgStatusOk","PkgStatusCode","PkgVinMatch","PkgVinMismatch","PkgMoreCount","PkgIbacTarget",
                "BagPill_Sfa","BagPill_Kds","BagPill_Prot","BagPill_Diag","BagPill_Coding","BagPill_Ecu","BagPill_Fsc","BagPill_X509","BagPill_Vo","BagPill_Rescue",
                "PkgKind_Unknown","PkgKind_SfaToken","PkgKind_KdsOffline","PkgKind_ProgrammingProtection","PkgKind_Sec4Diag",
                "PkgKind_SecureCodingJson","PkgKind_SecureCodingNcdZip","PkgKind_EcuValidation","PkgKind_FscSwt","PkgKind_X509Certificate","PkgKind_IbacActivationCode",
                "PkgKind_VehicleOrderXml","PkgKind_BlankGatewayRescue",
                "PkgCert_NotApplicable","PkgCert_Valid","PkgCert_ExpiringSoon","PkgCert_NotYetValid","PkgCert_Expired","PkgCert_Invalid",
                "PkgCertRole_leaf","PkgCertRole_chain","PkgCertRole_pem","PkgCertRole_x509","PkgCertRole_fsc","PkgCertRole_ecu","PkgCertRole_ibac"
            };
            string[] forbidden={
                "バックエンド","Telemetry","telemetry","fallback","legacy","兼容层","内部异常","StackTrace",
                "自动记录","备份原始值","backed up automatically","自動で安全にバックアップ","バックアップされます",
                "自动交付","auto-delivery","弹窗时自动","备料袋","折叠为",
                "VIN17","NotBefore","NotAfter","SCB JSON","NCD ZIP","Result: 0"
            };
            string[] buttonKeys={
                "TabWorkbench","TabVerify","TabPatch","TabOptimize","TabTools",
                "TabExtVci","TabExtSdp","TabExtVo","TabExtRescue",
                "LaunchIstaBtn","BagAddBtn","BagPasteBtn","BagExportBtn","BagDeleteBtn","BagClearAllBtn","BagOpenDirBtn",
                "VerifySaveBagBtn","CapsuleExpandBtn",
                "OptPreset5mBtn","OptPreset10mBtn","OptPreset30mBtn",
                "RecentReqBtn","ReqExportBtn","ReqCopyBtn","ReqClearBtn",
                "VciCheckBtn","VciApplyBtn","VciRestoreBtn",
                "SdpBrowseBtn","SdpMountBtn","SdpRestoreBtn","SdpSelectPlanBtn","SdpExportBtn",
                "VoLoadBtn","VoPasteBtn","VoSaveBagBtn","VoSaveIstaBtn","VoSaveEsysBtn",
                "RescueAttachBtn","RescueClearAttachBtn","RescueSaveBagBtn","RescueExportBtn",
                "Browse","Install","DeployOneClickBtn","DeployUpgradeBtn","CreateShortcutBtn","Restore","Close","OptApply","OptRestore","ToolOpenDir","ToolOpenFile","ToolInspectPaste"
            };
            foreach(string lang in langs) {
                InstallerText.CurrentLanguage=lang;
                foreach(string k in allKeys) {
                    string val=InstallerText.Get(k,"__MISSING__");
                    Check(val!="__MISSING__","InstallerText has localization for "+k+" in "+lang);
                    for(int i=0;i<forbidden.Length;i++) {
                        Check(val.IndexOf(forbidden[i],StringComparison.OrdinalIgnoreCase)<0,
                            "Copy gate rejects '"+forbidden[i]+"' in "+k+" ("+lang+")");
                    }
                }
                Check(InstallerText.Get("VerifyFileFilter").Contains("*.crt") && InstallerText.Get("VerifyFileFilter").Contains("*.txt"),
                    "VerifyFileFilter includes *.crt and *.txt in "+lang);
                Check(InstallerText.Get("BagFileFilter").Contains("*.crt") && !InstallerText.Get("BagFileFilter").Contains("*.txt"),
                    "BagFileFilter includes *.crt without *.txt in "+lang);
                if(lang=="ja-JP") {
                    Check(InstallerText.Get("BagPill_Coding")=="コーディング","Japanese BagPill_Coding uses katakana コーディング");
                }
                Check(InstallerText.Get("OptReadyStatus")=="","OptReadyStatus is empty in "+lang);
                string ve=InstallerText.Get("VerifyEmpty");
                Check(!ve.Contains("拖拽") && !ve.Contains("Drop ") && !ve.Contains("ドロップ") && !ve.Contains("貼り付け") && !ve.Contains("粘贴"),
                    "VerifyEmpty omits tutorial drop-hint prose in "+lang);
                foreach(string bk in buttonKeys) {
                    string bv=InstallerText.Get(bk);
                    Check(!bv.Contains("(") && !bv.Contains("（") && !bv.Contains("并") && !bv.Contains(" and ") && !bv.Contains("または"),
                        "Button label concise without conjunctions/parens: "+bk+" ("+lang+")");
                }
            }
        }
        finally { InstallerText.CurrentLanguage=saved; }
    }

    private static void UserInterface()
    {
        VerifyCustomerCopyGate();
        Rectangle portraitNegTop=new Rectangle(2560,-557,1440,2520);
        Point negCap=DpiHelper.PlaceCapsuleTopRight(new Size(340,44),portraitNegTop,20,16);
        Check(negCap.X==3640 && negCap.Y==-541,"PlaceCapsuleTopRight preserves negative Y coordinate on portrait secondary monitor");
        Rectangle leftNegMon=new Rectangle(-1920,-200,1920,1080);
        Rectangle leftCentered=DpiHelper.CenterInWorkingArea(new Size(620,580),leftNegMon);
        Check(leftCentered.X==-1270 && leftCentered.Y==50,"CenterInWorkingArea centers accurately on negative-coordinate monitor");
        Rectangle stranded=DpiHelper.ClampToWorkingArea(new Rectangle(-5000,-4000,620,580),portraitNegTop);
        Check(stranded.X==2560 && stranded.Y==-557,"ClampToWorkingArea rescues off-screen window into active monitor working area");

        WorkbenchStorage.OverrideRootForTest=Path.Combine(root,"ui-workbench");
        string testDesktop=Path.Combine(root,"ui-desktop");
        Directory.CreateDirectory(testDesktop);
        ShortcutCreator.DesktopOverrideForTest=testDesktop;
        try {
        InstallerText.CurrentLanguage="zh-CN";
        MockWindowRegistryStore mockStore=new MockWindowRegistryStore();
        string optBackupPath=Path.Combine(root,"ui-opt-backup","registry-optimization-backup.json");
        IstaOptimizer mockOpt=new IstaOptimizer(mockStore,optBackupPath,delegate { return false; },false);
        MockWindowRegistryStore mockVciStore=new MockWindowRegistryStore();
        string vciBackupPath=Path.Combine(root,"ui-vci-backup","vci-config-backup.json");
        MockVciNetworkProbe mockNetProbe=new MockVciNetworkProbe();
        mockNetProbe.Adapters.Add(new EthernetAdapterInfo("Ethernet 1","Intel I225-V",true,new[] {"169.254.42.10"}));
        MockVciSerialProbe mockSerProbe=new MockVciSerialProbe { Ports=new[] {"COM1","COM3"} };
        MockVciPassThruProbe mockPtProbe=new MockVciPassThruProbe();
        mockPtProbe.Devices.Add(new PassThruDeviceInfo("OpenPort 2.0","Tactrix","op20pt32.dll",false));
        VciConfigManager mockVci=new VciConfigManager(mockVciStore,vciBackupPath,delegate { return false; },mockNetProbe,mockSerProbe,mockPtProbe,false);
        MockWindowRegistryStore mockSdpStore=new MockWindowRegistryStore();
        string sdpBackupPath=Path.Combine(root,"ui-sdp-backup","sdp-mount-backup.json");
        SdpDataManager mockSdp=new SdpDataManager(mockSdpStore,sdpBackupPath,delegate { return false; },false);
        MockIstaLauncher mockLauncher=new MockIstaLauncher();
        string path=Fixture();
        string ediabasDir=Path.Combine(path,@"Ediabas\BIN");
        Directory.CreateDirectory(ediabasDir);
        File.WriteAllText(Path.Combine(ediabasDir,"EDIABAS.INI"),"[Configuration]\r\nInterface = ENET\r\n[TCP]\r\nRemoteHost = 169.254.92.38\r\nPort = 6801\r\n",Encoding.GetEncoding(28591));
        File.WriteAllText(Path.Combine(ediabasDir,"Obd.ini"),"[OBD]\r\nPort=COM1\r\n",Encoding.GetEncoding(28591));
        string extSdpParent=Path.Combine(root,"ui-ext-sdp");
        Directory.CreateDirectory(Path.Combine(extSdpParent,@"psdzdata\swe\btld"));
        Directory.CreateDirectory(Path.Combine(extSdpParent,@"psdzdata\swe\cafd"));
        Directory.CreateDirectory(Path.Combine(extSdpParent,@"psdzdata\mainseries\G020\S18A_24_07_530"));
        Directory.CreateDirectory(Path.Combine(extSdpParent,@"psdzdata\kiswb"));
        File.WriteAllBytes(Path.Combine(extSdpParent,@"psdzdata\swe\btld\btld_00001234.bin.001_002_003"),new byte[2048]);
        File.WriteAllBytes(Path.Combine(extSdpParent,@"psdzdata\swe\cafd\cafd_0000aaaa.caf.001_001_001"),new byte[1024]);
        string uiTalPath=Path.Combine(root,"ui-tal-plan.xml");
        File.WriteAllText(uiTalPath,
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><tal><talLine><blFlash><blFlashTA><sgbmids>" +
            "<sgbmid><processClass>BTLD</processClass><id>00001234</id><mainVersion>001</mainVersion><subVersion>002</subVersion><patchVersion>003</patchVersion></sgbmid>" +
            "<sgbmid><processClass>SWFL</processClass><id>0000DEAD</id><mainVersion>001</mainVersion><subVersion>000</subVersion><patchVersion>000</patchVersion></sgbmid>" +
            "</sgbmids></blFlashTA></blFlash></talLine></tal>",
            new UTF8Encoding(false));
        InstallerWindow window=new InstallerWindow(path,mockOpt,mockLauncher,mockVci,mockSdp);
        window.ExecutablePathOverrideForTest=Path.Combine(stage,@"release\ISTA离线工作台.exe");
        Check(!Directory.Exists(WorkbenchStorage.RecentRequestsRoot),
            "Unpatched InstallerWindow startup defers WorkbenchStorage directory creation");
        Check(Controls(window).OfType<Button>().Any(b=>b.Text=="—"),"Header bar provides minimize button");
        float expectedScale=DpiHelper.GetScaleFactor();
        int expectedW=DpiHelper.Scale(620,expectedScale),expectedH=DpiHelper.Scale(580,expectedScale);
        Exception failure=null;int phase=0;
        DateTime limit=DateTime.UtcNow.AddSeconds(45);
        System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer {Interval=100};
        timer.Tick+=delegate {
            try {
                if(DateTime.UtcNow>limit) throw new Exception("UI workflow timed out");
                if(window.Busy) return;
                if(failure!=null) {timer.Stop();window.Close();return;}
                Check(window.LastResult!=null && window.LastResult.ok,"UI operation reaches a successful result at phase "+phase);
                string caption=phase==0?"Ready":phase==1?"Applied":"Reverted";
                Check(window.FormBorderStyle==FormBorderStyle.None,"installer window uses borderless popup style");
                Check(window.ClientSize.Width==expectedW && window.ClientSize.Height==expectedH,"4-tab workbench scales 620x580 size by system DPI");
                Check(!Controls(window).OfType<Label>().Any(l=>l.Text.Contains("自动备份原版")),"installer omits explanatory subtitle prose");
                Check(window.Text=="ISTA 离线工作台","workbench window uses expected title");
                if(phase==0) {
                    Check(window.ActiveTabIndex==2,"unpatched startup auto-routes to Patch onboarding tab (index 2)");
                    Label[] modReadyLabels=Controls(window).OfType<Label>().Where(l=>l.Text=="✓ 已适配").ToArray();
                    Check(modReadyLabels.Length==14 && modReadyLabels.All(l=>l.Visible && l.Bottom<=l.Parent.ClientSize.Height),
                        "Patch tab renders all 14 module compatibility statuses without vertical clipping");
                    Check(Controls(window).OfType<Label>().Any(l=>l.Text=="安全设码 2.0") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="模块证书校验") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="FSC / SWT 导入") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="KDS 离线防盗") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="HDD 导航 FSC") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="配置单导入") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="网关离线急救") &&
                        Controls(window).OfType<Label>().Any(l=>l.Text=="离线会话防护"),
                        "Patch tab shows ZH labels for Modules 7 through 14");
                    Check(Controls(window).OfType<Button>().Any(b=>b.Text=="一键部署"),
                        "Patch onboarding primary button defaults to one-click deploy");
                    VerifyMnemonicsDisabled(window,"InstallerWindow");
                    SaveControlBitmap(window,"installer-tab-deploy-patch.png");
                    SaveControlBitmap(window,"installer-ready.png");
                    Button langBtnInit=Controls(window).OfType<Button>().Single(b=>b.Text=="文/A");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtnInit.PerformClick();
                        VerifyAllVisibleControlsFit(window,"TabPatch/"+code);
                        if(code=="en-US") SaveControlBitmap(window,"installer-tab-patch-en.png");
                    }

                    window.SelectTab(0);
                    Check(window.ActiveTabIndex==0,"SelectTab(0) switches to Workbench tab");
                    string sampleSfa="{\"VIN17\":\"WBA12345678901234\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
                    string bagFile=Path.Combine(root,"ui-bag-sfa.json");
                    File.WriteAllText(bagFile,sampleSfa,new UTF8Encoding(false));
                    VehicleBagImportResult bagRes=window.ImportFilesToBagForTest(new[] {bagFile},"");
                    Check(bagRes!=null && bagRes.Ok && Controls(window).OfType<ListBox>().Single().Items.Count==1,"Tab 0 imports vehicle bag and renders list entry");
                    string pasteVin="WBA22222222222222";
                    VehicleBagImportResult pasteRes=window.TriggerPasteBagForTest(sampleSfa.Replace("WBA12345678901234",pasteVin),pasteVin);
                    Check(pasteRes!=null && pasteRes.Ok && Controls(window).OfType<ListBox>().Single().Items.Count==2,"Tab 0 paste import stores second VIN bag");
                    string exportZip=Path.Combine(root,"ui-bag-export.zip");
                    int exportedCount=window.TriggerExportBagArchiveForTest("WBA12345678901234",exportZip);
                    Check(exportedCount==1 && File.Exists(exportZip),"Tab 0 exports single-VIN bag archive ZIP");
                    Check(!window.AllowDrop && !Controls(window).Any(c=>c.AllowDrop),
                        "Elevated InstallerWindow disables drag-drop across all controls");
                    Button openBagDirBtn=Controls(window).OfType<Button>().Single(b=>b.Text==InstallerText.Get("BagOpenDirBtn"));
                    Check(openBagDirBtn.BackColor==Color.FromArgb(243,245,247),
                        "Secondary buttons on white cards use CanvasGray (#F3F5F7) fill for visible contrast");
                    SaveControlBitmap(window,"installer-tab-workbench.png");

                    Check(Controls(window).OfType<Button>().Any(b=>b.Text=="工作台") &&
                        Controls(window).OfType<Button>().Any(b=>b.Text=="验包") &&
                        Controls(window).OfType<Button>().Any(b=>b.Text=="补丁") &&
                        Controls(window).OfType<Button>().Any(b=>b.Text=="优化") &&
                        Controls(window).OfType<Button>().Any(b=>b.Text=="扩展") &&
                        Controls(window).OfType<Button>().Any(b=>b.Text=="启动 ISTA"),
                        "UI shows ZH 5-tab titles and Launch button");

                    Check(Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text=="VIN" && TextRenderer.MeasureText(l.Text,l.Font).Width<=l.ClientSize.Width),
                        "Workbench VIN label fits without clipping");

                    Button langBtn=Controls(window).OfType<Button>().Single(b=>b.Text=="文/A");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Button launchB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("LaunchIstaBtn"));
                        Button addB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("BagAddBtn"));
                        Button pasteB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("BagPasteBtn"));
                        Button expB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("BagExportBtn"));
                        Button delB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("BagDeleteBtn"));
                        Button clrB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("BagClearAllBtn"));
                        Button openB=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("BagOpenDirBtn"));
                        LinkLabel noticeL=Controls(window).OfType<LinkLabel>().FirstOrDefault(ll=>ll.Text==InstallerText.Get("Notices"));
                        Label bagTitleL=Controls(window).OfType<Label>().Single(l=>l.Text==InstallerText.Get("BagTitle"));
                        Label bagStLbl=Controls(window).OfType<Label>().FirstOrDefault(l=>l.Text.StartsWith("✓ ",StringComparison.Ordinal));
                        Check(TextRenderer.MeasureText(bagTitleL.Text,bagTitleL.Font).Width<=bagTitleL.ClientSize.Width &&
                            TextRenderer.MeasureText(launchB.Text,launchB.Font).Width+10<=launchB.ClientSize.Width &&
                            TextRenderer.MeasureText(addB.Text,addB.Font).Width+10<=addB.ClientSize.Width &&
                            TextRenderer.MeasureText(pasteB.Text,pasteB.Font).Width+10<=pasteB.ClientSize.Width &&
                            TextRenderer.MeasureText(expB.Text,expB.Font).Width+10<=expB.ClientSize.Width &&
                            TextRenderer.MeasureText(delB.Text,delB.Font).Width+10<=delB.ClientSize.Width &&
                            TextRenderer.MeasureText(clrB.Text,clrB.Font).Width+10<=clrB.ClientSize.Width &&
                            TextRenderer.MeasureText(openB.Text,openB.Font).Width+10<=openB.ClientSize.Width &&
                            noticeL!=null && TextRenderer.MeasureText(noticeL.Text,noticeL.Font).Width<=noticeL.ClientSize.Width &&
                            (bagStLbl==null || bagStLbl.Width>=500),
                            "Workbench buttons and status row fit without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabWorkbench/"+code);
                        if(code=="en-US") {
                            Check(window.Text=="ISTA Offline Workbench" && InstallerSettings.Load().Language=="en-US" &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="Verify") &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="Patch") &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="Optimize") &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="Tools") &&
                                Controls(window).OfType<Label>().Any(l=>l.Text=="KDS Offline") &&
                                Controls(window).OfType<Label>().Any(l=>l.Text=="VO Import") &&
                                Controls(window).OfType<Label>().Any(l=>l.Text=="GW Rescue"),
                                "文/A click 1 switches live to English across 5 tabs and saves");
                            SaveControlBitmap(window,"installer-tab-workbench-en.png");
                        } else if(code=="ja-JP") {
                            Check(window.Text=="ISTA オフラインワークベンチ" && InstallerSettings.Load().Language=="ja-JP" &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="検証") &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="パッチ") &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="最適化") &&
                                Controls(window).OfType<Button>().Any(b=>b.Text=="拡張") &&
                                Controls(window).OfType<Label>().Any(l=>l.Text=="HDD ナビ FSC") &&
                                Controls(window).OfType<Label>().Any(l=>l.Text=="VO 取込") &&
                                Controls(window).OfType<Label>().Any(l=>l.Text=="GW 復旧"),
                                "文/A click 2 switches live to Japanese across 5 tabs and saves");
                            SaveControlBitmap(window,"installer-tab-workbench-ja.png");
                        } else {
                            Check(window.Text=="ISTA 离线工作台" && InstallerSettings.Load().Language=="zh-CN","文/A click 3 restores live Simplified Chinese and saves");
                        }
                    }

                    window.SelectTab(1);
                    Check(window.ActiveTabIndex==1,"SelectTab(1) switches to Verify tab");
                    window.SetToolsInputsForTest(sampleSfa,"WBA12345678901234");
                    window.TriggerTextInspectForTest();
                    Check(window.LastInspectReport!=null && window.LastInspectReport.IsValid,"Verify tab PackageInspector validates pasted SFA response");
                    TextBox inspectResultBox=Controls(window).OfType<TextBox>().FirstOrDefault(t=>t.Multiline && t.ReadOnly);
                    Check(inspectResultBox!=null && inspectResultBox.Text.Contains("SFA 整车/功能令牌") && inspectResultBox.Text.Contains(InstallerText.Get("PkgStatusOk")),
                        "Verify tab inspectResultBox renders localized package kind and status OK in zh-CN");
                    VehicleBagImportResult saveFromVerify=window.TriggerSaveInspectToBagForTest();
                    Check(saveFromVerify!=null && saveFromVerify.Ok,"Verify tab Save Bag action saves validated payload into VehicleBagStore");
                    TextBox verifyBox=Controls(window).OfType<TextBox>().FirstOrDefault(t=>t.Multiline && !t.ReadOnly);
                    Label statusLbl=Controls(window).OfType<Label>().FirstOrDefault(l=>l.Visible && l.AutoEllipsis && l.TextAlign==ContentAlignment.MiddleLeft && l.Font.Bold && l.Width>=400);
                    Check(verifyBox!=null && verifyBox.MaxLength==0,"Verify tab verifyInputBox allows unlimited paste length");
                    Check(statusLbl!=null && statusLbl.Width>=400,"Verify tab settingsStatusLabel has full card width without clipping");
                    window.TriggerSaveSettingsForTest();
                    SaveControlBitmap(window,"installer-tab-verify.png");
                    SaveControlBitmap(window,"installer-tab-verify-zh.png");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Button openFileBtn=Controls(window).OfType<Button>().FirstOrDefault(b=>b.Text==InstallerText.Get("ToolOpenFile"));
                        Button inspectPasteBtn=Controls(window).OfType<Button>().FirstOrDefault(b=>b.Text==InstallerText.Get("ToolInspectPaste"));
                        Button saveBagBtn=Controls(window).OfType<Button>().FirstOrDefault(b=>b.Text==InstallerText.Get("VerifySaveBagBtn"));
                        Check(openFileBtn!=null && inspectPasteBtn!=null && saveBagBtn!=null &&
                            TextRenderer.MeasureText(openFileBtn.Text,openFileBtn.Font).Width+10<=openFileBtn.ClientSize.Width &&
                            TextRenderer.MeasureText(inspectPasteBtn.Text,inspectPasteBtn.Font).Width+10<=inspectPasteBtn.ClientSize.Width &&
                            TextRenderer.MeasureText(saveBagBtn.Text,saveBagBtn.Font).Width+10<=saveBagBtn.ClientSize.Width,
                            "Verify tab buttons fit without clipping in "+code);
                        Check(Controls(window).OfType<CheckBox>().Where(cb=>cb.Text==InstallerText.Get("ToolWatchEnable")||cb.Text==InstallerText.Get("ToolAutoExport")).Count()==2 &&
                            Controls(window).OfType<CheckBox>().Where(cb=>cb.Text==InstallerText.Get("ToolWatchEnable")||cb.Text==InstallerText.Get("ToolAutoExport"))
                            .All(cb=>cb.Height>=26 && cb.Height>=TextRenderer.MeasureText(cb.Text,cb.Font).Height+4),
                            "Verify tab CheckBoxes fit height without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabVerify/"+code);
                        if(code=="en-US") SaveControlBitmap(window,"installer-tab-verify-en.png");
                        else if(code=="ja-JP") SaveControlBitmap(window,"installer-tab-verify-ja.png");
                    }

                    string conflictJson="{\"vin17\":\"WBA12345678901234\",\"ecuValidationResponse\":{\"vin17\":\"WBA99999999999999\",\"bindings\":[{\"ecu\":\"IPB\"}]}}";
                    window.SetToolsInputsForTest(conflictJson,"");
                    window.TriggerTextInspectForTest();
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Check(!inspectResultBox.Text.Contains("{0}") && !inspectResultBox.Text.Contains("{1}") &&
                            inspectResultBox.Text.Contains("WBA12345678901234") && inspectResultBox.Text.Contains("WBA99999999999999"),
                            "Verify tab renders ErrPkgVinConflict args without raw placeholders in "+code);
                    }

                    DateTime utcNow=DateTime.UtcNow;
                    byte[] soonDer=BuildExpiringSoonCertDer(utcNow.AddDays(-5),utcNow.AddDays(3));
                    string soonB64=Convert.ToBase64String(soonDer);
                    string soonSec4Json="{\"vin17\":\"WBA12345678901234\",\"certificate\":\""+soonB64+"\",\"certificateChain\":[\""+soonB64+"\"]}";
                    window.SetToolsInputsForTest(soonSec4Json,"WBA12345678901234");
                    window.TriggerTextInspectForTest();
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Check(!inspectResultBox.Text.Contains("{0}") && !inspectResultBox.Text.Contains("{1}") &&
                            !inspectResultBox.Text.Contains("{2}") && inspectResultBox.Text.Contains("7") &&
                            inspectResultBox.Text.Contains(utcNow.AddDays(3).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)),
                            "Verify tab renders WarnPkgCertSoon 3 args without raw placeholders in "+code);
                    }

                    Check(InstallerText.LocalizeRuntimeKind("KdsToken")==InstallerText.Get("BagPill_Kds"),
                        "LocalizeRuntimeKind maps KdsToken to BagPill_Kds across languages");
                    string[] tooManyFiles=new string[PackageInspector.MaxZipEntriesFsc+1];
                    for(int fi=0;fi<tooManyFiles.Length;fi++) tooManyFiles[fi]=Path.Combine(root,"dummy-"+fi+".json");
                    window.InspectFilesForTest(tooManyFiles);
                    Check(window.LastInspectReport!=null && !window.LastInspectReport.IsValid &&
                        window.LastInspectReport.ErrorItems.Any(ei=>ei.Code=="ErrPkgZipTooMany"),
                        "Multi-file Verify rejects archives exceeding 256 files before zipping");
                    string normalVerifyFile=Path.Combine(root,"verify-normal.json");
                    File.WriteAllText(normalVerifyFile,sampleSfa,new UTF8Encoding(false));
                    string oversizedVerifyFile=Path.Combine(root,"verify-oversized.fsc");
                    using(FileStream fs=new FileStream(oversizedVerifyFile,FileMode.Create,FileAccess.Write,FileShare.None)) {
                        fs.SetLength((long)PackageInspector.MaxPayloadBytes+1024);
                    }
                    window.InspectFilesForTest(new[] {normalVerifyFile,oversizedVerifyFile});
                    Check(window.LastInspectReport!=null && !window.LastInspectReport.IsValid &&
                        window.LastInspectReport.ErrorItems.Any(ei=>ei.Code=="ErrPkgZipEntryTooLarge"),
                        "Multi-file Verify rejects oversized files cleanly without reading into memory");
                    File.Delete(oversizedVerifyFile);

                    string validIbacCode=IbacVerifier.GenerateCode("0084","8901234",DateTime.Now.Date.AddDays(30),5);
                    window.SetToolsInputsForTest("0084:"+validIbacCode,"WBA12345678901234");
                    window.TriggerTextInspectForTest();
                    Button ibacSaveBtn=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VerifySaveBagBtn"));
                    Check(window.LastInspectReport!=null && window.LastInspectReport.IsValid &&
                        window.LastInspectReport.Kind==InspectedPackageKind.IbacActivationCode &&
                        !ibacSaveBtn.Enabled &&
                        inspectResultBox.Text.Contains("0084") &&
                        !inspectResultBox.Text.Contains("Order ") &&
                        !inspectResultBox.Text.Contains("0001-01-01"),
                        "Verify tab validates 15-digit IBAC code cleanly with localized target and disables Save Bag");
                    SaveControlBitmap(window,"installer-tab-verify-ibac.png");

                    window.SetToolsInputsForTest(sampleSfa,"WBA12345678901234");
                    window.TriggerTextInspectForTest();
                    Check(ibacSaveBtn.Enabled,"Valid SFA inspection enables Save Bag button");
                    verifyBox.Text=sampleSfa+" ";
                    Check(window.LastInspectReport==null && !ibacSaveBtn.Enabled,
                        "Editing verifyInputBox invalidates previous inspection report and disables Save Bag");

                    window.SelectTab(3);
                    Check(window.ActiveTabIndex==3,"SelectTab(3) switches to Optimize tab");
                    CheckBox[] optCheckBoxes=Controls(window).OfType<CheckBox>().Where(cb=>
                        cb.Text==InstallerText.Get("OptEnetTitle") || cb.Text==InstallerText.Get("OptQuickTitle") ||
                        cb.Text==InstallerText.Get("OptDiagTitle") || cb.Text==InstallerText.Get("OptHygieneTitle") ||
                        cb.Text==InstallerText.Get("OptSingleTitle") || cb.Text==InstallerText.Get("OptBenchTitle")).ToArray();
                    Check(optCheckBoxes.Length==6 && optCheckBoxes.Count(cb=>cb.Checked)==4,
                        "Optimize tab displays 6 groups with 4 standard groups checked by default");
                    window.TriggerOptimizeApplyForTest();
                    Check(mockStore.Data.Count>0 && File.Exists(optBackupPath),
                        "Default Optimize Apply writes standard vehicle optimization keys to mock store");
                    int fourGroupCount=mockStore.Data.Count;
                    foreach(CheckBox ocb in optCheckBoxes) ocb.Checked=true;
                    window.TriggerOptimizeApplyForTest();
                    Check(mockStore.Data.Count>fourGroupCount,"Selecting all 6 Optimize groups writes additional opt-in keys");
                    CheckBox singleCb=optCheckBoxes.Single(cb=>cb.Text==InstallerText.Get("OptSingleTitle"));
                    CheckBox benchCb=optCheckBoxes.Single(cb=>cb.Text==InstallerText.Get("OptBenchTitle"));
                    singleCb.Checked=false;
                    benchCb.Checked=false;
                    window.SelectTab(0);
                    window.SelectTab(3);
                    Check(!singleCb.Checked && !benchCb.Checked,
                        "RefreshOptimizeStatus preserves manual uncheck state before Apply");
                    window.TriggerOptimizeApplyForTest();
                    Check(mockStore.Data.Count==fourGroupCount,
                        "Optimize Apply syncs unchecked groups back to original state");
                    foreach(CheckBox ocb in optCheckBoxes) ocb.Checked=true;
                    window.TriggerOptimizeApplyForTest();
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        CheckBox[] localizedCbs=Controls(window).OfType<CheckBox>().Where(cb=>
                            cb.Text==InstallerText.Get("OptEnetTitle") || cb.Text==InstallerText.Get("OptQuickTitle") ||
                            cb.Text==InstallerText.Get("OptDiagTitle") || cb.Text==InstallerText.Get("OptHygieneTitle") ||
                            cb.Text==InstallerText.Get("OptSingleTitle") || cb.Text==InstallerText.Get("OptBenchTitle")).ToArray();
                        Check(localizedCbs.Length==6 && localizedCbs.All(cb=>
                            cb.Visible && cb.Bottom<=cb.Parent.ClientSize.Height &&
                            TextRenderer.MeasureText(cb.Text,cb.Font).Width+22<=cb.ClientSize.Width),
                            "All 6 Optimize group checkboxes fit without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabOptimize/"+code);
                        if(code=="en-US") SaveControlBitmap(window,"installer-tab-optimize-en.png");
                    }
                    SaveControlBitmap(window,"installer-tab-deploy-optimize.png");
                    window.TriggerOptimizeRestoreForTest();
                    Check(mockStore.Data.Count==0 && !File.Exists(optBackupPath),"Optimize Restore reverts mock store cleanly and removes backup");
                    Check(!singleCb.Checked && !benchCb.Checked && optCheckBoxes.Count(cb=>cb.Checked)==4,
                        "Optimize Restore resets opt-in groups 5 & 6 checkboxes to unchecked");

                    optCheckBoxes=Controls(window).OfType<CheckBox>().Where(cb=>
                        cb.Text==InstallerText.Get("OptEnetTitle") || cb.Text==InstallerText.Get("OptQuickTitle") ||
                        cb.Text==InstallerText.Get("OptDiagTitle") || cb.Text==InstallerText.Get("OptHygieneTitle") ||
                        cb.Text==InstallerText.Get("OptSingleTitle") || cb.Text==InstallerText.Get("OptBenchTitle")).ToArray();
                    foreach(CheckBox ocb in optCheckBoxes) ocb.Checked=false;
                    window.TriggerOptimizeApplyForTest();
                    Check(Controls(window).OfType<Label>().Any(l=>l.Text==InstallerText.Get("OptNoneSelected")),
                        "Optimize Apply with 0 groups checked warns user with OptNoneSelected");
                    for(int oi=0;oi<optCheckBoxes.Length;oi++) {
                        optCheckBoxes[oi].Checked=(optCheckBoxes[oi].Text!=InstallerText.Get("OptSingleTitle") &&
                            optCheckBoxes[oi].Text!=InstallerText.Get("OptBenchTitle"));
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(optBackupPath));
                    File.WriteAllText(optBackupPath,"{bad",new UTF8Encoding(false));
                    window.SelectTab(3);
                    Button optRestoreBtn=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("OptRestore"));
                    Check(optRestoreBtn.Enabled && Controls(window).OfType<Label>().Any(l=>l.Text==InstallerText.Get("ErrOptBackupCorrupt")),
                        "Corrupt optimization backup keeps Restore enabled and surfaces ErrOptBackupCorrupt");
                    window.SelectTab(2);
                    CheckBox restoreOptChk=Controls(window).OfType<CheckBox>().Single(cb=>cb.Text==InstallerText.Get("DeployChkRestoreOpt"));
                    Check(restoreOptChk.Enabled && !restoreOptChk.Checked,
                        "Corrupt optimization backup does not auto-check sync restore without user confirmation");
                    window.SelectTab(3);
                    window.AutoConfirmCorruptBackupResetForTest=true;
                    window.TriggerOptimizeRestoreForTest();
                    Check(!File.Exists(optBackupPath) && !optRestoreBtn.Enabled,
                        "Confirmed Optimize Restore clears corrupt backup cleanly");

                    window.SelectTab(4);
                    Check(window.ActiveTabIndex==4,"SelectTab(4) switches to Tools tab");

                    window.SelectExtSubTab(0);
                    Check(window.ActiveExtSubTabIndex==0,"Tools subtab 0 opens VCI view");
                    window.TriggerVciInspectForTest();
                    Check(Controls(window).OfType<TextBox>().Any(tb=>tb.Visible && tb.Text.Contains("169.254.42.10") && tb.Text.Contains("COM3") && tb.Text.Contains("OpenPort 2.0")),
                        "VCI view displays live NIC APIPA, COM ports, and PassThru driver summary");
                    window.TriggerVciApplyForTest(VciConnectionMode.Icom,"192.168.68.40","6801","",true);
                    Check(File.Exists(vciBackupPath) && File.ReadAllText(Path.Combine(ediabasDir,"EDIABAS.INI"),Encoding.GetEncoding(28591)).Contains("192.168.68.40"),
                        "VCI Apply writes ICOM host and creates reversible backup");
                    SaveControlBitmap(window,"installer-tab-tools-vci.png");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Button[] vciBtns=new[] {
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VciCheckBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VciApplyBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VciRestoreBtn"))
                        };
                        Check(vciBtns.All(b=>TextRenderer.MeasureText(b.Text,b.Font).Width+10<=b.ClientSize.Width),
                            "Tools VCI buttons fit without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabTools/Vci/"+code);
                        if(code=="en-US") SaveControlBitmap(window,"installer-tab-tools-vci-en.png");
                        else if(code=="ja-JP") SaveControlBitmap(window,"installer-tab-tools-vci-ja.png");
                    }
                    window.TriggerVciRestoreForTest();
                    Check(!File.Exists(vciBackupPath) && File.ReadAllText(Path.Combine(ediabasDir,"EDIABAS.INI"),Encoding.GetEncoding(28591)).Contains("Interface = ENET"),
                        "VCI Restore reverts EDIABAS.INI and cleans backup");

                    window.SelectExtSubTab(1);
                    Check(window.ActiveExtSubTabIndex==1,"Tools subtab 1 opens SDP view");
                    window.TriggerSdpMountForTest(extSdpParent);
                    Check(File.Exists(sdpBackupPath) && mockSdpStore.Data.ContainsKey(SdpDataManager.PsdzDataPathKey),
                        "SDP Mount writes external PsdzDataPath and creates backup");
                    MissingSweReport uiMissingRep=window.TriggerSdpCheckPlanForTest(uiTalPath);
                    Check(uiMissingRep!=null && uiMissingRep.PresentCount==1 && uiMissingRep.MissingCount==1,
                        "SDP Missing-SWE Pre-Check identifies 1 present and 1 missing SWE from TAL XML");
                    Check(Controls(window).OfType<TextBox>().Any(tb=>tb.Visible && tb.ReadOnly && tb.Text.Contains(InstallerText.Get("SdpPlanKind_TalXml")) && !tb.Text.Contains("TalXml") && !tb.Text.Contains("SweRoot:")),
                        "SDP Pre-Check UI box renders localized customer-facing report without internal enum names");
                    string exportedMissingTxt=Path.Combine(root,"ui-missing-swe.txt");
                    Check(window.TriggerSdpExportReportForTest(exportedMissingTxt) && File.Exists(exportedMissingTxt) && File.ReadAllText(exportedMissingTxt).Contains("SWFL-0000DEAD"),
                        "SDP Export writes missing SWE list");
                    string guardTargetDir=Path.Combine(root,"ui-export-guard-target");
                    Directory.CreateDirectory(guardTargetDir);
                    string guardJuncDir=Path.Combine(root,"ui-export-guard-junc");
                    using(Process jp=Process.Start(new ProcessStartInfo("cmd.exe","/c mklink /J \""+guardJuncDir+"\" \""+guardTargetDir+"\"") {CreateNoWindow=true,UseShellExecute=false})) {
                        jp.WaitForExit();
                        Check(jp.ExitCode==0,"created junction fixture for elevated export and attach guard tests");
                    }
                    Check(!window.TriggerSdpExportReportForTest(@"\\server\share\swe.txt") &&
                        !window.TriggerSdpExportReportForTest(Path.Combine(guardJuncDir,"swe.txt")) &&
                        !File.Exists(Path.Combine(guardTargetDir,"swe.txt")),
                        "SDP Export rejects UNC and junction paths without writing");
                    window.TriggerSdpExportReportForTest(exportedMissingTxt);
                    SaveControlBitmap(window,"installer-tab-tools-sdp.png");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Button[] sdpBtns=new[] {
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("SdpBrowseBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("SdpMountBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("SdpRestoreBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("SdpSelectPlanBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("SdpExportBtn"))
                        };
                        Check(sdpBtns.All(b=>TextRenderer.MeasureText(b.Text,b.Font).Width+10<=b.ClientSize.Width),
                            "Tools SDP buttons fit without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabTools/Sdp/"+code);
                        if(code=="ja-JP") SaveControlBitmap(window,"installer-tab-tools-sdp-ja.png");
                    }
                    window.TriggerSdpRestoreForTest();
                    Check(!File.Exists(sdpBackupPath) && !mockSdpStore.Data.ContainsKey(SdpDataManager.PsdzDataPathKey),
                        "SDP Restore reverts registry mount and removes backup");
                    mockSdpStore.SetStringValue(SdpDataManager.PsdzDataPathKey,guardJuncDir);
                    window.TriggerSdpScanForTest();
                    Check(Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("ErrSdpReparse")) &&
                        !Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("ErrReparse")),
                        "SDP scan maps ErrReparse from junction PsdzDataPath to ErrSdpReparse");
                    mockSdpStore.Data.Remove(SdpDataManager.PsdzDataPathKey);
                    window.TriggerSdpScanForTest();

                    window.SelectExtSubTab(2);
                    Check(window.ActiveExtSubTabIndex==2,"Tools subtab 2 opens FA/VO view");
                    string sampleCompactFa="G20#0724*5U91%0300&KGNL$2TB$5AS$6U3-E001+HO01";
                    Check(window.TriggerVoParseTextForTest(sampleCompactFa),"FA/VO parses compact FA string cleanly");
                    window.SetVoFieldsForTest("WBA5U91000F123456",null,null,null,null,null,"2TB 5AS 5DF 6U3",null,null);
                    Check(Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text.Contains("+1") && l.Text.Contains("基本信息")) &&
                        Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("VoFmtCompact")),
                        "FA/VO live diff label and source format badge render localized customer-facing copy");
                    VehicleBagImportResult voBagRes=window.TriggerVoSaveBagForTest();
                    Check(voBagRes!=null && voBagRes.Ok && voBagRes.Summary.Items.Any(it=>it.Kind==InspectedPackageKind.VehicleOrderXml),
                        "FA/VO Save Bag persists validated ISTA VO XML into VehicleBagStore");
                    string exportedIstaVo=Path.Combine(root,"ui-export-ista-vo.xml");
                    string exportedEsysVo=Path.Combine(root,"ui-export-esys-fa.xml");
                    Check(window.TriggerVoExportXmlForTest(true,exportedIstaVo) && File.Exists(exportedIstaVo) && File.ReadAllText(exportedIstaVo).Contains("vehicleOrders") &&
                        window.TriggerVoExportXmlForTest(false,exportedEsysVo) && File.Exists(exportedEsysVo) && File.ReadAllText(exportedEsysVo).Contains("psdz.data.fa"),
                        "FA/VO exports both ISTA XML and E-Sys FA XML cleanly");
                    Check(!window.TriggerVoExportXmlForTest(true,@"\\server\share\vo.xml") &&
                        !window.TriggerVoExportXmlForTest(false,Path.Combine(guardJuncDir,"fa.xml")) &&
                        !File.Exists(Path.Combine(guardTargetDir,"fa.xml")),
                        "FA/VO Export rejects UNC and junction paths without writing");
                    window.TriggerVoExportXmlForTest(true,exportedIstaVo);
                    SaveControlBitmap(window,"installer-tab-tools-vo.png");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Button[] voBtns=new[] {
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VoLoadBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VoPasteBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VoSaveBagBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VoSaveIstaBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("VoSaveEsysBtn"))
                        };
                        Check(voBtns.All(b=>TextRenderer.MeasureText(b.Text,b.Font).Width+10<=b.ClientSize.Width) &&
                            Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text=="VIN" && TextRenderer.MeasureText(l.Text,l.Font).Width<=l.ClientSize.Width),
                            "Tools FA/VO buttons and VIN label fit without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabTools/Vo/"+code);
                        if(code=="ja-JP") SaveControlBitmap(window,"installer-tab-tools-vo-ja.png");
                    }

                    window.SelectExtSubTab(3);
                    Check(window.ActiveExtSubTabIndex==3,"Tools subtab 3 opens Rescue view");
                    window.SetRescueFieldsForTest("WBA5U91000F123456","G20","5U91","S18A-24-07-530","S18A-24-11-530","10, 12, 40");
                    Check(window.TriggerRescueAttachFileForTest(exportedIstaVo),"Rescue attaches validated VO XML cleanly");
                    VehicleBagImportResult rescueBagRes=window.TriggerRescueSaveBagForTest();
                    Check(rescueBagRes!=null && rescueBagRes.Ok && rescueBagRes.Summary.Items.Any(it=>it.Kind==InspectedPackageKind.BlankGatewayRescue),
                        "Rescue Save Bag persists validated rescue JSON into VehicleBagStore");
                    string exportedRescueJson=Path.Combine(root,"ui-export-rescue.json");
                    Check(window.TriggerRescueExportJsonForTest(exportedRescueJson) && File.Exists(exportedRescueJson) && File.ReadAllText(exportedRescueJson).Contains("ista-blank-rescue/1"),
                        "Rescue exports validated JSON profile cleanly");
                    Check(!window.TriggerRescueExportJsonForTest(@"\\server\share\rescue.json") &&
                        !window.TriggerRescueExportJsonForTest(Path.Combine(guardJuncDir,"rescue.json")) &&
                        !File.Exists(Path.Combine(guardTargetDir,"rescue.json")),
                        "Rescue Export rejects UNC and junction paths without writing");
                    string latin1VoPath=Path.Combine(guardTargetDir,"latin1-vo.xml");
                    string latin1VoXml=File.ReadAllText(exportedIstaVo,Encoding.UTF8)
                        .Replace("encoding=\"utf-8\"","encoding=\"ISO-8859-1\"")
                        .Replace("location=\"OFFLINE\"","location=\"M\u00fcnchen\"");
                    Check(latin1VoXml.Contains("M\u00fcnchen"),"prepared ISO-8859-1 VO XML test fixture with umlaut");
                    File.WriteAllBytes(latin1VoPath,Encoding.GetEncoding(28591).GetBytes(latin1VoXml));
                    Check(!window.TriggerRescueAttachFileForTest(@"\\server\share\vo.xml") &&
                        !window.TriggerRescueAttachFileForTest(Path.Combine(guardJuncDir,"latin1-vo.xml")),
                        "Rescue Attach rejects UNC and junction paths");
                    string emptyAttachPath=Path.Combine(root,"empty-attach.xml");
                    File.WriteAllBytes(emptyAttachPath,new byte[0]);
                    Check(!window.TriggerRescueAttachFileForTest(Path.Combine(root,"missing-attach.xml")) &&
                        Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("ErrPkgNotFound")),
                        "Rescue Attach reports ErrPkgNotFound for missing file");
                    Check(!window.TriggerRescueAttachFileForTest(emptyAttachPath) &&
                        Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("ErrPkgEmpty")),
                        "Rescue Attach reports ErrPkgEmpty for 0-byte file");
                    Check(window.TriggerRescueAttachFileForTest(latin1VoPath),
                        "Rescue Attach decodes ISO-8859-1 VO XML cleanly via TryDecodeXmlBytes");
                    string exportedLatin1Rescue=Path.Combine(root,"ui-export-rescue-latin1.json");
                    Check(window.TriggerRescueExportJsonForTest(exportedLatin1Rescue),
                        "Rescue Export writes JSON with attached ISO-8859-1 VO XML");
                    BlankRescueProfile parsedLatin1Rescue=BlankRescueProfile.Parse(File.ReadAllText(exportedLatin1Rescue,Encoding.UTF8));
                    Check(parsedLatin1Rescue.FaXml.Contains("M\u00fcnchen") && !parsedLatin1Rescue.FaXml.Contains("\uFFFD"),
                        "Rescue Export preserves decoded ISO-8859-1 location without UTF-8 corruption");
                    window.SetRescueFieldsForTest("WBA99999999999999","G20","5U91","S18A-24-07-530","","10, 12");
                    Check(window.TriggerRescueSaveBagForTest()==null &&
                        Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("ErrRescueFaVinMismatch") && !l.Text.Contains("{0}")),
                        "Rescue build classifies attached FA XML VIN mismatch as ErrRescueFaVinMismatch");
                    StringBuilder overEcus=new StringBuilder();
                    for(int ei=0;ei<130;ei++) { if(ei>0) overEcus.Append(','); overEcus.Append(ei.ToString("X2")); }
                    window.SetRescueFieldsForTest("WBA5U91000F123456","G20","5U91","S18A-24-07-530","",overEcus.ToString());
                    Check(window.TriggerRescueSaveBagForTest()==null &&
                        Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text==InstallerText.Get("ErrRescueEcuListInvalid")),
                        "Rescue build rejects >128 ECU addresses as ErrRescueEcuListInvalid");
                    window.SetRescueFieldsForTest("WBA5U91000F123456","G20","5U91","S18A-24-07-530","S18A-24-11-530","10, 12, 40");
                    window.TriggerRescueAttachFileForTest(exportedIstaVo);
                    Check(Controls(window).OfType<TextBox>().Any(tb=>tb.Visible && tb.ReadOnly && tb.Text.Contains(InstallerText.Get("RescuePrevReady")) && !tb.Text.Contains("\"schema\"") && !tb.Text.Contains("\"vin17\"")),
                        "Rescue preview box renders localized human-readable summary without raw JSON keys");
                    window.TriggerRescueExportJsonForTest(exportedRescueJson);
                    SaveControlBitmap(window,"installer-tab-tools-rescue.png");
                    foreach(string code in new[] {"en-US","ja-JP","zh-CN"}) {
                        langBtn.PerformClick();
                        Button[] rescueBtns=new[] {
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("RescueAttachBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("RescueClearAttachBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("RescueSaveBagBtn")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("RescueExportBtn"))
                        };
                        Button[] subTabBtns=new[] {
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("TabExtVci")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("TabExtSdp")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("TabExtVo")),
                            Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("TabExtRescue"))
                        };
                        Check(rescueBtns.All(b=>TextRenderer.MeasureText(b.Text,b.Font).Width+10<=b.ClientSize.Width) &&
                            subTabBtns.All(b=>TextRenderer.MeasureText(b.Text,b.Font).Width+10<=b.ClientSize.Width) &&
                            Controls(window).OfType<Label>().Any(l=>l.Visible && l.Text=="VIN" && TextRenderer.MeasureText(l.Text,l.Font).Width<=l.ClientSize.Width),
                            "Tools Rescue buttons, VIN label, and 4 subtabs fit without clipping in "+code);
                        VerifyAllVisibleControlsFit(window,"TabTools/Rescue/"+code);
                        if(code=="ja-JP") SaveControlBitmap(window,"installer-tab-tools-rescue-ja.png");
                    }

                    window.SelectTab(1);
                    window.SetToolsInputsForTest(File.ReadAllText(exportedIstaVo,Encoding.UTF8),"WBA5U91000F123456");
                    window.TriggerTextInspectForTest();
                    Check(window.LastInspectReport!=null && window.LastInspectReport.IsValid &&
                        window.LastInspectReport.Kind==InspectedPackageKind.VehicleOrderXml,
                        "Verify tab validates exported ISTA Vehicle Order XML with VIN match");
                    SaveControlBitmap(window,"installer-tab-verify-vo.png");

                    window.SelectTab(0);
                    SaveControlBitmap(window,"installer-tab-workbench.png");

                    window.SelectTab(2);
                    Check(window.LastResult.canInstall && !window.LastResult.canRestore,"UI enables installation only after inspection");
                    window.Start("Apply");window.Close();
                    Check(!window.IsDisposed && window.Busy && !Controls(window).OfType<Button>().Any(b=>b.Enabled),"in-flight transaction blocks window closure and repeat clicks");
                }
                else if(phase==1) {
                    Check(window.ActiveTabIndex==0,"one-click onboarding deploy auto-routes to Workbench tab (index 0)");
                    Check(Directory.Exists(WorkbenchStorage.RecentRequestsRoot),
                        "Apply ensures RecentRequests directory exists once patched");
                    Check(mockStore.Data.Count>0 && File.Exists(optBackupPath),"one-click deploy enables standard registry optimizations");
                    string lnkPath=Path.Combine(testDesktop,"ISTA 离线工作台.lnk");
                    Check(File.Exists(lnkPath),"one-click deploy creates desktop shortcut in isolated test folder");
                    Check(Controls(window).OfType<Label>().Any(l=>l.Text.Contains(InstallerText.Get("WbPatchOn")) && l.Text.Contains("4/6")),
                        "Workbench status bar reflects installed patch and 4/6 optimization state");
                    SaveControlBitmap(window,"installer-"+caption.ToLowerInvariant()+".png");
                    window.SelectTab(4);
                    window.SelectExtSubTab(0);
                    window.TriggerVciApplyForTest(VciConnectionMode.Icom,"192.168.68.55","6801","",true);
                    window.SelectExtSubTab(1);
                    window.TriggerSdpMountForTest(extSdpParent);
                    Check(File.Exists(vciBackupPath) && File.Exists(sdpBackupPath),"VCI and SDP backups exist before full Patch Revert closure test");
                    window.SelectTab(2);
                    Check(window.LastResult.canRestore && !window.LastResult.canInstall,"installed UI offers restoration");
                    File.Delete(lnkPath);
                    window.SelectTab(0);
                    window.SelectTab(2);
                    Button repairScBtn=Controls(window).OfType<Button>().Single(b=>b.Text==InstallerText.Get("CreateShortcutBtn"));
                    Check(repairScBtn.Enabled,"missing shortcut on patched root enables 1-click CreateShortcutBtn");
                    repairScBtn.PerformClick();
                    Check(File.Exists(lnkPath) && !repairScBtn.Enabled,"1-click CreateShortcutBtn recreates shortcut and disables itself");
                    timer.Stop();
                    byte[] validHelperBytes=File.ReadAllBytes(Bin(path,"Bridge.IstaManualAuth.dll"));
                    File.WriteAllText(Bin(path,"Bridge.IstaManualAuth.dll"),"external drift block");
                    window.Start("Revert");
                    DateTime failRevLimit=DateTime.UtcNow.AddSeconds(15);
                    while(window.Busy && DateTime.UtcNow<failRevLimit) {
                        Application.DoEvents();
                        Thread.Sleep(20);
                    }
                    Check(window.LastResult!=null && !window.LastResult.ok &&
                        mockStore.Data.Count>0 && File.Exists(optBackupPath) && File.Exists(lnkPath) && File.Exists(vciBackupPath) && File.Exists(sdpBackupPath),
                        "failed DLL Revert preserves registry optimizations, VCI/SDP backups, and owned shortcut without premature cleanup");
                    File.WriteAllBytes(Bin(path,"Bridge.IstaManualAuth.dll"),validHelperBytes);
                    window.Start("Revert");
                    timer.Start();
                }
                else {
                    Check(mockStore.Data.Count==0 && !File.Exists(optBackupPath),"Revert with sync option restores registry optimizations cleanly");
                    Check(!File.Exists(vciBackupPath) && !File.Exists(sdpBackupPath) && !mockSdpStore.Data.ContainsKey(SdpDataManager.PsdzDataPathKey) &&
                        File.ReadAllText(Path.Combine(ediabasDir,"EDIABAS.INI"),Encoding.GetEncoding(28591)).Contains("Interface = ENET"),
                        "Revert with sync option closes full restore loop for VCI and SDP backups");
                    Check(!File.Exists(Path.Combine(testDesktop,"ISTA 离线工作台.lnk")),"Revert removes owned desktop shortcut");
                    SaveControlBitmap(window,"installer-"+caption.ToLowerInvariant()+".png");
                    State(path,false);
                    timer.Stop();
                    string exeForTest=Path.Combine(stage,@"release\ISTA离线工作台.exe");
                    string lnkPathAfterRev=Path.Combine(testDesktop,"ISTA 离线工作台.lnk");
                    Check(ShortcutCreator.TryCreateOwnedWorkbenchShortcut(path,exeForTest,"ISTA 离线工作台") && File.Exists(lnkPathAfterRev),
                        "recreated owned shortcut on confirmed unpatched installation");
                    window.SelectTab(3);
                    window.TriggerOptimizeApplyForTest();
                    window.SelectTab(2);
                    Button patchRestoreBtn=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("Restore"));
                    Check(patchRestoreBtn.Enabled,"confirmed unpatched state enables composite Restore for owned artifacts and optimizations");
                    string stateJsonFile=Path.Combine(path,@"_manual-auth-backup\state.json");
                    byte[] savedStateJsonBytes=File.ReadAllBytes(stateJsonFile);
                    File.WriteAllText(stateJsonFile,"{corrupt-journal",new UTF8Encoding(false));
                    window.Start("Inspect");
                    DateTime badInspLimit=DateTime.UtcNow.AddSeconds(15);
                    while(window.Busy && DateTime.UtcNow<badInspLimit) {
                        Application.DoEvents();
                        Thread.Sleep(20);
                    }
                    Check(window.LastResult!=null && !window.LastResult.ok && !window.LastResult.canRestore,
                        "corrupt journal causes Inspect failure with canRestore=false");
                    Check(!patchRestoreBtn.Enabled,
                        "failed Inspect disables Patch tab Restore even when owned artifacts and optimization backup exist");
                    window.Start("Revert");
                    Check(window.LastResult!=null && !window.LastResult.ok && window.LastResult.status!="Reverted" &&
                        File.Exists(lnkPathAfterRev) && ShortcutCreator.HasOwnedArtifacts(path) && mockStore.Data.Count>0,
                        "Start(Revert) refuses cleanup-only shortcut on unverified failed Inspect state");
                    window.SelectTab(3);
                    Button optTabRestoreBtn=Controls(window).OfType<Button>().Single(b=>b.Visible && b.Text==InstallerText.Get("OptRestore"));
                    Check(optTabRestoreBtn.Enabled,"Optimize tab Restore remains independently enabled during Patch Inspect error");
                    File.WriteAllBytes(stateJsonFile,savedStateJsonBytes);
                    window.SelectTab(2);
                    window.Start("Inspect");
                    DateTime okInspLimit=DateTime.UtcNow.AddSeconds(15);
                    while(window.Busy && DateTime.UtcNow<okInspLimit) {
                        Application.DoEvents();
                        Thread.Sleep(20);
                    }
                    Check(window.LastResult!=null && window.LastResult.ok && patchRestoreBtn.Enabled,
                        "restored valid unpatched journal re-enables composite cleanup Restore");
                    window.Start("Revert");
                    Check(window.LastResult!=null && window.LastResult.ok && window.LastResult.status=="Reverted" &&
                        mockStore.Data.Count==0 && !File.Exists(optBackupPath) && !File.Exists(lnkPathAfterRev) && !ShortcutCreator.HasOwnedArtifacts(path),
                        "composite cleanup Restore on confirmed unpatched root cleans optimizations and owned artifacts");
                    window.SelectTab(0);
                    window.LaunchIstaForTest(250);
                    Check(!window.Visible && window.ActiveCapsule!=null,"Launch ISTA folds Workbench to CapsuleWindow");
                    Check(!Controls(window.ActiveCapsule).OfType<Button>().Any(b=>b.Text=="×"),"CapsuleWindow omits ambiguous close button");
                    string testMut="Local\\TestMut_"+Guid.NewGuid().ToString("N");
                    string testEvt="Local\\TestEvt_"+Guid.NewGuid().ToString("N");
                    ManualResetEvent wokeSignal=new ManualResetEvent(false);
                    using(SingleInstanceCoordinator primary=SingleInstanceCoordinator.AcquireOrSignalExisting(testMut,testEvt,delegate {
                        window.BeginInvoke((Action)delegate {
                            window.RestoreAndActivateFromExternalSignal();
                            wokeSignal.Set();
                        });
                    })) {
                        Check(primary.IsPrimaryInstance,"SingleInstanceCoordinator acquires primary mutex");
                        bool secondaryIsPrimary=true;
                        Thread secThread=new Thread(delegate() {
                            using(SingleInstanceCoordinator secondary=SingleInstanceCoordinator.AcquireOrSignalExisting(testMut,testEvt,null)) {
                                secondaryIsPrimary=secondary.IsPrimaryInstance;
                            }
                        });
                        secThread.Start();
                        secThread.Join();
                        Check(!secondaryIsPrimary,"2nd SingleInstanceCoordinator detects existing primary instance");
                        DateTime wakeDeadline=DateTime.UtcNow.AddSeconds(3);
                        while(!wokeSignal.WaitOne(20) && DateTime.UtcNow<wakeDeadline) {
                            Application.DoEvents();
                        }
                        Application.DoEvents();
                        Check(window.Visible && window.ActiveCapsule==null,
                            "2nd instance wakeup unfolds CapsuleWindow back to visible InstallerWindow");
                    }
                    wokeSignal.Dispose();
                    window.LaunchIstaForTest(250);
                    WorkbenchRuntimeStatus.RecordAutoFeedForProcess(mockLauncher.LastWatcher.ProcessId,"WBA12345678901234","SfaToken");
                    window.ActiveCapsule.PollNowForTest();
                    Check(window.ActiveCapsule.LastStatus!=null && window.ActiveCapsule.LastStatus.AutoFeedCount==1 &&
                        Controls(window.ActiveCapsule).OfType<Label>().Any(l=>l.Text.Contains(InstallerText.LocalizeRuntimeKind("SfaToken")) && !l.Text.Contains("SfaToken")),
                        "CapsuleWindow live-reads ISTA process auto-feed status with localized kind");
                    SaveControlBitmap(window.ActiveCapsule,"installer-capsule.png");
                    Controls(window.ActiveCapsule).OfType<Button>().Single(b=>b.Text==InstallerText.Get("CapsuleExpandBtn")).PerformClick();
                    Check(window.Visible && window.ActiveCapsule==null,"Capsule Expand restores Workbench");
                    window.LaunchIstaForTest(250);
                    mockLauncher.LastWatcher.Running=false;
                    window.ActiveCapsule.PollNowForTest();
                    Check(window.IsDisposed && WorkbenchRuntimeStatus.ReadForProcess(mockLauncher.LastWatcher.ProcessId)==null,
                        "Capsule auto-cleans status and exits Workbench when ISTA closes");
                }
                phase++;
            } catch(Exception error) {failure=error;if(!window.Busy) {timer.Stop();window.Close();}}
        };
        window.Shown+=delegate {timer.Start();};Application.Run(window);timer.Dispose();
        if(failure!=null) throw failure;
        Check(phase==3,"GUI performs inspect install and restore as a complete workflow");
        } finally {
            ShortcutCreator.DesktopOverrideForTest=null;
            WorkbenchStorage.OverrideRootForTest=null;
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try {
            stage=Path.GetFullPath(args[0]);root=Path.GetFullPath(args[1]);Directory.CreateDirectory(root);
            package=new JavaScriptSerializer().Deserialize<Package>(File.ReadAllText(Path.Combine(stage,@"dist\package.json")));
            count+=InstallerSecurityTests.Run(root);count+=OptimizerTests.Run(root);count+=EnvToolsTests.Run(root);PrepareDependencies();EndToEnd();UpgradeFromPreviousBuild();Rejections();TransactionFailures();VersionAndStructure();count+=MultiVersionPatchTests.Run(stage,root);ResourcesAndIsolation();
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);UserInterface();
            Console.WriteLine("Passed "+count+" installer checks. Fixtures: "+root);return 0;
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
