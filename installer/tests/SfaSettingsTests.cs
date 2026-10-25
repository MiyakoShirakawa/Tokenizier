using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using Bridge.SfaPatch;

[assembly: System.Reflection.AssemblyFileVersion(SfaSettingsTests.FixtureVersion)]

internal static class SfaSettingsTests
{
#if ISTA460
    internal const string FixtureVersion="4.60.30.33676";
#else
    internal const string FixtureVersion="4.55.30.31657";
#endif
    const string A="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion";
    const string B="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation";
    static int count;
    static void Check(bool value,string label) {if(!value)throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    sealed class Store : ISfaSettingsStore
    {
        public string version="4.55.30.31657";
        public byte[] config=Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><appSettings><add key=\"Other\" value=\"preserve\"/></appSettings></configuration>");
        public string journal;
        public bool failWrite,unknownRules,discardConfig,discardRegistry;
        public string identity="offline-fixture";
        public int configWrites,verifications,failRegistryAt;
        public Action afterJournalWrite;
        public Action<int> onVerify;
        public Action afterConfigWrite;
        public int registryWrites; public bool failRegistryWrite;
        public Dictionary<string,SfaRegistryValue> registry=new Dictionary<string,SfaRegistryValue>();
        public byte[] ReadConfig(){return (byte[])config.Clone();}
        public NativeSettingsRules ReadRules(){if(unknownRules)throw new System.IO.InvalidDataException("unrecognized fixture");return new NativeSettingsRules(version=="4.60.30.33676"?new[]{1,2}:new[]{0,1,2},identity);}
        public void VerifyRules(NativeSettingsRules rules){verifications++;if(onVerify!=null)onVerify(verifications);if(rules.Identity!=identity)throw new System.IO.IOException("fixture identity drift");}
        public void WriteConfig(byte[] value){configWrites++;if(failWrite){failWrite=false;throw new System.IO.IOException("injected");}if(!discardConfig)config=(byte[])value.Clone();var callback=afterConfigWrite;afterConfigWrite=null;if(callback!=null)callback();}
        public string ReadJournal(){return journal;}
        public void WriteJournal(string value){journal=value;var callback=afterJournalWrite;afterJournalWrite=null;if(callback!=null)callback();}
        public void DeleteJournal(){journal=null;}
        public SfaRegistryValue ReadRegistry(int location,string key){SfaRegistryValue value;return registry.TryGetValue(location+key,out value)?new SfaRegistryValue{Exists=value.Exists,Kind=value.Kind,Data=value.Data}:new SfaRegistryValue{Exists=false};}
        public void WriteRegistry(int location,string key,SfaRegistryValue value){registryWrites++;if(failRegistryWrite || registryWrites==failRegistryAt){failRegistryWrite=false;throw new System.IO.IOException("injected registry failure");}if(!discardRegistry)registry[location+key]=new SfaRegistryValue{Exists=value.Exists,Kind=value.Kind,Data=value.Data};}
        public void Set(int location,string key,int kind,string data){registry[location+key]=new SfaRegistryValue{Exists=true,Kind=kind,Data=data};}
    }
    static bool Fails(Store store,string action){try{return !SfaSettings.Run(store,action).ok;}catch(Exception){return true;}}
    static void Roundtrip()
    {
        Store s=new Store();string original=Convert.ToBase64String(s.config);
        Check(SfaSettings.Run(s,"Inspect").canInstall,"missing settings detected");
        Check(s.journal==null && s.registryWrites==0,"inspect is read only");
        Check(SfaSettings.Run(s,"Apply").ok,"enable missing settings");
        Check(Encoding.UTF8.GetString(s.config).Contains("preserve"),"unrelated setting preserved");
        Check(s.registryWrites==0,"absent registry values not created");
        string backup=s.journal;Check(backup!=null,"backup created");
        Fails(s,"Apply");Check(s.journal==backup,"repeat apply preserves first backup");
        Check(SfaSettings.Run(s,"Revert").ok,"restore succeeds");
        Check(Convert.ToBase64String(s.config)==original,"missing keys restored by exact original bytes");
        Check(s.journal==null,"backup consumed after successful restore");
    }
    static void Registry()
    {
        Store s=new Store();s.Set(0,A,1,"");s.Set(1,A,2,"false");s.Set(2,B,1,"false");s.Set(0,B,4,"1");
        Check(SfaSettings.Run(s,"Apply").ok,"enable competing registry overrides");
        Check(s.ReadRegistry(0,A).Data=="" && s.ReadRegistry(1,A).Data=="true" && s.ReadRegistry(2,B).Data=="true","empty source skipped and effective false overrides enabled");
        Check(s.ReadRegistry(0,B).Kind==4 && s.ReadRegistry(0,B).Data=="1","nonstring registry data untouched");
        Check(SfaSettings.Run(s,"Revert").ok,"registry restore succeeds");
        Check(s.ReadRegistry(0,A).Data=="" && s.ReadRegistry(1,A).Kind==2 && s.ReadRegistry(1,A).Data=="false","original value and exact type restored");
        s=new Store();s.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\"BMW.Rheingold.IGNORE.REGKEYS\" value=\"true\"/></appSettings></configuration>");s.Set(0,A,1,"false");
        Check(SfaSettings.Run(s,"Apply").ok && s.registryWrites==0,"ignore registry flag preserves registry");
        Check(s.ReadRegistry(0,A).Data=="false","ignored override unchanged");
    }
    static void Version460Registry()
    {
        Store s=new Store();s.version="4.60.30.33676";
        s.Set(0,A,1,"true");s.Set(0,B,1,"true");s.Set(1,A,1,"false");s.Set(2,B,1,"false");
        Check(SfaSettings.Run(s,"Inspect").status=="disabled","4.60 detects native overrides despite WOW values being true");
        string original=Convert.ToBase64String(s.config);
        Check(SfaSettings.Run(s,"Apply").ok,"4.60 enables the effective native overrides");
        Check(s.ReadRegistry(1,A).Data=="true" && s.ReadRegistry(2,B).Data=="true" && s.registryWrites==2,"4.60 updates HKLM and HKCU without writing WOW");
        Check(SfaSettings.Run(s,"Inspect").canRestore,"4.60 enabled state retains recovery access");
        Check(SfaSettings.Run(s,"Revert").ok && s.ReadRegistry(1,A).Data=="false" && s.ReadRegistry(2,B).Data=="false","4.60 restores both native overrides");
        Check(Convert.ToBase64String(s.config)==original && s.ReadRegistry(0,A).Data=="true" && s.ReadRegistry(0,B).Data=="true","4.60 restores config and preserves WOW values");
    }
    static void BooleanValues()
    {
        Store s=new Store();s.Set(1,A,1," true ");s.Set(2,B,1,"true");
        Check(SfaSettings.Run(s,"Inspect").status=="disabled","whitespace is not accepted as native true");
        string[] values={"true","TRUE","TrUe"," true ","\ttrue","true\r\n","","false","1","true\0"};
        foreach(string version in new[]{"4.55.30.31657","4.60.30.33676"}) for(int i=0;i<values.Length;i++) {
            s=new Store();s.version=version;s.Set(1,A,1,values[i]);s.Set(2,B,1,"TRUE");
            string label=version+" boolean case "+i;
            Check((SfaSettings.Run(s,"Inspect").status=="enabled")== (i<3),label+" matches native truth semantics");
            Check(SfaSettings.Run(s,"Apply").ok && s.ReadRegistry(1,A).Data==(i<3 || values[i]==""?values[i]:"true"),label+" skips empty and enables only a false effective value");
            Check(SfaSettings.Run(s,"Revert").ok && s.ReadRegistry(1,A).Data==values[i],label+" restores the exact original value");
        }
    }
    static void RegistryCase(string version,string wow,string machine,string user,int changedLocation)
    {
        Store s=new Store();s.version=version;
        foreach(string key in new[]{A,B}) {
            if(wow!=null)s.Set(0,key,1,wow);
            if(machine!=null)s.Set(1,key,1,machine);
            if(user!=null)s.Set(2,key,1,user);
        }
        string original=Convert.ToBase64String(s.config),label=version+" precedence "+changedLocation+" / "+wow+" / "+machine+" / "+user;
        Check((SfaSettings.Run(s,"Inspect").status=="enabled")== (changedLocation==-2),label+" inspect");
        Check(SfaSettings.Run(s,"Apply").ok && s.registryWrites==(changedLocation>=0?2:0),label+" only effective values written");
        for(int location=0;location<3;location++) {
            string expected=new[]{wow,machine,user}[location];
            var current=s.ReadRegistry(location,A);
            Check(current.Exists==(expected!=null) && current.Data==(location==changedLocation?"true":expected),label+" location "+location);
        }
        Check(SfaSettings.Run(s,"Revert").ok && Convert.ToBase64String(s.config)==original,label+" config roundtrip");
        for(int location=0;location<3;location++) Check(s.ReadRegistry(location,A).Data==new[]{wow,machine,user}[location],label+" registry roundtrip "+location);
    }
    static void VersionMatrix()
    {
        RegistryCase("4.55.30.31657","true","false",null,-2);
        RegistryCase("4.60.30.33676","true","false",null,1);
        RegistryCase("4.55.30.31657","false","TRUE",null,0);
        RegistryCase("4.60.30.33676","false","TRUE",null,-2);
        RegistryCase("4.55.30.31657","true",null,"false",-2);
        RegistryCase("4.60.30.33676","true",null,"false",2);
        RegistryCase("4.55.30.31657","false",null,"true",0);
        RegistryCase("4.60.30.33676","false",null,"true",-2);
        foreach(string version in new[]{"4.55.30.31657","4.60.30.33676"}) {
            RegistryCase(version,null,"","true",-2);
            RegistryCase(version,null,null,"false",2);
            RegistryCase(version,null,null,null,-1);
            Store s=new Store();s.version=version;s.Set(0,A,7,"[]");
            if(version=="4.60.30.33676") Check(SfaSettings.Run(s,"Apply").ok && s.registryWrites==0,"4.60 does not read unsupported types from ignored WOW branch");
            else Check(SfaSettings.Run(s,"Apply").ok && s.registryWrites==0,"empty multi string continues to config without rewriting WOW");
            s=new Store();s.version=version;s.Set(0,SfaSettings.Ignore,1,"true");s.Set(1,SfaSettings.Ignore,1,"false");s.Set(0,A,1,"false");s.Set(1,A,1,"false");
            Check(SfaSettings.Run(s,"Apply").ok && s.registryWrites==(version=="4.55.30.31657"?0:1),version+" applies native precedence to IGNORE itself");
            Check(s.ReadRegistry(0,SfaSettings.Ignore).Data=="true" && s.ReadRegistry(1,SfaSettings.Ignore).Data=="false",version+" never changes IGNORE");
            SfaSettings.Run(s,"Revert");
            s=new Store();s.version=version;s.Set(1,SfaSettings.Ignore,1," true ");s.Set(1,A,1,"false");
            Check(SfaSettings.Run(s,"Apply").ok && s.ReadRegistry(1,A).Data=="true" && s.ReadRegistry(1,SfaSettings.Ignore).Data==" true ",version+" does not trim or change IGNORE");
            SfaSettings.Run(s,"Revert");
            s=new Store();s.version=version;s.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\""+A+"\" value=\" true \"/><add key=\""+B+"\" value=\"TRUE\"/></appSettings></configuration>");
            string original=Convert.ToBase64String(s.config);
            Check(SfaSettings.Run(s,"Inspect").status=="disabled",version+" config whitespace is false");
            Check(SfaSettings.Run(s,"Apply").ok && SfaSettings.Run(s,"Inspect").canRestore && s.registryWrites==0,version+" config normalized without new registry values");
            Check(SfaSettings.Run(s,"Revert").ok && Convert.ToBase64String(s.config)==original,version+" config whitespace restored byte for byte");
        }
    }
    static void VersionFailures()
    {
        foreach(string version in new[]{null,"","4.55.30.31658","4.60.31.0","4.57.0.0"}) {
            Store s=new Store();s.version=version;string original=Convert.ToBase64String(s.config);
            Check(SfaSettings.Run(s,"Inspect").canInstall && SfaSettings.Run(s,"Apply").ok,"proven rules admit any display version label: "+version);
            s.unknownRules=true;Check(SfaSettings.Run(s,"Revert").ok && Convert.ToBase64String(s.config)==original,"backup recovery does not require known rules");
        }
        foreach(string version in new[]{"4.55.30.31657","4.60.30.33676"}) {
            Store s=new Store();s.version=version;s.Set(1,A,1,"false");string original=Convert.ToBase64String(s.config);SfaSettings.Run(s,"Apply");
            s.version="99.0.0.0";
            Check(SfaSettings.Run(s,"Revert").ok && s.ReadRegistry(1,A).Data=="false" && Convert.ToBase64String(s.config)==original,version+" backup restores after the installed version changes");
            s=new Store();s.version=version;s.Set(1,A,2,"false");s.failRegistryWrite=true;original=Convert.ToBase64String(s.config);
            Check(Fails(s,"Apply") && s.journal==null && s.ReadRegistry(1,A).Kind==2 && s.ReadRegistry(1,A).Data=="false" && Convert.ToBase64String(s.config)==original,version+" partial apply rolls back bytes and value type");
        }
        Store drift=new Store();drift.version="4.60.30.33676";drift.Set(0,A,1,"true");string before=Convert.ToBase64String(drift.config);
        drift.afterConfigWrite=delegate {drift.Set(1,A,1,"false");};
        Check(Fails(drift,"Apply") && drift.ReadRegistry(1,A).Data=="false" && Convert.ToBase64String(drift.config)==before,"4.60 readback rejects a newly introduced native false override");
    }
    static void Failures()
    {
        Store unsupported=new Store();unsupported.unknownRules=true;Check(Fails(unsupported,"Apply") && unsupported.journal==null && unsupported.configWrites==0 && unsupported.registryWrites==0,"unknown rules rejected before backup or mutation");
        Store s=new Store();s.config=Encoding.UTF8.GetBytes("<configuration><appSettings configSource=\"external.config\"/></configuration>");
        Check(Fails(s,"Apply") && s.journal==null,"external config rejected before mutation");
        s=new Store();s.config=Encoding.UTF8.GetBytes("not XML");Check(Fails(s,"Apply") && s.journal==null,"invalid XML rejected before mutation");
        s=new Store();SfaSettings.Run(s,"Apply");s.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\"ThirdParty\" value=\"changed\"/></appSettings></configuration>");string drift=Convert.ToBase64String(s.config);
        Check(Fails(s,"Revert") && Convert.ToBase64String(s.config)==drift && s.journal!=null,"config drift refused without data loss");
        s=new Store();string original=Convert.ToBase64String(s.config);s.failWrite=true;Check(Fails(s,"Apply"),"write failure reported");
        if(s.journal!=null) SfaSettings.Run(s,"Revert");
        Check(Convert.ToBase64String(s.config)==original,"failed apply recoverable");
        s=new Store();original=Convert.ToBase64String(s.config);s.Set(0,A,1,"false");s.failRegistryWrite=true;Check(Fails(s,"Apply"),"registry failure after config write reported");if(s.journal!=null)SfaSettings.Run(s,"Revert");Check(Convert.ToBase64String(s.config)==original && s.ReadRegistry(0,A).Data=="false","partial apply recovered config and registry");
        s=new Store();s.Set(0,A,1,"false");SfaSettings.Run(s,"Apply");s.Set(0,A,1,"third party edit");Check(Fails(s,"Revert") && s.ReadRegistry(0,A).Data=="third party edit" && s.journal!=null,"registry drift refused without overwriting external change");
    }
    static void ProtectedConfiguration()
    {
        foreach(string section in new[]{"<appSettings configProtectionProvider=\"DataProtectionConfigurationProvider\"/>","<appSettings><EncryptedData xmlns=\"http://www.w3.org/2001/04/xmlenc#\"/></appSettings>","<appSettings><enc:EncryptedData xmlns:enc=\"http://www.w3.org/2001/04/xmlenc#\"/></appSettings>"}) {
            var store=new Store();store.config=Encoding.UTF8.GetBytes("<configuration>"+section+"</configuration>");string original=Convert.ToBase64String(store.config);
            Check(Fails(store,"Inspect"),"encrypted settings structure is not reported as editable");
            Check(Fails(store,"Apply") && store.journal==null && store.configWrites==0 && store.registryWrites==0 && Convert.ToBase64String(store.config)==original,"encrypted settings rejected before backup and mutation");
        }
        string path=Path.Combine(Path.GetTempPath(),"SFA-protected-config-"+Guid.NewGuid().ToString("N")+".config");
        File.WriteAllText(path,"<configuration><appSettings><add key=\"Fixture\" value=\"keep\"/></appSettings></configuration>");
        var map=new System.Configuration.ExeConfigurationFileMap {ExeConfigFilename=path};
        var config=System.Configuration.ConfigurationManager.OpenMappedExeConfiguration(map,System.Configuration.ConfigurationUserLevel.None);
        config.AppSettings.SectionInformation.ProtectSection("DataProtectionConfigurationProvider");config.Save();byte[] encrypted=File.ReadAllBytes(path);
        Check(System.Configuration.ConfigurationManager.OpenMappedExeConfiguration(map,System.Configuration.ConfigurationUserLevel.None).AppSettings.Settings["Fixture"].Value=="keep","real DPAPI fixture is accepted by native configuration reader");
        var actual=new Store();actual.config=encrypted;
        Check(Fails(actual,"Apply") && actual.journal==null && actual.configWrites==0 && actual.registryWrites==0 && Convert.ToBase64String(actual.config)==Convert.ToBase64String(encrypted),"real DPAPI configuration remains byte-exact after refused apply");
        actual=AppliedPair();var journal=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SfaSettings.Journal>(actual.journal);journal.Before=Convert.ToBase64String(encrypted);actual.journal=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(journal);
        Check(SfaSettings.Run(actual,"Revert").ok && Convert.ToBase64String(actual.config)==Convert.ToBase64String(encrypted),"existing backup can restore encrypted original without parsing it");
    }
    sealed class FileStore : ISfaSettingsStore, IDisposable
    {
        readonly ISfaSettingsStore disk;
        public FileStore(string path) {disk=(ISfaSettingsStore)Activator.CreateInstance(typeof(SfaSettings).GetNestedType("WindowsStore",System.Reflection.BindingFlags.NonPublic),System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new object[]{path},null);}
        public NativeSettingsRules ReadRules(){return disk.ReadRules();}
        public void VerifyRules(NativeSettingsRules rules){disk.VerifyRules(rules);}
        public byte[] ReadConfig(){return disk.ReadConfig();}
        public void WriteConfig(byte[] bytes){disk.WriteConfig(bytes);}
        public string ReadJournal(){return disk.ReadJournal();}
        public void WriteJournal(string value){disk.WriteJournal(value);}
        public void DeleteJournal(){disk.DeleteJournal();}
        public SfaRegistryValue ReadRegistry(int location,string key){return new SfaRegistryValue{Exists=false};}
        public void WriteRegistry(int location,string key,SfaRegistryValue value){throw new Exception("Unexpected registry write");}
        public void Dispose(){((IDisposable)disk).Dispose();}
    }
    static void Files()
    {
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"SFA-settings-fixture-"+Guid.NewGuid().ToString("N"));
        string bin=System.IO.Path.Combine(root,@"TesterGUI\bin\Release");System.IO.Directory.CreateDirectory(bin);
        string config=System.IO.Path.Combine(bin,"ISTAGUI.exe.config");
        byte[] original=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\"Other\" value=\"keep\"/></appSettings></configuration>");
        string gui=System.IO.Path.Combine(bin,"ISTAGUI.exe");
        System.IO.File.WriteAllBytes(config,original);System.IO.File.WriteAllText(gui,"fixture without version metadata");
        string dll=System.IO.Path.Combine(bin,"untouched.dll");System.IO.File.WriteAllText(dll,"sentinel DLL");
        using(var store=new FileStore(root)) {
            bool rejected=false;try {SfaSettings.Run(store,"Apply");}catch {rejected=true;}
            Check(rejected && store.ReadJournal()==null,"disk rejects unrecognized native inputs before backup");
            Check(Convert.ToBase64String(store.ReadConfig())==Convert.ToBase64String(original),"disk unknown rules leave config unchanged");
        }
        NativeSettingsFixture.Write(bin);string guiBefore=Convert.ToBase64String(System.IO.File.ReadAllBytes(gui));
        using(var store=new FileStore(root)) {
            Check(store.ReadRules().RegistryLocations.Length>0,"disk discovers raw native metadata without executing it");
            Check(SfaSettings.Run(store,"Inspect").ok,"disk inspect");
            Check(SfaSettings.Run(store,"Apply").ok,"disk apply with protected backup");
            Check(store.ReadJournal()!=null,"disk backup persisted");
            Check(Convert.ToBase64String(System.IO.File.ReadAllBytes(gui))==guiBefore,"GUI fixture untouched during settings apply");
            bool locked=false;try {using(var writer=System.IO.File.Open(System.IO.Path.Combine(bin,"RheingoldCoreFramework.dll"),System.IO.FileMode.Open,System.IO.FileAccess.Write,System.IO.FileShare.ReadWrite)) { }}catch(System.IO.IOException){locked=true;}
            Check(locked,"input handles prevent concurrent native DLL changes");
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(bin,"RheingoldCoreFramework.dll"),"broken metadata");System.IO.File.Delete(gui);
        using(var engine=new InstallerEngine(root)) Check(engine.Root==root,"recovery window accepts remaining config when GUI is absent");
        using(var store=new FileStore(root)) {
            Check(SfaSettings.Run(store,"Inspect").canRestore,"backup survives reopened store");
            Check(SfaSettings.Run(store,"Revert").ok,"disk restore");
            Check(store.ReadJournal()==null,"disk journal removed");
        }
        Check(Convert.ToBase64String(System.IO.File.ReadAllBytes(config))==Convert.ToBase64String(original),"disk config exact bytes restored");
        Check(System.IO.File.ReadAllText(dll)=="sentinel DLL","DLL sentinel untouched");
        Check(!System.IO.File.Exists(gui) && System.IO.File.ReadAllText(System.IO.Path.Combine(bin,"RheingoldCoreFramework.dll"))=="broken metadata","restore does not require or alter native binaries");
        Console.WriteLine("Fixture retained: "+root);
    }
    static Store AppliedPair()
    {
        Store s=new Store();s.Set(0,A,2,"false");s.Set(2,B,7,"[\"fal\",\"se\"]");SfaSettings.Run(s,"Apply");return s;
    }
    static void EmptyValuesAndRecovery()
    {
        foreach(string label in new[]{"4.55.30.31657","4.60.30.33676"}) {
            Store s=new Store();s.version=label;s.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\""+A+"\" value=\"false\"/><add key=\""+B+"\" value=\"false\"/></appSettings></configuration>");
            s.Set(1,SfaSettings.Ignore,1,"");s.Set(2,SfaSettings.Ignore,1,"true");s.Set(1,A,1,"true");s.Set(1,B,1,"true");string original=Convert.ToBase64String(s.config);
            Check(SfaSettings.Run(s,"Inspect").status=="disabled",label+" empty IGNORE cannot cause false enabled");
            Check(SfaSettings.Run(s,"Apply").ok && s.registryWrites==0,label+" HKCU IGNORE selects config only");
            Check(s.ReadRegistry(1,SfaSettings.Ignore).Data=="" && s.ReadRegistry(2,SfaSettings.Ignore).Data=="true",label+" IGNORE values preserved");
            Check(SfaSettings.Run(s,"Revert").ok && Convert.ToBase64String(s.config)==original,label+" empty IGNORE roundtrip");
            s=new Store();s.version=label;s.Set(1,A,7,"[\"tr\",\"ue\"]");s.Set(2,B,1,"true");
            Check(SfaSettings.Run(s,"Inspect").status=="enabled",label+" nonempty multi string is concatenated");
            s=new Store();s.version=label;s.Set(1,A,7,"[\"\",\"\"]");s.Set(2,A,1,"true");s.Set(2,B,1,"true");
            Check(SfaSettings.Run(s,"Inspect").status=="enabled",label+" empty multi string continues to next source");
        }
        Store drift=new Store();string before=Convert.ToBase64String(drift.config);drift.afterJournalWrite=delegate {drift.Set(1,SfaSettings.Ignore,1,"true");};
        Check(Fails(drift,"Apply") && drift.configWrites==0 && drift.registryWrites==0 && drift.journal==null && Convert.ToBase64String(drift.config)==before,"IGNORE drift after backup stops before first settings write");
        Check(drift.ReadRegistry(1,SfaSettings.Ignore).Data=="true","recovery preserves external IGNORE change");
        drift=new Store();drift.Set(0,A,1,"false");before=Convert.ToBase64String(drift.config);drift.afterJournalWrite=delegate {drift.Set(0,A,1,"true");};
        Check(Fails(drift,"Apply") && drift.configWrites==0 && drift.registryWrites==0 && drift.journal==null && drift.ReadRegistry(0,A).Data=="true" && Convert.ToBase64String(drift.config)==before,"rollback never overwrites a planned value that this process did not write");
        drift=new Store();drift.Set(0,A,1,"false");before=Convert.ToBase64String(drift.config);drift.afterConfigWrite=delegate {drift.Set(0,A,1,"true");};
        Check(Fails(drift,"Apply") && drift.registryWrites==0 && drift.journal==null && drift.ReadRegistry(0,A).Data=="true" && Convert.ToBase64String(drift.config)==before,"post-config rollback preserves an unattempted external registry value");
        drift=new Store();before=Convert.ToBase64String(drift.config);drift.onVerify=delegate(int step){if(step==3)drift.identity="replaced input";};
        Check(Fails(drift,"Apply") && drift.configWrites==0 && drift.journal==null && Convert.ToBase64String(drift.config)==before,"native identity drift after backup stops before settings write");
        Store s2=AppliedPair();string backup=s2.journal;s2.unknownRules=true;s2.config=Encoding.UTF8.GetBytes("invalid config");
        Check(SfaSettings.Run(s2,"Inspect").canRestore,"backup is accessible with unknown rules and unreadable XML");
        s2.config=Convert.FromBase64String(new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SfaSettings.Journal>(backup).After);
        Check(SfaSettings.Run(s2,"Revert").ok && s2.journal==null,"restore bypasses failed rule discovery");
        s2=AppliedPair();var legacy=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string,object>>(s2.journal);legacy.Remove("Format");legacy.Remove("RulesIdentity");s2.journal=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(legacy);s2.unknownRules=true;
        Check(SfaSettings.Run(s2,"Revert").ok && s2.ReadRegistry(0,A).Kind==2 && s2.ReadRegistry(2,B).Kind==7,"previous backup format restores exact value types");
        s2=AppliedPair();backup=s2.journal;s2.failRegistryAt=s2.registryWrites+2;
        Check(Fails(s2,"Revert") && s2.journal==backup && s2.ReadRegistry(0,A).Kind==2,"interrupted restore keeps backup after first value restored");
        Check(SfaSettings.Run(s2,"Revert").ok && s2.journal==null && s2.ReadRegistry(2,B).Kind==7,"restore retries mixed before and after states");
        s2=AppliedPair();backup=s2.journal;s2.discardRegistry=true;
        Check(Fails(s2,"Revert") && s2.journal==backup,"failed registry restore readback retains backup");
        s2.discardRegistry=false;Check(SfaSettings.Run(s2,"Revert").ok,"registry readback failure is retryable");
        s2=AppliedPair();backup=s2.journal;s2.discardConfig=true;
        Check(Fails(s2,"Revert") && s2.journal==backup,"failed config restore readback retains backup");
        s2.discardConfig=false;Check(SfaSettings.Run(s2,"Revert").ok,"config readback failure is retryable");
        s2=new Store();s2.Set(0,A,1,"false");s2.afterConfigWrite=delegate{s2.failRegistryWrite=true;s2.failWrite=true;};
        Check(Fails(s2,"Apply") && s2.journal!=null,"failed automatic rollback retains recovery record");
        Check(SfaSettings.Run(s2,"Revert").ok && s2.journal==null && s2.ReadRegistry(0,A).Data=="false","retained recovery record restores on retry");
        s2=new Store();s2.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\""+A.ToLowerInvariant()+"\" value=\"true\"/><add key=\""+B.ToLowerInvariant()+"\" value=\"true\"/></appSettings></configuration>");
        Check(SfaSettings.Run(s2,"Inspect").status=="enabled","configuration keys are case insensitive");
        s2=new Store();s2.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\""+SfaSettings.Ignore.ToLowerInvariant()+"\" value=\"true\"/><add key=\""+A+"\" value=\"false\"/><add key=\""+B+"\" value=\"false\"/></appSettings></configuration>");s2.Set(1,A,1,"true");s2.Set(1,B,1,"true");
        Check(SfaSettings.Run(s2,"Inspect").status=="disabled","lowercase IGNORE cannot cause false enabled");
        s2=new Store();s2.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\""+A.ToLowerInvariant()+"\" value=\"false\"/><add key=\""+B.ToLowerInvariant()+"\" value=\"false\"/></appSettings></configuration>");before=Convert.ToBase64String(s2.config);
        Check(SfaSettings.Run(s2,"Apply").ok && !Encoding.UTF8.GetString(s2.config).Contains(A.ToLowerInvariant()),"enable replaces case variants of the same keys");
        Check(SfaSettings.Run(s2,"Revert").ok && Convert.ToBase64String(s2.config)==before,"case variants restore exact original bytes");
        s2=new Store();s2.config=Encoding.UTF8.GetBytes("<configuration><appSettings><add key=\""+A+"\" value=\"true\"/><add key=\""+A.ToLowerInvariant()+"\" value=\"false\"/></appSettings></configuration>");
        Check(Fails(s2,"Inspect") && Fails(s2,"Apply") && s2.journal==null && s2.configWrites==0,"case-insensitive duplicate keys cannot cause enabled misreport");
        foreach(string mutation in new[]{"key","location","duplicate","type","format"}) {
            s2=AppliedPair();var journal=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SfaSettings.Journal>(s2.journal);
            if(mutation=="key")journal.Changes[0].Key=SfaSettings.Ignore;
            if(mutation=="location")journal.Changes[0].Location=99;
            if(mutation=="duplicate")journal.Changes.Add(journal.Changes[0]);
            if(mutation=="type")journal.Changes[0].Before.Kind=4;
            if(mutation=="format")journal.Format=99;
            s2.journal=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(journal);int writes=s2.registryWrites;
            Check(Fails(s2,"Revert") && s2.registryWrites==writes && s2.journal!=null,"malformed journal rejected without writes: "+mutation);
        }
    }
    static void InterruptedRecords()
    {
        foreach(int progress in new[]{0,1,2,3}) {
            Store s=AppliedPair();var record=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SfaSettings.Journal>(s.journal);
            s.Set(0,A,2,"false");s.Set(2,B,7,"[\"fal\",\"se\"]");
            record.ConfigAttempted=progress>0;record.RegistryAttempted=progress>=2?new List<int>{0}:new List<int>();
            s.config=Convert.FromBase64String(progress>0?record.After:record.Before);
            if(progress==2)s.Set(0,A,1,"true");
            s.Set(2,B,1,"true");s.journal=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(record);s.unknownRules=true;
            Check(SfaSettings.Run(s,"Revert").ok && s.ReadRegistry(0,A).Kind==2 && s.ReadRegistry(0,A).Data=="false" && s.ReadRegistry(2,B).Data=="true" && Convert.ToBase64String(s.config)==record.Before && s.journal==null,"interrupted journal restores attempted scope only: "+progress);
        }
        foreach(string invalid in new[]{"null","duplicate","outside"}) {
            Store s=AppliedPair();var record=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SfaSettings.Journal>(s.journal);
            record.RegistryAttempted=invalid=="null"?null:invalid=="duplicate"?new List<int>{0,0}:new List<int>{99};
            s.journal=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(record);int writes=s.registryWrites;
            Check(Fails(s,"Revert") && s.registryWrites==writes && s.journal!=null,"invalid mutation intent rejected: "+invalid);
        }
    }
    static void ProcessGuard()
    {
        foreach(string name in new[]{"ISTAGUI","IstaOperation","ISTAResizeHost"})Check(SfaSettings.BlocksModification(name,null),"active install host blocks writes: "+name);
        Check(SfaSettings.BlocksModification("IstaServicesHost",null) && SfaSettings.BlocksModification("IstaServicesHost",new string[0]),"unreadable service modules block restoration");
        foreach(string name in new[]{"RheingoldProgramming.dll","Bridge.IstaManualAuth.dll","QRCoder.dll"})Check(SfaSettings.BlocksModification("IstaServicesHost",new[]{"kernel32.dll",name}),"loaded restored module blocks writes: "+name);
        Check(!SfaSettings.BlocksModification("IstaServicesHost",new[]{"kernel32.dll"}),"service without restored modules permits the operation");
    }
    static int Main(string[] args){try{if(args.Length>0 && args[0]=="files"){Files();Console.WriteLine("PASS "+count+" filesystem assertions");return 0;}Check(SfaSettings.SameUser("S-1","S-1"),"same account accepted");Check(!SfaSettings.SameUser("S-1","S-2") && !SfaSettings.SameUser(null,"S-1"),"different or unknown account rejected");ProcessGuard();Roundtrip();Registry();Version460Registry();BooleanValues();VersionMatrix();VersionFailures();Failures();ProtectedConfiguration();EmptyValuesAndRecovery();InterruptedRecords();Console.WriteLine("PASS "+count+" targeted assertions");return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
