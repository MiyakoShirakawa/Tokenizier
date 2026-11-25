using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("SFA安全认证补丁")]
[assembly: AssemblyProduct("SFA安全认证补丁")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace Bridge.SfaPatch
{
    internal static class InstallerText
    {
        private static string currentLang = DetectDefault();

        internal static string CurrentLanguage
        {
            get { return currentLang; }
            set { currentLang = Normalize(value); }
        }

        internal static string DetectDefault()
        {
            string saved = InstallerSettings.Load().Language;
            if (!String.IsNullOrEmpty(saved)) return Normalize(saved);
            string ui = CultureInfo.CurrentUICulture.Name ?? "";
            if (ui.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
            if (ui.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en-US";
            return "zh-CN";
        }

        private static string Normalize(string code)
        {
            if (String.Equals(code, "en-US", StringComparison.OrdinalIgnoreCase)) return "en-US";
            if (String.Equals(code, "ja-JP", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
            return "zh-CN";
        }

        internal static string Get(string key, string fallback = null)
        {
            string zh, en, ja;
            switch (key) {
                case "Title": zh = "SFA安全认证补丁"; en = "SFA Security Auth Patch"; ja = "SFA セキュリティ認証パッチ"; break;
                case "Subtitle": zh = "自动备份原版，支持跨版本适配与一键恢复。"; en = "Auto-backup, multi-version adaptation, and one-click restore."; ja = "自動バックアップ・複数バージョン対応・ワンクリック復元。"; break;
                case "DirLabel": zh = "ISTA 根目录"; en = "ISTA Root Folder"; ja = "ISTA ルートフォルダ"; break;
                case "NoDirSelected": zh = "未检测到 ISTA，请点击右侧选择目录…"; en = "ISTA not detected. Click Browse to select…"; ja = "ISTA が見つかりません。参照から選択してください…"; break;
                case "SelectFolderPrompt": zh = "请选择包含 TesterGUI 文件夹的 ISTA 根目录。"; en = "Please select an ISTA root folder containing TesterGUI."; ja = "TesterGUI フォルダを含む ISTA ルートを選択してください。"; break;
                case "Browse": zh = "选择目录…"; en = "Browse…"; ja = "参照…"; break;
                case "BrowseTitle": zh = "选择 ISTA 根目录（包含 TesterGUI）"; en = "Select ISTA Root Folder (contains TesterGUI)"; ja = "ISTA ルートフォルダを選択（TesterGUI を含む）"; break;
                case "VersionLabel": zh = "目标版本："; en = "Target Version: "; ja = "対象バージョン："; break;
                case "ModulesLabel": zh = "模块兼容状态"; en = "Module Compatibility"; ja = "モジュール対応状況"; break;
                case "Notices": zh = "组件许可"; en = "Notices"; ja = "ライセンス情報"; break;
                case "Install": zh = "安装补丁"; en = "Install"; ja = "パッチ適用"; break;
                case "Restore": zh = "恢复原版"; en = "Restore"; ja = "元に戻す"; break;
                case "Close": zh = "关闭"; en = "Close"; ja = "閉じる"; break;
                case "Checking": zh = "正在检查 ISTA…"; en = "Inspecting ISTA…"; ja = "ISTA を確認中…"; break;
                case "Applying": zh = "正在备份并安装…"; en = "Backing up & installing…"; ja = "バックアップと適用中…"; break;
                case "Reverting": zh = "正在恢复原版…"; en = "Restoring original…"; ja = "元の状態に復元中…"; break;
                case "ModApplied": zh = "✓ 已适配"; en = "✓ Ready"; ja = "✓ 対応済"; break;
                case "ModNotPresent": zh = "— 无此模块"; en = "— Absent"; ja = "— 対象外"; break;
                case "ModUnsupported": zh = "✗ 不兼容"; en = "✗ Unsupported"; ja = "✗ 非対応"; break;

                case "Mod_SecureTokenAuto": zh = "ECU 自动安全令牌"; en = "Auto ECU Security Token"; ja = "ECU 自動セキュリティトークン"; break;
                case "Mod_SecureTokenManual": zh = "ECU 手动导入/导出接管"; en = "Manual ECU Token Handoff"; ja = "ECU 手動トークン連携"; break;
                case "Mod_SfaPackage": zh = "SFA 整车包与在线检查"; en = "SFA Package & Online Check"; ja = "SFA パッケージ・接続確認"; break;
                case "Mod_ProgrammingProtection": zh = "编程保护车级令牌"; en = "Programming Protection"; ja = "プログラミング保護トークン"; break;
                case "Mod_Sec4DiagDiagnostic": zh = "Sec4Diag 诊断证书认证"; en = "Sec4Diag Diagnostic Auth"; ja = "Sec4Diag 診断認証"; break;
                case "Mod_Sec4DiagPsdzAos": zh = "PSdZ AOS S29 证书"; en = "PSdZ AOS S29 Cert"; ja = "PSdZ AOS S29 証明書"; break;

                case "StatusReady": zh = "检查通过，可以安装。"; en = "Inspection passed. Ready to install."; ja = "確認完了。パッチを適用できます。"; break;
                case "StatusApplied": zh = "补丁安装完成。"; en = "Patch installed."; ja = "パッチの適用が完了しました。"; break;
                case "StatusAlreadyApplied": zh = "补丁已安装。"; en = "Patch is already installed."; ja = "パッチは既に適用されています。"; break;
                case "StatusReverted": zh = "原版已恢复。"; en = "Original files restored."; ja = "元のファイルに復元しました。"; break;
                case "StatusNotInstalled": zh = "未安装此补丁。"; en = "Not installed."; ja = "未適用です。"; break;
                case "StatusDrift": zh = "文件已被改动，已停止操作。"; en = "Files were modified externally; stopped."; ja = "外部でファイルが変更されたため停止しました。"; break;
                case "StatusIncomplete": zh = "安装未完成，请恢复原版后重试。"; en = "Incomplete transaction; restore first."; ja = "未完了の状態です。先に復元してください。"; break;

                case "ErrIstaRunning": zh = "请关闭 ISTA 后重试。"; en = "Please close ISTA and retry."; ja = "ISTA を終了してから再試行してください。"; break;
                case "ErrOtherPatch": zh = "检测到其他补丁或备份记录，请先使用原补丁恢复原版。"; en = "Another patch or backup exists; revert it first."; ja = "別のパッチまたはバックアップがあります。先に復元してください。"; break;
                case "ErrBackupAcl": zh = "备份目录权限异常，已停止操作。"; en = "Backup folder permissions are untrusted; stopped."; ja = "バックアップフォルダの権限が不正なため停止しました。"; break;
                case "ErrBackupCorrupt": zh = "备份记录不完整，已停止操作。"; en = "Backup record is incomplete; stopped."; ja = "バックアップ記録が不完全なため停止しました。"; break;
                case "ErrIncompleteTx": zh = "安装未完成，请先恢复原版。"; en = "Incomplete installation; please restore first."; ja = "適用が未完了です。先に復元してください。"; break;
                case "ErrRecoveryFailed": zh = "恢复未完成。请保留 _manual-auth-backup 文件夹，停止使用 ISTA。"; en = "Recovery incomplete. Keep _manual-auth-backup and stop using ISTA."; ja = "復元に失敗しました。_manual-auth-backup を保持してください。"; break;
                case "ErrApplyRestored": zh = "安装失败，原文件已恢复。"; en = "Install failed; original files restored."; ja = "適用に失敗したため元のファイルを復元しました。"; break;
                case "ErrRevertRestored": zh = "恢复失败，文件已还原至操作前状态。"; en = "Restore failed; prior state preserved."; ja = "復元に失敗したため操作前の状態を維持しました。"; break;
                case "ErrFileMismatch": zh = "文件版本或内容不匹配，已停止操作。"; en = "File mismatch; operation stopped."; ja = "ファイルが一致しないため停止しました。"; break;
                case "ErrReparse": zh = "安装路径包含不受支持的链接，请使用 ISTA 的实际目录。"; en = "Unsupported link in path; use actual ISTA folder."; ja = "パスにリンクが含まれています。実際のフォルダを指定してください。"; break;
                case "ErrAccessDenied": zh = "无法写入 ISTA 目录，请检查目录权限。"; en = "Access denied to ISTA folder."; ja = "ISTA フォルダへの書き込み権限がありません。"; break;
                case "ErrNotIstaDir": zh = "请选择包含 TesterGUI 文件夹的 ISTA 根目录。"; en = "Please select an ISTA root folder containing TesterGUI."; ja = "TesterGUI を含む ISTA ルートを選択してください。"; break;
                case "ErrUnsupportedStructure": zh = "无法识别此版本的认证接入点，文件未修改。"; en = "Unsupported ISTA version structure; no files changed."; ja = "このバージョンの構成に対応していません（ファイル未変更）。"; break;
                case "ErrBusy": zh = "另一项补丁操作正在进行，请稍后重试。"; en = "Another patch operation is running."; ja = "別のパッチ処理が実行中です。"; break;
                case "ErrPowerShell": zh = "无法运行安装检查，请确认 Windows PowerShell 可用。"; en = "Cannot run installer check; verify Windows PowerShell."; ja = "確認スクリプトを実行できません。"; break;
                default: return fallback ?? key;
            }
            if (currentLang == "en-US") return en;
            if (currentLang == "ja-JP") return ja;
            return zh;
        }
    }

    internal sealed class InstallerWindow : Form
    {
        private InstallerEngine engine;
        private readonly Label headerTitle, subtitleLabel, dirTitleLabel, versionLabel, modulesTitleLabel, status;
        private readonly TextBox pathBox;
        private readonly Button browse, install, restore, close, langZh, langEn, langJa;
        private readonly LinkLabel notice;
        private readonly TableLayoutPanel moduleGrid;
        private readonly Dictionary<string, Label> moduleNameLabels = new Dictionary<string, Label>();
        private readonly Dictionary<string, Label> moduleStatusLabels = new Dictionary<string, Label>();
        private string selectedRoot;

        internal bool Busy { get; private set; }
        internal OperationResult LastResult { get; private set; }

        internal InstallerWindow(string root)
        {
            string detected = IstaPathDetector.DetectBest(root);
            selectedRoot = detected;
            if (detected != null) {
                try { engine = new InstallerEngine(detected); }
                catch (Exception) { engine = null; selectedRoot = null; }
            }

            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 500);
            MinimumSize = new Size(720, 480);
            Font = new Font("Microsoft YaHei UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(243, 245, 247);
            ForeColor = Color.FromArgb(24, 43, 67);

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
            Controls.Add(layout);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(20, 43, 69), Padding = new Padding(24, 14, 24, 10) };
            TableLayoutPanel headerGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerTitle = new Label { Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 21, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft };
            headerGrid.Controls.Add(headerTitle, 0, 0);

            FlowLayoutPanel langBar = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0, 12, 0, 0) };
            langZh = LangButton("中文", "zh-CN");
            langEn = LangButton("EN", "en-US");
            langJa = LangButton("日本語", "ja-JP");
            langBar.Controls.Add(langZh);
            langBar.Controls.Add(langEn);
            langBar.Controls.Add(langJa);
            headerGrid.Controls.Add(langBar, 1, 0);
            header.Controls.Add(headerGrid);
            layout.Controls.Add(header, 0, 0);

            TableLayoutPanel content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 8), ColumnCount = 1, RowCount = 6 };
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            subtitleLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            content.Controls.Add(subtitleLabel, 0, 0);

            TableLayoutPanel dirHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            dirHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            dirHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            dirTitleLabel = new Label { Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            versionLabel = new Label { Dock = DockStyle.Fill, ForeColor = Color.FromArgb(88, 106, 126), TextAlign = ContentAlignment.MiddleRight };
            dirHeader.Controls.Add(dirTitleLabel, 0, 0);
            dirHeader.Controls.Add(versionLabel, 1, 0);
            content.Controls.Add(dirHeader, 0, 1);

            TableLayoutPanel pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            pathBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, Margin = new Padding(0, 4, 8, 4), Font = new Font("Consolas", 9.5f) };
            browse = Button("", false);
            browse.Margin = new Padding(0, 2, 0, 2);
            browse.Click += delegate { BrowseFolder(); };
            pathRow.Controls.Add(pathBox, 0, 0);
            pathRow.Controls.Add(browse, 1, 0);
            content.Controls.Add(pathRow, 0, 2);

            modulesTitleLabel = new Label { Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            content.Controls.Add(modulesTitleLabel, 0, 3);

            Panel moduleBox = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(12, 8, 12, 8), Margin = new Padding(0, 4, 0, 4) };
            moduleGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6 };
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            string[] modIds = { "SecureTokenAuto", "SecureTokenManual", "SfaPackage", "ProgrammingProtection", "Sec4DiagDiagnostic", "Sec4DiagPsdzAos" };
            for (int i = 0; i < modIds.Length; i++) {
                moduleGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / modIds.Length));
                Label nameLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
                Label statLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font, FontStyle.Bold), ForeColor = Color.FromArgb(88, 106, 126) };
                moduleNameLabels[modIds[i]] = nameLbl;
                moduleStatusLabels[modIds[i]] = statLbl;
                moduleGrid.Controls.Add(nameLbl, 0, i);
                moduleGrid.Controls.Add(statLbl, 1, i);
            }
            moduleBox.Controls.Add(moduleGrid);
            content.Controls.Add(moduleBox, 0, 4);

            status = new Label { Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            content.Controls.Add(status, 0, 5);
            layout.Controls.Add(content, 0, 1);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(20, 14, 20, 14), ColumnCount = 4, RowCount = 1 };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int n = 0; n < 3; n++) footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136));
            notice = new LinkLabel { AutoSize = true, Anchor = AnchorStyles.Left, LinkColor = Color.FromArgb(88, 106, 126) };
            notice.LinkClicked += delegate { ShowNotices(); };
            footer.Controls.Add(notice, 0, 0);
            install = Button("", true); restore = Button("", false); close = Button("", false);
            install.Enabled = restore.Enabled = false;
            install.Click += delegate { Start("Apply"); };
            restore.Click += delegate { Start("Revert"); };
            close.Click += delegate { Close(); };
            footer.Controls.Add(install, 1, 0); footer.Controls.Add(restore, 2, 0); footer.Controls.Add(close, 3, 0);
            layout.Controls.Add(footer, 0, 2);

            ApplyLocalization();

            Shown += delegate {
                if (engine != null) Start("Inspect");
                else {
                    status.ForeColor = Color.FromArgb(88, 106, 126);
                    status.Text = InstallerText.Get("SelectFolderPrompt");
                }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (Busy) e.Cancel = true; };
        }

        private Button LangButton(string text, string code)
        {
            Button btn = new Button {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(212, 226, 242), BackColor = Color.FromArgb(20, 43, 69),
                Margin = new Padding(4, 0, 0, 0), Padding = new Padding(6, 2, 6, 2), Font = new Font(Font.FontFamily, 8.5f, FontStyle.Bold)
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(76, 116, 158);
            btn.Click += delegate {
                InstallerText.CurrentLanguage = code;
                InstallerSettings.SaveFields(code, null);
                ApplyLocalization();
            };
            return btn;
        }

        private void ApplyLocalization()
        {
            Text = InstallerText.Get("Title");
            headerTitle.Text = InstallerText.Get("Title");
            subtitleLabel.Text = InstallerText.Get("Subtitle");
            dirTitleLabel.Text = InstallerText.Get("DirLabel");
            browse.Text = InstallerText.Get("Browse");
            modulesTitleLabel.Text = InstallerText.Get("ModulesLabel");
            notice.Text = InstallerText.Get("Notices");
            install.Text = InstallerText.Get("Install");
            restore.Text = InstallerText.Get("Restore");
            close.Text = InstallerText.Get("Close");

            pathBox.Text = selectedRoot ?? InstallerText.Get("NoDirSelected");
            foreach (KeyValuePair<string, Label> pair in moduleNameLabels) {
                pair.Value.Text = InstallerText.Get("Mod_" + pair.Key, pair.Key);
            }

            StyleLangButton(langZh, InstallerText.CurrentLanguage == "zh-CN");
            StyleLangButton(langEn, InstallerText.CurrentLanguage == "en-US");
            StyleLangButton(langJa, InstallerText.CurrentLanguage == "ja-JP");

            RenderResult(LastResult);
        }

        private static void StyleLangButton(Button button, bool active)
        {
            button.BackColor = active ? Color.FromArgb(28, 105, 212) : Color.FromArgb(20, 43, 69);
            button.ForeColor = active ? Color.White : Color.FromArgb(212, 226, 242);
        }

        private void BrowseFolder()
        {
            if (Busy) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog()) {
                dialog.Description = InstallerText.Get("BrowseTitle");
                if (!String.IsNullOrEmpty(selectedRoot) && Directory.Exists(selectedRoot))
                    dialog.SelectedPath = selectedRoot;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try {
                    InstallerEngine next = new InstallerEngine(dialog.SelectedPath);
                    if (engine != null) engine.Dispose();
                    engine = next;
                    selectedRoot = next.Root;
                    pathBox.Text = selectedRoot;
                    InstallerSettings.SaveFields(null, selectedRoot);
                    Start("Inspect");
                }
                catch (Exception ex) {
                    status.ForeColor = Color.FromArgb(180, 35, 24);
                    status.Text = ex is InvalidDataException ? InstallerText.Get("ErrNotIstaDir") : ex.Message;
                }
            }
        }

        private Button Button(string text, bool primary)
        {
            Button button = new Button {
                Text = text, Dock = DockStyle.Fill, Margin = new Padding(5, 0, 0, 0), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Color.FromArgb(28, 105, 212) : Color.White, ForeColor = primary ? Color.White : ForeColor
            };
            button.FlatAppearance.BorderColor = primary ? button.BackColor : Color.FromArgb(219, 225, 232);
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && engine != null) engine.Dispose();
            base.Dispose(disposing);
        }

        internal void Start(string action)
        {
            if (Busy || engine == null) return;
            Busy = true;
            langZh.Enabled = langEn.Enabled = langJa.Enabled = browse.Enabled = install.Enabled = restore.Enabled = close.Enabled = false;
            ControlBox = false;
            status.ForeColor = Color.FromArgb(88, 106, 126);
            status.Text = action == "Apply" ? InstallerText.Get("Applying") :
                action == "Revert" ? InstallerText.Get("Reverting") : InstallerText.Get("Checking");

            InstallerEngine activeEngine = engine;
            BackgroundWorker worker = new BackgroundWorker();
            worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = activeEngine.Execute(action); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                Busy = false; ControlBox = true; close.Enabled = browse.Enabled = langZh.Enabled = langEn.Enabled = langJa.Enabled = true;
                LastResult = e.Error == null ? (OperationResult)e.Result : OperationResult.Failure(e.Error.Message);
                RenderResult(LastResult);
                if (LastResult != null) {
                    install.Enabled = LastResult.canInstall;
                    restore.Enabled = LastResult.canRestore;
                }
                worker.Dispose();
            };
            worker.RunWorkerAsync();
        }

        private void RenderResult(OperationResult res)
        {
            if (res == null) {
                versionLabel.Text = "";
                foreach (Label lbl in moduleStatusLabels.Values) {
                    lbl.Text = "—";
                    lbl.ForeColor = Color.FromArgb(88, 106, 126);
                }
                return;
            }
            versionLabel.Text = String.IsNullOrWhiteSpace(res.istaVersion) ? "" : (InstallerText.Get("VersionLabel") + res.istaVersion);
            if (!String.IsNullOrEmpty(res.messageKey))
                status.Text = InstallerText.Get(res.messageKey, res.message);
            else
                status.Text = res.message ?? "";
            status.ForeColor = res.ok ? Color.FromArgb(19, 115, 51) : Color.FromArgb(180, 35, 24);

            Dictionary<string, ModuleReport> map = new Dictionary<string, ModuleReport>();
            if (res.modules != null) {
                foreach (ModuleReport mr in res.modules) if (mr != null && mr.id != null) map[mr.id] = mr;
            }
            foreach (KeyValuePair<string, Label> pair in moduleStatusLabels) {
                ModuleReport mr;
                if (!map.TryGetValue(pair.Key, out mr)) {
                    pair.Value.Text = "—";
                    pair.Value.ForeColor = Color.FromArgb(88, 106, 126);
                } else if (mr.status == "Applied") {
                    pair.Value.Text = InstallerText.Get("ModApplied");
                    pair.Value.ForeColor = Color.FromArgb(19, 115, 51);
                } else if (mr.status == "Unsupported") {
                    pair.Value.Text = InstallerText.Get("ModUnsupported");
                    pair.Value.ForeColor = Color.FromArgb(180, 35, 24);
                } else {
                    pair.Value.Text = InstallerText.Get("ModNotPresent");
                    pair.Value.ForeColor = Color.FromArgb(88, 106, 126);
                }
            }
        }

        private void ShowNotices()
        {
            using (Form noticeForm = new Form { Text = InstallerText.Get("Notices"), StartPosition = FormStartPosition.CenterParent, Size = new Size(680, 480) }) {
                EmbeddedFile file = Array.Find(PayloadCatalog.Files, f => f.Name == "THIRD-PARTY-NOTICES.txt");
                noticeForm.Controls.Add(new TextBox {
                    Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
                    Font = new Font("Consolas", 10), Text = Encoding.UTF8.GetString(PackageWorkspace.Resource(file))
                });
                noticeForm.ShowDialog(this);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try {
                using (InstallerWindow window = new InstallerWindow(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)))
                    Application.Run(window);
            }
            catch (Exception error) {
                string message;
                if (error is InvalidDataException) message = error.Message;
                else if (error is IOException) message = InstallerText.Get("ErrNotIstaDir");
                else if (error is UnauthorizedAccessException || error is Win32Exception) message = InstallerText.Get("ErrAccessDenied");
                else message = "Cannot start installer.";
                MessageBox.Show(message, InstallerText.Get("Title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
