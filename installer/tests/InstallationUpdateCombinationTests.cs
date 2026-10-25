using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Text;
using System.Web.Script.Serialization;
using Bridge.SfaPatch;

internal static class InstallationUpdateCombinationTests
{
    private static int count;
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer {MaxJsonLength=32*1024*1024};
    private const string Bin=@"TesterGUI\bin\Release\",Old=@"_manual-auth-backup\";
    private const string A="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion",B="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation";
    private static byte[] Bytes(string value){return Encoding.UTF8.GetBytes(value);}
    private static string Hash(byte[] bytes){if(bytes==null)return null;using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    private static void Check(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    private static bool Fails(Action action){try{action();return false;}catch{return true;}}
    private static void FileBytes(string root,string relative,byte[] bytes){string path=Path.Combine(root,relative);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,bytes);}
    private sealed class Registry
    {
        internal readonly Dictionary<string,SfaRegistryValue> Values=new Dictionary<string,SfaRegistryValue>();
        internal bool FailNext,FailAlways,RejectRules;
        internal Registry(){Set(1,A,2,"false");Set(2,B,1,"false");}
        internal void Set(int location,string key,int kind,string data){Values[location+key]=new SfaRegistryValue {Exists=true,Kind=kind,Data=data};}
        internal SfaRegistryValue Read(int location,string key){SfaRegistryValue value;return Values.TryGetValue(location+key,out value)?new SfaRegistryValue {Exists=value.Exists,Kind=value.Kind,Data=value.Data}:new SfaRegistryValue();}
        internal void Write(int location,string key,SfaRegistryValue value){if(FailNext || FailAlways){FailNext=false;throw new IOException("injected fake registry failure");}Values[location+key]=new SfaRegistryValue {Exists=value.Exists,Kind=value.Kind,Data=value.Data};}
        internal string Snapshot(){return Json.Serialize(Values.OrderBy(p=>p.Key).Select(p=>new {p.Key,p.Value.Exists,p.Value.Kind,p.Value.Data}));}
    }
    private sealed class Store : IInstallationInputStore
    {
        private readonly SfaSettings.WindowsStore disk;private readonly Registry registry;
        internal Store(string root,Registry registry){disk=new SfaSettings.WindowsStore(root);this.registry=registry;}
        public byte[] ReadInput(string name){return disk.ReadInput(name);}
        public NativeSettingsRules ReadRules(){if(registry.RejectRules)throw new InvalidDataException("unexpected native discovery during recovery");return disk.ReadRules();}
        public void VerifyRules(NativeSettingsRules rules){disk.VerifyRules(rules);}
        public byte[] ReadConfig(){return disk.ReadConfig();}
        public void WriteConfig(byte[] bytes){disk.WriteConfig(bytes);}
        public string ReadJournal(){return disk.ReadJournal();}
        public void WriteJournal(string text){disk.WriteJournal(text);}
        public void DeleteJournal(){disk.DeleteJournal();}
        public SfaRegistryValue ReadRegistry(int location,string key){return registry.Read(location,key);}
        public void WriteRegistry(int location,string key,SfaRegistryValue value){registry.Write(location,key,value);}
        public void Dispose(){disk.Dispose();}
    }
    private sealed class FileTransaction : PreviousInstallationRecovery.ITransaction
    {
        private readonly PreviousInstallationRecovery.ITransaction inner;private readonly Action afterClean;
        internal FileTransaction(PreviousInstallationRecovery.ITransaction inner,Action afterClean){this.inner=inner;this.afterClean=afterClean;}
        public string SessionId{get{return inner.SessionId;}}
        public string Status{get{return inner.Status;}}
        public void CleanOriginals(){inner.CleanOriginals();if(afterClean!=null)afterClean();}
        public void Commit(){inner.Commit();}
        public void Rollback(){inner.Rollback();}
        public void Dispose(){inner.Dispose();}
    }
    private static IInstallationUpdatePersistence Persistence(string root)
    {
        Type type=typeof(InstallationUpdate).GetNestedType("WindowsPersistence",System.Reflection.BindingFlags.NonPublic);
        return (IInstallationUpdatePersistence)Activator.CreateInstance(type,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new object[]{root},null);
    }
    private static InstallationUpdate.Dependencies Dependencies(string root,Registry registry,IInstallationUpdatePersistence persistence,Action afterClean)
    {
        return new InstallationUpdate.Dependencies {Persistence=persistence,Open=delegate{return new Store(root,registry);},DiscoverFiles=delegate{return PreviousInstallationRecovery.Discover(root);},BeginFiles=delegate(PreviousInstallationRecovery.Plan plan){return new FileTransaction(PreviousInstallationRecovery.Begin(root,plan),afterClean);},OpenPendingFiles=delegate{return PreviousInstallationRecovery.OpenPending(root);},FileRollbackComplete=delegate(string session){return PreviousInstallationRecovery.IsRollbackComplete(root,session);},DiscoverRules=NativeSettingsRules.Discover};
    }
    private static void OldPackage(string root,int generation,byte[] originalProgramming)
    {
        string session=Guid.NewGuid().ToString("N");var rows=new List<object>();
        var replacements=new List<string>{"RheingoldVehicleCommunication.dll","RheingoldProgramming.dll"};if(generation==2)replacements.Add("RheingoldSessionController.dll");
        foreach(string name in replacements){byte[] original=name=="RheingoldProgramming.dll"?originalProgramming:Bytes("ORIGINAL "+name);byte[] payload=original.Concat(Bytes("OLD DECLARED PACKAGE OVERLAY")).ToArray();FileBytes(root,Bin+name,payload);FileBytes(root,Old+session+@"\originals\"+name,original);FileBytes(root,Old+session+@"\payload\"+name,payload);rows.Add(new{name=name,action="replace",originalExists=true,originalSha256=Hash(original),sha256=Hash(payload)});}
        foreach(string name in new[]{"Bridge.IstaManualAuth.dll","QRCoder.dll"}){byte[] bytes=Bytes("OWNED FIXTURE "+name);FileBytes(root,Bin+name,bytes);FileBytes(root,Old+session+@"\payload\"+name,bytes);rows.Add(new{name=name,action="add",originalExists=false,originalSha256=(string)null,sha256=Hash(bytes)});}
        var requirements=new[]{new{name="ISTAGUI.exe",sha256=Hash(File.ReadAllBytes(Path.Combine(root,Bin+"ISTAGUI.exe")))},new{name="RheingoldCoreFramework.dll",sha256=Hash(File.ReadAllBytes(Path.Combine(root,Bin+"RheingoldCoreFramework.dll")))}};
        byte[] package=Bytes(Json.Serialize(new{schemaVersion=1,targetVersion="offline fixture",files=rows,requirements=requirements}));FileBytes(root,Old+session+@"\payload\package.json",package);
        byte[] state=Bytes(Json.Serialize(new{schemaVersion=1,istaRoot=root,targetVersion="offline fixture",sessionId=session,packageSha256=Hash(package),status="Applied",files=rows,requirements=requirements}));FileBytes(root,Old+"state.json",state);FileBytes(root,Old+session+@"\manifest.json",state);
    }
    private static void Run(int generation,string scenario)
    {
        var input=NativeSettingsFixture.Read();string root=Path.Combine(Path.GetTempPath(),"SFA-combo-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,Bin));
        FileBytes(root,Bin+"ISTAGUI.exe",input.Gui);FileBytes(root,Bin+"RheingoldCoreFramework.dll",input.Core);FileBytes(root,Bin+"RheingoldProgramming.dll",input.Programming);
        byte[] originalConfig=Bytes("<configuration><appSettings><add key=\"Other\" value=\"preserve\"/></appSettings></configuration>");FileBytes(root,Bin+"ISTAGUI.exe.config",originalConfig);var registry=new Registry();
        string oldJournal;
        using(var store=new Store(root,registry)){SfaSettings.Run(store,"Apply");var old=Json.Deserialize<SfaSettings.Journal>(store.ReadJournal());old.Format=generation==1?0:2;oldJournal=Json.Serialize(old);store.WriteJournal(oldJournal);}
        OldPackage(root,generation,input.Programming);
        var priorFiles=Directory.GetFiles(root,"*",SearchOption.AllDirectories).ToDictionary(path=>path,path=>Hash(File.ReadAllBytes(path)),StringComparer.OrdinalIgnoreCase);string priorRegistry=registry.Snapshot();
        Action injected=null;if(scenario=="failure")injected=delegate{registry.FailNext=true;};if(scenario=="pending")injected=delegate{registry.FailAlways=true;};
        using(var persistence=Persistence(root)) {
            var dependencies=Dependencies(root,registry,persistence,injected);
            OperationResult inspect=InstallationUpdate.Execute(dependencies,"Inspect");
            Check(inspect.canInstall && priorFiles.All(pair=>Hash(File.ReadAllBytes(pair.Key))==pair.Value) && registry.Snapshot()==priorRegistry,"combined raw PE + old "+generation+" inspect is read only / "+scenario);
            if(scenario=="success") {
                Check(InstallationUpdate.Execute(dependencies,"Apply").ok,"combined raw PE + old "+generation+" update succeeds");
                Check(Hash(File.ReadAllBytes(Path.Combine(root,Bin+"RheingoldProgramming.dll")))==Hash(input.Programming) && !File.Exists(Path.Combine(root,Bin+"Bridge.IstaManualAuth.dll")),"combined update physically restores original DLL bytes before latest settings");
                Check(InstallationUpdate.Execute(dependencies,"Revert").ok && Hash(File.ReadAllBytes(Path.Combine(root,Bin+"ISTAGUI.exe.config")))==Hash(originalConfig) && registry.Read(1,A).Kind==2 && registry.Read(1,A).Data=="false" && registry.Read(2,B).Data=="false","combined successful update restores original clean settings baseline");
                Check(!File.Exists(Path.Combine(root,Bin+"Bridge.IstaManualAuth.dll")) && !InstallationUpdate.HasPending(root),"combined successful restore keeps previous DLL patch removed");
            } else {
                Check(Fails(delegate{InstallationUpdate.Execute(dependencies,"Apply");}),"combined "+scenario+" is reported");
                if(scenario=="failure")Check(priorFiles.All(pair=>File.Exists(pair.Key) && Hash(File.ReadAllBytes(pair.Key))==pair.Value) && registry.Snapshot()==priorRegistry,"combined late apply failure restores full update-entry files, config, old journal and registry");
                else Check(InstallationUpdate.HasPending(root) && InstallationUpdate.Execute(dependencies,"Inspect").canRestore,"combined interrupted rollback is durably pending");
            }
        }
        if(scenario=="pending") {
            registry.FailAlways=false;registry.RejectRules=true;
            string folder=Directory.GetDirectories(Path.Combine(root,Bin),".Bridge-SfaUpgrade-*").Single(),index=Path.Combine(folder,"state.json"),fileState=File.ReadAllText(index);
            string nativeJournal;byte[] nativeConfig;using(var store=new Store(root,registry)){nativeJournal=store.ReadJournal();nativeConfig=store.ReadConfig();}string nativeRegistry=registry.Snapshot();
            File.Move(index,index+".held");
            using(var persistence=Persistence(root)){var dependencies=Dependencies(root,registry,persistence,null);Check(Fails(delegate{InstallationUpdate.Execute(dependencies,"Revert");}) && registry.Snapshot()==nativeRegistry && Hash(File.ReadAllBytes(Path.Combine(root,Bin+"ISTAGUI.exe.config")))==Hash(nativeConfig),"combined missing file WAL rejects pending restore before settings mutation");}File.Move(index+".held",index);
            var fileJournal=Json.Deserialize<PreviousInstallationRecovery.Journal>(fileState);string recoverySession=fileJournal.Session;fileJournal.Session="33333333333333333333333333333333";File.WriteAllText(index,Json.Serialize(fileJournal));
            using(var persistence=Persistence(root)){var dependencies=Dependencies(root,registry,persistence,null);using(var store=new Store(root,registry))Check(Fails(delegate{InstallationUpdate.Execute(dependencies,"Revert");}) && registry.Snapshot()==nativeRegistry && store.ReadJournal()==nativeJournal && Hash(store.ReadConfig())==Hash(nativeConfig),"combined different file session rejects pending restore before settings mutation");}File.WriteAllText(index,fileState);
            fileJournal=Json.Deserialize<PreviousInstallationRecovery.Journal>(fileState);int unattempted=fileJournal.Files.FindIndex(file=>file.Path==Bin+"RheingoldProgramming.dll");var native=fileJournal.Files[unattempted];byte[] entryNative=File.ReadAllBytes(Path.Combine(folder,recoverySession,native.Before+".bin"));fileJournal.Attempted.Remove(unattempted);fileJournal.Status="RollingBack";string interrupted=Json.Serialize(fileJournal);File.WriteAllText(index,interrupted);File.WriteAllText(Path.Combine(folder,recoverySession,"manifest.json"),interrupted);
            byte[] foreign=Bytes("EXTERNAL UNATTEMPTED NATIVE CHANGE");FileBytes(root,native.Path,foreign);
            using(var persistence=Persistence(root)){var dependencies=Dependencies(root,registry,persistence,null);Check(Fails(delegate{InstallationUpdate.Execute(dependencies,"Revert");}) && Hash(File.ReadAllBytes(Path.Combine(root,native.Path)))==Hash(foreign) && InstallationUpdate.HasPending(root),"combined rollback preserves unattempted foreign native bytes and stays durably pending");}
            string nativePath=Path.Combine(root,native.Path);File.SetAttributes(nativePath,FileAttributes.Normal);File.WriteAllBytes(nativePath,entryNative);var metadata=Json.Deserialize<Dictionary<string,object>>(native.BeforeMetadata);File.SetCreationTimeUtc(nativePath,new DateTime(Convert.ToInt64(metadata["Creation"]),DateTimeKind.Utc));File.SetLastWriteTimeUtc(nativePath,new DateTime(Convert.ToInt64(metadata["LastWrite"]),DateTimeKind.Utc));var security=new FileSecurity();security.SetSecurityDescriptorSddlForm((string)metadata["Dacl"],AccessControlSections.Access);File.SetAccessControl(nativePath,security);File.SetAttributes(nativePath,(FileAttributes)Convert.ToInt32(metadata["Attributes"]));
            using(var persistence=Persistence(root)){var dependencies=Dependencies(root,registry,persistence,null);Check(InstallationUpdate.Execute(dependencies,"Revert").ok && priorFiles.All(pair=>File.Exists(pair.Key) && Hash(File.ReadAllBytes(pair.Key))==pair.Value) && registry.Snapshot()==priorRegistry && !InstallationUpdate.HasPending(root),"combined restart recovers full update-entry without native discovery");}
        }
        Console.WriteLine("Fixture retained: "+root);
    }
    private static int Main()
    {
        try{foreach(int generation in new[]{1,2})foreach(string scenario in new[]{"success","failure","pending"})Run(generation,scenario);Console.WriteLine("PASS "+count+" combined installation update assertions");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
