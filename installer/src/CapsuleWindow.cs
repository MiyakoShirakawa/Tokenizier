using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using Bridge.IstaManualAuth;

namespace Bridge.SfaPatch
{
    internal static class DpiHelper
    {
        private const int LogPixelsX = 88;

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        internal static int GetSystemDpi()
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return 96;
            try {
                int dpi = GetDeviceCaps(hdc, LogPixelsX);
                return dpi >= 96 ? dpi : 96;
            }
            finally {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }

        internal static float GetScaleFactor()
        {
            return GetSystemDpi() / 96f;
        }

        internal static int Scale(int px, float scale)
        {
            if (px == 0 || Math.Abs(scale - 1f) < 0.001f) return px;
            return (int)Math.Round(px * scale, MidpointRounding.AwayFromZero);
        }

        internal static Size ScaleSize(int width, int height, float scale)
        {
            return new Size(Scale(width, scale), Scale(height, scale));
        }

        internal static Padding ScalePadding(int left, int top, int right, int bottom, float scale)
        {
            return new Padding(Scale(left, scale), Scale(top, scale), Scale(right, scale), Scale(bottom, scale));
        }

        internal static Rectangle ClampToWorkingArea(Rectangle windowBounds, Rectangle workingArea)
        {
            int width = Math.Min(windowBounds.Width, Math.Max(1, workingArea.Width));
            int height = Math.Min(windowBounds.Height, Math.Max(1, workingArea.Height));
            int maxX = workingArea.Right - width;
            int maxY = workingArea.Bottom - height;
            int x = windowBounds.X;
            int y = windowBounds.Y;
            if (maxX < workingArea.Left) x = workingArea.Left;
            else x = Math.Max(workingArea.Left, Math.Min(x, maxX));
            if (maxY < workingArea.Top) y = workingArea.Top;
            else y = Math.Max(workingArea.Top, Math.Min(y, maxY));
            return new Rectangle(x, y, windowBounds.Width, windowBounds.Height);
        }

        internal static Rectangle CenterInWorkingArea(Size windowSize, Rectangle workingArea)
        {
            int x = workingArea.Left + (workingArea.Width - windowSize.Width) / 2;
            int y = workingArea.Top + (workingArea.Height - windowSize.Height) / 2;
            return ClampToWorkingArea(new Rectangle(x, y, windowSize.Width, windowSize.Height), workingArea);
        }

        internal static Point PlaceCapsuleTopRight(Size capsuleSize, Rectangle workingArea, int rightMargin, int topMargin)
        {
            int x = workingArea.Right - capsuleSize.Width - rightMargin;
            int y = workingArea.Top + topMargin;
            return ClampToWorkingArea(new Rectangle(x, y, capsuleSize.Width, capsuleSize.Height), workingArea).Location;
        }

        internal static Rectangle GetCursorWorkingArea()
        {
            Screen screen = null;
            try { screen = Screen.FromPoint(Cursor.Position); }
            catch (Exception) { }
            if (screen == null) {
                try { screen = Screen.PrimaryScreen; }
                catch (Exception) { }
            }
            return screen != null ? screen.WorkingArea : new Rectangle(0, 0, 1024, 768);
        }

