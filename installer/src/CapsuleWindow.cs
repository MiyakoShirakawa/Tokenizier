using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Bridge.IstaManualAuth;

namespace Bridge.SfaPatch
{
    internal interface IIstaProcessWatcher : IDisposable
    {
        bool IsRunning { get; }
        int ProcessId { get; }
    }

    internal interface IIstaLauncher
    {
        IIstaProcessWatcher LaunchOrAttach(string istaRoot, out string errorKey);
    }

    internal sealed class RealIstaProcessWatcher : IIstaProcessWatcher
    {
        private Process process;
        private readonly int processId;

        internal RealIstaProcessWatcher(Process process)
        {
            if (process == null) throw new ArgumentNullException("process");
            this.process = process;
            this.processId = process.Id;
        }

        public int ProcessId
        {
            get { return processId; }
        }

        public bool IsRunning
        {
            get
            {
                if (process == null) return false;
                try {
                    return !process.HasExited;
                }
                catch (InvalidOperationException) {
                    return false;
                }
                catch (Win32Exception) {
                    return false;
                }
            }
        }

        public void Dispose()
        {
            Process p = process;
            process = null;
            if (p != null) {
                try { p.Dispose(); }
                catch (Exception) { }
            }
        }
    }

    internal sealed class RealIstaLauncher : IIstaLauncher
    {
        public IIstaProcessWatcher LaunchOrAttach(string istaRoot, out string errorKey)
        {
            errorKey = null;
            Process[] running = Process.GetProcessesByName("ISTAGUI");
            Process adopted = null;
            for (int i = 0; i < running.Length; i++) {
                Process p = running[i];
                bool alive = false;
                try { alive = !p.HasExited; }
                catch (Exception) { alive = false; }
                if (adopted == null && alive) {
                    adopted = p;
                } else {
                    try { p.Dispose(); }
                    catch (Exception) { }
                }
            }
            if (adopted != null) {
                return new RealIstaProcessWatcher(adopted);
            }

            if (String.IsNullOrWhiteSpace(istaRoot)) {
                errorKey = "SelectFolderPrompt";
                return null;
            }
            string exePath = Path.Combine(istaRoot, "TesterGUI", "bin", "Release", "ISTAGUI.exe");
            if (!File.Exists(exePath)) {
                errorKey = "ErrIstaExeMissing";
                return null;
            }
            try {
                WorkbenchStorage.RejectReparseAncestors(exePath);
                ProcessStartInfo psi = new ProcessStartInfo {
                    FileName = exePath,
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = false
                };
                Process started = Process.Start(psi);
                if (started == null) {
                    errorKey = "ErrIstaLaunchFailed";
                    return null;
                }
                return new RealIstaProcessWatcher(started);
            }
            catch (Exception) {
                errorKey = "ErrIstaLaunchFailed";
                return null;
            }
        }
    }

    internal sealed class CapsuleWindow : Form
    {
        private static readonly Color NavyBg = Color.FromArgb(20, 43, 69);
        private static readonly Color NavyBorder = Color.FromArgb(46, 78, 114);
        private static readonly Color NavyButtonBg = Color.FromArgb(30, 59, 92);
        private static readonly Color NavyButtonHover = Color.FromArgb(28, 105, 212);
        private static readonly Color StatusGreenDot = Color.FromArgb(52, 211, 153);
        private static readonly Color StatusRedHover = Color.FromArgb(180, 35, 24);
        private static readonly Color CloseDown = Color.FromArgb(146, 27, 18);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private readonly IIstaProcessWatcher watcher;
        private readonly Timer pollTimer;
        private readonly Label dotLabel;
        private readonly Label statusLabel;
        private readonly Button expandButton;
        private readonly Button closeButton;
        private readonly Font dotFont;
        private readonly Font textFont;
        private readonly Font buttonFont;
        private readonly Font closeFont;

        internal event EventHandler ExpandRequested;
        internal event EventHandler IstaExited;

        internal WorkbenchProcessStatus LastStatus { get; private set; }
        internal bool ExitedWithIsta { get; private set; }

