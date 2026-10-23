using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Bridge.SfaPatch
{
    internal sealed class EmbeddedFile
    {
        internal readonly string Name, Hash;
        internal EmbeddedFile(string name,string hash) {Name=name;Hash=hash;}
    }

    internal sealed class OperationResult
    {
        public bool ok {get;set;}
        public string status {get;set;}
        public bool canInstall {get;set;}
        public bool canRestore {get;set;}
        public string message {get;set;}
        public string error {get;set;}
        internal static OperationResult Failure(string text)
        {return new OperationResult {ok=false,status="",message=text,error=""};}
    }

    internal sealed class PackageWorkspace : IDisposable
    {
        internal readonly string Root;
        private readonly List<FileStream> locks=new List<FileStream>();
        private bool disposed,created;
        private readonly PathGuard paths=new PathGuard();
        internal static byte[] Resource(EmbeddedFile file)
        {
            using(Stream input=Assembly.GetExecutingAssembly().GetManifestResourceStream("SfaPayload."+file.Name)) {
                if(input==null) throw new InvalidDataException("补丁文件不完整。");
                using(MemoryStream copy=new MemoryStream()) {
                    input.CopyTo(copy);
                    byte[] bytes=copy.ToArray();
                    if(Hash(bytes)!=file.Hash) throw new InvalidDataException("补丁文件校验失败。");
                    return bytes;
                }
            }
        }
        internal static string Hash(byte[] bytes)
        {using(SHA256 sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}

        internal PackageWorkspace()
        {
            string parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp");
            paths.Pin(parent);
            InstallerEngine.RejectLinks(parent);
            Root=Path.Combine(parent,"SFA-Patch-"+Guid.NewGuid().ToString("N"));
            try {
                PathGuard.CreatePrivateDirectory(Root);created=true;
                paths.Pin(Root);
                PathGuard.SetHighIntegrity(Root);
                foreach(EmbeddedFile file in PayloadCatalog.Files) {
                    if(Path.GetFileName(file.Name)!=file.Name) throw new InvalidDataException("补丁文件名无效。");
                    string path=Path.Combine(Root,file.Name);
                    using(FileStream output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        byte[] bytes=Resource(file);output.Write(bytes,0,bytes.Length);output.Flush(true);
                    }
                    FileStream lease=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    locks.Add(lease);
                    using(SHA256 sha=SHA256.Create()) {
                        if(BitConverter.ToString(sha.ComputeHash(lease)).Replace("-","").ToLowerInvariant()!=file.Hash)
                            throw new InvalidDataException("补丁文件校验失败。");
                    }
                    lease.Position=0;
                }
            } catch {Dispose();throw;}
        }

        public void Dispose()
        {
            if(disposed) return;disposed=true;
            foreach(FileStream lease in locks) lease.Dispose();locks.Clear();
            try {
                string parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp").TrimEnd(Path.DirectorySeparatorChar);
                if(!created || Path.GetDirectoryName(Root)!=parent || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(Root),"^SFA-Patch-[a-f0-9]{32}$")) return;
                InstallerEngine.RejectLinks(Root);
                RemoveOwnedDirectory(Root);
            } catch(IOException) { } catch(UnauthorizedAccessException) { }
            finally { paths.Dispose(); }
        }

        private void RemoveOwnedDirectory(string directory)
        {
            InstallerEngine.RejectLinks(directory);
            foreach(string item in Directory.GetFileSystemEntries(directory)) {
                InstallerEngine.RejectLinks(item);
                if(Directory.Exists(item)) RemoveOwnedDirectory(item);else File.Delete(item);
            }
            paths.Release(directory);
            Directory.Delete(directory,false);
        }
    }

    internal sealed class InstallerEngine : IDisposable
    {
        internal readonly string Root;
        private readonly PathGuard selection=new PathGuard();
        internal InstallerEngine(string root)
        {
            if(String.IsNullOrWhiteSpace(root)) throw new InvalidDataException("请将程序放入 ISTA 根目录后重新运行。");
            string full=Path.GetFullPath(root);
            Root=full==Path.GetPathRoot(full)?full:full.TrimEnd(Path.DirectorySeparatorChar);
            if(Root.StartsWith(@"\\",StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(Root)).DriveType==DriveType.Network)
                throw new InvalidDataException("请使用本地磁盘上的 ISTA 目录。");
            try {
                string bin=Path.Combine(Root,@"TesterGUI\bin\Release");
                selection.Pin(bin);
                using(FileStream gui=selection.Read(Path.Combine(bin,"ISTAGUI.exe"))) { }
            } catch(IOException error) {selection.Dispose();throw new InvalidDataException("请将程序放入 ISTA 根目录后重新运行。",error);}
            catch {selection.Dispose();throw;}

        }

        internal static void RejectLinks(string path)
        {
            string full=Path.GetFullPath(path);
            for(string cursor=full;!String.IsNullOrEmpty(cursor);cursor=Path.GetDirectoryName(cursor)) {
                if((File.Exists(cursor)||Directory.Exists(cursor)) && (File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("安装路径包含不受支持的链接，请使用实际目录。");
                if(cursor==Path.GetPathRoot(cursor)) break;
            }
        }

        internal OperationResult Execute(string action)
        {
            if(action!="Inspect" && action!="Apply" && action!="Revert") throw new ArgumentException("Unsupported action.");
            string lockName=@"Global\BridgeMobility.SfaPatch."+PackageWorkspace.Hash(Encoding.UTF8.GetBytes(Root.ToUpperInvariant()));
            using(Mutex gate=new Mutex(false,lockName)) {
                bool acquired;
                try {acquired=gate.WaitOne(0);} catch(AbandonedMutexException) {acquired=true;}
                if(!acquired) return OperationResult.Failure("另一项补丁操作正在进行，请稍后重试。");
                try {
                    selection.Pin(Path.Combine(Root,@"TesterGUI\bin\Release"));
                    using(PackageWorkspace workspace=new PackageWorkspace()) {
                        string script="$ProgressPreference='SilentlyContinue'\n$ErrorActionPreference='Stop'\n[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false)\n"+
                            "$ctx=$env:SFA_PATCH_CONTEXT | ConvertFrom-Json\n"+
                            "Add-Type -Path (Join-Path $ctx.PackagePath 'PathGuard.cs')\n"+
                            "$manager=Join-Path $ctx.PackagePath 'manage.ps1'\n$runner=Join-Path $ctx.PackagePath 'Runner.ps1'\n"+
                            "if((Get-FileHash -LiteralPath $manager).Hash -ine '"+Pin("manage.ps1")+"' -or (Get-FileHash -LiteralPath $runner).Hash -ine '"+Pin("Runner.ps1")+"') {throw 'Patch script hash mismatch.'}\n"+
                            ". ([ScriptBlock]::Create([IO.File]::ReadAllText($manager,[Text.Encoding]::UTF8))) -Action DryRun -IstaPath $ctx.Root -PackagePath $ctx.PackagePath\n"+
                            "& ([ScriptBlock]::Create([IO.File]::ReadAllText($runner,[Text.Encoding]::UTF8))) -Root $ctx.Root -PackagePath $ctx.PackagePath -Action $ctx.Action\n";
                        ProcessStartInfo start=new ProcessStartInfo {
                            FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe"),
                            Arguments="-NoLogo -NoProfile -NonInteractive -InputFormat None -OutputFormat Text -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
                            WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.System)
                        };
                        // PowerShell 7's inherited module path can hide the bundled Windows PowerShell commands.
                        start.EnvironmentVariables["PSModulePath"]=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\Modules");
                        start.EnvironmentVariables["SFA_PATCH_CONTEXT"]=new JavaScriptSerializer().Serialize(new {Root=Root,PackagePath=workspace.Root,Action=action});
                        start.EnvironmentVariables["SFA_PATCH_ID"]=PayloadCatalog.PatchId;
                        using(Process process=new Process {StartInfo=start}) {
                            StringBuilder output=new StringBuilder(),errors=new StringBuilder();
                            process.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) {if(e.Data!=null) output.AppendLine(e.Data);};
                            process.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e) {if(e.Data!=null) errors.AppendLine(e.Data);};
                            process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();process.WaitForExit();
                            if(process.ExitCode!=0 || errors.Length>0) {
                                OperationResult failure=OperationResult.Failure("无法运行安装检查，请确认 Windows PowerShell 可用。");
                                failure.error=errors.ToString();return failure;
                            }
                            OperationResult result;
                            try {result=new JavaScriptSerializer().Deserialize<OperationResult>(output.ToString());}
                            catch(ArgumentException) {throw new InvalidDataException("无法读取安装结果。");}
                            if(result==null || String.IsNullOrWhiteSpace(result.message)) throw new InvalidDataException("无法读取安装结果。");
                            return result;
                        }
                    }
                } finally {gate.ReleaseMutex();}
            }
        }

        public void Dispose() {selection.Dispose();}

        private static string Pin(string name)
        {return Array.Find(PayloadCatalog.Files,f=>f.Name==name).Hash;}
    }
}