        internal static Rectangle GetBestWorkingAreaForWindow(Rectangle currentBounds, bool forceCursorScreen)
        {
            if (forceCursorScreen || currentBounds.Width <= 0 || currentBounds.Height <= 0) {
                return GetCursorWorkingArea();
            }
            try {
                Screen[] screens = Screen.AllScreens;
                int minOverlapW = Math.Min(64, Math.Max(1, currentBounds.Width / 2));
                int minOverlapH = Math.Min(24, Math.Max(1, currentBounds.Height / 2));
                for (int i = 0; i < screens.Length; i++) {
                    Rectangle inter = Rectangle.Intersect(currentBounds, screens[i].WorkingArea);
                    if (inter.Width >= minOverlapW && inter.Height >= minOverlapH) {
                        return Screen.FromRectangle(currentBounds).WorkingArea;
                    }
                }
            }
            catch (Exception) { }
            return GetCursorWorkingArea();
        }
    }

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
        private const uint ProcessQueryInformation = 0x0400;
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint TokenDuplicate = 0x0002;
        private const uint TokenQuery = 0x0008;
        private const uint PrimaryTokenMinimalAccess = 0x018B;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public uint dwProcessId;
            public uint dwThreadId;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DuplicateTokenEx(
            IntPtr hExistingToken,
            uint dwDesiredAccess,
            IntPtr lpTokenAttributes,
            int ImpersonationLevel,
            int TokenType,
            out IntPtr phNewToken);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessWithTokenW(
            IntPtr hToken,
            uint dwLogonFlags,
            string lpApplicationName,
            string lpCommandLine,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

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
                string workingDir = Path.GetDirectoryName(exePath);
                if (WorkbenchStorage.IsAdministrator()) {
                    Process shellStarted = TryStartViaDesktopShellToken(exePath, workingDir);
                    if (shellStarted != null) {
                        return new RealIstaProcessWatcher(shellStarted);
                    }
                }
                ProcessStartInfo psi = new ProcessStartInfo {
                    FileName = exePath,
                    WorkingDirectory = workingDir,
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

        private static Process TryStartViaDesktopShellToken(string exePath, string workingDir)
        {
            IntPtr hShellProcess = IntPtr.Zero;
            IntPtr hShellToken = IntPtr.Zero;
            IntPtr hPrimaryToken = IntPtr.Zero;
            PROCESS_INFORMATION pi = new PROCESS_INFORMATION();
            try {
                IntPtr shellWnd = GetShellWindow();
                if (shellWnd == IntPtr.Zero) return null;
                uint shellPid;
                GetWindowThreadProcessId(shellWnd, out shellPid);
                if (shellPid == 0 || shellPid == (uint)Process.GetCurrentProcess().Id) return null;

                hShellProcess = OpenProcess(ProcessQueryInformation, false, shellPid);
                if (hShellProcess == IntPtr.Zero) {
                    hShellProcess = OpenProcess(ProcessQueryLimitedInformation, false, shellPid);
                }
                if (hShellProcess == IntPtr.Zero) return null;

                if (!OpenProcessToken(hShellProcess, TokenDuplicate | TokenQuery, out hShellToken) || hShellToken == IntPtr.Zero) {
                    return null;
                }
                if (!DuplicateTokenEx(hShellToken, PrimaryTokenMinimalAccess, IntPtr.Zero, 2, 1, out hPrimaryToken) || hPrimaryToken == IntPtr.Zero) {
                    return null;
                }

                STARTUPINFO si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                string cmdLine = "\"" + exePath + "\"";
                if (!CreateProcessWithTokenW(hPrimaryToken, 0, exePath, cmdLine, 0, IntPtr.Zero, workingDir, ref si, out pi)) {
                    return null;
                }
                return Process.GetProcessById((int)pi.dwProcessId);
            }
            catch (Exception) {
                return null;
            }
            finally {
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                if (hPrimaryToken != IntPtr.Zero) CloseHandle(hPrimaryToken);
                if (hShellToken != IntPtr.Zero) CloseHandle(hShellToken);
                if (hShellProcess != IntPtr.Zero) CloseHandle(hShellProcess);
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

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private readonly IIstaProcessWatcher watcher;
        private readonly Timer pollTimer;
        private readonly ToolTip toolTip = new ToolTip();
        private readonly Label dotLabel;
        private readonly Label statusLabel;
        private readonly Button expandButton;
        private readonly Font dotFont;
        private readonly Font textFont;
        private readonly Font buttonFont;
        private readonly float dpiScale;

        internal event EventHandler ExpandRequested;
        internal event EventHandler IstaExited;

        internal WorkbenchProcessStatus LastStatus { get; private set; }
        internal bool ExitedWithIsta { get; private set; }

        internal CapsuleWindow(IIstaProcessWatcher watcher, int pollIntervalMs = 1000)
            : this(watcher, pollIntervalMs, Rectangle.Empty)
        {
        }

        internal CapsuleWindow(IIstaProcessWatcher watcher, int pollIntervalMs, Rectangle referenceBounds)
        {
            if (watcher == null) throw new ArgumentNullException("watcher");
            this.watcher = watcher;
            this.dpiScale = DpiHelper.GetScaleFactor();

            try { WorkbenchStorage.SweepStaleRuntimeStatuses(); }
            catch (Exception) { }

            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            Size capSize = DpiHelper.ScaleSize(340, 44, dpiScale);
            ClientSize = capSize;
            MinimumSize = capSize;
            MaximumSize = capSize;
            BackColor = NavyBg;
            ForeColor = Color.White;

            Rectangle area = !referenceBounds.IsEmpty
                ? DpiHelper.GetBestWorkingAreaForWindow(referenceBounds, false)
                : DpiHelper.GetCursorWorkingArea();
            Location = DpiHelper.PlaceCapsuleTopRight(capSize, area, DpiHelper.Scale(20, dpiScale), DpiHelper.Scale(16, dpiScale));

            dotFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            textFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            buttonFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);

            TableLayoutPanel layout = new TableLayoutPanel {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = NavyBg,
                Padding = DpiHelper.ScalePadding(10, 6, 8, 6, dpiScale),
                Margin = Padding.Empty
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiHelper.Scale(20, dpiScale)));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiHelper.Scale(68, dpiScale)));

            dotLabel = new Label {
                Text = "●",
                Dock = DockStyle.Fill,
                ForeColor = StatusGreenDot,
                Font = dotFont,
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false
            };
            statusLabel = new Label {
                Dock = DockStyle.Fill,
                ForeColor = Color.White,
                Font = textFont,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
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
                Margin = DpiHelper.ScalePadding(6, 2, 0, 2, dpiScale),
                TabStop = false,
                UseMnemonic = false
            };
            expandButton.FlatAppearance.BorderSize = 0;
            expandButton.FlatAppearance.MouseOverBackColor = NavyButtonHover;
            expandButton.FlatAppearance.MouseDownBackColor = NavyButtonHover;
            expandButton.Click += delegate {
                EventHandler handler = ExpandRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            layout.Controls.Add(dotLabel, 0, 0);
            layout.Controls.Add(statusLabel, 1, 0);
            layout.Controls.Add(expandButton, 2, 0);
            Controls.Add(layout);

            pollTimer = new Timer { Interval = pollIntervalMs > 0 ? pollIntervalMs : 1000 };
            pollTimer.Tick += delegate { PollTick(); };

            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            ApplyLocalization();
            PollTick();

            Shown += delegate {
                EnsureVisibleOnScreen();
                if (!ExitedWithIsta) pollTimer.Start();
            };
            FormClosing += delegate { pollTimer.Stop(); };
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired) {
                try { BeginInvoke((Action)EnsureVisibleOnScreen); }
                catch (Exception) { }
            } else {
                EnsureVisibleOnScreen();
            }
        }

