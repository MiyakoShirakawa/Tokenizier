using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Security.AccessControl;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Bridge.SfaPatch
{
    internal interface IPreviousInstallationStore : IDisposable
    {
        string Root {get;}
        byte[] Read(string relativePath);
        void Replace(string relativePath,byte[] bytes);
        void Delete(string relativePath);
        string ReadJournal();
        void WriteJournal(string session,string text);
        byte[] ReadBlob(string session,string digest);
        void WriteBlob(string session,string digest,byte[] bytes);
    }
    internal interface IPreviousInstallationMetadataStore
    {
        string ReadMetadata(string relativePath);
        void ValidateMetadata(string metadata);
        void RestoreMetadata(string relativePath,string metadata,string expectedHash);
        bool MetadataMatches(string left,string right);
    }

    internal static class PreviousInstallationRecovery
    {
        internal interface ITransaction : IDisposable
        {
            string SessionId {get;}
            string Status {get;}
            void CleanOriginals();
            void Commit();
            void Rollback();
        }
        private const string Bin=@"TesterGUI\bin\Release\";
        private const string OldRoot=@"_manual-auth-backup\";
        private static readonly string[] Native={"RheingoldVehicleCommunication.dll","RheingoldProgramming.dll","RheingoldSessionController.dll"};
        private static readonly string[] Added={"Bridge.IstaManualAuth.dll","QRCoder.dll"};
        private static readonly string[] Statuses={"Prepared","Applying","Applied","Reverting","Reverted","RolledBack","RecoveryFailed"};
        private const string Failure="无法确认已有修改及原始备份，未修改安装。";
        private static JavaScriptSerializer Json() {return new JavaScriptSerializer {MaxJsonLength=16*1024*1024,RecursionLimit=80};}
        private static string Hash(byte[] bytes) {if(bytes==null)return null;using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        private static void Require(bool value,string message) {if(!value)throw new InvalidDataException(message);}
        private static bool Digest(string value) {return value!=null && Regex.IsMatch(value,"^[a-f0-9]{64}$",RegexOptions.CultureInvariant);}
        private static bool Session(string value) {return value!=null && Regex.IsMatch(value,"^[a-f0-9]{32}$",RegexOptions.CultureInvariant);}
        private static byte[] Copy(byte[] bytes) {return bytes==null?null:(byte[])bytes.Clone();}
        private static bool Same(byte[] left,byte[] right) {return Hash(left)==Hash(right);}
        private static bool HasAdapterReference(byte[] bytes)
        {
            if(bytes==null)return false;byte[] marker=Encoding.ASCII.GetBytes("Bridge.IstaManualAuth");
            for(int start=0;start<=bytes.Length-marker.Length;start++) {int index=0;while(index<marker.Length && bytes[start+index]==marker[index])index++;if(index==marker.Length)return true;}return false;
        }
        private static string RootName(string root) {string full=Path.GetFullPath(root);return full==Path.GetPathRoot(full)?full:full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);}
        private static string Single(string value) {Require(!String.IsNullOrWhiteSpace(value) && Path.GetFileName(value)==value && value.IndexOfAny(new[]{'\\','/',':','*','?','"','<','>','|'})<0 && !value.Any(Char.IsControl) && value.TrimEnd(' ','.')==value && value!="." && value!=".." && !Regex.IsMatch(value,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),"Invalid predecessor filename");return value;}

        internal sealed class FileImage
        {
            internal string RelativePath;
            internal byte[] Before,After;
            internal string BeforeMetadata,AfterMetadata;
            internal bool BeforeExists {get{return Before!=null;}}
            internal bool AfterExists {get{return After!=null;}}
        }
        private sealed class Guard
        {
            internal string Path,Hash;
        }
        internal sealed class Plan
        {
            internal string Root;
            internal string SessionId;
            internal string Identity;
            internal readonly List<FileImage> Files=new List<FileImage>();
            private readonly List<Guard> guards=new List<Guard>();
            internal bool IsEmpty {get{return Files.All(f=>Same(f.Before,f.After));}}
            internal byte[] Resolve(string relativePath,byte[] current)
            {
                FileImage image=Files.SingleOrDefault(f=>String.Equals(f.RelativePath,relativePath,StringComparison.OrdinalIgnoreCase));
                return image==null?Copy(current):Copy(image.After);
            }
            internal void Verify(IPreviousInstallationStore store,bool originals)
            {
                VerifySources(store);
                var metadata=store as IPreviousInstallationMetadataStore;
                foreach(var file in Files) {Require(Same(store.Read(file.RelativePath),originals?file.After:file.Before),"Predecessor target changed");if(metadata!=null)Require(metadata.MetadataMatches(metadata.ReadMetadata(file.RelativePath),originals?file.AfterMetadata:file.BeforeMetadata),"Predecessor file metadata changed");}
            }
            internal void VerifySources(IPreviousInstallationStore store)
            {
                Require(String.Equals(RootName(store.Root),Root,StringComparison.OrdinalIgnoreCase),"Predecessor root changed");
                foreach(var guard in guards) Require(Hash(store.Read(guard.Path))==guard.Hash,"Predecessor backup or dependency changed");
            }
            internal void AddGuard(string path,byte[] bytes) {Require(bytes!=null,"Missing predecessor backup");guards.Add(new Guard {Path=path,Hash=Hash(bytes)});}
        }
        private sealed class OldFile
        {
            public string name {get;set;} public string action {get;set;} public bool originalExists {get;set;}
            public string originalSha256 {get;set;} public string sha256 {get;set;}
        }
        private sealed class OldRequirement
        {
            public string name {get;set;} public string sha256 {get;set;}
        }
        private sealed class OldState
        {
            public int schemaVersion {get;set;} public string istaRoot {get;set;} public string targetVersion {get;set;}
            public string sessionId {get;set;} public string packageSha256 {get;set;} public string status {get;set;}
            public List<OldFile> files {get;set;} public List<OldRequirement> requirements {get;set;}
        }
        private static string StateSignature(OldState state)
        {
            return Json().Serialize(new {state.schemaVersion,root=RootName(state.istaRoot),state.targetVersion,state.sessionId,state.packageSha256,state.status,files=state.files.Select(f=>new {f.name,f.action,f.originalExists,f.originalSha256,f.sha256}),requirements=state.requirements.Select(r=>new {r.name,r.sha256})});
        }
        internal static Plan Discover(string root) {using(var store=new WindowsStore(root))return Discover(store);}
        internal static Plan Discover(IPreviousInstallationStore store)
        {
            try {
                var plan=new Plan {Root=RootName(store.Root)};
                byte[] stateBytes=store.Read(OldRoot+"state.json");
                if(stateBytes==null) {
                    Require(store.Read(Bin+Added[0])==null && Native.All(name=>!HasAdapterReference(store.Read(Bin+name))),"An old adapter has no verified backup");
                    plan.Identity=Hash(Encoding.UTF8.GetBytes(plan.Root+"|none"));return plan;
                }
                OldState state=Json().Deserialize<OldState>(Encoding.UTF8.GetString(stateBytes));
                Require(state!=null && state.schemaVersion==1 && Session(state.sessionId) && Digest(state.packageSha256) && Statuses.Contains(state.status) && String.Equals(RootName(state.istaRoot),plan.Root,StringComparison.OrdinalIgnoreCase),"Invalid predecessor state");
                Require(state.files!=null && (state.files.Count==4 || state.files.Count==5) && state.requirements!=null && state.requirements.Count<=64,"Invalid predecessor inventory");
                plan.SessionId=state.sessionId;
                string session=OldRoot+state.sessionId+"\\",manifestPath=session+"manifest.json";
                byte[] manifestBytes=store.Read(manifestPath);Require(manifestBytes!=null,"Missing predecessor manifest");
                OldState manifest=Json().Deserialize<OldState>(Encoding.UTF8.GetString(manifestBytes));
                Require(manifest!=null && manifest.files!=null && manifest.requirements!=null && StateSignature(state)==StateSignature(manifest),"Predecessor state/manifest conflict");
                byte[] packageBytes=store.Read(session+@"payload\package.json");Require(Hash(packageBytes)==state.packageSha256,"Predecessor package identity changed");
                OldState package=Json().Deserialize<OldState>(Encoding.UTF8.GetString(packageBytes));
                Require(package!=null && package.schemaVersion==1 && package.files!=null && package.requirements!=null && package.files.Count==state.files.Count && package.requirements.Count==state.requirements.Count && package.targetVersion==state.targetVersion,"Predecessor package conflict");
                plan.AddGuard(session+@"payload\package.json",packageBytes);
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var file in state.files) {
                    Require(file!=null,"Invalid predecessor file");Single(file.name);
                    bool replace=Native.Contains(file.name),add=Added.Contains(file.name);
                    Require((replace || add) && seen.Add(file.name) && file.action==(replace?"replace":"add") && file.originalExists==replace && Digest(file.sha256) && (!replace || (Digest(file.originalSha256) && file.originalSha256!=file.sha256)),"Invalid predecessor file record");
                    OldFile packaged=package.files.SingleOrDefault(f=>f.name==file.name);
                    Require(packaged!=null && packaged.action==file.action && packaged.sha256==file.sha256 && (!replace || packaged.originalSha256==file.originalSha256),"Predecessor package file conflict");
                    byte[] payload=store.Read(session+@"payload\"+file.name);Require(Hash(payload)==file.sha256,"Predecessor payload changed");plan.AddGuard(session+@"payload\"+file.name,payload);
                    byte[] original=null;
                    if(replace) {original=store.Read(session+@"originals\"+file.name);Require(Hash(original)==file.originalSha256,"Predecessor original changed");plan.AddGuard(session+@"originals\"+file.name,original);}
                    byte[] current=store.Read(Bin+file.name);
                    Require(Hash(current)==file.sha256 || Hash(current)==(replace?file.originalSha256:null),"Predecessor target has an external change");
                    if(state.status=="Reverted" || state.status=="RolledBack") Require(Same(current,original),"Restored predecessor state has modified targets");
                    plan.Files.Add(new FileImage {RelativePath=Bin+file.name,Before=current,After=original});
                }
                Require(seen.Contains(Native[0]) && seen.Contains(Native[1]) && Added.All(seen.Contains) && (state.files.Count!=5 || seen.Contains(Native[2])),"Incomplete predecessor inventory");
                foreach(var requirement in state.requirements) {
                    Require(requirement!=null,"Invalid predecessor requirement");Single(requirement.name);
                    Require(seen.Add(requirement.name) && (requirement.name=="ISTAGUI.exe" || requirement.name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) && Digest(requirement.sha256),"Invalid predecessor requirement");
                    OldRequirement packaged=package.requirements.SingleOrDefault(r=>r.name==requirement.name);Require(packaged!=null && packaged.sha256==requirement.sha256,"Predecessor requirement conflict");
                    byte[] current=store.Read(Bin+requirement.name);Require(Hash(current)==requirement.sha256,"Predecessor dependency changed");plan.AddGuard(Bin+requirement.name,current);
                }
                if(state.status!="Reverted" && state.status!="RolledBack") {
                    var cleaned=Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(stateBytes));cleaned["status"]="Reverted";cleaned["updatedUtc"]=DateTime.UtcNow.ToString("o");cleaned["lastError"]=null;
                    byte[] after=Encoding.UTF8.GetBytes(Json().Serialize(cleaned));
                    plan.Files.Add(new FileImage {RelativePath=manifestPath,Before=manifestBytes,After=after});
                    plan.Files.Add(new FileImage {RelativePath=OldRoot+"state.json",Before=stateBytes,After=after});
                }
                var metadata=store as IPreviousInstallationMetadataStore;
                if(metadata!=null)foreach(var image in plan.Files) {image.BeforeMetadata=metadata.ReadMetadata(image.RelativePath);image.AfterMetadata=image.After==null?null:image.BeforeMetadata;if(image.Before!=null)metadata.ValidateMetadata(image.BeforeMetadata);}
                plan.Identity=Hash(Encoding.UTF8.GetBytes(plan.Root+"|"+Hash(stateBytes)+"|"+String.Join("|",plan.Files.Select(f=>f.RelativePath+":"+Hash(f.Before)+":"+f.BeforeMetadata+":"+(f.RelativePath.StartsWith(Bin,StringComparison.Ordinal)?Hash(f.After):"Reverted")))));
                return plan;
            } catch(Exception error) {if(error is InvalidDataException && error.Message==Failure)throw;throw new InvalidDataException(Failure,error);}
        }

        internal sealed class Record
        {
            public string Path {get;set;} public string Before {get;set;} public string After {get;set;}
            public string BeforeMetadata {get;set;} public string AfterMetadata {get;set;}
        }
        internal sealed class Journal
        {
            public int Format {get;set;} public string Root {get;set;} public string Session {get;set;}
            public string Status {get;set;} public string SourceIdentity {get;set;} public string OldSession {get;set;}
            public List<Record> Files {get;set;} public List<int> Attempted {get;set;}
        }
        private static void Validate(Journal journal,string root)
        {
            Require(journal!=null && journal.Format==1 && Session(journal.Session) && Session(journal.OldSession) && Digest(journal.SourceIdentity) && String.Equals(RootName(journal.Root),RootName(root),StringComparison.OrdinalIgnoreCase),"Invalid recovery journal");
            Require(new[]{"Prepared","Cleaning","Clean","Committed","RollingBack","RolledBack"}.Contains(journal.Status) && journal.Files!=null && (journal.Files.Count==6 || journal.Files.Count==7) && journal.Attempted!=null && journal.Attempted.Count<=journal.Files.Count && journal.Attempted.Distinct().Count()==journal.Attempted.Count && journal.Attempted.All(i=>i>=0 && i<journal.Files.Count),"Invalid recovery state");
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var record in journal.Files) {
                Require(record!=null && paths.Add(record.Path) && (record.Before==null || Digest(record.Before)) && (record.After==null || Digest(record.After)),"Invalid recovery file");
                bool payload=Native.Concat(Added).Any(name=>record.Path==Bin+name);
                bool state=record.Path==OldRoot+"state.json" || record.Path==OldRoot+journal.OldSession+@"\manifest.json";
                Require(payload || state,"Recovery target is outside approved files");
                if(state) Require(record.Before!=null && record.After!=null,"Missing predecessor record snapshot");
                if(Native.Any(name=>record.Path==Bin+name))Require(record.Before!=null && record.After!=null,"Missing native file snapshot");
                if(Added.Any(name=>record.Path==Bin+name))Require(record.After==null,"An owned adapter cannot survive original restoration");
            }
            Require(paths.Contains(Bin+Native[0]) && paths.Contains(Bin+Native[1]) && Added.All(name=>paths.Contains(Bin+name)) && paths.Contains(OldRoot+"state.json") && paths.Contains(OldRoot+journal.OldSession+@"\manifest.json") && (journal.Files.Count!=7 || paths.Contains(Bin+Native[2])),"Incomplete recovery snapshot inventory");
        }
        internal static Transaction Begin(string root,Plan plan) {return Begin(new WindowsStore(root),plan,true);}
        internal static Transaction Begin(IPreviousInstallationStore store,Plan plan) {return Begin(store,plan,false);}
        private static Transaction Begin(IPreviousInstallationStore store,Plan plan,bool owns)
        {
            try {
                Require(plan!=null && !plan.IsEmpty,"No predecessor recovery is needed");plan.Verify(store,false);
                string current=store.ReadJournal();
                if(current!=null) {Journal previous=Json().Deserialize<Journal>(current);Validate(previous,store.Root);Require(previous.Status=="Committed" || previous.Status=="RolledBack","A predecessor recovery is incomplete");}
                var journal=new Journal {Format=1,Root=plan.Root,Session=Guid.NewGuid().ToString("N"),OldSession=plan.SessionId,SourceIdentity=plan.Identity,Status="Prepared",Files=new List<Record>(),Attempted=new List<int>()};
                foreach(var image in plan.Files) {
                    var record=new Record {Path=image.RelativePath,Before=Hash(image.Before),After=Hash(image.After),BeforeMetadata=image.BeforeMetadata,AfterMetadata=image.AfterMetadata};
                    foreach(byte[] bytes in new[]{image.Before,image.After}) if(bytes!=null) {string hash=Hash(bytes);store.WriteBlob(journal.Session,hash,bytes);Require(Hash(store.ReadBlob(journal.Session,hash))==hash,"Recovery snapshot write failed");}
                    journal.Files.Add(record);
                }
                Validate(journal,store.Root);plan.Verify(store,false);
                var transaction=new Transaction(store,journal,current,owns,plan);transaction.Save();return transaction;
            } catch {if(owns)store.Dispose();throw;}
        }
        internal static Transaction OpenPending(string root)
        {
            var store=new WindowsStore(root);
            try {return OpenPending(store,true);}catch{store.Dispose();throw;}
        }
        internal static Transaction OpenPending(IPreviousInstallationStore store) {return OpenPending(store,false);}
        private static Transaction OpenPending(IPreviousInstallationStore store,bool owns)
        {
            string text=store.ReadJournal();if(text==null) {if(owns)store.Dispose();return null;}
            Journal journal=Json().Deserialize<Journal>(text);Validate(journal,store.Root);
            if(journal.Status=="Committed" || journal.Status=="RolledBack") {if(owns)store.Dispose();return null;}
            return new Transaction(store,journal,text,owns,null);
        }
        internal static bool IsRollbackComplete(string root,string expectedSession)
        {
            using(var store=new WindowsStore(root))return IsRollbackComplete(store,expectedSession);
        }
        internal static bool IsRollbackComplete(IPreviousInstallationStore store,string expectedSession)
        {
            string text=store.ReadJournal();if(text==null)return false;
            Journal journal=Json().Deserialize<Journal>(text);Validate(journal,store.Root);
            if(journal.Session!=expectedSession || journal.Status!="RolledBack")return false;
            VerifyRollbackState(store,journal);Require(store.ReadJournal()==text,"Recovery journal changed");return true;
        }
        private static void VerifyRollbackState(IPreviousInstallationStore store,Journal journal)
        {
            var metadata=store as IPreviousInstallationMetadataStore;
            foreach(var record in journal.Files) {
                if(record.Before!=null)Require(Hash(store.ReadBlob(journal.Session,record.Before))==record.Before,"Recovery snapshot changed");
                Require(Hash(store.Read(record.Path))==record.Before,"Restored recovery target changed");
                if(metadata!=null) {if(record.Before!=null)metadata.ValidateMetadata(record.BeforeMetadata);Require(metadata.MetadataMatches(metadata.ReadMetadata(record.Path),record.BeforeMetadata),"Restored recovery metadata changed");}
            }
        }
        internal sealed class Transaction : ITransaction
        {
            private readonly IPreviousInstallationStore store;private readonly bool owns;private readonly Plan plan;
            private readonly Journal journal;private string owned;
            public string SessionId {get{return journal.Session;}}
            public string Status {get{return journal.Status;}}
            internal Transaction(IPreviousInstallationStore source,Journal state,string previous,bool ownsStore,Plan sourcePlan) {store=source;journal=state;owned=previous;owns=ownsStore;plan=sourcePlan;}
            internal void Save()
            {
                Require(store.ReadJournal()==owned,"Recovery journal changed");string text=Json().Serialize(journal);
                try {store.WriteJournal(journal.Session,text);owned=text;Require(store.ReadJournal()==owned,"Recovery journal did not persist");}
                catch {if(store.ReadJournal()==text){owned=text;return;}throw;}
            }
            private byte[] Blob(string hash) {if(hash==null)return null;byte[] bytes=store.ReadBlob(journal.Session,hash);Require(Hash(bytes)==hash,"Recovery snapshot changed");return bytes;}
            private void VerifyProgress(ICollection<int> applied)
            {
                if(plan!=null)plan.VerifySources(store);
                var metadata=store as IPreviousInstallationMetadataStore;
                for(int i=0;i<journal.Files.Count;i++) {Record file=journal.Files[i];bool after=applied.Contains(i);Require(Hash(store.Read(file.Path))==(after?file.After:file.Before),"Recovery target changed");if(metadata!=null)Require(metadata.MetadataMatches(metadata.ReadMetadata(file.Path),after?file.AfterMetadata:file.BeforeMetadata),"Recovery metadata changed");}
            }
            private void Write(int index,bool after)
            {
                Record record=journal.Files[index];byte[] bytes=Blob(after?record.After:record.Before);
                if(!after) {string current=Hash(store.Read(record.Path));Require(current==record.Before || current==record.After,"Recovery rollback target changed before its write");}
                if(bytes==null)store.Delete(record.Path);else store.Replace(record.Path,bytes);
                RestoreMetadata(record,after);
                Require(Hash(store.Read(record.Path))==(after?record.After:record.Before),"Recovery target readback failed");
            }
            private void RestoreMetadata(Record record,bool after)
            {
                var metadata=store as IPreviousInstallationMetadataStore;string digest=after?record.After:record.Before;
                if(metadata!=null && digest!=null) {string value=after?record.AfterMetadata:record.BeforeMetadata;metadata.ValidateMetadata(value);metadata.RestoreMetadata(record.Path,value,digest);Require(metadata.MetadataMatches(metadata.ReadMetadata(record.Path),value),"Recovery metadata readback failed");}
            }
            public void CleanOriginals()
            {
                Require(journal.Status=="Prepared" && journal.Attempted.Count==0 && plan!=null,"Recovery cannot restart without its original plan");
                plan.Verify(store,false);var attempted=new List<int>();var applied=new List<int>();
                try {
                    journal.Status="Cleaning";Save();
                    for(int i=0;i<journal.Files.Count;i++) {
                        VerifyProgress(applied);if(journal.Files[i].Before==journal.Files[i].After)continue;
                        journal.Attempted.Add(i);Save();VerifyProgress(applied);attempted.Add(i);Write(i,true);applied.Add(i);
                    }
                    VerifyProgress(applied);journal.Status="Clean";Save();
                } catch(Exception cause) {
                    try {journal.Attempted=attempted;Save();Rollback();}catch(Exception recovery) {throw new IOException("已有修改恢复未完成，完整备份已保留。请停止使用 ISTA 并联系支持。",new AggregateException(cause,recovery));}
                    throw;
                }
            }
            public void Commit()
            {
                Require(journal.Status=="Clean","Predecessor restoration is not complete");
                foreach(var record in journal.Files){Require(Hash(store.Read(record.Path))==record.After,"Clean predecessor files changed before completion");var metadata=store as IPreviousInstallationMetadataStore;if(metadata!=null)Require(metadata.MetadataMatches(metadata.ReadMetadata(record.Path),record.AfterMetadata),"Clean predecessor metadata changed before completion");}
                journal.Status="Committed";try{Save();}catch{journal.Status="Clean";throw;}
            }
            public void Rollback()
            {
                Require(journal.Status!="Committed","Completed predecessor recovery cannot be undone by the new settings restore");
                foreach(int index in journal.Attempted) {Record file=journal.Files[index];string current=Hash(store.Read(file.Path));Require(current==file.Before || current==file.After,"Recovery rollback encountered an external change");Blob(file.Before);var metadata=store as IPreviousInstallationMetadataStore;if(metadata!=null && file.Before!=null)metadata.ValidateMetadata(file.BeforeMetadata);}
                journal.Status="RollingBack";Save();
                foreach(int index in journal.Attempted.AsEnumerable().Reverse()) {Record record=journal.Files[index];if(Hash(store.Read(record.Path))!=record.Before)Write(index,false);else RestoreMetadata(record,false);}
                VerifyRollbackState(store,journal);
                journal.Status="RolledBack";Save();
            }
            public void Dispose() {if(owns)store.Dispose();}
        }

        private sealed class WindowsStore : IPreviousInstallationStore,IPreviousInstallationMetadataStore
        {
            [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
            [DllImport("kernel32.dll",SetLastError=true)]private static extern bool SetFileTime(SafeFileHandle file,ref long creation,IntPtr access,ref long write);
            [DllImport("advapi32.dll",SetLastError=true)]private static extern bool SetKernelObjectSecurity(SafeFileHandle file,uint information,byte[] descriptor);
            private readonly PathGuard guard=new PathGuard();private readonly string root,backup,index;
            public string Root {get{return root;}}
            internal WindowsStore(string path)
            {
                root=RootName(path);Require(!root.StartsWith(@"\\",StringComparison.Ordinal) && new DriveInfo(Path.GetPathRoot(root)).DriveType!=DriveType.Network,"Use a local installation");guard.Pin(root);
                string id=Hash(Encoding.UTF8.GetBytes(root.ToUpperInvariant()+"|"+WindowsIdentity.GetCurrent().User.Value));
                backup=Path.Combine(root,Bin,".Bridge-SfaUpgrade-"+id.Substring(0,24));index=Path.Combine(backup,"state.json");
            }
            private string Full(string relative)
            {
                Require(!String.IsNullOrWhiteSpace(relative) && !Path.IsPathRooted(relative) && relative.IndexOf(':')<0 && relative.Split('\\','/').All(p=>p.Length>0 && p!="." && p!=".."),"Invalid recovery path");
                string full=Path.GetFullPath(Path.Combine(root,relative));Require(full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Recovery path escaped installation");return full;
            }
            private byte[] Bytes(string path) {if(!File.Exists(path))return null;using(var input=guard.Read(path))using(var output=new MemoryStream()) {Require(input.Length<=128*1024*1024,"Recovery file is too large");input.CopyTo(output);return output.ToArray();}}
            public byte[] Read(string relativePath) {return Bytes(Full(relativePath));}
            private void Atomic(string path,byte[] bytes)
            {
                string temp=Path.Combine(Path.GetDirectoryName(path),".sfa-recovery-"+Guid.NewGuid().ToString("N")+".tmp");
                try {using(var output=guard.WriteNew(temp)){output.Write(bytes,0,bytes.Length);output.Flush(true);}Writable(path);guard.Replace(temp,path);}
                finally {if(File.Exists(temp))guard.Delete(temp);}
            }
            public void Replace(string relativePath,byte[] bytes) {Atomic(Full(relativePath),bytes);}
            private void Writable(string path) {if(File.Exists(path))using(var input=guard.Read(path)){var attributes=File.GetAttributes(path);if((attributes&FileAttributes.ReadOnly)!=0)File.SetAttributes(path,attributes&~FileAttributes.ReadOnly);}}
            public void Delete(string relativePath) {string path=Full(relativePath);if(File.Exists(path)){Writable(path);guard.Delete(path);}}
            private sealed class Metadata
            {
                public string Dacl {get;set;} public int Attributes {get;set;} public long Creation {get;set;} public long LastWrite {get;set;}
            }
            public string ReadMetadata(string relativePath)
            {
                string path=Full(relativePath);if(!File.Exists(path))return null;
                using(var input=guard.Read(path)) {
                    var value=new Metadata {Dacl=File.GetAccessControl(path,AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access),Attributes=(int)File.GetAttributes(path),Creation=File.GetCreationTimeUtc(path).Ticks,LastWrite=File.GetLastWriteTimeUtc(path).Ticks};
                    return Json().Serialize(value);
                }
            }
            private static Metadata ParseMetadata(string value)
            {
                Require(value!=null,"Missing original file metadata");var data=Json().Deserialize<Metadata>(value);
                int allowed=(int)(FileAttributes.ReadOnly|FileAttributes.Hidden|FileAttributes.System|FileAttributes.Archive|FileAttributes.Normal|FileAttributes.Temporary|FileAttributes.NotContentIndexed);
                Require(data!=null && data.Dacl!=null && (data.Attributes&~allowed)==0 && data.Creation>=new DateTime(1601,1,1,0,0,0,DateTimeKind.Utc).Ticks && data.Creation<=DateTime.MaxValue.Ticks && data.LastWrite>=new DateTime(1601,1,1,0,0,0,DateTimeKind.Utc).Ticks && data.LastWrite<=DateTime.MaxValue.Ticks,"Unsupported original file metadata");
                var security=new FileSecurity();security.SetSecurityDescriptorSddlForm(data.Dacl,AccessControlSections.Access);return data;
            }
            public void ValidateMetadata(string metadata) {ParseMetadata(metadata);}
            private static string PermissionDescriptor(string dacl)
            {
                var descriptor=new RawSecurityDescriptor(dacl);
                // Windows recalculates inheritance bookkeeping when a deleted file is recreated.
                descriptor.SetFlags(descriptor.ControlFlags&~(ControlFlags.DiscretionaryAclAutoInherited|ControlFlags.DiscretionaryAclAutoInheritRequired));
                return descriptor.GetSddlForm(AccessControlSections.Access);
            }
            public bool MetadataMatches(string left,string right)
            {
                if(left==null || right==null)return left==right;
                Metadata a=ParseMetadata(left),b=ParseMetadata(right);
                return a.Attributes==b.Attributes && a.Creation==b.Creation && a.LastWrite==b.LastWrite && PermissionDescriptor(a.Dacl)==PermissionDescriptor(b.Dacl);
            }
            public void RestoreMetadata(string relativePath,string metadata,string expectedHash)
            {
                var data=ParseMetadata(metadata);string path=Full(relativePath);
                using(var input=guard.Read(path))using(var sha=SHA256.Create()) {
                    Require(BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant()==expectedHash,"File changed before metadata restore");
                    using(var metadataFile=CreateFile(path,0x40100,7,IntPtr.Zero,3,0x200000,IntPtr.Zero)) {
                        if(metadataFile.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                        long creation=new DateTime(data.Creation,DateTimeKind.Utc).ToFileTimeUtc(),write=new DateTime(data.LastWrite,DateTimeKind.Utc).ToFileTimeUtc();
                        if(!SetFileTime(metadataFile,ref creation,IntPtr.Zero,ref write))throw new Win32Exception(Marshal.GetLastWin32Error());
                        File.SetAttributes(path,(FileAttributes)data.Attributes);
                        var security=new RawSecurityDescriptor(data.Dacl);byte[] raw=new byte[security.BinaryLength];security.GetBinaryForm(raw,0);
                        uint information=4u|((security.ControlFlags&ControlFlags.DiscretionaryAclProtected)!=0?0x80000000u:0u);
                        if(!SetKernelObjectSecurity(metadataFile,information,raw))throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                }
            }
            private string SessionRoot(string session,bool create)
            {
                Require(Session(session),"Invalid recovery session");
                if(!Directory.Exists(backup)) {Require(create,"Missing recovery snapshot");guard.CreatePrivateTree(backup);}else guard.VerifyPrivateTree(backup);
                string path=Path.Combine(backup,session);if(!Directory.Exists(path)) {Require(create,"Missing recovery session");guard.CreateDirectory(path);}else guard.Pin(path);return path;
            }
            public string ReadJournal() {if(!Directory.Exists(backup))return null;guard.VerifyPrivateTree(backup);return File.Exists(index)?guard.ReadText(index):null;}
            public void WriteJournal(string session,string text) {string path=SessionRoot(session,true);Atomic(Path.Combine(path,"manifest.json"),Encoding.UTF8.GetBytes(text));Atomic(index,Encoding.UTF8.GetBytes(text));}
            public byte[] ReadBlob(string session,string digest) {Require(Digest(digest),"Invalid recovery blob");return Bytes(Path.Combine(SessionRoot(session,false),digest+".bin"));}
            public void WriteBlob(string session,string digest,byte[] bytes) {Require(Digest(digest) && Hash(bytes)==digest,"Invalid recovery snapshot");string path=Path.Combine(SessionRoot(session,true),digest+".bin");if(File.Exists(path)){Require(Hash(Bytes(path))==digest,"Recovery snapshot conflict");return;}using(var output=guard.WriteNew(path)){output.Write(bytes,0,bytes.Length);output.Flush(true);}}
            public void Dispose() {guard.Dispose();}
        }
    }
}
