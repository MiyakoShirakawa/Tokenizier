using System;
using System.IO;
namespace Bridge.SfaPatch
{
    internal sealed class OperationResult
    {
        public bool ok {get;set;}
        public string status {get;set;}
        public bool canInstall {get;set;}
        public bool canRestore {get;set;}
        public string message {get;set;}
        public string error {get;set;}
        internal static OperationResult Failure(string text) {return new OperationResult {ok=false,status="",message=text,error=""};}
    }
    internal sealed class InstallerEngine : IDisposable
    {
        internal readonly string Root;
        private readonly PathGuard selection=new PathGuard();
        internal InstallerEngine(string root)
        {
            if(String.IsNullOrWhiteSpace(root)) throw new InvalidDataException("请将程序放入包含 TesterGUI 文件夹的 ISTA 根目录后重新运行。");
            string full=Path.GetFullPath(root);
            Root=full==Path.GetPathRoot(full)?full:full.TrimEnd(Path.DirectorySeparatorChar);
            if(Root.StartsWith(@"\\",StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(Root)).DriveType==DriveType.Network)
                throw new InvalidDataException("请使用本地磁盘上的 ISTA 目录。");
            try {
                string bin=Path.Combine(Root,@"TesterGUI\bin\Release");
                selection.Pin(bin);
                string gui=Path.Combine(bin,"ISTAGUI.exe"),config=Path.Combine(bin,"ISTAGUI.exe.config");
                using(FileStream input=selection.Read(File.Exists(gui)?gui:config)) { }
            } catch(IOException error) {selection.Dispose();throw new InvalidDataException("请将程序放入包含 TesterGUI 文件夹的 ISTA 根目录后重新运行。",error);}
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

        internal OperationResult Execute(string action) {return SfaSettings.Execute(Root,action);}
        public void Dispose() {selection.Dispose();}
    }
}