        internal void EnsureVisibleOnScreen()
        {
            if (IsDisposed) return;
            Rectangle area = DpiHelper.GetBestWorkingAreaForWindow(Bounds, false);
            Rectangle clamped = DpiHelper.ClampToWorkingArea(Bounds, area);
            if (clamped.Location != Location) {
                Location = clamped.Location;
            }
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
            string kind = LastStatus != null && !String.IsNullOrEmpty(LastStatus.LastKind)
                ? InstallerText.LocalizeRuntimeKind(LastStatus.LastKind)
                : String.Empty;
            if (!String.IsNullOrEmpty(vin)) {
                string tail = vin.Length > 7 ? vin.Substring(vin.Length - 7) : vin;
                string core = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("CapsuleRunningVin"), tail, count);
                statusLabel.Text = String.IsNullOrEmpty(kind) ? core : (core + " · " + kind);
                toolTip.SetToolTip(statusLabel, vin + (String.IsNullOrEmpty(kind) ? "" : " · " + kind));
            } else {
                statusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("CapsuleRunning"), count);
                toolTip.SetToolTip(statusLabel, String.Empty);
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
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                pollTimer.Stop();
                pollTimer.Dispose();
                toolTip.Dispose();
                dotFont.Dispose();
                textFont.Dispose();
                buttonFont.Dispose();
                watcher.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
