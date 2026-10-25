using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Security.AccessControl;
using System.Security.Principal;
using Bridge.SfaPatch;

internal static class PreviousInstallationRecoveryTests
{
    private static int count;
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer {MaxJsonLength=16*1024*1024};
    private const string Bin=@"TesterGUI\bin\Release\";
    private const string Old=@"_manual-auth-backup\";
    private const string Session="11111111111111111111111111111111";
    private static byte[] Bytes(string value) {return Encoding.UTF8.GetBytes(value);}
    private static string Hash(byte[] value) {if(value==null)return null;using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(value)).Replace("-","").ToLowerInvariant();}
    private static void Check(bool value,string name) {if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    private static bool Fails(Action action) {try {action();return false;}catch{return true;}}
    private static string DaclPermissions(string value) {var descriptor=new RawSecurityDescriptor(value);descriptor.SetFlags(descriptor.ControlFlags&~(ControlFlags.DiscretionaryAclAutoInherited|ControlFlags.DiscretionaryAclAutoInheritRequired));return descriptor.GetSddlForm(AccessControlSections.Access);}
    private sealed class Store : IPreviousInstallationStore
    {
        public string Root {get{return @"C:\OfflineFixture";}}
        internal readonly Dictionary<string,byte[]> Files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string,byte[]> Blobs=new Dictionary<string,byte[]>();
        internal string Journal;
        internal int Writes,FailAt,Saves,FailSaveAt;internal bool FailAfterSave;
        internal Action AfterJournal;
        internal Action AfterMutation;
        public byte[] Read(string name) {byte[] bytes;return Files.TryGetValue(name,out bytes)?(byte[])bytes.Clone():null;}
        public void Replace(string name,byte[] bytes) {Writes++;if(Writes==FailAt)throw new IOException("injected");Files[name]=(byte[])bytes.Clone();var callback=AfterMutation;AfterMutation=null;if(callback!=null)callback();}
        public void Delete(string name) {Writes++;if(Writes==FailAt)throw new IOException("injected");Files.Remove(name);var callback=AfterMutation;AfterMutation=null;if(callback!=null)callback();}
        public string ReadJournal() {return Journal;}
        public void WriteJournal(string session,string text) {Saves++;if(Saves==FailSaveAt && !FailAfterSave)throw new IOException("injected journal failure");Journal=text;var callback=AfterJournal;AfterJournal=null;if(callback!=null)callback();if(Saves==FailSaveAt && FailAfterSave)throw new IOException("injected failure after journal write");}
        public byte[] ReadBlob(string session,string digest) {byte[] value;return Blobs.TryGetValue(session+digest,out value)?(byte[])value.Clone():null;}
        public void WriteBlob(string session,string digest,byte[] value) {Blobs[session+digest]=(byte[])value.Clone();}
        public void Dispose() { }
    }
    private static Store Fixture(int generation)
    {
        var store=new Store();var rows=new List<object>();
        var names=new List<string>{"RheingoldVehicleCommunication.dll","RheingoldProgramming.dll"};if(generation==2)names.Add("RheingoldSessionController.dll");
        foreach(string name in names) {
            byte[] before=Bytes("ORIGINAL "+name),after=Bytes("PATCHED "+name);
            store.Files[Bin+name]=after;store.Files[Old+Session+@"\originals\"+name]=before;store.Files[Old+Session+@"\payload\"+name]=after;
            rows.Add(new {name=name,action="replace",originalExists=true,originalSha256=Hash(before),sha256=Hash(after)});
        }
        foreach(string name in new[]{"Bridge.IstaManualAuth.dll","QRCoder.dll"}) {
            byte[] after=Bytes("OWNED "+name);store.Files[Bin+name]=after;store.Files[Old+Session+@"\payload\"+name]=after;
            rows.Add(new {name=name,action="add",originalExists=false,originalSha256=(string)null,sha256=Hash(after)});
        }
        store.Files[Bin+"ISTAGUI.exe"]=Bytes("HOST");store.Files[Bin+"RheingoldCoreFramework.dll"]=Bytes("CORE");
        var requirements=new[]{new {name="ISTAGUI.exe",sha256=Hash(store.Files[Bin+"ISTAGUI.exe"])},new {name="RheingoldCoreFramework.dll",sha256=Hash(store.Files[Bin+"RheingoldCoreFramework.dll"])}};
        byte[] package=Bytes(Json.Serialize(new {schemaVersion=1,targetVersion="any application version",files=rows,requirements=requirements}));
        store.Files[Old+Session+@"\payload\package.json"]=package;
        byte[] state=Bytes(Json.Serialize(new {schemaVersion=1,istaRoot=store.Root,targetVersion="any application version",sessionId=Session,packageSha256=Hash(package),status="Applied",createdUtc="fixture",updatedUtc="fixture",files=rows,requirements=requirements}));
        store.Files[Old+"state.json"]=state;store.Files[Old+Session+@"\manifest.json"]=state;
        return store;
    }
    private static Dictionary<string,string> Hashes(Store store) {return store.Files.ToDictionary(p=>p.Key,p=>Hash(p.Value),StringComparer.OrdinalIgnoreCase);}
    private static bool Equal(Store store,Dictionary<string,string> hashes) {return store.Files.Count==hashes.Count && hashes.All(p=>Hash(store.Read(p.Key))==p.Value);}
    private static void Roundtrips()
    {
        foreach(int generation in new[]{1,2}) {
            Store store=Fixture(generation);var before=Hashes(store);var plan=PreviousInstallationRecovery.Discover(store);
            Check(!plan.IsEmpty && plan.Files.Count==generation+5,"detect generation "+generation+" complete changed-file set");
            Check(store.Writes==0 && store.Journal==null,"discovery is read only "+generation);
            Check(PreviousInstallationRecovery.Discover(store).Identity==plan.Identity,"discovery identity is stable across repeated inspections");
            byte[] resolved=plan.Resolve(Bin+"RheingoldProgramming.dll",null);Check(Hash(resolved)==Hash(Bytes("ORIGINAL RheingoldProgramming.dll")),"clean candidate bytes available before any mutation");resolved[0]=0;Check(plan.Resolve(Bin+"RheingoldProgramming.dll",null)[0]!='\0',"resolved candidate bytes are defensive copies");
            using(var transaction=PreviousInstallationRecovery.Begin(store,plan)) {
                Check(Equal(store,before) && store.Blobs.Count>0 && transaction.Status=="Prepared","all complete snapshots persist before first mutation");
                transaction.CleanOriginals();
                Check(store.Read(Bin+"Bridge.IstaManualAuth.dll")==null && Hash(store.Read(Bin+"RheingoldProgramming.dll"))==Hash(Bytes("ORIGINAL RheingoldProgramming.dll")),"restore originals and remove owned adapter only");
                Check(Encoding.UTF8.GetString(store.Read(Old+"state.json")).Contains("Reverted"),"old state records restored installation");
                Check(store.Read(Old+Session+@"\payload\Bridge.IstaManualAuth.dll")!=null && store.Read(Old+Session+@"\originals\RheingoldProgramming.dll")!=null,"old complete backups retained");
                transaction.Rollback();Check(Equal(store,before) && transaction.Status=="RolledBack","failure rollback restores exact update-entry bytes and existence");
            }
            plan=PreviousInstallationRecovery.Discover(store);using(var transaction=PreviousInstallationRecovery.Begin(store,plan)) {transaction.CleanOriginals();transaction.Commit();Check(transaction.Status=="Committed" && PreviousInstallationRecovery.OpenPending(store)==null,"committed cleanup has no pending automatic rollback");Check(Fails(transaction.Rollback),"normal new-settings restore cannot reinstall old patch");}
            Check(PreviousInstallationRecovery.Discover(store).IsEmpty,"already clean predecessor is not modified twice");
        }
    }
    private static void Failures()
    {
        for(int step=1;step<=7;step++) {
            Store store=Fixture(2);var before=Hashes(store);var plan=PreviousInstallationRecovery.Discover(store);store.FailAt=step;
            using(var transaction=PreviousInstallationRecovery.Begin(store,plan)) Check(Fails(transaction.CleanOriginals) && Equal(store,before) && transaction.Status=="RolledBack","fault at mutation "+step+" restores full update-entry state");
        }
        Store conflict=Fixture(2);var selected=PreviousInstallationRecovery.Discover(conflict);conflict.Files[Bin+"RheingoldProgramming.dll"]=Bytes("external");Check(Fails(delegate{PreviousInstallationRecovery.Begin(conflict,selected);}) && conflict.Journal==null && conflict.Writes==0,"drift before snapshot rejects all writes");
        conflict=Fixture(2);selected=PreviousInstallationRecovery.Discover(conflict);
        using(var transaction=PreviousInstallationRecovery.Begin(conflict,selected)) {
            conflict.AfterJournal=delegate {conflict.Files[Bin+"RheingoldProgramming.dll"]=Bytes("ORIGINAL RheingoldProgramming.dll");};
            Check(Fails(transaction.CleanOriginals) && Hash(conflict.Read(Bin+"RheingoldProgramming.dll"))==Hash(Bytes("ORIGINAL RheingoldProgramming.dll")),"rollback does not overwrite an unattempted external change equal to plan");
        }
        conflict=Fixture(2);selected=PreviousInstallationRecovery.Discover(conflict);
        using(var transaction=PreviousInstallationRecovery.Begin(conflict,selected)) {
            conflict.AfterJournal=delegate {conflict.Files[Bin+"RheingoldCoreFramework.dll"]=Bytes("external core");};
            Check(Fails(transaction.CleanOriginals) && conflict.Writes==0 && Encoding.UTF8.GetString(conflict.Read(Bin+"RheingoldCoreFramework.dll"))=="external core","dependency drift after backup stops cleanup without overwriting external files");
        }
        foreach(string source in new[]{Old+"state.json",Old+Session+@"\manifest.json",Old+Session+@"\payload\package.json",Old+Session+@"\originals\RheingoldProgramming.dll",Old+Session+@"\payload\QRCoder.dll",Bin+"RheingoldCoreFramework.dll"}) {
            var store=Fixture(2);store.Files[source]=Bytes("corrupt");Check(Fails(delegate{PreviousInstallationRecovery.Discover(store);}) && store.Writes==0 && store.Journal==null,"corrupt provenance rejects cleanup: "+source);
        }
        var orphan=Fixture(1);orphan.Files.Remove(Old+"state.json");Check(Fails(delegate{PreviousInstallationRecovery.Discover(orphan);}),"adapter without verified active backup is rejected");
        orphan=new Store();orphan.Files[Bin+"QRCoder.dll"]=Bytes("unrelated QR library");Check(PreviousInstallationRecovery.Discover(orphan).IsEmpty,"a QR library alone is not classified as this patch");
        orphan=new Store();orphan.Files[Bin+"RheingoldProgramming.dll"]=Bytes("metadata Bridge.IstaManualAuth metadata");Check(Fails(delegate{PreviousInstallationRecovery.Discover(orphan);}),"missing helper does not hide an orphaned old native reference");
        foreach(bool after in new[]{false,true}) {
            var store=Fixture(2);var before=Hashes(store);var plan=PreviousInstallationRecovery.Discover(store);
            using(var transaction=PreviousInstallationRecovery.Begin(store,plan)) {
                transaction.CleanOriginals();store.FailSaveAt=store.Saves+1;store.FailAfterSave=after;
                if(after){transaction.Commit();Check(transaction.Status=="Committed" && PreviousInstallationRecovery.OpenPending(store)==null,"verified durable commit survives a write-then-error report");}
                else {Check(Fails(transaction.Commit) && transaction.Status=="Clean","failed final journal write does not falsely mark file transaction committed");transaction.Rollback();Check(Equal(store,before),"failed final commit remains fully rollbackable");}
            }
        }
    }
    private static void Interrupted()
    {
        foreach(bool duringWrite in new[]{false,true}) {
            var store=Fixture(2);var before=Hashes(store);var plan=PreviousInstallationRecovery.Discover(store);
            using(var transaction=PreviousInstallationRecovery.Begin(store,plan))transaction.CleanOriginals();
            string target=Bin+"RheingoldProgramming.dll";byte[] expected=store.Read(target),foreign=Bytes("EXTERNAL DURING ROLLBACK");Action inject=delegate{store.Files[target]=foreign;};
            if(duringWrite)store.AfterMutation=inject;else store.AfterJournal=inject;
            using(var transaction=PreviousInstallationRecovery.OpenPending(store)) {
                Check(Fails(transaction.Rollback) && Hash(store.Read(target))==Hash(foreign) && transaction.Status=="RollingBack" && PreviousInstallationRecovery.OpenPending(store)!=null,"concurrent rollback change is preserved and remains pending: "+duringWrite);
                store.Files[target]=expected;transaction.Rollback();Check(Equal(store,before),"rollback retries after concurrent conflict is resolved: "+duringWrite);
            }
        }
        for(int applied=0;applied<=7;applied++) {
            Store store=Fixture(2);var before=Hashes(store);var plan=PreviousInstallationRecovery.Discover(store);
            using(var transaction=PreviousInstallationRecovery.Begin(store,plan)) transaction.CleanOriginals();
            var journal=Json.Deserialize<PreviousInstallationRecovery.Journal>(store.Journal);journal.Status="Cleaning";journal.Attempted=Enumerable.Range(0,applied).ToList();
            for(int index=applied;index<journal.Files.Count;index++) {var record=journal.Files[index];if(record.Before==null)store.Files.Remove(record.Path);else store.Files[record.Path]=store.ReadBlob(journal.Session,record.Before);}
            store.Journal=Json.Serialize(journal);
            using(var transaction=PreviousInstallationRecovery.OpenPending(store)) {transaction.Rollback();Check(Equal(store,before),"restart restores interrupted write-ahead journal at step "+applied);}
        }
        Store corrupt=Fixture(2);var initial=PreviousInstallationRecovery.Discover(corrupt);using(var transaction=PreviousInstallationRecovery.Begin(corrupt,initial)) transaction.CleanOriginals();
        var state=Json.Deserialize<PreviousInstallationRecovery.Journal>(corrupt.Journal);corrupt.Blobs[state.Session+state.Files[0].Before]=Bytes("tampered snapshot");int writes=corrupt.Writes;
        using(var transaction=PreviousInstallationRecovery.OpenPending(corrupt)) Check(Fails(transaction.Rollback) && corrupt.Writes==writes,"corrupt update-entry snapshot stops rollback before any write");
        foreach(string corruption in new[]{"missing-file","duplicate-intent","outside-intent","wrong-target","native-delete"}) {
            var store=Fixture(2);var plan=PreviousInstallationRecovery.Discover(store);using(var transaction=PreviousInstallationRecovery.Begin(store,plan))transaction.CleanOriginals();
            var journal=Json.Deserialize<PreviousInstallationRecovery.Journal>(store.Journal);
            if(corruption=="missing-file")journal.Files.RemoveAt(0);
            if(corruption=="duplicate-intent")journal.Attempted.Add(journal.Attempted[0]);
            if(corruption=="outside-intent")journal.Attempted.Add(99);
            if(corruption=="wrong-target")journal.Files[0].Path=@"TesterGUI\bin\Release\Unrelated.dll";
            if(corruption=="native-delete")journal.Files[0].After=null;
            store.Journal=Json.Serialize(journal);writes=store.Writes;
            Check(Fails(delegate{PreviousInstallationRecovery.OpenPending(store);}) && store.Writes==writes,"damaged recovery scope is rejected: "+corruption);
        }
    }
    private static void Filesystem()
    {
        string root=Path.Combine(Path.GetTempPath(),"SFA-predecessor-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var fixture=Fixture(2);
        foreach(string name in new[]{Old+"state.json",Old+Session+@"\manifest.json"}) {
            var state=Json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(fixture.Files[name]));state["istaRoot"]=root;fixture.Files[name]=Bytes(Json.Serialize(state));
        }
        foreach(var file in fixture.Files) {string path=Path.Combine(root,file.Key);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,file.Value);}
        string owned=Path.Combine(root,Bin+"Bridge.IstaManualAuth.dll");
        var originalAcl=File.GetAccessControl(owned,AccessControlSections.Access);originalAcl.SetAccessRuleProtection(true,true);originalAcl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-5-32-545"),FileSystemRights.ReadAndExecute,AccessControlType.Allow));File.SetAccessControl(owned,originalAcl);
        File.SetCreationTimeUtc(owned,new DateTime(2001,2,3,4,5,6,DateTimeKind.Utc));File.SetLastWriteTimeUtc(owned,new DateTime(2002,3,4,5,6,7,DateTimeKind.Utc));File.SetAttributes(owned,File.GetAttributes(owned)|FileAttributes.ReadOnly);
        string savedDacl=File.GetAccessControl(owned,AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);FileAttributes savedAttributes=File.GetAttributes(owned);long savedCreation=File.GetCreationTimeUtc(owned).Ticks,savedWrite=File.GetLastWriteTimeUtc(owned).Ticks;
        var before=Hashes(fixture);var plan=PreviousInstallationRecovery.Discover(root);
        Check(!plan.IsEmpty,"filesystem discovers verified predecessor without mutation");
        string recoverySession;
        using(var transaction=PreviousInstallationRecovery.Begin(root,plan)) {recoverySession=transaction.SessionId;transaction.CleanOriginals();Check(!File.Exists(Path.Combine(root,Bin+"Bridge.IstaManualAuth.dll")),"filesystem removes only owned adapter");}
        using(var pending=PreviousInstallationRecovery.OpenPending(root)) {Check(pending!=null && pending.Status=="Clean","filesystem restart opens durable pending cleanup");pending.Rollback();}
        Check(before.All(p=>Hash(File.ReadAllBytes(Path.Combine(root,p.Key)))==p.Value),"filesystem rollback restores exact update-entry file bytes");
        Check(DaclPermissions(File.GetAccessControl(owned,AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access))==DaclPermissions(savedDacl),"filesystem rollback restores deleted adapter custom DACL permissions and protection");
        Check(File.GetAttributes(owned)==savedAttributes && (File.GetAttributes(owned)&FileAttributes.ReadOnly)!=0,"filesystem rollback restores deleted adapter read-only attributes");
        Check(File.GetCreationTimeUtc(owned).Ticks==savedCreation && File.GetLastWriteTimeUtc(owned).Ticks==savedWrite,"filesystem rollback restores creation and write timestamps");
        Check(PreviousInstallationRecovery.OpenPending(root)==null,"filesystem completed rollback is not pending");
        Check(PreviousInstallationRecovery.IsRollbackComplete(root,recoverySession),"filesystem terminal rollback verifies current bytes and saved metadata");
        File.SetAttributes(owned,savedAttributes&~FileAttributes.ReadOnly);
        Check(Fails(delegate{PreviousInstallationRecovery.IsRollbackComplete(root,recoverySession);}),"filesystem terminal marker cannot hide changed read-only metadata");File.SetAttributes(owned,savedAttributes);
        plan=PreviousInstallationRecovery.Discover(root);
        using(var transaction=PreviousInstallationRecovery.Begin(root,plan)){transaction.CleanOriginals();transaction.Commit();}
        Check(PreviousInstallationRecovery.Discover(root).IsEmpty && PreviousInstallationRecovery.OpenPending(root)==null,"filesystem committed cleanup remains clean on restart");
        Check(File.Exists(Path.Combine(root,Old+Session+@"\originals\RheingoldProgramming.dll")) && Directory.GetDirectories(Path.Combine(root,Bin),".Bridge-SfaUpgrade-*").Length==1,"filesystem preserves old originals and new complete snapshots");
        Console.WriteLine("Fixture retained: "+root);
    }
    private static void TerminalRollback()
    {
        var store=Fixture(2);Check(!PreviousInstallationRecovery.IsRollbackComplete(store,Session),"missing file WAL cannot prove a completed rollback");
        var plan=PreviousInstallationRecovery.Discover(store);string session;
        using(var transaction=PreviousInstallationRecovery.Begin(store,plan)) {
            session=transaction.SessionId;Check(!PreviousInstallationRecovery.IsRollbackComplete(store,session),"prepared file WAL is not a completed rollback");
            transaction.CleanOriginals();Check(!PreviousInstallationRecovery.IsRollbackComplete(store,session),"cleaned file WAL is not a completed rollback");transaction.Rollback();
        }
        Check(PreviousInstallationRecovery.IsRollbackComplete(store,session),"same-session terminal rollback verifies complete update-entry files");
        Check(!PreviousInstallationRecovery.IsRollbackComplete(store,Session),"another file recovery session cannot satisfy outer recovery");
        byte[] saved=store.Read(Bin+"RheingoldProgramming.dll");store.Files[Bin+"RheingoldProgramming.dll"]=Bytes("external");int writes=store.Writes;
        Check(Fails(delegate{PreviousInstallationRecovery.IsRollbackComplete(store,session);}) && store.Writes==writes,"terminal rollback rejects changed current bytes without writing");store.Files[Bin+"RheingoldProgramming.dll"]=saved;
        saved=store.Read(Bin+"Bridge.IstaManualAuth.dll");store.Files.Remove(Bin+"Bridge.IstaManualAuth.dll");
        Check(Fails(delegate{PreviousInstallationRecovery.IsRollbackComplete(store,session);}) && store.Writes==writes,"terminal rollback rejects changed file existence without writing");store.Files[Bin+"Bridge.IstaManualAuth.dll"]=saved;
        var journal=Json.Deserialize<PreviousInstallationRecovery.Journal>(store.Journal);store.Blobs[session+journal.Files[0].Before]=Bytes("corrupt");
        Check(Fails(delegate{PreviousInstallationRecovery.IsRollbackComplete(store,session);}) && store.Writes==writes,"terminal rollback validates retained entry snapshot before accepting status");
        store=Fixture(2);plan=PreviousInstallationRecovery.Discover(store);using(var transaction=PreviousInstallationRecovery.Begin(store,plan))transaction.CleanOriginals();
        journal=Json.Deserialize<PreviousInstallationRecovery.Journal>(store.Journal);int unattempted=journal.Files.FindIndex(file=>file.Path==Bin+"RheingoldProgramming.dll");journal.Attempted.Remove(unattempted);store.Journal=Json.Serialize(journal);byte[] foreign=Bytes("EXTERNAL UNATTEMPTED NATIVE CHANGE");store.Files[Bin+"RheingoldProgramming.dll"]=foreign;
        using(var transaction=PreviousInstallationRecovery.OpenPending(store))Check(Fails(transaction.Rollback) && transaction.Status=="RollingBack" && Hash(store.Read(Bin+"RheingoldProgramming.dll"))==Hash(foreign),"rollback preserves unattempted foreign native bytes and refuses completed marker");
        using(var transaction=PreviousInstallationRecovery.OpenPending(store))Check(transaction!=null && transaction.Status=="RollingBack","file-only incomplete full-state verification remains durably pending");
    }
    private static int Main(string[] args)
    {
        try {
            if(args.Length==2 && args[0]=="inspect") {
                var plan=PreviousInstallationRecovery.Discover(args[1]);
                Console.WriteLine(Json.Serialize(new {scope="Read-only predecessor discovery; no cleanup, snapshot creation or target assembly load",root=plan.Root,hasVerifiedPreviousModification=!plan.IsEmpty,affectedFileCount=plan.Files.Count,paths=plan.Files.Select(f=>f.RelativePath).ToArray(),identity=plan.Identity}));return 0;
            }
            Roundtrips();Failures();Interrupted();TerminalRollback();Filesystem();Console.WriteLine("PASS "+count+" predecessor recovery assertions");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
