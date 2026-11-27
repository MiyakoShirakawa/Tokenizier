using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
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

        internal static string NextLanguage(string code)
        {
            string norm = Normalize(code);
            if (norm == "zh-CN") return "en-US";
            if (norm == "en-US") return "ja-JP";
            return "zh-CN";
        }

        internal static string LanguageName(string code)
        {
            string norm = Normalize(code);
            if (norm == "en-US") return "English";
            if (norm == "ja-JP") return "日本語";
            return "中文";
        }

        internal static string Get(string key, string fallback = null)
        {
            string zh, en, ja;
            switch (key) {
                case "Title": zh = "SFA安全认证补丁"; en = "SFA Security Auth Patch"; ja = "SFA セキュリティ認証パッチ"; break;
                case "DirLabel": zh = "ISTA"; en = "ISTA"; ja = "ISTA"; break;
                case "NoDirSelected": zh = "未选择"; en = "Not set"; ja = "未選択"; break;
                case "SelectFolderPrompt": zh = "请选择 ISTA 目录"; en = "Select ISTA folder"; ja = "ISTA フォルダを選択"; break;
                case "Browse": zh = "选择"; en = "Browse"; ja = "参照"; break;
                case "BrowseTitle": zh = "选择 ISTA 根目录"; en = "Select ISTA Root Folder"; ja = "ISTA ルートフォルダを選択"; break;
                case "Notices": zh = "许可"; en = "Notices"; ja = "ライセンス"; break;
                case "Install": zh = "安装"; en = "Install"; ja = "適用"; break;
                case "Restore": zh = "恢复"; en = "Restore"; ja = "復元"; break;
                case "Checking": zh = "检查中"; en = "Inspecting"; ja = "確認中"; break;
                case "Applying": zh = "安装中"; en = "Installing"; ja = "適用中"; break;
                case "Reverting": zh = "恢复中"; en = "Restoring"; ja = "復元中"; break;
                case "ModApplied": zh = "✓ 已适配"; en = "✓ Ready"; ja = "✓ 対応済"; break;
                case "ModNotPresent": zh = "— 无此模块"; en = "— Absent"; ja = "— 対象外"; break;
                case "ModUnsupported": zh = "✗ 不兼容"; en = "✗ Unsupported"; ja = "✗ 非対応"; break;

                case "Mod_SecureTokenAuto": zh = "ECU 自动令牌"; en = "Auto ECU Token"; ja = "ECU 自動トークン"; break;
                case "Mod_SecureTokenManual": zh = "ECU 手动接管"; en = "Manual ECU Handoff"; ja = "ECU 手動連携"; break;
                case "Mod_SfaPackage": zh = "SFA 整车包"; en = "SFA Package"; ja = "SFA パッケージ"; break;
                case "Mod_ProgrammingProtection": zh = "编程保护令牌"; en = "Protection Token"; ja = "保護トークン"; break;
                case "Mod_Sec4DiagDiagnostic": zh = "Sec4Diag 诊断"; en = "Sec4Diag Auth"; ja = "Sec4Diag 診断"; break;
                case "Mod_Sec4DiagPsdzAos": zh = "PSdZ AOS S29"; en = "PSdZ AOS S29"; ja = "PSdZ AOS S29"; break;
                case "Mod_SecureCoding": zh = "安全设码 2.0"; en = "Secure Coding 2.0"; ja = "セキュアコーディング"; break;
                case "Mod_EcuValidation": zh = "模块证书校验"; en = "ECU Cert Validation"; ja = "ECU 証明書検証"; break;
                case "Mod_FscImport": zh = "FSC / SWT 导入"; en = "FSC / SWT Import"; ja = "FSC / SWT 取込"; break;
                case "Mod_KdsOffline": zh = "KDS 离线防盗"; en = "KDS Offline"; ja = "KDS オフライン"; break;
                case "Mod_HddNavFsc": zh = "HDD 导航证书"; en = "HDD Nav FSC"; ja = "HDD ナビ FSC"; break;

                case "StatusReady": zh = "就绪"; en = "Ready"; ja = "適用可能"; break;
                case "StatusApplied": zh = "已安装"; en = "Installed"; ja = "適用済"; break;
                case "StatusAlreadyApplied": zh = "已安装"; en = "Installed"; ja = "適用済"; break;
                case "StatusReverted": zh = "已恢复"; en = "Restored"; ja = "復元済"; break;
                case "StatusNotInstalled": zh = "未安装"; en = "Not installed"; ja = "未適用"; break;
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
                case "ErrNetworkDrive": zh = "不支持网络路径或映射盘，请选择本地磁盘上的 ISTA 目录。"; en = "Network paths are not supported. Select a local ISTA directory."; ja = "ネットワークパスは非対応です。ローカルディスクの ISTA フォルダを選択してください。"; break;
                case "ErrUnsupportedStructure": zh = "无法识别此版本的认证接入点，文件未修改。"; en = "Unsupported ISTA version structure; no files changed."; ja = "このバージョンの構成に対応していません（ファイル未変更）。"; break;
                case "ErrBusy": zh = "另一项补丁操作正在进行，请稍后重试。"; en = "Another patch operation is running."; ja = "別のパッチ処理が実行中です。"; break;
                case "ErrPowerShell": zh = "无法运行安装检查，请确认 Windows PowerShell 可用。"; en = "Cannot run installer check; verify Windows PowerShell."; ja = "確認スクリプトを実行できません。"; break;
                case "ErrGeneric": zh = "操作未完成。"; en = "Operation did not complete."; ja = "操作を完了できませんでした。"; break;
                default: return fallback ?? key;
            }
            if (currentLang == "en-US") return en;
            if (currentLang == "ja-JP") return ja;
            return zh;
        }
    }

    internal sealed class InstallerWindow : Form
    {
        private static readonly Color NavyHeader = Color.FromArgb(20, 43, 69);
        private static readonly Color NavyHover = Color.FromArgb(30, 59, 92);
        private static readonly Color PrimaryBlue = Color.FromArgb(28, 105, 212);
        private static readonly Color PrimaryHover = Color.FromArgb(21, 85, 172);
        private static readonly Color PrimaryDown = Color.FromArgb(16, 69, 139);
        private static readonly Color CanvasGray = Color.FromArgb(243, 245, 247);
        private static readonly Color SecondaryHover = Color.FromArgb(230, 235, 240);
        private static readonly Color SecondaryDown = Color.FromArgb(213, 222, 232);
        private static readonly Color DisabledBg = Color.FromArgb(226, 231, 237);
        private static readonly Color DisabledFg = Color.FromArgb(138, 153, 170);
        private static readonly Color TextPrimary = Color.FromArgb(24, 43, 67);
        private static readonly Color TextMuted = Color.FromArgb(88, 106, 126);
        private static readonly Color StatusGreen = Color.FromArgb(19, 115, 51);
        private static readonly Color StatusRed = Color.FromArgb(180, 35, 24);
        private static readonly Color CloseDown = Color.FromArgb(146, 27, 18);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private InstallerEngine engine;
        private readonly Label headerTitle, dirTitleLabel, versionLabel, status;
        private readonly TextBox pathBox;
        private readonly Button browse, install, restore, langToggle, headerClose;
        private readonly LinkLabel notice;
        private readonly TableLayoutPanel moduleGrid;
        private readonly Dictionary<string, Label> moduleNameLabels = new Dictionary<string, Label>();
        private readonly Dictionary<string, Label> moduleStatusLabels = new Dictionary<string, Label>();
        private readonly List<Font> ownedFonts = new List<Font>();
        private readonly ToolTip toolTip = new ToolTip();
        private string selectedRoot;

        internal bool Busy { get; private set; }
        internal OperationResult LastResult { get; private set; }

        private Font MakeFont(string familyName, float size, FontStyle style)
        {
            Font f = new Font(familyName, size, style);
            ownedFonts.Add(f);
            return f;
        }

        private Font MakeFont(Font prototype, FontStyle style)
        {
            Font f = new Font(prototype, style);
            ownedFonts.Add(f);
            return f;
        }

        private Font MakeFont(FontFamily family, float size, FontStyle style)
        {
            Font f = new Font(family, size, style);
            ownedFonts.Add(f);
            return f;
        }

        internal InstallerWindow(string root)
        {
            string detected = IstaPathDetector.DetectBest(root);
            selectedRoot = detected;
            if (detected != null) {
                try { engine = new InstallerEngine(detected); }
                catch (Exception) { engine = null; selectedRoot = null; }
            }

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 528);
            MinimumSize = new Size(560, 528);
            MaximumSize = new Size(560, 528);
            Font = MakeFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = CanvasGray;
            ForeColor = TextPrimary;
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Escape && !Busy) Close();
            };

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            Controls.Add(layout);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = NavyHeader, Margin = Padding.Empty, Padding = Padding.Empty };
            TableLayoutPanel headerGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            headerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));

            headerTitle = new Label {
                Dock = DockStyle.Fill,
                Font = MakeFont(Font.FontFamily, 11.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Padding = new Padding(20, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            headerTitle.MouseDown += BeginDrag;
            headerGrid.MouseDown += BeginDrag;
            header.MouseDown += BeginDrag;
            headerGrid.Controls.Add(headerTitle, 0, 0);

            langToggle = HeaderButton("文/A", false);
            langToggle.Click += delegate {
                string next = InstallerText.NextLanguage(InstallerText.CurrentLanguage);
                InstallerText.CurrentLanguage = next;
                InstallerSettings.SaveFields(next, null);
                ApplyLocalization();
            };
            headerGrid.Controls.Add(langToggle, 1, 0);

            headerClose = HeaderButton("×", true);
            headerClose.Click += delegate { if (!Busy) Close(); };
            headerGrid.Controls.Add(headerClose, 2, 0);

            header.Controls.Add(headerGrid);
            layout.Controls.Add(header, 0, 0);

            TableLayoutPanel content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 8), Margin = Padding.Empty, ColumnCount = 1, RowCount = 4 };
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            TableLayoutPanel dirHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            dirHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dirHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            dirHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            dirTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            versionLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight };
            dirHeader.Controls.Add(dirTitleLabel, 0, 0);
            dirHeader.Controls.Add(versionLabel, 1, 0);
            content.Controls.Add(dirHeader, 0, 0);

            TableLayoutPanel pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            pathRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));

            Panel pathPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.None, Margin = new Padding(0, 2, 8, 2), Padding = new Padding(10, 7, 10, 5) };
            pathBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ReadOnly = true, TabStop = false, BackColor = Color.White, ForeColor = ForeColor, Font = MakeFont("Consolas", 9.5f, FontStyle.Regular) };
            pathPanel.Controls.Add(pathBox);

            browse = FlatButton("", false);
            browse.Margin = new Padding(0, 2, 0, 2);
            browse.Click += delegate { BrowseFolder(); };
            pathRow.Controls.Add(pathPanel, 0, 0);
            pathRow.Controls.Add(browse, 1, 0);
            content.Controls.Add(pathRow, 0, 1);

            Panel moduleBox = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.None, Padding = new Padding(14, 10, 14, 10), Margin = new Padding(0, 10, 0, 0) };
            moduleGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 11 };
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            string[] modIds = { "SecureTokenAuto", "SecureTokenManual", "SfaPackage", "ProgrammingProtection", "Sec4DiagDiagnostic", "Sec4DiagPsdzAos", "SecureCoding", "EcuValidation", "FscImport", "KdsOffline", "HddNavFsc" };
            for (int i = 0; i < modIds.Length; i++) {
                moduleGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / modIds.Length));
                Label nameLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
                Label statLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted };
                moduleNameLabels[modIds[i]] = nameLbl;
                moduleStatusLabels[modIds[i]] = statLbl;
                moduleGrid.Controls.Add(nameLbl, 0, i);
                moduleGrid.Controls.Add(statLbl, 1, i);
            }
            moduleBox.Controls.Add(moduleGrid);
            content.Controls.Add(moduleBox, 0, 2);

            status = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 6, 0, 0) };
            content.Controls.Add(status, 0, 3);
            layout.Controls.Add(content, 0, 1);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = CanvasGray, Padding = new Padding(20, 4, 20, 14), Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 8));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            notice = new LinkLabel { AutoSize = true, Anchor = AnchorStyles.Left, LinkColor = TextMuted, ActiveLinkColor = PrimaryBlue, LinkBehavior = LinkBehavior.HoverUnderline };
            notice.LinkClicked += delegate { ShowNotices(); };
            footer.Controls.Add(notice, 0, 0);
            restore = FlatButton("", false);
            install = FlatButton("", true);
            install.Enabled = restore.Enabled = false;
            restore.Click += delegate { Start("Revert"); };
            install.Click += delegate { Start("Apply"); };
            footer.Controls.Add(restore, 1, 0);
            footer.Controls.Add(install, 3, 0);
            layout.Controls.Add(footer, 0, 2);

            ApplyLocalization();

            Shown += delegate {
                pathBox.SelectionLength = 0;
                pathBox.SelectionStart = 0;
                if (engine != null) Start("Inspect");
                else {
                    status.ForeColor = TextMuted;
                    status.Text = InstallerText.Get("SelectFolderPrompt");
                }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (Busy) e.Cancel = true; };
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }

        private Button HeaderButton(string text, bool isClose)
        {
            Button btn = new Button {
                Text = text,
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = NavyHeader,
                Margin = Padding.Empty,
                Font = MakeFont(Font.FontFamily, isClose ? 11.5f : 9f, FontStyle.Bold),
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = isClose ? StatusRed : NavyHover;
            btn.FlatAppearance.MouseDownBackColor = isClose ? CloseDown : PrimaryBlue;
            return btn;
        }

        private void ApplyLocalization()
        {
            Text = InstallerText.Get("Title");
            headerTitle.Text = InstallerText.Get("Title");
            toolTip.SetToolTip(langToggle, InstallerText.LanguageName(InstallerText.CurrentLanguage));
            dirTitleLabel.Text = InstallerText.Get("DirLabel");
            browse.Text = InstallerText.Get("Browse");
            notice.Text = InstallerText.Get("Notices");
            install.Text = InstallerText.Get("Install");
            restore.Text = InstallerText.Get("Restore");

            pathBox.Text = selectedRoot ?? InstallerText.Get("NoDirSelected");
            pathBox.SelectionLength = 0;
            pathBox.SelectionStart = 0;
            foreach (KeyValuePair<string, Label> pair in moduleNameLabels) {
                pair.Value.Text = InstallerText.Get("Mod_" + pair.Key, pair.Key);
            }

            if (LastResult == null && engine == null) {
                status.ForeColor = TextMuted;
                status.Text = InstallerText.Get("SelectFolderPrompt");
            }

            RenderResult(LastResult);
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
                    pathBox.SelectionLength = 0;
                    pathBox.SelectionStart = 0;
                    InstallerSettings.SaveFields(null, selectedRoot);
                    Start("Inspect");
                }
                catch (Exception ex) {
                    status.ForeColor = StatusRed;
                    string errKey = ex.Data != null ? (ex.Data["ErrorKey"] as string) : null;
                    status.Text = !String.IsNullOrEmpty(errKey)
                        ? InstallerText.Get(errKey, ex.Message)
                        : (ex is InvalidDataException ? InstallerText.Get("ErrNotIstaDir") : ex.Message);
                }
            }
        }

        private Button FlatButton(string text, bool primary)
        {
            Button button = new Button {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                FlatStyle = FlatStyle.Flat,
                Font = MakeFont(Font, FontStyle.Bold)
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = primary ? PrimaryHover : SecondaryHover;
            button.FlatAppearance.MouseDownBackColor = primary ? PrimaryDown : SecondaryDown;
            Action syncState = delegate {
                button.BackColor = !button.Enabled ? DisabledBg : (primary ? PrimaryBlue : Color.White);
                button.ForeColor = !button.Enabled ? DisabledFg : (primary ? Color.White : TextPrimary);
            };
            button.EnabledChanged += delegate { syncState(); };
            syncState();
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (engine != null) engine.Dispose();
                toolTip.Dispose();
                for (int i = 0; i < ownedFonts.Count; i++) {
                    if (ownedFonts[i] != null) ownedFonts[i].Dispose();
                }
                ownedFonts.Clear();
            }
            base.Dispose(disposing);
        }

        internal void Start(string action)
        {
            if (Busy || engine == null) return;
            Busy = true;
            langToggle.Enabled = headerClose.Enabled = browse.Enabled = install.Enabled = restore.Enabled = false;
            status.ForeColor = TextMuted;
            status.Text = action == "Apply" ? InstallerText.Get("Applying") :
                action == "Revert" ? InstallerText.Get("Reverting") : InstallerText.Get("Checking");

            InstallerEngine activeEngine = engine;
            BackgroundWorker worker = new BackgroundWorker();
            worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = activeEngine.Execute(action); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                Busy = false;
                langToggle.Enabled = headerClose.Enabled = browse.Enabled = true;
                if (e.Error == null) {
                    LastResult = (OperationResult)e.Result;
                } else {
                    LastResult = OperationResult.Failure(InstallerText.Get("ErrGeneric"), "ErrGeneric");
                    LastResult.error = e.Error.Message;
                }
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
                    lbl.ForeColor = TextMuted;
                }
                return;
            }
            versionLabel.Text = String.IsNullOrWhiteSpace(res.istaVersion) ? "" : res.istaVersion;
            if (!String.IsNullOrEmpty(res.messageKey))
                status.Text = InstallerText.Get(res.messageKey, res.message);
            else
                status.Text = res.message ?? "";
            status.ForeColor = res.ok ? StatusGreen : StatusRed;

            Dictionary<string, ModuleReport> map = new Dictionary<string, ModuleReport>();
            if (res.modules != null) {
                foreach (ModuleReport mr in res.modules) if (mr != null && mr.id != null) map[mr.id] = mr;
            }
            foreach (KeyValuePair<string, Label> pair in moduleStatusLabels) {
                ModuleReport mr;
                if (!map.TryGetValue(pair.Key, out mr)) {
                    pair.Value.Text = "—";
                    pair.Value.ForeColor = TextMuted;
                } else if (mr.status == "Applied") {
                    pair.Value.Text = InstallerText.Get("ModApplied");
                    pair.Value.ForeColor = StatusGreen;
                } else if (mr.status == "Unsupported") {
                    pair.Value.Text = InstallerText.Get("ModUnsupported");
                    pair.Value.ForeColor = StatusRed;
                } else {
                    pair.Value.Text = InstallerText.Get("ModNotPresent");
                    pair.Value.ForeColor = TextMuted;
                }
            }
        }

        private void ShowNotices()
        {
            using (Font titleFont = new Font(Font.FontFamily, 10.5f, FontStyle.Bold))
            using (Font closeFont = new Font(Font.FontFamily, 11.5f, FontStyle.Bold))
            using (Font boxFont = new Font("Consolas", 9.5f))
            using (Form noticeForm = new Form {
                FormBorderStyle = FormBorderStyle.None,
                Text = InstallerText.Get("Notices"),
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(640, 440),
                BackColor = CanvasGray,
                ForeColor = TextPrimary,
                Font = Font,
                KeyPreview = true
            }) {
                noticeForm.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) noticeForm.Close(); };
                TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                TableLayoutPanel bar = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = NavyHeader, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
                Label barTitle = new Label {
                    Dock = DockStyle.Fill, Text = InstallerText.Get("Notices"),
                    Font = titleFont,
                    ForeColor = Color.White, Padding = new Padding(16, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft
                };
                MouseEventHandler dragNotice = delegate(object s, MouseEventArgs e) {
                    if (e.Button != MouseButtons.Left) return;
                    ReleaseCapture();
                    SendMessage(noticeForm.Handle, 0xA1, 0x2, 0);
                };
                barTitle.MouseDown += dragNotice;
                bar.MouseDown += dragNotice;
                bar.Controls.Add(barTitle, 0, 0);

                Button barClose = new Button {
                    Text = "×",
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    ForeColor = Color.White,
                    BackColor = NavyHeader,
                    Margin = Padding.Empty,
                    Font = closeFont,
                    TabStop = false
                };
                barClose.FlatAppearance.BorderSize = 0;
                barClose.FlatAppearance.MouseOverBackColor = StatusRed;
                barClose.FlatAppearance.MouseDownBackColor = CloseDown;
                barClose.Click += delegate { noticeForm.Close(); };
                bar.Controls.Add(barClose, 1, 0);
                grid.Controls.Add(bar, 0, 0);

                Panel textWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16), Margin = new Padding(16) };
                EmbeddedFile file = Array.Find(PayloadCatalog.Files, f => f.Name == "THIRD-PARTY-NOTICES.txt");
                TextBox box = new TextBox {
                    Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, TabStop = false,
                    BackColor = Color.White, ForeColor = TextPrimary,
                    ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
                    Font = boxFont, Text = Encoding.UTF8.GetString(PackageWorkspace.Resource(file))
                };
                textWrap.Controls.Add(box);
                grid.Controls.Add(textWrap, 0, 1);
                noticeForm.Controls.Add(grid);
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