        internal CapsuleWindow(IIstaProcessWatcher watcher, int pollIntervalMs = 1000)
        {
            if (watcher == null) throw new ArgumentNullException("watcher");
            this.watcher = watcher;

            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(340, 44);
            MinimumSize = new Size(340, 44);
            MaximumSize = new Size(340, 44);
            BackColor = NavyBg;
            ForeColor = Color.White;

            Rectangle area = Screen.PrimaryScreen != null
                ? Screen.PrimaryScreen.WorkingArea
                : new Rectangle(0, 0, 1024, 768);
            Location = new Point(Math.Max(0, area.Right - 340 - 20), Math.Max(0, area.Top + 16));

            dotFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            textFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            buttonFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
            closeFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);

            TableLayoutPanel layout = new TableLayoutPanel {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = NavyBg,
                Padding = new Padding(10, 6, 6, 6),
                Margin = Padding.Empty
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));

            dotLabel = new Label {
                Text = "●",
                Dock = DockStyle.Fill,
                ForeColor = StatusGreenDot,
                Font = dotFont,
                TextAlign = ContentAlignment.MiddleCenter
            };
            statusLabel = new Label {
                Dock = DockStyle.Fill,
                ForeColor = Color.White,
                Font = textFont,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };

            dotLabel.MouseDown += BeginDrag;
            statusLabel.MouseDown += BeginDrag;
            layout.MouseDown += BeginDrag;

            expandButton = new Button {
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = NavyButtonBg,
                ForeColor = Color.White,
                Font = buttonFont,
                Margin = new Padding(4, 2, 4, 2),
                TabStop = false
            };
            expandButton.FlatAppearance.BorderSize = 0;
            expandButton.FlatAppearance.MouseOverBackColor = NavyButtonHover;
            expandButton.FlatAppearance.MouseDownBackColor = NavyButtonHover;
            expandButton.Click += delegate {
                EventHandler handler = ExpandRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            closeButton = new Button {
                Text = "×",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = NavyBg,
                ForeColor = Color.White,
                Font = closeFont,
                Margin = new Padding(0, 2, 0, 2),
                TabStop = false
            };
            closeButton.FlatAppearance.BorderSize = 0;
            closeButton.FlatAppearance.MouseOverBackColor = StatusRedHover;
            closeButton.FlatAppearance.MouseDownBackColor = CloseDown;
            closeButton.Click += delegate {
                EventHandler handler = ExpandRequested;
                if (handler != null) handler(this, EventArgs.Empty);
                else Close();
            };

            layout.Controls.Add(dotLabel, 0, 0);
            layout.Controls.Add(statusLabel, 1, 0);
            layout.Controls.Add(expandButton, 2, 0);
            layout.Controls.Add(closeButton, 3, 0);
            Controls.Add(layout);

            pollTimer = new Timer { Interval = pollIntervalMs > 0 ? pollIntervalMs : 1000 };
            pollTimer.Tick += delegate { PollTick(); };

            ApplyLocalization();
            PollTick();

            Shown += delegate { if (!ExitedWithIsta) pollTimer.Start(); };
            FormClosing += delegate { pollTimer.Stop(); };
        }

        internal void ApplyLocalization()
        {
            Text = InstallerText.Get("Title");
            expandButton.Text = InstallerText.Get("CapsuleExpandBtn");
            RenderStatusText();
        }

        internal void PollNowForTest()
        {
            PollTick();
        }

        private void PollTick()
        {
            if (IsDisposed) return;
            if (!watcher.IsRunning) {
                pollTimer.Stop();
                WorkbenchRuntimeStatus.CleanupForProcess(watcher.ProcessId);
                ExitedWithIsta = true;
                EventHandler handler = IstaExited;
                if (handler != null) handler(this, EventArgs.Empty);
                Close();
                return;
            }
            LastStatus = WorkbenchRuntimeStatus.ReadForProcess(watcher.ProcessId);
            RenderStatusText();
        }

        private void RenderStatusText()
        {
            int count = LastStatus != null ? LastStatus.AutoFeedCount : 0;
            string vin = LastStatus != null && !String.IsNullOrEmpty(LastStatus.Vin)
                ? LastStatus.Vin
                : String.Empty;
            if (!String.IsNullOrEmpty(vin)) {
                string tail = vin.Length > 7 ? vin.Substring(vin.Length - 7) : vin;
                statusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("CapsuleRunningVin"), tail, count);
            } else {
                statusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("CapsuleRunning"), count);
            }
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(NavyBorder, 1)) {
                e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                pollTimer.Stop();
                pollTimer.Dispose();
                dotFont.Dispose();
                textFont.Dispose();
                buttonFont.Dispose();
                closeFont.Dispose();
                watcher.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
