using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("SFA安全认证补丁")]
[assembly: AssemblyProduct("SFA安全认证补丁")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Bridge.SfaPatch
{
    internal sealed class InstallerWindow : Form
    {
        private readonly InstallerEngine engine;
        private readonly Button install,restore,close;
        private readonly Label status;
        internal bool Busy {get;private set;}
        internal OperationResult LastResult {get;private set;}

        internal InstallerWindow(string root)
        {
            engine=new InstallerEngine(root);Text="SFA安全认证补丁";StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(720,380);MinimumSize=new Size(680,400);Font=new Font("Microsoft YaHei UI",10);
            AutoScaleMode=AutoScaleMode.Dpi;BackColor=Color.FromArgb(243,245,247);ForeColor=Color.FromArgb(24,43,67);
            TableLayoutPanel layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,88));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,78));
            Controls.Add(layout);
            Panel header=new Panel {Dock=DockStyle.Fill,BackColor=Color.FromArgb(20,43,69),Padding=new Padding(24,16,24,10)};
            header.Controls.Add(new Label {Text=Text,Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,23,FontStyle.Bold),ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft});
            layout.Controls.Add(header,0,0);
            TableLayoutPanel content=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(24,20,24,10),ColumnCount=1,RowCount=3};
            content.RowStyles.Add(new RowStyle(SizeType.Absolute,32));content.RowStyles.Add(new RowStyle(SizeType.Percent,100));content.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
            content.Controls.Add(new Label {Text="安装前自动备份，支持恢复原版。",AutoSize=true,Dock=DockStyle.Fill},0,0);
            content.Controls.Add(new Label {Text="ISTA 目录\r\n"+root,Dock=DockStyle.Fill,AutoEllipsis=true},0,1);
            status=new Label {Text="正在检查 ISTA…",Dock=DockStyle.Fill,Font=new Font(Font,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
            content.Controls.Add(status,0,2);layout.Controls.Add(content,0,1);
            TableLayoutPanel footer=new TableLayoutPanel {Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(20,16,20,16),ColumnCount=4,RowCount=1};
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int n=0;n<3;n++) footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,136));
            LinkLabel notice=new LinkLabel {Text="组件许可",AutoSize=true,Anchor=AnchorStyles.Left,LinkColor=Color.FromArgb(88,106,126)};
            notice.LinkClicked+=delegate {ShowNotices();};footer.Controls.Add(notice,0,0);
            install=Button("安装补丁",true);restore=Button("恢复原版",false);close=Button("关闭",false);
            install.Enabled=restore.Enabled=false;
            install.Click+=delegate {Start("Apply");};restore.Click+=delegate {Start("Revert");};close.Click+=delegate {Close();};
            footer.Controls.Add(install,1,0);footer.Controls.Add(restore,2,0);footer.Controls.Add(close,3,0);layout.Controls.Add(footer,0,2);
            Shown+=delegate {Start("Inspect");};
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {if(Busy) e.Cancel=true;};
        }

        private Button Button(string text,bool primary)
        {
            Button button=new Button {Text=text,Dock=DockStyle.Fill,Margin=new Padding(5,0,0,0),FlatStyle=FlatStyle.Flat,
                BackColor=primary?Color.FromArgb(28,105,212):Color.White,ForeColor=primary?Color.White:ForeColor};
            button.FlatAppearance.BorderColor=primary?button.BackColor:Color.FromArgb(219,225,232);return button;
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && engine!=null) engine.Dispose();
            base.Dispose(disposing);
        }

        internal void Start(string action)
        {
            if(Busy) return;Busy=true;install.Enabled=restore.Enabled=close.Enabled=false;ControlBox=false;
            status.ForeColor=Color.FromArgb(88,106,126);
            status.Text=action=="Apply"?"正在备份并安装…":action=="Revert"?"正在恢复原版…":"正在检查 ISTA…";
            BackgroundWorker worker=new BackgroundWorker();
            worker.DoWork+=delegate(object sender,DoWorkEventArgs e) {e.Result=engine.Execute(action);};
            worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e) {
                Busy=false;ControlBox=true;close.Enabled=true;
                LastResult=e.Error==null?(OperationResult)e.Result:OperationResult.Failure(e.Error.Message);
                status.Text=LastResult.message;status.ForeColor=LastResult.ok?Color.FromArgb(19,115,51):Color.FromArgb(180,35,24);
                install.Enabled=LastResult.canInstall;restore.Enabled=LastResult.canRestore;worker.Dispose();
            };
            worker.RunWorkerAsync();
        }

        private void ShowNotices()
        {
            using(Form notice=new Form {Text="组件许可",StartPosition=FormStartPosition.CenterParent,Size=new Size(680,480)}) {
                EmbeddedFile file=Array.Find(PayloadCatalog.Files,f=>f.Name=="THIRD-PARTY-NOTICES.txt");
                notice.Controls.Add(new TextBox {Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,
                    Font=new Font("Consolas",10),Text=Encoding.UTF8.GetString(PackageWorkspace.Resource(file))});
                notice.ShowDialog(this);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerWindow(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)));
        }
    }
}
