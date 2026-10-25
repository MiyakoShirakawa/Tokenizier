using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Bridge.SfaPatch;

internal static class InstallationUpdateTests
{
    private static int count;
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer {MaxJsonLength=32*1024*1024};
    private const string Root=@"C:\OfflineUpdate";
    private const string A="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion",B="BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation";
    private static byte[] Bytes(string value){return value==null?null:Encoding.UTF8.GetBytes(value);}
    private static string Hash(byte[] bytes){if(bytes==null)return null;using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    private static void Check(bool value,string message){if(!value)throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
    private static bool Fails(Action action){try{action();return false;}catch{return true;}}
    private sealed class Persistence : IInstallationUpdatePersistence
    {
        public string Root {get{return InstallationUpdateTests.Root;}}
        internal string Journal;internal Action AfterSave,CompletionFailed;internal bool FailCompletion,FailAfterCompletion;internal readonly Dictionary<string,byte[]> Blobs=new Dictionary<string,byte[]>();
        public string ReadJournal(){return Journal;}
        public void WriteJournal(string session,string text){bool completion=text.Contains("\"Status\":\"Completed\"") && FailCompletion;if(completion){FailCompletion=false;if(!FailAfterCompletion){if(CompletionFailed!=null)CompletionFailed();throw new IOException("injected final marker failure");}}Journal=text;var callback=AfterSave;AfterSave=null;if(callback!=null)callback();if(completion && FailAfterCompletion)throw new IOException("injected error after completed marker");}
        public void WriteBlob(string session,string digest,byte[] bytes){Blobs[session+digest]=(byte[])bytes.Clone();}
        public byte[] ReadBlob(string session,string digest){byte[] bytes;return Blobs.TryGetValue(session+digest,out bytes)?(byte[])bytes.Clone():null;}
        public void Dispose(){ }
    }
    private sealed class Shared
    {
        internal byte[] Config=Bytes("<configuration><appSettings><add key=\"Other\" value=\"preserve\"/></appSettings></configuration>");
        internal string Journal;
        internal readonly Dictionary<string,SfaRegistryValue> Registry=new Dictionary<string,SfaRegistryValue>();
        internal byte[][] Input={new byte[256],new byte[256],new byte[256]};
        internal int Writes,FailAt,FailAfterAt;internal bool RejectRules,FailRecovery;
        internal Action AfterWrite;
        internal Shared(){for(int i=0;i<Input.Length;i++)for(int p=0;p<Input[i].Length;p++)Input[i][p]=(byte)(i+p);Set(1,A,2,"false");Set(2,B,1,"false");}
        internal void Set(int location,string key,int kind,string data){Registry[location+key]=new SfaRegistryValue {Exists=true,Kind=kind,Data=data};}
        internal string Snapshot(){return Json.Serialize(new{config=Hash(Config),journal=Journal,registry=Registry.OrderBy(p=>p.Key).Select(p=>new {key=p.Key,p.Value.Exists,p.Value.Kind,p.Value.Data})});}
        internal NativeSettingsRules Rules(){if(RejectRules)throw new InvalidDataException("unknown fixture reader");return new NativeSettingsRules(new[]{1,2},NativeSettingsRules.Identify(Input[0],Input[1],Input[2]));}
        internal void Write(Action action){Writes++;if(Writes==FailAt || FailRecovery)throw new IOException("injected write failure");action();var callback=AfterWrite;AfterWrite=null;if(callback!=null)callback();if(Writes==FailAfterAt)throw new IOException("injected failure after writing");}
    }
    private sealed class NativeStore : IInstallationInputStore
    {
        private readonly Shared state;internal NativeStore(Shared state){this.state=state;}
        public byte[] ReadInput(string name){int index=Array.IndexOf(new[]{"ISTAGUI.exe","RheingoldCoreFramework.dll","RheingoldProgramming.dll"},name);return (byte[])state.Input[index].Clone();}
        public NativeSettingsRules ReadRules(){return state.Rules();}
        public void VerifyRules(NativeSettingsRules rules){if(rules.Identity!=state.Rules().Identity)throw new IOException("input drift");}
        public byte[] ReadConfig(){return (byte[])state.Config.Clone();}
        public void WriteConfig(byte[] bytes){state.Write(delegate{state.Config=(byte[])bytes.Clone();});}
        public string ReadJournal(){return state.Journal;}
        public void WriteJournal(string text){state.Write(delegate{state.Journal=text;});}
        public void DeleteJournal(){state.Write(delegate{state.Journal=null;});}
        public SfaRegistryValue ReadRegistry(int location,string key){SfaRegistryValue value;return state.Registry.TryGetValue(location+key,out value)?new SfaRegistryValue {Exists=value.Exists,Kind=value.Kind,Data=value.Data}:new SfaRegistryValue();}
        public void WriteRegistry(int location,string key,SfaRegistryValue value){state.Write(delegate{state.Registry[location+key]=new SfaRegistryValue {Exists=value.Exists,Kind=value.Kind,Data=value.Data};});}
        public void Dispose(){ }
    }
    private sealed class FileTransaction : PreviousInstallationRecovery.ITransaction
    {
        internal string status="Prepared",session="11111111111111111111111111111111";internal int CleanCount,RollbackCount,CommitCount;internal bool FailCommit,Begun;internal Action AfterClean;internal readonly Shared shared;internal readonly byte[] before,after;
        internal FileTransaction(Shared shared,byte[] after){this.shared=shared;before=(byte[])shared.Input[2].Clone();this.after=after;}
        public string SessionId{get{return session;}}
        public string Status{get{return status;}}
        public void CleanOriginals(){CleanCount++;shared.Input[2]=(byte[])after.Clone();status="Clean";if(AfterClean!=null)AfterClean();}
        public void Rollback(){RollbackCount++;shared.Input[2]=(byte[])before.Clone();status="RolledBack";}
        public void Commit(){CommitCount++;if(FailCommit)throw new IOException("injected file commit failure");status="Committed";}
        public void Dispose(){ }
    }
    private sealed class Fixture
    {
        internal readonly Shared State=new Shared();internal readonly Persistence Backup=new Persistence();internal readonly InstallationUpdate.Dependencies Dependencies;
        internal FileTransaction Files;internal PreviousInstallationRecovery.Plan Plan;
        internal Fixture(bool files)
        {
            Plan=new PreviousInstallationRecovery.Plan {Root=Root,Identity=Hash(Bytes("known predecessor")),SessionId="22222222222222222222222222222222"};
            if(files){byte[] clean=(byte[])State.Input[2].Clone();clean[0]=123;Plan.Files.Add(new PreviousInstallationRecovery.FileImage {RelativePath=@"TesterGUI\bin\Release\RheingoldProgramming.dll",Before=(byte[])State.Input[2].Clone(),After=clean});Files=new FileTransaction(State,clean);}
            Dependencies=new InstallationUpdate.Dependencies {Persistence=Backup,Open=delegate{return new NativeStore(State);},DiscoverFiles=delegate{return Files!=null && Files.Status=="Committed"?new PreviousInstallationRecovery.Plan {Root=Root,Identity=Hash(Bytes("clean"))}:Plan;},BeginFiles=delegate(PreviousInstallationRecovery.Plan unused){Files.Begun=true;return Files;},OpenPendingFiles=delegate{return Files!=null && Files.Begun && Files.Status!="Committed" && Files.Status!="RolledBack"?Files:null;},FileRollbackComplete=delegate(string session){return Files!=null && Files.SessionId==session && Files.Status=="RolledBack" && Hash(State.Input[2])==Hash(Files.before);},DiscoverRules=delegate(byte[] gui,byte[] core,byte[] programming){if(State.RejectRules)throw new InvalidDataException("unknown fixture shape");return new NativeSettingsRules(new[]{1,2},NativeSettingsRules.Identify(gui,core,programming));}};
        }
        internal void OldSettings(int format)
        {
            SfaSettings.Run(new NativeStore(State),"Apply");var journal=Json.Deserialize<SfaSettings.Journal>(State.Journal);journal.Format=format;State.Journal=Json.Serialize(journal);State.Writes=0;
        }
    }
    private static void Migrates()
    {
        foreach(bool files in new[]{false,true})foreach(int format in new[]{0,2}) {
            var fixture=new Fixture(files);string originalConfig=Hash(fixture.State.Config);fixture.OldSettings(format);string entry=fixture.State.Snapshot();int writes=fixture.State.Writes;
            OperationResult inspect=InstallationUpdate.Execute(fixture.Dependencies,"Inspect");Check(inspect.canInstall && fixture.State.Writes==writes && fixture.Backup.Journal==null,"old format "+format+" with files="+files+" has a read-only complete plan");
            Check(InstallationUpdate.Execute(fixture.Dependencies,"Apply").ok,"old format "+format+" migration enables latest settings");
            Check(Json.Deserialize<SfaSettings.Journal>(fixture.State.Journal).Format==3,"migration produces current settings record");
            Check(fixture.Files==null || fixture.Files.CleanCount==1 && fixture.Files.CommitCount==1 && fixture.Files.Status=="Committed","old native files cleaned before final commit");
            string current=fixture.State.Snapshot();Check(Fails(delegate{InstallationUpdate.Execute(fixture.Dependencies,"Apply");}) && fixture.State.Snapshot()==current,"repeat latest apply preserves original recovery baseline");
            Check(InstallationUpdate.Execute(fixture.Dependencies,"Revert").ok && Hash(fixture.State.Config)==originalConfig && fixture.State.Journal==null && fixture.State.Registry[1+A].Data=="false" && fixture.State.Registry[2+B].Data=="false","successful update restore returns original clean settings baseline");
            Check(fixture.Files==null || fixture.Files.Status=="Committed" && fixture.Files.RollbackCount==0,"normal restore never reinstalls previous native patch");
            Check(fixture.Backup.Blobs.Count>0 && entry!=fixture.State.Snapshot(),"complete update-entry snapshot retained for audit");
        }
    }
    private static void Faults()
    {
        for(int step=1;step<=15;step++)foreach(bool after in new[]{false,true}) {
            var fixture=new Fixture(true);fixture.OldSettings(2);string entry=fixture.State.Snapshot();if(after)fixture.State.FailAfterAt=step;else fixture.State.FailAt=step;
            bool failed=Fails(delegate{InstallationUpdate.Execute(fixture.Dependencies,"Apply");});
            if(failed)Check(fixture.State.Snapshot()==entry && fixture.Files.Status=="RolledBack","full update-entry rollback for "+(after?"after":"before")+"-write fault "+step);
            else Check(Json.Deserialize<SfaSettings.Journal>(fixture.State.Journal).Format==3,"unreached fault leaves a complete successful update "+step);
        }
        var commit=new Fixture(true);commit.OldSettings(0);string saved=commit.State.Snapshot();commit.Files.FailCommit=true;
        Check(Fails(delegate{InstallationUpdate.Execute(commit.Dependencies,"Apply");}) && commit.State.Snapshot()==saved && commit.Files.Status=="RolledBack","last file completion failure restores entire update-entry state");
        var unknown=new Fixture(true);unknown.OldSettings(2);unknown.State.RejectRules=true;saved=unknown.State.Snapshot();
        Check(Fails(delegate{InstallationUpdate.Execute(unknown.Dependencies,"Apply");}) && unknown.State.Writes==0 && unknown.Files.CleanCount==0 && unknown.Backup.Journal==null && unknown.State.Snapshot()==saved,"unknown clean reader stops before any backup or old cleanup");
        var conflict=new Fixture(false);conflict.OldSettings(0);conflict.State.Set(1,A,1,"external");saved=conflict.State.Snapshot();
        Check(Fails(delegate{InstallationUpdate.Execute(conflict.Dependencies,"Apply");}) && conflict.State.Writes==0 && conflict.Backup.Journal==null && conflict.State.Snapshot()==saved,"old journal conflict is rejected by the pure planner");
        var finalMarker=new Fixture(false);finalMarker.OldSettings(2);saved=finalMarker.State.Snapshot();finalMarker.Backup.FailCompletion=true;
        Check(Fails(delegate{InstallationUpdate.Execute(finalMarker.Dependencies,"Apply");}) && finalMarker.State.Snapshot()==saved,"failed final outer marker rolls settings back to update entry");
        finalMarker=new Fixture(false);finalMarker.OldSettings(2);finalMarker.Backup.FailCompletion=true;finalMarker.Backup.FailAfterCompletion=true;
        Check(InstallationUpdate.Execute(finalMarker.Dependencies,"Apply").ok && Json.Deserialize<SfaSettings.Journal>(finalMarker.State.Journal).Format==3,"verified completed marker survives write-then-error report");
        finalMarker=new Fixture(false);finalMarker.OldSettings(2);saved=finalMarker.State.Snapshot();finalMarker.Backup.FailCompletion=true;finalMarker.Backup.CompletionFailed=delegate{finalMarker.State.FailRecovery=true;};
        Check(Fails(delegate{InstallationUpdate.Execute(finalMarker.Dependencies,"Apply");}) && InstallationUpdate.Execute(finalMarker.Dependencies,"Inspect").canRestore,"final marker failure with interrupted rollback remains pending");
        finalMarker.State.FailRecovery=false;Check(InstallationUpdate.Execute(finalMarker.Dependencies,"Revert").ok && finalMarker.State.Snapshot()==saved,"pending final marker failure restores update entry on retry");
    }
    private static void Pending()
    {
        var fixture=new Fixture(true);fixture.OldSettings(2);string entry=fixture.State.Snapshot();
        fixture.State.AfterWrite=delegate{fixture.State.FailRecovery=true;};
        Check(Fails(delegate{InstallationUpdate.Execute(fixture.Dependencies,"Apply");}),"unrecoverable injected process state preserves pending recovery");
        int writes=fixture.State.Writes;OperationResult inspect=InstallationUpdate.Execute(fixture.Dependencies,"Inspect");
        Check(inspect.canRestore && !inspect.canInstall && fixture.State.Writes==writes,"pending inspection offers recovery without mutation");
        fixture.State.FailRecovery=false;fixture.State.RejectRules=true;
        Check(InstallationUpdate.Execute(fixture.Dependencies,"Revert").ok && fixture.State.Snapshot()==entry,"pending restart restore is independent of native rule discovery");
        var current=new Fixture(false);current.OldSettings(3);current.State.RejectRules=true;
        Check(InstallationUpdate.Execute(current.Dependencies,"Inspect").canRestore,"current backup is restorable even if metadata is unrecognized");
        Check(InstallationUpdate.Execute(current.Dependencies,"Revert").ok && current.State.Journal==null,"current direct restore preserves metadata independence");
        var missing=new Fixture(true);missing.OldSettings(2);missing.Files.AfterClean=delegate{missing.State.FailRecovery=true;};
        Check(Fails(delegate{InstallationUpdate.Execute(missing.Dependencies,"Apply");}) && missing.Files.Status=="Clean","late settings failure preserves both linked pending transactions");
        missing.State.FailRecovery=false;missing.Dependencies.OpenPendingFiles=delegate{return null;};writes=missing.State.Writes;string unchanged=missing.State.Snapshot();
        Check(Fails(delegate{InstallationUpdate.Execute(missing.Dependencies,"Revert");}) && missing.State.Writes==writes && missing.State.Snapshot()==unchanged,"missing associated file WAL rejects recovery before any settings write");
        var mismatched=new Fixture(true);mismatched.OldSettings(2);mismatched.Files.AfterClean=delegate{mismatched.State.FailRecovery=true;};
        Check(Fails(delegate{InstallationUpdate.Execute(mismatched.Dependencies,"Apply");}) && mismatched.Files.Status=="Clean","mismatched-session fixture reaches durable pending cleanup");
        mismatched.State.FailRecovery=false;mismatched.Files.session="33333333333333333333333333333333";writes=mismatched.State.Writes;unchanged=mismatched.State.Snapshot();
        Check(Fails(delegate{InstallationUpdate.Execute(mismatched.Dependencies,"Revert");}) && mismatched.State.Writes==writes && mismatched.State.Snapshot()==unchanged && mismatched.Files.RollbackCount==0,"different associated file session rejects recovery before any settings write");
        var completed=new Fixture(true);completed.OldSettings(2);entry=completed.State.Snapshot();completed.Files.AfterClean=delegate{completed.State.FailRecovery=true;};
        Check(Fails(delegate{InstallationUpdate.Execute(completed.Dependencies,"Apply");}),"completed-file rollback fixture reaches settings recovery failure");
        completed.Files.Rollback();completed.State.FailRecovery=false;completed.State.RejectRules=true;
        Check(InstallationUpdate.Execute(completed.Dependencies,"Revert").ok && completed.State.Snapshot()==entry,"verified same-session completed file rollback permits settings-only recovery");
    }
    private static IInstallationUpdatePersistence PersistenceAt(string root)
    {
        Type type=typeof(InstallationUpdate).GetNestedType("WindowsPersistence",System.Reflection.BindingFlags.NonPublic);
        return (IInstallationUpdatePersistence)Activator.CreateInstance(type,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new object[]{root},null);
    }
    private static void DurablePersistence()
    {
        string root=Path.Combine(Path.GetTempPath(),"SFA-update-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,@"TesterGUI\bin\Release"));
        var fixture=new Fixture(false);fixture.OldSettings(2);string entry=fixture.State.Snapshot();
        using(var persistence=PersistenceAt(root)) {
            fixture.Dependencies.Persistence=persistence;fixture.State.AfterWrite=delegate{fixture.State.FailRecovery=true;};
            Check(Fails(delegate{InstallationUpdate.Execute(fixture.Dependencies,"Apply");}),"physical update snapshot survives injected settings recovery failure");
            Check(persistence.ReadJournal()!=null && InstallationUpdate.HasPending(root),"physical pending marker is discoverable without metadata");
        }
        fixture.State.FailRecovery=false;fixture.State.RejectRules=true;
        using(var persistence=PersistenceAt(root)) {
            fixture.Dependencies.Persistence=persistence;
            Check(InstallationUpdate.Execute(fixture.Dependencies,"Inspect").canRestore,"reopened physical update marker offers recovery");
            Check(InstallationUpdate.Execute(fixture.Dependencies,"Revert").ok && fixture.State.Snapshot()==entry,"reopened physical blob snapshot restores exact update-entry settings");
            Check(!InstallationUpdate.HasPending(root),"completed physical rollback clears pending disposition");
        }
        fixture.State.RejectRules=false;
        using(var persistence=PersistenceAt(root)) {
            fixture.Dependencies.Persistence=persistence;Check(InstallationUpdate.Execute(fixture.Dependencies,"Apply").ok,"a recovered installation can update successfully");
            Check(!InstallationUpdate.HasPending(root) && Directory.GetDirectories(Path.Combine(root,@"TesterGUI\bin\Release"),".Bridge-SfaUpdate-*").Length==1,"successful update retains protected complete audit snapshots");
        }
        Console.WriteLine("Fixture retained: "+root);
    }
    private static int Main()
    {
        try{Migrates();Faults();Pending();DurablePersistence();Console.WriteLine("PASS "+count+" installation update assertions");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
