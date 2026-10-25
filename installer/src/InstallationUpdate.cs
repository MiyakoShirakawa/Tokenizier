using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Bridge.SfaPatch
{
    internal interface IInstallationInputStore : ISfaSettingsStore,IDisposable
    {
        byte[] ReadInput(string name);
    }
    internal interface IInstallationUpdatePersistence : IDisposable
    {
        string Root {get;}
        string ReadJournal();
        void WriteJournal(string session,string text);
        void WriteBlob(string session,string digest,byte[] bytes);
        byte[] ReadBlob(string session,string digest);
    }
    internal static class InstallationUpdate
    {
        private const string Bin=@"TesterGUI\bin\Release\";
        private static readonly string[] Inputs={"ISTAGUI.exe","RheingoldCoreFramework.dll","RheingoldProgramming.dll"};
        private static JavaScriptSerializer Json() {return new JavaScriptSerializer {MaxJsonLength=32*1024*1024,RecursionLimit=80};}
        private static byte[] Clone(byte[] value) {return value==null?null:(byte[])value.Clone();}
        private static SfaRegistryValue Clone(SfaRegistryValue value) {return new SfaRegistryValue {Exists=value.Exists,Kind=value.Kind,Data=value.Data};}
        private static byte[] Text(string text) {return text==null?null:Encoding.UTF8.GetBytes(text);}
        private static string String(byte[] bytes) {return bytes==null?null:Encoding.UTF8.GetString(bytes);}
        private static string Hash(byte[] bytes) {if(bytes==null)return null;using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        private static string Root(string root) {string full=Path.GetFullPath(root);return full==Path.GetPathRoot(full)?full:full.TrimEnd(Path.DirectorySeparatorChar);}
        private static void Require(bool value,string reason) {if(!value)throw new InvalidDataException("无法确认安装文件及备份，已停止操作。",new InvalidDataException(reason));}
        private static bool Digest(string value) {return value!=null && Regex.IsMatch(value,"^[a-f0-9]{64}$",RegexOptions.CultureInvariant);}
        private static bool Session(string value) {return value!=null && Regex.IsMatch(value,"^[a-f0-9]{32}$",RegexOptions.CultureInvariant);}
        internal sealed class Dependencies
        {
            internal IInstallationUpdatePersistence Persistence;
            internal Func<IInstallationInputStore> Open;
            internal Func<PreviousInstallationRecovery.Plan> DiscoverFiles;
            internal Func<PreviousInstallationRecovery.Plan,PreviousInstallationRecovery.ITransaction> BeginFiles;
            internal Func<PreviousInstallationRecovery.ITransaction> OpenPendingFiles;
            internal Func<string,bool> FileRollbackComplete;
            internal Func<byte[],byte[],byte[],NativeSettingsRules> DiscoverRules;
        }
        private sealed class Entry
        {
            internal byte[] Config;
            internal string Journal;
            internal readonly Dictionary<string,SfaRegistryValue> Registry=new Dictionary<string,SfaRegistryValue>();
        }
        private sealed class UpdatePlan
        {
            internal Entry Entry,Final;
            internal NativeSettingsRules Rules;
            internal PreviousInstallationRecovery.Plan Files;
            internal bool PreviousSettings;
            internal bool CurrentOnly;
        }
        private static string Id(int location,string key) {return location+":"+key;}
        private static Entry ReadEntry(ISfaSettingsStore store)
        {
            var entry=new Entry {Config=store.ReadConfig(),Journal=store.ReadJournal()};
            foreach(int location in new[]{0,1,2})foreach(string key in SfaSettings.Keys.Concat(new[]{SfaSettings.Ignore}))entry.Registry[Id(location,key)]=Clone(store.ReadRegistry(location,key));
            return entry;
        }
        private static bool Same(Entry left,Entry right)
        {
            return Hash(left.Config)==Hash(right.Config) && left.Journal==right.Journal && left.Registry.Count==right.Registry.Count && left.Registry.All(pair=>right.Registry.ContainsKey(pair.Key) && Hash(Text(Json().Serialize(pair.Value)))==Hash(Text(Json().Serialize(right.Registry[pair.Key]))));
        }
        private sealed class Model : ISfaSettingsStore
        {
            private readonly Entry entry;private readonly NativeSettingsRules rules;
            internal Model(Entry source,NativeSettingsRules proof) {entry=new Entry {Config=Clone(source.Config),Journal=source.Journal};foreach(var value in source.Registry)entry.Registry[value.Key]=Clone(value.Value);rules=proof;}
            public NativeSettingsRules ReadRules() {Require(rules!=null,"Rules were not supplied to the offline planner");return rules;}
            public void VerifyRules(NativeSettingsRules expected) {Require(Object.ReferenceEquals(expected,rules),"Planner rule identity changed");}
            public byte[] ReadConfig() {return Clone(entry.Config);}
            public void WriteConfig(byte[] bytes) {entry.Config=Clone(bytes);}
            public string ReadJournal() {return entry.Journal;}
            public void WriteJournal(string text) {entry.Journal=text;}
            public void DeleteJournal() {entry.Journal=null;}
            public SfaRegistryValue ReadRegistry(int location,string key) {SfaRegistryValue value;return entry.Registry.TryGetValue(Id(location,key),out value)?Clone(value):new SfaRegistryValue();}
            public void WriteRegistry(int location,string key,SfaRegistryValue value) {var copy=Clone(value);if(copy.Exists && copy.Kind==7)copy.Data=Json().Serialize(Json().Deserialize<string[]>(copy.Data));entry.Registry[Id(location,key)]=copy;}
        }
        private static int Format(string text) {if(text==null)return -1;var journal=Json().Deserialize<SfaSettings.Journal>(text);Require(journal!=null,"Missing settings journal");return journal.Format;}
        private static UpdatePlan Plan(Dependencies dependencies)
        {
            PreviousInstallationRecovery.Plan files=dependencies.DiscoverFiles();
            using(var store=dependencies.Open()) {
                Entry before=ReadEntry(store);int format=Format(before.Journal);
                if(format==3 && files.IsEmpty)return new UpdatePlan {Entry=before,Files=files,CurrentOnly=true};
                Require(format==-1 || format==0 || format==2 || format==3,"Unsupported previous settings journal");
                byte[][] inputs=Inputs.Select(name=>files.Resolve(Bin+name,store.ReadInput(name))).ToArray();
                NativeSettingsRules rules=dependencies.DiscoverRules(inputs[0],inputs[1],inputs[2]);
                var model=new Model(before,rules);
                if(before.Journal!=null)Require(SfaSettings.Run(model,"Revert").ok,"Previous settings cannot be restored");
                Require(SfaSettings.Run(model,"Apply").ok,"Latest settings cannot be enabled after restoration");
                Require(Same(before,ReadEntry(store)),"Installation changed during offline planning");
                return new UpdatePlan {Entry=before,Final=ReadEntry(model),Rules=rules,Files=files,PreviousSettings=before.Journal!=null};
            }
        }
        internal sealed class Record
        {
            public string Kind {get;set;} public int Location {get;set;} public string Key {get;set;} public string Before {get;set;}
            public List<string> AllowedAfter {get;set;}
        }
        internal sealed class Journal
        {
            public int Format {get;set;} public string Root {get;set;} public string Session {get;set;}
            public string Status {get;set;} public string FileSession {get;set;}
            public List<Record> Records {get;set;} public List<int> Attempted {get;set;}
        }
        private static void Validate(Journal journal,string root)
        {
            Require(journal!=null && journal.Format==1 && Session(journal.Session) && System.String.Equals(Root(journal.Root),Root(root),StringComparison.OrdinalIgnoreCase) && (journal.FileSession==null || Session(journal.FileSession)),"Invalid installation update journal");
            Require(new[]{"Prepared","Running","Completed","RollingBack","RolledBack"}.Contains(journal.Status) && journal.Records!=null && journal.Records.Count==8 && journal.Attempted!=null && journal.Attempted.Count<=8 && journal.Attempted.Distinct().Count()==journal.Attempted.Count && journal.Attempted.All(index=>index>=0 && index<8),"Invalid installation update scope");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var record in journal.Records) {
                Require(record!=null && record.AllowedAfter!=null && record.AllowedAfter.Count<=200 && (record.Before==null || Digest(record.Before)) && record.AllowedAfter.All(value=>value==null || Digest(value)),"Invalid update snapshot reference");
                string key=record.Kind=="config" || record.Kind=="journal"?record.Kind:record.Kind=="registry" && record.Location>=0 && record.Location<=2 && Array.IndexOf(SfaSettings.Keys,record.Key)>=0?Id(record.Location,record.Key):null;
                Require(key!=null && seen.Add(key),"Unexpected or duplicate installation update target");
                if(record.Kind!="journal")Require(record.Before!=null,"Missing update-entry data");
            }
        }
        private sealed class UpdateTransaction
        {
            private readonly Dependencies dependencies;internal readonly Journal State;private string owned;
            private readonly HashSet<int> actual=new HashSet<int>();
            private readonly Dictionary<int,string> expected=new Dictionary<int,string>();
            internal UpdateTransaction(Dependencies dependencies,Journal journal,string previous) {this.dependencies=dependencies;State=journal;owned=previous;for(int i=0;i<journal.Records.Count;i++)expected[i]=journal.Records[i].Before;}
            internal void Save()
            {
                Require(dependencies.Persistence.ReadJournal()==owned,"Update journal changed");string text=Json().Serialize(State);
                try{dependencies.Persistence.WriteJournal(State.Session,text);owned=text;Require(dependencies.Persistence.ReadJournal()==owned,"Update journal did not persist");}
                catch{if(dependencies.Persistence.ReadJournal()==text){owned=text;return;}throw;}
            }
            internal byte[] Blob(string digest) {if(digest==null)return null;byte[] bytes=dependencies.Persistence.ReadBlob(State.Session,digest);Require(Hash(bytes)==digest,"Update snapshot changed");return bytes;}
            private string Put(byte[] bytes) {if(bytes==null)return null;string digest=Hash(bytes);dependencies.Persistence.WriteBlob(State.Session,digest,bytes);Require(Hash(dependencies.Persistence.ReadBlob(State.Session,digest))==digest,"Update snapshot write failed");return digest;}
            internal static UpdateTransaction Begin(Dependencies dependencies,Entry entry,string fileSession)
            {
                string previous=dependencies.Persistence.ReadJournal();
                if(previous!=null){var old=Json().Deserialize<Journal>(previous);Validate(old,dependencies.Persistence.Root);Require(old.Status=="Completed" || old.Status=="RolledBack","An installation update is unfinished");}
                var state=new Journal {Format=1,Root=Root(dependencies.Persistence.Root),Session=Guid.NewGuid().ToString("N"),Status="Prepared",FileSession=fileSession,Records=new List<Record>(),Attempted=new List<int>()};
                var transaction=new UpdateTransaction(dependencies,state,previous);
                transaction.Add("config",0,null,entry.Config);transaction.Add("journal",0,null,Text(entry.Journal));
                foreach(int location in new[]{0,1,2})foreach(string key in SfaSettings.Keys)transaction.Add("registry",location,key,Text(Json().Serialize(entry.Registry[Id(location,key)])));
                Validate(state,dependencies.Persistence.Root);transaction.Save();return transaction;
            }
            private void Add(string kind,int location,string key,byte[] bytes) {State.Records.Add(new Record {Kind=kind,Location=location,Key=key,Before=Put(bytes),AllowedAfter=new List<string>()});expected[State.Records.Count-1]=Hash(bytes);}
            private static byte[] Read(ISfaSettingsStore store,Record record)
            {
                return record.Kind=="config"?store.ReadConfig():record.Kind=="journal"?Text(store.ReadJournal()):Text(Json().Serialize(store.ReadRegistry(record.Location,record.Key)));
            }
            private static void Write(ISfaSettingsStore store,Record record,byte[] bytes)
            {
                if(record.Kind=="config")store.WriteConfig(bytes);
                else if(record.Kind=="journal"){if(bytes==null)store.DeleteJournal();else store.WriteJournal(String(bytes));}
                else {var value=Json().Deserialize<SfaRegistryValue>(String(bytes));Require(value!=null,"Invalid registry snapshot");store.WriteRegistry(record.Location,record.Key,value);}
            }
            internal void Mutation(ISfaSettingsStore store,string kind,int location,string key,byte[] after,Action write)
            {
                int index=State.Records.FindIndex(record=>record.Kind==kind && (kind!="registry" || (record.Location==location && record.Key==key)));Require(index>=0,"Untracked settings write");
                Record target=State.Records[index];string current=Hash(Read(store,target));Require(current==expected[index],"Settings changed before update write");
                string digest=Put(after);if(!target.AllowedAfter.Contains(digest))target.AllowedAfter.Add(digest);if(!State.Attempted.Contains(index))State.Attempted.Add(index);Save();
                Require(Hash(Read(store,target))==current,"Settings changed while persisting write intent");actual.Add(index);write();
                Require(Hash(Read(store,target))==digest,"Settings update readback failed");expected[index]=digest;
            }
            internal void ConstrainToActual() {State.Attempted=State.Attempted.Where(actual.Contains).ToList();Save();}
            internal void RollbackSettings()
            {
                var images=new Dictionary<int,byte[]>();
                using(var store=dependencies.Open()) {
                    foreach(int index in State.Attempted) {Record record=State.Records[index];images[index]=Blob(record.Before);string current=Hash(Read(store,record));Require(current==record.Before || record.AllowedAfter.Contains(current),"External settings change prevents update recovery");if(record.Kind=="registry") {var value=Json().Deserialize<SfaRegistryValue>(String(images[index]));Require(value!=null && (!value.Exists || value.Kind==1 || value.Kind==2 || value.Kind==7),"Unsupported registry recovery value");}}
                    State.Status="RollingBack";Save();
                    foreach(int index in State.Attempted.OrderBy(index=>State.Records[index].Kind=="journal"?2:State.Records[index].Kind=="config"?1:0)) {
                        Record record=State.Records[index];string current=Hash(Read(store,record));Require(current==record.Before || record.AllowedAfter.Contains(current),"External settings change during recovery");
                        if(current!=record.Before)Write(store,record,images[index]);Require(Hash(Read(store,record))==record.Before,"Update-entry settings did not restore");
                    }
                }
            }
            internal void MarkRolledBack() {State.Status="RolledBack";Save();}
        }
        private sealed class TrackedStore : ISfaSettingsStore
        {
            private readonly IInstallationInputStore store;private readonly UpdateTransaction transaction;private readonly NativeSettingsRules proof;
            internal TrackedStore(IInstallationInputStore store,UpdateTransaction transaction,NativeSettingsRules proof) {this.store=store;this.transaction=transaction;this.proof=proof;}
            public NativeSettingsRules ReadRules() {NativeSettingsRules actual=store.ReadRules();Require(actual.Identity==proof.Identity && actual.RegistryLocations.SequenceEqual(proof.RegistryLocations),"Native files changed after offline planning");return actual;}
            public void VerifyRules(NativeSettingsRules rules) {store.VerifyRules(rules);}
            public byte[] ReadConfig() {return store.ReadConfig();}
            public void WriteConfig(byte[] bytes) {transaction.Mutation(store,"config",0,null,bytes,delegate{store.WriteConfig(bytes);});}
            public string ReadJournal() {return store.ReadJournal();}
            public void WriteJournal(string text) {transaction.Mutation(store,"journal",0,null,Text(text),delegate{store.WriteJournal(text);});}
            public void DeleteJournal() {transaction.Mutation(store,"journal",0,null,null,store.DeleteJournal);}
            public SfaRegistryValue ReadRegistry(int location,string key) {return store.ReadRegistry(location,key);}
            public void WriteRegistry(int location,string key,SfaRegistryValue value) {transaction.Mutation(store,"registry",location,key,Text(Json().Serialize(value)),delegate{store.WriteRegistry(location,key,value);});}
        }
        private static Journal ReadUpdate(Dependencies dependencies) {string text=dependencies.Persistence.ReadJournal();if(text==null)return null;var state=Json().Deserialize<Journal>(text);Validate(state,dependencies.Persistence.Root);return state;}
        private static bool Pending(Journal state,PreviousInstallationRecovery.ITransaction files)
        {
            return state!=null && state.Status!="Completed" && state.Status!="RolledBack" || files!=null;
        }
        private static void RollbackFiles(Dependencies dependencies,PreviousInstallationRecovery.ITransaction files)
        {
            files.Rollback();Require(dependencies.FileRollbackComplete!=null && dependencies.FileRollbackComplete(files.SessionId),"Complete update-entry files could not be verified after rollback");
        }
        internal static bool HasPending(string root)
        {
            try {using(var persistence=new WindowsPersistence(root))using(var files=PreviousInstallationRecovery.OpenPending(root))return Pending(ReadUpdate(new Dependencies{Persistence=persistence}),files);}catch{return true;}
        }
        internal static OperationResult Execute(string root,string action)
        {
            NativeSettingsDependency.Initialize();
            try {using(var persistence=new WindowsPersistence(root))return Execute(new Dependencies {Persistence=persistence,Open=delegate{return new RealStore(root);},DiscoverFiles=delegate{return PreviousInstallationRecovery.Discover(root);},BeginFiles=delegate(PreviousInstallationRecovery.Plan plan){return PreviousInstallationRecovery.Begin(root,plan);},OpenPendingFiles=delegate{return PreviousInstallationRecovery.OpenPending(root);},FileRollbackComplete=delegate(string session){return PreviousInstallationRecovery.IsRollbackComplete(root,session);},DiscoverRules=DiscoverInputs},action);}
            catch(Exception error) {if(error.Message.Any(character=>character>127))throw;throw new IOException("无法完成安装更新，请保留现有文件并使用恢复设置。",error);}
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static NativeSettingsRules DiscoverInputs(byte[] gui,byte[] core,byte[] programming) {return NativeSettingsRules.Discover(gui,core,programming);}
        internal static OperationResult Execute(Dependencies dependencies,string action)
        {
            Require(action=="Inspect" || action=="Apply" || action=="Revert","Unknown installation action");
            Journal saved=ReadUpdate(dependencies);
            using(var pendingFiles=dependencies.OpenPendingFiles()) {
                if(Pending(saved,pendingFiles)) {
                    if(action=="Inspect")return new OperationResult {ok=false,status="",canRestore=true,message="上次操作尚未完成，请恢复设置。"};
                    Require(action=="Revert","Restore the interrupted installation before enabling settings");
                    bool associated=saved!=null && (saved.Status!="Completed" && saved.Status!="RolledBack" || pendingFiles!=null && saved.FileSession==pendingFiles.SessionId);
                    if(associated) {
                        if(pendingFiles!=null)Require(saved.FileSession==pendingFiles.SessionId,"Recovery sessions do not match");
                        else if(saved.FileSession!=null)Require(dependencies.FileRollbackComplete!=null && dependencies.FileRollbackComplete(saved.FileSession),"Associated file recovery is missing or incomplete");
                        var transaction=new UpdateTransaction(dependencies,saved,dependencies.Persistence.ReadJournal());transaction.RollbackSettings();if(pendingFiles!=null)RollbackFiles(dependencies,pendingFiles);transaction.MarkRolledBack();
                    }
                    else {Require(pendingFiles!=null,"Missing pending file snapshot");RollbackFiles(dependencies,pendingFiles);}
                    return new OperationResult {ok=true,status="restored",canInstall=true,message="已恢复到更新前的状态。"};
                }
            }
            if(action=="Revert")using(var store=dependencies.Open())return SfaSettings.Run(store,"Revert");
            UpdatePlan plan=Plan(dependencies);
            if(plan.CurrentOnly)using(var store=dependencies.Open())return SfaSettings.Run(store,action);
            if(action=="Inspect") {
                if(!plan.PreviousSettings && plan.Files.IsEmpty)using(var store=dependencies.Open())return SfaSettings.Run(store,"Inspect");
                return new OperationResult {ok=true,status="disabled",canInstall=true,message="可以启用人工导入。"};
            }
            if(!plan.PreviousSettings && plan.Files.IsEmpty)using(var store=dependencies.Open())return SfaSettings.Run(store,"Apply");
            PreviousInstallationRecovery.ITransaction fileTransaction=null;UpdateTransaction update=null;
            try {
                using(var store=dependencies.Open())Require(Same(plan.Entry,ReadEntry(store)),"Settings changed before the update snapshot");
                if(!plan.Files.IsEmpty)fileTransaction=dependencies.BeginFiles(plan.Files);
                update=UpdateTransaction.Begin(dependencies,plan.Entry,fileTransaction==null?null:fileTransaction.SessionId);
                using(var store=dependencies.Open())Require(Same(plan.Entry,ReadEntry(store)),"Settings changed after the update snapshot");
                update.State.Status="Running";update.Save();
                if(plan.PreviousSettings)using(var store=dependencies.Open())Require(SfaSettings.Run(new TrackedStore(store,update,plan.Rules),"Revert").ok,"Previous settings restore failed");
                if(fileTransaction!=null)fileTransaction.CleanOriginals();
                OperationResult result;
                using(var store=dependencies.Open()) {
                    result=SfaSettings.Run(new TrackedStore(store,update,plan.Rules),"Apply");Require(result.ok && Same(plan.Final,ReadEntry(store)),"Applied settings differ from the complete offline plan");
                }
                update.State.Status="Completed";update.Save();
                if(fileTransaction!=null)fileTransaction.Commit();
                return result;
            } catch(Exception cause) {
                try {
                    if(update!=null){update.State.Status="RollingBack";update.ConstrainToActual();update.RollbackSettings();}
                    if(fileTransaction!=null && fileTransaction.Status!="Committed")RollbackFiles(dependencies,fileTransaction);
                    if(update!=null)update.MarkRolledBack();
                } catch(Exception recovery) {throw new IOException("更新未完成，无法自动恢复。请保留现有文件并使用恢复设置。",new AggregateException(cause,recovery));}
                throw;
            } finally {if(fileTransaction!=null)fileTransaction.Dispose();}
        }
        private sealed class RealStore : IInstallationInputStore
        {
            private readonly SfaSettings.WindowsStore store;
            internal RealStore(string root) {store=new SfaSettings.WindowsStore(root);}
            public byte[] ReadInput(string name) {return store.ReadInput(name);}
            public NativeSettingsRules ReadRules() {return store.ReadRules();}
            public void VerifyRules(NativeSettingsRules rules) {store.VerifyRules(rules);}
            public byte[] ReadConfig() {return store.ReadConfig();}
            public void WriteConfig(byte[] bytes) {store.WriteConfig(bytes);}
            public string ReadJournal() {return store.ReadJournal();}
            public void WriteJournal(string text) {store.WriteJournal(text);}
            public void DeleteJournal() {store.DeleteJournal();}
            public SfaRegistryValue ReadRegistry(int location,string key) {return store.ReadRegistry(location,key);}
            public void WriteRegistry(int location,string key,SfaRegistryValue value) {store.WriteRegistry(location,key,value);}
            public void Dispose() {store.Dispose();}
        }
        private sealed class WindowsPersistence : IInstallationUpdatePersistence
        {
            private readonly PathGuard guard=new PathGuard();private readonly string root,folder,index;
            public string Root {get{return root;}}
            internal WindowsPersistence(string path) {root=InstallationUpdate.Root(path);guard.Pin(root);string id=Hash(Text(root.ToUpperInvariant()+"|"+WindowsIdentity.GetCurrent().User.Value));folder=Path.Combine(root,Bin,".Bridge-SfaUpdate-"+id.Substring(0,24));index=Path.Combine(folder,"state.json");}
            private string SessionRoot(string session,bool create) {Require(Session(session),"Invalid update session");if(!Directory.Exists(folder)){Require(create,"Missing update snapshot");guard.CreatePrivateTree(folder);}else guard.VerifyPrivateTree(folder);string path=Path.Combine(folder,session);if(!Directory.Exists(path)){Require(create,"Missing update session");guard.CreateDirectory(path);}else guard.Pin(path);return path;}
            private void Atomic(string path,byte[] bytes) {string temp=Path.Combine(Path.GetDirectoryName(path),".sfa-update-"+Guid.NewGuid().ToString("N")+".tmp");try{using(var output=guard.WriteNew(temp)){output.Write(bytes,0,bytes.Length);output.Flush(true);}guard.Replace(temp,path);}finally{if(File.Exists(temp))guard.Delete(temp);}}
            public string ReadJournal() {if(!Directory.Exists(folder))return null;guard.VerifyPrivateTree(folder);return File.Exists(index)?guard.ReadText(index):null;}
            public void WriteJournal(string session,string text) {string path=SessionRoot(session,true);Atomic(Path.Combine(path,"manifest.json"),Text(text));Atomic(index,Text(text));}
            public void WriteBlob(string session,string digest,byte[] bytes) {Require(Digest(digest) && Hash(bytes)==digest,"Invalid update blob");string path=Path.Combine(SessionRoot(session,true),digest+".bin");if(File.Exists(path)){Require(Hash(ReadBlob(session,digest))==digest,"Update snapshot collision");return;}using(var output=guard.WriteNew(path)){output.Write(bytes,0,bytes.Length);output.Flush(true);}}
            public byte[] ReadBlob(string session,string digest) {Require(Digest(digest),"Invalid update snapshot reference");string path=Path.Combine(SessionRoot(session,false),digest+".bin");using(var input=guard.Read(path))using(var output=new MemoryStream()){Require(input.Length<=128*1024*1024,"Update snapshot is too large");input.CopyTo(output);return output.ToArray();}}
            public void Dispose() {guard.Dispose();}
        }
    }
}
