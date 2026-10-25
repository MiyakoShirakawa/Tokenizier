using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Security.Principal;
using System.Web.Script.Serialization;
using System.Xml;
using Microsoft.Win32;

namespace Bridge.SfaPatch
{
    internal sealed class SfaRegistryValue
    {
        public bool Exists {get;set;}
        public int Kind {get;set;}
        public string Data {get;set;}
    }
    internal interface ISfaSettingsStore
    {
        NativeSettingsRules ReadRules();
        void VerifyRules(NativeSettingsRules rules);
        byte[] ReadConfig();
        void WriteConfig(byte[] bytes);
        string ReadJournal();
        void WriteJournal(string json);
        void DeleteJournal();
        SfaRegistryValue ReadRegistry(int location,string key);
        void WriteRegistry(int location,string key,SfaRegistryValue value);
    }
    internal static class SfaSettings
    {
        internal static readonly string[] Keys={"BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion","BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation"};
        internal const string Ignore="BMW.Rheingold.IGNORE.REGKEYS";
        internal sealed class Change
        {
            public int Location {get;set;} public string Key {get;set;}
            public SfaRegistryValue Before {get;set;} public SfaRegistryValue After {get;set;}
        }
        internal sealed class Journal
        {
            public int Format {get;set;}
            public string RulesIdentity {get;set;}
            public bool ConfigAttempted {get;set;}
            public List<int> RegistryAttempted {get;set;}
            public string Before {get;set;} public string After {get;set;}
            public List<Change> Changes {get;set;}
        }
        private sealed class Observation
        {
            internal int Location;
            internal string Key;
            internal SfaRegistryValue Value;
        }
        private sealed class Snapshot
        {
            internal bool Ignore;
            internal readonly List<Observation> Reads=new List<Observation>();
        }
        private static string Hash(byte[] bytes) {using(var sha=System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        private static JavaScriptSerializer Json() {return new JavaScriptSerializer {MaxJsonLength=32*1024*1024};}
        private static bool Equal(SfaRegistryValue a,SfaRegistryValue b) {return a.Exists==b.Exists && (!a.Exists || (a.Kind==b.Kind && a.Data==b.Data));}
        private static bool True(string value) {return String.Equals(value,"true",StringComparison.OrdinalIgnoreCase);}
        private static string StringValue(SfaRegistryValue v)
        {
            if(!v.Exists) return null;
            string value=null;
            if(v.Kind==1) value=v.Data;
            else if(v.Kind==2) value=Environment.ExpandEnvironmentVariables(v.Data);
            else if(v.Kind==7) value=String.Concat(MultiString(v.Data));
            return String.IsNullOrEmpty(value)?null:value;
        }
        private static string[] MultiString(string json)
        {
            string[] values=Json().Deserialize<string[]>(json);
            if(values==null || Array.Exists(values,delegate(string value){return value==null;})) throw new InvalidDataException("认证设置的多字符串值无效。");
            return values;
        }
        private static XmlDocument Parse(byte[] bytes)
        {
            XmlDocument doc=new XmlDocument {PreserveWhitespace=true,XmlResolver=null};
            using(var input=new MemoryStream(bytes)) using(var reader=XmlReader.Create(input,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null})) doc.Load(reader);
            if(doc.DocumentElement==null || doc.DocumentElement.Name!="configuration") throw new InvalidDataException("ISTA 配置文件格式不正确。");
            if(doc.SelectNodes("/configuration/appSettings").Count>1) throw new InvalidDataException("ISTA 配置包含重复的 appSettings。");
            var settings=doc.SelectSingleNode("/configuration/appSettings") as XmlElement;
            if(settings!=null && (settings.HasAttribute("configProtectionProvider") || settings.SelectNodes("*[local-name()='EncryptedData']").Count!=0)) throw new InvalidDataException("此安装使用加密配置，无法修改认证设置。");
            if(settings!=null && (settings.HasAttribute("file") || settings.HasAttribute("configSource"))) throw new InvalidDataException("此安装使用独立配置文件，请先由软件提供方确认配置位置。");
            return doc;
        }
        private static string ConfigValue(XmlDocument doc,string key)
        {
            string value=null;
            foreach(XmlNode node in doc.SelectNodes("/configuration/appSettings/*")) {
                var e=node as XmlElement;if(e==null) continue;
                if(e.Name=="clear") value=null;
                if(!String.Equals(e.GetAttribute("key"),key,StringComparison.OrdinalIgnoreCase)) continue;
                if(e.Name=="remove") value=null;
                if(e.Name=="add") {if(value!=null) throw new InvalidDataException("ISTA 配置包含重复设置："+key);value=e.GetAttribute("value");}
            }
            return value;
        }
        private static string Effective(ISfaSettingsStore store,XmlDocument doc,string key,bool ignore,int[] locations,Snapshot snapshot)
        {
            if(!ignore) foreach(int location in locations) {
                var value=store.ReadRegistry(location,key);
                if(snapshot!=null) snapshot.Reads.Add(new Observation {Location=location,Key=key,Value=value});
                string text=StringValue(value);if(text!=null) return text;
            }
            string configured=ConfigValue(doc,key);
            return String.IsNullOrEmpty(configured)?null:configured;
        }
        private static Snapshot Capture(ISfaSettingsStore store,XmlDocument doc,int[] locations,out bool enabled)
        {
            var snapshot=new Snapshot();
            snapshot.Ignore=True(Effective(store,doc,Ignore,false,locations,snapshot));
            enabled=true;foreach(string key in Keys) enabled&=True(Effective(store,doc,key,snapshot.Ignore,locations,snapshot));
            return snapshot;
        }
        private static void VerifyObserved(ISfaSettingsStore store,Snapshot snapshot,List<Change> applied)
        {
            foreach(var observed in snapshot.Reads) {
                SfaRegistryValue expected=observed.Value;
                if(applied!=null) foreach(var change in applied) if(change.Location==observed.Location && change.Key==observed.Key) expected=change.After;
                if(!Equal(store.ReadRegistry(observed.Location,observed.Key),expected)) throw new IOException("认证设置已被其他程序修改，请重新检测。");
            }
        }
        private static void Restore(ISfaSettingsStore store,string saved,byte[] currentConfig)
        {
            Journal journal=Json().Deserialize<Journal>(saved);
            if(journal==null || (journal.Format!=0 && journal.Format!=2 && journal.Format!=3) || journal.Before==null || journal.After==null || journal.Changes==null) throw new InvalidDataException("设置备份不完整。");
            byte[] original=Convert.FromBase64String(journal.Before);Convert.FromBase64String(journal.After);
            bool restoreConfig=journal.Format==0 || journal.ConfigAttempted;
            var changes=journal.Changes;
            if(journal.Format>=2) {
                if(journal.RegistryAttempted==null || journal.RegistryAttempted.Count>changes.Count || new HashSet<int>(journal.RegistryAttempted).Count!=journal.RegistryAttempted.Count || journal.RegistryAttempted.Exists(delegate(int index){return index<0 || index>=changes.Count;}) || (!restoreConfig && journal.RegistryAttempted.Count!=0)) throw new InvalidDataException("设置备份格式不正确。");
            }
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(Change change in journal.Changes) {
                if(change==null || change.Location<0 || change.Location>2 || Array.IndexOf(Keys,change.Key)<0 || change.Before==null || change.After==null ||
                    !change.Before.Exists || (change.Before.Kind!=1 && change.Before.Kind!=2 && change.Before.Kind!=7) || change.Before.Data==null ||
                    !change.After.Exists || change.After.Kind!=1 || change.After.Data!="true" || !seen.Add(change.Location+":"+change.Key)) throw new InvalidDataException("设置备份格式不正确。");
                if(change.Before.Kind==7) MultiString(change.Before.Data);
            }
            var attempted=new List<Change>();
            for(int i=0;i<changes.Count;i++) if(journal.Format==0 || journal.RegistryAttempted.Contains(i)) attempted.Add(changes[i]);
            foreach(Change change in attempted) {
                var current=store.ReadRegistry(change.Location,change.Key);
                if(!Equal(current,change.Before) && !Equal(current,change.After)) throw new IOException("认证设置已被其他程序修改，已停止恢复。");
            }
            string now=Convert.ToBase64String(currentConfig);
            if(now!=journal.Before && (!restoreConfig || now!=journal.After)) throw new IOException("ISTA 配置在启用后发生变化，已停止恢复，请保留备份并联系支持。");
            foreach(Change change in attempted) {
                var current=store.ReadRegistry(change.Location,change.Key);
                if(!Equal(current,change.Before) && !Equal(current,change.After)) throw new IOException("认证设置已被其他程序修改，已停止恢复。");
                if(!Equal(current,change.Before)) store.WriteRegistry(change.Location,change.Key,change.Before);
            }
            now=Convert.ToBase64String(store.ReadConfig());
            if(now!=journal.Before && (!restoreConfig || now!=journal.After)) throw new IOException("ISTA 配置已被其他程序修改，已停止恢复。");
            if(restoreConfig && now!=journal.Before) store.WriteConfig(original);
            if(Convert.ToBase64String(store.ReadConfig())!=journal.Before) throw new IOException("配置尚未恢复，备份已保留。");
            foreach(Change change in attempted) if(!Equal(store.ReadRegistry(change.Location,change.Key),change.Before)) throw new IOException("认证设置尚未恢复，备份已保留。");
            if(store.ReadJournal()!=saved) throw new IOException("设置备份已变化，已停止操作。");
            store.DeleteJournal();
            if(store.ReadJournal()!=null) throw new IOException("设置已恢复，备份清理未完成。");
        }
        private static void SaveJournal(ISfaSettingsStore store,Journal journal,ref string owned)
        {
            if(store.ReadJournal()!=owned) throw new IOException("设置备份已变化，已停止操作。");
            string text=Json().Serialize(journal);store.WriteJournal(text);owned=text;
            if(store.ReadJournal()!=text) throw new IOException("设置备份未完成，已停止操作。");
        }
        private static byte[] Enabled(XmlDocument doc)
        {
            var settings=doc.SelectSingleNode("/configuration/appSettings") as XmlElement;
            if(settings==null) {settings=doc.CreateElement("appSettings");doc.DocumentElement.AppendChild(settings);}
            foreach(string key in Keys) {
                var remove=new List<XmlNode>();
                foreach(XmlNode n in settings.ChildNodes) {var e=n as XmlElement;if(e!=null && String.Equals(e.GetAttribute("key"),key,StringComparison.OrdinalIgnoreCase)) remove.Add(n);}
                foreach(XmlNode n in remove) settings.RemoveChild(n);
                var item=doc.CreateElement("add");item.SetAttribute("key",key);item.SetAttribute("value","true");settings.AppendChild(item);
            }
            using(var output=new MemoryStream()) {using(var writer=XmlWriter.Create(output,new XmlWriterSettings {Encoding=new UTF8Encoding(false),Indent=false,CloseOutput=false})) doc.Save(writer);return output.ToArray();}
        }
        internal static OperationResult Run(ISfaSettingsStore store,string action)
        {
            if(action!="Inspect" && action!="Apply" && action!="Revert") throw new ArgumentException("Unsupported action.");
            string saved=store.ReadJournal();byte[] before=store.ReadConfig();
            if(action=="Revert") {
                if(saved==null) throw new InvalidDataException("没有可恢复的设置备份。");
                Restore(store,saved,before);
                return new OperationResult {ok=true,status="restored",canInstall=true,message="设置已恢复。请重新启动 ISTA 并建立新的车辆作业。"};
            }
            if(saved!=null && action=="Inspect") return new OperationResult {ok=true,status="backed-up",canRestore=true,message="已有设置备份，可恢复。"};
            if(saved!=null) throw new InvalidDataException("已有设置备份，请先恢复后再启用。");
            XmlDocument doc=Parse(before);
            NativeSettingsRules rules=store.ReadRules();int[] locations=rules.RegistryLocations;
            bool enabled;Snapshot snapshot=Capture(store,doc,locations,out enabled);
            store.VerifyRules(rules);VerifyObserved(store,snapshot,null);
            if(action=="Inspect") return new OperationResult {ok=true,status=enabled?"enabled":"disabled",canInstall=!enabled,message=enabled?"人工导入选项已启用。":"人工导入选项尚未启用。"};
            Journal journal=new Journal {Format=3,RulesIdentity=rules.Identity,Before=Convert.ToBase64String(before),After=Convert.ToBase64String(Enabled(doc)),Changes=new List<Change>(),RegistryAttempted=new List<int>()};
            foreach(var observed in snapshot.Reads) if(Array.IndexOf(Keys,observed.Key)>=0) {
                string value=StringValue(observed.Value);
                if(value!=null && !True(value)) journal.Changes.Add(new Change {Location=observed.Location,Key=observed.Key,Before=observed.Value,After=new SfaRegistryValue {Exists=true,Kind=1,Data="true"}});
            }
            store.VerifyRules(rules);VerifyObserved(store,snapshot,null);
            if(Convert.ToBase64String(store.ReadConfig())!=journal.Before) throw new IOException("ISTA 配置已被其他程序修改。");
            // The complete undo record precedes the first mutation, allowing recovery after process loss.
            string backup=null;SaveJournal(store,journal,ref backup);
            bool configAttempted=false;var registryAttempted=new List<int>();
            try {
                store.VerifyRules(rules);VerifyObserved(store,snapshot,null);
                if(store.ReadJournal()!=backup) throw new IOException("设置备份未完成，已停止操作。");
                if(Convert.ToBase64String(store.ReadConfig())!=journal.Before) throw new IOException("ISTA 配置已被其他程序修改。");
                journal.ConfigAttempted=true;SaveJournal(store,journal,ref backup);
                store.VerifyRules(rules);VerifyObserved(store,snapshot,null);
                if(Convert.ToBase64String(store.ReadConfig())!=journal.Before) throw new IOException("ISTA 配置已被其他程序修改。");
                configAttempted=true;store.WriteConfig(Convert.FromBase64String(journal.After));
                var applied=new List<Change>();
                for(int i=0;i<journal.Changes.Count;i++) {
                    Change c=journal.Changes[i];
                    store.VerifyRules(rules);VerifyObserved(store,snapshot,applied);
                    if(!Equal(store.ReadRegistry(c.Location,c.Key),c.Before)) throw new IOException("认证设置已被其他程序修改。");
                    journal.RegistryAttempted.Add(i);SaveJournal(store,journal,ref backup);
                    store.VerifyRules(rules);VerifyObserved(store,snapshot,applied);
                    registryAttempted.Add(i);
                    store.WriteRegistry(c.Location,c.Key,c.After);applied.Add(c);
                }
                store.VerifyRules(rules);VerifyObserved(store,snapshot,applied);
                byte[] after=store.ReadConfig();if(Convert.ToBase64String(after)!=journal.After) throw new IOException("ISTA 配置已被其他程序修改。");
                bool effective;Snapshot final=Capture(store,Parse(after),locations,out effective);
                VerifyObserved(store,final,null);store.VerifyRules(rules);
                if(Convert.ToBase64String(store.ReadConfig())!=journal.After || store.ReadJournal()!=backup) throw new IOException("启用结果已变化，请重新检测。");
                if(!effective) throw new IOException("设置未生效。");
            } catch {
                try {
                    journal.ConfigAttempted=configAttempted;journal.RegistryAttempted=registryAttempted;
                    SaveJournal(store,journal,ref backup);
                    if(!configAttempted && registryAttempted.Count==0) store.DeleteJournal();
                    else Restore(store,backup,store.ReadConfig());
                } catch {throw new IOException("启用未完成，无法自动恢复。请保留现有文件并联系支持。");}
                throw;
            }
            return new OperationResult {ok=true,status="enabled",canRestore=true,message="人工导入选项已启用。请重新启动 ISTA 并建立新的车辆作业。"};
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr OpenProcess(uint access,bool inherit,uint process);
        [System.Runtime.InteropServices.DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        internal static bool SameUser(string desktopSid,string currentSid) {return !String.IsNullOrEmpty(desktopSid) && String.Equals(desktopSid,currentSid,StringComparison.Ordinal);}
        private static void RequireDesktopUser()
        {
            IntPtr shell=GetShellWindow();uint pid;
            if(shell==IntPtr.Zero || GetWindowThreadProcessId(shell,out pid)==0) throw new InvalidDataException("无法确认当前桌面用户，请在登录桌面后运行。");
            IntPtr process=OpenProcess(0x1000,false,pid),token=IntPtr.Zero;
            try {
                if(process==IntPtr.Zero || !OpenProcessToken(process,8,out token)) throw new InvalidDataException("无法确认当前桌面用户，请使用当前登录账户运行。");
                using(var desktop=new WindowsIdentity(token)) using(var current=WindowsIdentity.GetCurrent())
                    if(!SameUser(desktop.User.Value,current.User.Value)) throw new InvalidDataException("请使用当前登录账户的管理员权限运行，不能使用其他账户修改认证设置。");
            } finally {if(token!=IntPtr.Zero) CloseHandle(token);if(process!=IntPtr.Zero) CloseHandle(process);}
        }
        internal static bool BlocksModification(string processName,IEnumerable<string> modules)
        {
            if(String.Equals(processName,"ISTAGUI",StringComparison.OrdinalIgnoreCase) || String.Equals(processName,"IstaOperation",StringComparison.OrdinalIgnoreCase) || String.Equals(processName,"ISTAResizeHost",StringComparison.OrdinalIgnoreCase))return true;
            if(!String.Equals(processName,"IstaServicesHost",StringComparison.OrdinalIgnoreCase))return false;
            if(modules==null)return true;
            bool any=false;
            foreach(string module in modules) {
                any=true;
                foreach(string target in new[]{"RheingoldVehicleCommunication.dll","RheingoldProgramming.dll","RheingoldSessionController.dll","Bridge.IstaManualAuth.dll","QRCoder.dll"})
                    if(String.Equals(module,target,StringComparison.OrdinalIgnoreCase))return true;
            }
            return !any;
        }
        private static void RequireInstallationIdle()
        {
            foreach(string name in new[]{"ISTAGUI","IstaOperation","ISTAResizeHost","IstaServicesHost"})
                foreach(var process in Process.GetProcessesByName(name))using(process) {
                    var modules=new List<string>();
                    if(name=="IstaServicesHost")try {foreach(ProcessModule module in process.Modules)modules.Add(module.ModuleName);}catch {modules=null;}
                    if(BlocksModification(name,modules))throw new InvalidDataException("请先关闭 ISTA，再修改或恢复设置。");
                }
        }
        internal static OperationResult Execute(string root,string action)
        {
            try {
                using(var gate=new Mutex(false,@"Global\BridgeMobility.SfaNativeSettings")) {
                    bool held;try {held=gate.WaitOne(0);} catch(AbandonedMutexException) {held=true;}
                    if(!held) return OperationResult.Failure("另一项设置操作正在进行，请稍后重试。");
                    try {
                        if(action!="Inspect") RequireDesktopUser();
                        if(action!="Inspect") RequireInstallationIdle();
                        return InstallationUpdate.Execute(root,action);
                    } finally {gate.ReleaseMutex();}
                }
            } catch(Exception e) {
                var result=OperationResult.Failure(e.Message);
                try {using(var recovery=new WindowsStore(root)) result.canRestore=recovery.ReadJournal()!=null;} catch { }
                try {result.canRestore|=InstallationUpdate.HasPending(root);} catch { }
                return result;
            }
        }
        internal sealed class WindowsStore : ISfaSettingsStore,IDisposable
        {
            private readonly PathGuard guard=new PathGuard();
            private readonly string config,folder,journal;
            private readonly List<FileStream> ruleFiles=new List<FileStream>();
            private NativeSettingsRules rules;
            private static readonly string[] Paths={@"SOFTWARE\WOW6432Node\BMWGroup\ISPI\Rheingold",@"SOFTWARE\BMWGroup\ISPI\Rheingold",@"SOFTWARE\BMWGroup\ISPI\Rheingold"};
            internal WindowsStore(string root)
            {
                string full=Path.GetFullPath(root);
                if(full.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(full)).DriveType==DriveType.Network) throw new InvalidDataException("请使用本地 ISTA 目录。");
                config=Path.Combine(full,@"TesterGUI\bin\Release\ISTAGUI.exe.config");guard.Pin(Path.GetDirectoryName(config));
                string id=Hash(Encoding.UTF8.GetBytes(full.TrimEnd('\\').ToUpperInvariant()+"|"+WindowsIdentity.GetCurrent().User.Value));
                folder=Path.Combine(Path.GetDirectoryName(config),".Bridge-SfaSettings-"+id);
                journal=Path.Combine(folder,"settings.json");
            }
            public byte[] ReadInput(string name)
            {
                if(Array.IndexOf(new[]{"ISTAGUI.exe","RheingoldCoreFramework.dll","RheingoldProgramming.dll"},name)<0)throw new ArgumentException("Invalid native input.");
                string path=Path.Combine(Path.GetDirectoryName(config),name);if(!File.Exists(path))return null;
                using(var input=guard.Read(path))using(var output=new MemoryStream()) {if(input.Length>128*1024*1024)throw new InvalidDataException("无法确认此安装的认证设置读取规则，未修改设置。");input.CopyTo(output);return output.ToArray();}
            }
            private byte[][] RuleBytes()
            {
                if(ruleFiles.Count==0) try {
                    foreach(string name in new[]{"ISTAGUI.exe","RheingoldCoreFramework.dll","RheingoldProgramming.dll"}) ruleFiles.Add(guard.Read(Path.Combine(Path.GetDirectoryName(config),name)));
                } catch {foreach(var file in ruleFiles) file.Dispose();ruleFiles.Clear();throw;}
                var bytes=new byte[ruleFiles.Count][];
                for(int i=0;i<ruleFiles.Count;i++) using(var output=new MemoryStream()) {
                    var input=ruleFiles[i];if(input.Length>128*1024*1024) throw new InvalidDataException("无法确认此安装的认证设置读取规则，未修改设置。");
                    input.Position=0;input.CopyTo(output);bytes[i]=output.ToArray();
                }
                return bytes;
            }
            public NativeSettingsRules ReadRules() {if(rules==null) rules=DiscoverRules(RuleBytes());return rules;}
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            private static NativeSettingsRules DiscoverRules(byte[][] bytes) {return NativeSettingsRules.Discover(bytes[0],bytes[1],bytes[2]);}
            public void VerifyRules(NativeSettingsRules expected)
            {
                // Retained input handles deny write/delete sharing for the entire operation.
                if(!Object.ReferenceEquals(expected,rules) || ruleFiles.Count!=3 || ruleFiles.Exists(delegate(FileStream file){return !file.CanRead;})) throw new IOException("ISTA 文件已变化，请重新检测。");
            }
            public byte[] ReadConfig() {using(var input=guard.Read(config)) using(var output=new MemoryStream()) {input.CopyTo(output);return output.ToArray();}}
            private void Atomic(string destination,byte[] bytes)
            {
                string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
                try {using(var file=guard.WriteNew(temp)) {file.Write(bytes,0,bytes.Length);file.Flush(true);} guard.Replace(temp,destination);}
                finally {if(File.Exists(temp)) guard.Delete(temp);}
            }
            public void WriteConfig(byte[] bytes) {Atomic(config,bytes);}
            public string ReadJournal() {if(!Directory.Exists(folder)) return null;guard.VerifyPrivateTree(folder);return File.Exists(journal)?guard.ReadText(journal):null;}
            public void WriteJournal(string json) {if(!Directory.Exists(folder)) guard.CreatePrivateTree(folder);else guard.VerifyPrivateTree(folder);Atomic(journal,Encoding.UTF8.GetBytes(json));}
            public void DeleteJournal() {guard.Delete(journal);}
            public SfaRegistryValue ReadRegistry(int location,string key)
            {
                using(var hive=RegistryKey.OpenBaseKey(location==2?RegistryHive.CurrentUser:RegistryHive.LocalMachine,RegistryView.Registry64))
                using(var branch=hive.OpenSubKey(Paths[location],false)) {
                    if(branch==null || !Array.Exists(branch.GetValueNames(),delegate(string name) {return String.Equals(name,key,StringComparison.OrdinalIgnoreCase);})) return new SfaRegistryValue();
                    var kind=branch.GetValueKind(key);object value=branch.GetValue(key,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return new SfaRegistryValue {Exists=true,Kind=(int)kind,Data=value as string ?? Json().Serialize(value)};
                }
            }
            public void WriteRegistry(int location,string key,SfaRegistryValue value)
            {
                using(var hive=RegistryKey.OpenBaseKey(location==2?RegistryHive.CurrentUser:RegistryHive.LocalMachine,RegistryView.Registry64))
                using(var branch=hive.OpenSubKey(Paths[location],true)) {
                    if(branch==null) throw new IOException("认证设置位置已变化，请重新检测。");
                    if(!value.Exists) branch.DeleteValue(key,false);
                    else if(value.Kind==1 || value.Kind==2) branch.SetValue(key,value.Data,(RegistryValueKind)value.Kind);
                    else if(value.Kind==7) branch.SetValue(key,MultiString(value.Data),RegistryValueKind.MultiString);
                    else throw new InvalidDataException("备份中的注册表类型不受支持。");
                    branch.Flush();
                }
            }
            public void Dispose() {foreach(var file in ruleFiles) file.Dispose();ruleFiles.Clear();guard.Dispose();}
        }
    }
}
