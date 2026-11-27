using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Bridge.IstaManualAuth;

internal static class UiSmoke
{
    private static string root;
    private static Exception failure;
    private static IEnumerable<DependencyObject> Children(DependencyObject item)
    {
        yield return item;
        foreach (object child in LogicalTreeHelper.GetChildren(item)) {
            DependencyObject dependency = child as DependencyObject;
            if (dependency != null) foreach (DependencyObject nested in Children(dependency)) yield return nested;
        }
    }
    private static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    private static void Click(Window window, string label)
    {
        Button button = Children(window).OfType<Button>().Single(b => Convert.ToString(b.Content) == label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static AuthRequest Request(bool large)
    {
        string text = "{\"vin17\":\"TEST0000000000000\",\"publicKey\":\"AA==\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"request\":\"" + (large ? new String('X', 8000) : "synthetic UI check") + "\"}";
        return AuthRequest.Create("Sec4Diag", text, Encoding.UTF8.GetBytes(text), "TEST0000000000000", "request.json");
    }
    private static void CaptureWindow(AuthWindow window, string name)
    {
        window.UpdateLayout();
        int width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth > 0 ? window.ActualWidth : window.Width));
        int height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight > 0 ? window.ActualHeight : window.Height));
        UIElement content = window.Content as UIElement;
        if (content != null) {
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
        }
        System.Windows.Media.DrawingVisual dv = new System.Windows.Media.DrawingVisual();
        using (System.Windows.Media.DrawingContext dc = dv.RenderOpen()) {
            dc.DrawRectangle(window.Background ?? System.Windows.Media.Brushes.White, null, new Rect(0, 0, width, height));
            if (content != null) {
                System.Windows.Media.VisualBrush vb = new System.Windows.Media.VisualBrush(content) { Stretch = System.Windows.Media.Stretch.None };
                dc.DrawRectangle(vb, null, new Rect(0, 0, width, height));
            }
        }
        RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(dv);
        PngBitmapEncoder encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(Path.Combine(root, name + ".png"))) encoder.Save(file);
    }

    private static void RunWindow(bool save, bool large, bool screenshot)
    {
        Strings.CurrentLanguage = UiLanguage.ZhCn;
        UserSettings testSettings = new UserSettings { Language = "zh-CN", TimeoutSeconds = 600, WatchEnabled = false };
        AuthRequest request = Request(large);
        if (!large && save) {
            UserSettings enSettings = new UserSettings { Language = "en-US", TimeoutSeconds = 600, WatchEnabled = false };
            AuthWindow enProbe = new AuthWindow(request, new CaptureStore(Path.Combine(root, "sessions-lang")),
                delegate(string text) { return new PreparedReply(); },
                CancellationToken.None, AuthWindow.ReplyTimeout, enSettings);
            Assert(enProbe.ShowInTaskbar, "AuthWindow enables ShowInTaskbar by default");
            Assert(enProbe.Title == "SFA Security Auth", "AuthWindow initializes language from explicit UserSettings");
            enProbe.Close();
            Strings.CurrentLanguage = UiLanguage.ZhCn;
            Rect negArea = new Rect(2560, -557, 1440, 2520);
            Rect negClamped = AuthWindow.ClampDipRectToWorkingArea(new Rect(2700, -500, 820, 540), negArea);
            Assert(Math.Abs(negClamped.Left - 2700) < 0.1 && Math.Abs(negClamped.Top - (-500)) < 0.1,
                "ClampDipRectToWorkingArea preserves negative monitor Y coordinates");
            Rect rescued = AuthWindow.ClampDipRectToWorkingArea(new Rect(-5000, -4000, 820, 540), negArea);
            Assert(Math.Abs(rescued.Left - 2560) < 0.1 && Math.Abs(rescued.Top - (-557)) < 0.1,
                "ClampDipRectToWorkingArea rescues off-screen AuthWindow into working area");
        }
        AuthWindow window = new AuthWindow(request, new CaptureStore(Path.Combine(root, "sessions")),
            delegate(string text) { return new PreparedReply { CertificatePayload = ReplyAdapter.ParseSec4DiagPayload(request, text, "CaSubCa") }; },
            CancellationToken.None, AuthWindow.ReplyTimeout, testSettings);
        Assert(window.ShowInTaskbar, "AuthWindow keeps ShowInTaskbar true");
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.Topmost = true;
        if (large) { window.Width = window.MinWidth; window.Height = window.MinHeight; }
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += async delegate {
            timer.Stop();
            try {
                await System.Threading.Tasks.Task.Delay(200);
                Assert(window.WindowStyle == WindowStyle.None && window.ResizeMode == ResizeMode.NoResize, "auth window uses borderless popup style");
                var images = Children(window).OfType<Image>().ToArray();
                if (large) {
                    Assert(images.Length == 3, "oversize QR shows only 3 brand logos and fallback text");
                    Assert(Children(window).OfType<TextBlock>().Any(t => t.Text.Contains("请求过大")), "oversize QR directs copy or export");
                } else {
                    Assert(images.Length == 4, "native WPF QR image and 3 vector brand logos are visible without WebView2");
                    Image qrImg = images.FirstOrDefault(im => im.Source is BitmapSource);
                    Assert(qrImg != null && ((BitmapSource)qrImg.Source).PixelWidth > 0, "native WPF QR bitmap renders with positive dimensions");
                }

                Button saveButton = Children(window).OfType<Button>().Single(b => Convert.ToString(b.Content) == "提交");
                TextBox reply = Children(window).OfType<TextBox>().Single();
                Assert(window.Title == "SFA 安全令牌认证", "window title matches SFA workflow");
                TextBlock waiting = Children(window).OfType<TextBlock>().Single(t => t.Text == "等待回复");
                Assert(waiting.FontWeight == FontWeights.Bold, "waiting status uses bold type");
                Assert(Children(window).OfType<TextBlock>().Any(t => System.Text.RegularExpressions.Regex.IsMatch(t.Text, @"^\d{2}:\d{2}$")), "live MM:SS countdown timer is displayed");
                Assert(!Children(window).OfType<TextBlock>().Any(t => t.Text.Contains("拖入此处")), "no explanatory drop hint prose is shown");
                Assert(Children(window).OfType<TextBlock>().Any(t => t.Text == "1. 发送请求") &&
                       Children(window).OfType<TextBlock>().Any(t => t.Text == "2. 拖入回复") &&
                       Children(window).OfType<TextBlock>().Any(t => t.Text == "3. 核对提交"),
                    "3-step drag-drop cards show localized step headers");
                Assert(Children(window).OfType<TextBlock>().Any(t => t.Text == "待导入"), "default plain overlay hides raw JSON waiting state");
                Assert(reply.Visibility == Visibility.Collapsed, "raw JSON editor collapsed by default");
                Click(window, "原文");
                window.UpdateLayout();
                Assert(reply.Visibility == Visibility.Visible && reply.ActualWidth > 240 && reply.ActualHeight >= 200, "raw toggle reveals usable reply editor at dialog size");
                Click(window, "原文");
                window.UpdateLayout();
                Assert(!saveButton.IsEnabled, "blank reply cannot submit");

                Click(window, "文/A");
                Assert(window.Title == "SFA Security Auth" && UserSettings.Load().Language == "en-US", "文/A click 1 switches dialog to English and saves");
                Click(window, "文/A");
                Assert(window.Title == "SFA セキュリティ認証" && UserSettings.Load().Language == "ja-JP", "文/A click 2 switches dialog to Japanese and saves");
                Click(window, "文/A");
                Assert(window.Title == "SFA 安全令牌认证" && UserSettings.Load().Language == "zh-CN", "文/A click 3 restores dialog to Simplified Chinese and saves");

                if (screenshot) CaptureWindow(window, "waiting");
                reply.Text = " \r\n "; Assert(!saveButton.IsEnabled, "whitespace reply cannot submit");
                reply.Text = "  示例 +/=\r\n完整回复  ";
                Assert(saveButton.IsEnabled, "manual reply enables save");
                Click(window, "提交");
                Assert(window.IsVisible && window.Outcome.Action == CaptureAction.Cancelled && !Directory.Exists(Path.Combine(root, "sessions", request.RequestId)), "invalid reply stays open without persistence or delivery");
                Assert(waiting.Foreground == AuthStatus.Error && waiting.FontWeight == FontWeights.Bold, "format failure status is bold red");
                if (screenshot) CaptureWindow(window, "invalid-reply");

                reply.Text = " {\"vin17\":\"TEST0000000000000\",\"certificate\":\"AA==\",\"certificateChain\":[\"AQ==\"]} \r\n";
                bool copied = false;
                for (int attempt = 0; attempt < 20 && !copied; attempt++) {
                    Click(window, "复制");
                    string clipText = null;
                    try { clipText = Clipboard.GetText(); }
                    catch (System.Runtime.InteropServices.ExternalException) { }
                    if (String.IsNullOrEmpty(clipText)) ClipboardHelper.TryGetText(out clipText);
                    copied = clipText == request.Payload;
                    if (!copied) await System.Threading.Tasks.Task.Delay(100);
                }
                Assert(copied, "copy exports complete request text");
                if (screenshot) {
                    CaptureWindow(window, "popup");
                    Click(window, "原文");
                    window.UpdateLayout();
                    CaptureWindow(window, "popup-raw");
                    Click(window, "原文");
                    window.UpdateLayout();
                }
                if (save) {
                    string expected = reply.Text;
                    Click(window, "提交");
                    Assert(window.Outcome.Action == CaptureAction.Saved, "save closes dialog with saved state");
                    Assert(window.Outcome.Reply != null && window.Outcome.Reply.CertificatePayload != null, "saved outcome contains prepared Sec4Diag payload");
                    string session = window.Outcome.SessionDirectory;
                    byte[] entropy;
                    using (SHA256 sha = SHA256.Create()) entropy = sha.ComputeHash(Encoding.UTF8.GetBytes("Bridge.IstaManualAuth.Reply.v3\n" + request.RequestId + "\n" + request.RequestSha256));
                    string actual = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(session, "reply.dpapi")), entropy, DataProtectionScope.CurrentUser));
                    Assert(actual == expected, "UI reply reaches encrypted store intact");
                    Assert(RequestHistoryStore.ListRecent().Any(r => r.Vin == request.Vin && r.Kind == request.Kind),
                        "AuthWindow OnLoaded records request in RequestHistoryStore");
                } else {
                    Click(window, "取消");
                    Assert(window.Outcome.Action == CaptureAction.Cancelled, "cancel closes without authorizing");
                    Assert(!Directory.Exists(Path.Combine(root, "sessions", request.RequestId)), "cancel does not create a reply session");
                }
            }
            catch (Exception error) { failure = error; window.Close(); }
        };
        window.Loaded += delegate { timer.Start(); };
        window.ShowDialog();
        timer.Stop();
        if (failure != null) throw failure;
    }

    private static void RunWatchFolderZipIngest()
    {
        VehicleBagStore.ClearBag("TEST0000000000000");
        Strings.CurrentLanguage = UiLanguage.ZhCn;
        string watchDir = Path.Combine(root, "watch-folder");
        Directory.CreateDirectory(watchDir);
        string reqText = "{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
        AuthRequest request = AuthRequest.Create("SecureToken", reqText, Encoding.UTF8.GetBytes(reqText), "TEST0000000000000", "TokenRequest.json");
        UserSettings settings = new UserSettings { Language = "zh-CN", WatchEnabled = true, WatchDirectory = watchDir, AutoExportToWatch = true, TimeoutSeconds = 60 };
        AuthWindow window = new AuthWindow(request, new CaptureStore(Path.Combine(root, "watch-sessions")),
            delegate(string text) { return new PreparedReply { TokenBytes = ReplyAdapter.ParseToken(request, text) }; },
            CancellationToken.None, TimeSpan.FromSeconds(15), settings);
        Exception watchFailure = null;
        DispatcherTimer driver = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        int stage = 0;
        driver.Tick += delegate {
            try {
                if (stage == 0) {
                    Assert(File.Exists(Path.Combine(watchDir, "TokenRequest.json")), "watch folder auto-exports request without re-ingesting it");
                    File.WriteAllText(Path.Combine(watchDir, "wrong-vin.json"), "{\"VIN17\":\"OTHER000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[]}");
                    stage = 1;
                } else if (stage == 1) {
                    Assert(window.IsVisible, "non-matching file in watch folder leaves window open");
                    string zipPath = Path.Combine(watchDir, "reply.zip");
                    using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) {
                        ZipArchiveEntry entry = zip.CreateEntry("token_response.json");
                        using (StreamWriter sw = new StreamWriter(entry.Open(), new UTF8Encoding(false))) {
                            sw.Write("{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"99\",\"TokenRaw\":\"0xABCD\",\"SigningCert\":\"0xEF01\"}]}");
                        }
                    }
                    driver.Stop();
                }
            }
            catch (Exception ex) { watchFailure = ex; driver.Stop(); window.Close(); }
        };
        DispatcherTimer watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        watchdog.Tick += delegate { watchdog.Stop(); watchFailure = new Exception("Watch folder auto-ingest timed out"); window.Close(); };
        window.Loaded += delegate { driver.Start(); watchdog.Start(); };
        window.ShowDialog();
        driver.Stop(); watchdog.Stop();
        if (watchFailure != null) throw watchFailure;
        Assert(window.Outcome.Action == CaptureAction.Saved, "watch folder auto-ingests matching .zip reply and submits automatically");
        Assert(VehicleBagStore.GetBag("TEST0000000000000") == null, "watch folder auto-ingest does not silently populate VehicleBagStore");
    }

    [STAThread]
    private static int Main()
    {
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        root = Path.Combine(Path.GetTempPath(), "IstaManualAuthUI-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        WorkbenchStorage.OverrideRootForTest = Path.Combine(root, "workbench-storage");
        try {
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            RunWindow(true, false, true);
            RunWindow(false, true, false);
            RunWatchFolderZipIngest();
            RunTokenManualHandoff(false);
            RunTokenManualHandoff(true);
            RunSfaPackageWindow(false);
            RunSfaPackageWindow(true);
            RunSfaPackageWindow(false, true);
            RunSfaPackageWindow(true, true);
            RunCancelledWindow(false);
            RunCancelledWindow(true);
            Assert(AuthWindow.ReplyTimeout == TimeSpan.FromSeconds(600), "reply deadline is 600 seconds");
            RunDeadlineWindow(0);
            RunDeadlineWindow(1);
            RunDeadlineWindow(2);
            RunResultWindow(true, false, false);
            RunResultWindow(false, false, false);
            RunResultWindow(true, true, false);
            RunResultWindow(false, true, false);
            RunResultWindow(false, true, true);
            CapturePhase1Badge("SecureCoding", "{\"fa\":\"<fa/>\",\"calcEcuData\":{\"ecuData\":[{\"btld\":\"btld_00001234_001_001_001\",\"cafd\":[\"cafd_0000aaaa_001_001_001\"]}]}}", "request.json", "authwindow-securecoding");
            CapturePhase1Badge("EcuValidation", "{\"vin\":\"TEST0000000000000\",\"ecuValidationRequest\":[{\"ecu\":\"IPB\"}]}", "ValidationRequest.json", "authwindow-ecuvalidation");
            CapturePhase1Badge("FscActivate", "{\"vin\":\"TEST0000000000000\",\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0001\"},{\"appNo\":\"00A0\",\"upgradeIndex\":\"0001\"}]}", "FscRequest.json", "authwindow-fscactivate");
            CapturePhase1Badge("KdsOffline", "{\"vin17\":\"TEST0000000000000\",\"flow\":\"KdsOffline\"}", "KdsRequest.json", "authwindow-kdsoffline");
            RunKdsMultiJsonStaging();
            app.Shutdown();
            Console.WriteLine("UI smoke passed. Evidence: " + root);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally {
            WorkbenchStorage.OverrideRootForTest = null;
        }
    }

    private static void RunSfaPackageWindow(bool cancel, bool protection = false)
    {
        string fixture = Path.Combine(root, (protection ? "protection-" : "sfa-package-") + cancel); Directory.CreateDirectory(fixture);
        string input = protection ? ProtectionReplyTests.Request : SfaPackageTests.Request;
        string reply = protection ? ProtectionReplyTests.Reply : SfaPackageTests.Reply;
        string source = Path.Combine(fixture, "request.json"); File.WriteAllText(source, input, new UTF8Encoding(false));
        AuthRequest request = protection ? AuthRequest.FromProtectionFile(source) : AuthRequest.FromSfaFile(source);
        CaptureStore store = new CaptureStore(Path.Combine(fixture, "sessions"));
        string result = null; bool cancelled = false;
        try {
            Func<AuthRequest, string, Func<string>, CancellationToken, CaptureStore, EntryPoints.CaptureHandler, string> exchange = protection ?
                (Func<AuthRequest, string, Func<string>, CancellationToken, CaptureStore, EntryPoints.CaptureHandler, string>)EntryPoints.ExchangeProtection : EntryPoints.ExchangeSfa;
            result = exchange(request, source, delegate { return request.Vin; }, CancellationToken.None, store,
                delegate(AuthRequest value, CaptureStore target, Func<string, PreparedReply> prepare) {
                    AuthWindow window = new AuthWindow(value, target, prepare); Exception uiFailure = null;
                    window.Loaded += delegate {
                        try { Children(window).OfType<TextBox>().Single().Text = reply; Click(window, cancel ? "取消" : "提交"); }
                        catch (Exception error) { uiFailure = error; window.Close(); }
                    };
                    window.ShowDialog(); if (uiFailure != null) throw uiFailure; return window.Outcome;
                });
        }
        catch (OperationCanceledException) { cancelled = true; }
        Assert(cancelled == cancel && (cancel ? result == null : result == reply),
            "programming SFA manual window hands off complete text only after submission; cancelled=" + cancel);
        string saved = Path.Combine(fixture, "sessions", request.RequestId);
        Assert(cancel ? !Directory.Exists(saved) : store.ReadReply(request, saved) == reply,
            "programming SFA manual window persists only submitted responses; cancelled=" + cancel);
        if (!cancel) VehicleBagStore.ClearBag(request.Vin);
    }

    private static void RunTokenManualHandoff(bool cancel)
    {
        const string vin = "TEST0000000000000";
        const string input = "{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
        const string reply = "{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
        string fixture = Path.Combine(root, "manual-token-" + cancel);
        Directory.CreateDirectory(fixture);
        string generated = Path.Combine(fixture, "generated-request.json");
        File.WriteAllText(generated, input, new UTF8Encoding(false));
        AuthRequest request = AuthRequest.FromTokenFile(generated);
        string sessions = Path.Combine(fixture, "sessions");
        CaptureStore store = new CaptureStore(sessions);
        object session = new object();
        using (TokenReplyRegistry registry = new TokenReplyRegistry(store, Path.Combine(fixture, "work"))) {
            string export = null;
            bool cancelled = false;
            try {
                export = EntryPoints.ExchangeToken(request, session, delegate { return vin; }, CancellationToken.None, store, registry,
                    delegate(AuthRequest captured, CaptureStore target, Func<string, PreparedReply> prepare) {
                        AuthWindow window = new AuthWindow(captured, target, prepare);
                        Exception uiFailure = null;
                        window.Loaded += delegate {
                            try {
                                TextBox box = Children(window).OfType<TextBox>().Single();
                                if (!cancel) {
                                    box.Text = reply.Replace(vin, "TEST0000000000001");
                                    Click(window, "提交");
                                    Assert(window.IsVisible && !Directory.Exists(Path.Combine(sessions, request.RequestId)),
                                        "manual SFA rejects a foreign VIN before storing or handing off the reply");
                                }
                                box.Text = reply;
                                Click(window, cancel ? "取消" : "提交");
                            }
                            catch (Exception error) { uiFailure = error; window.Close(); }
                        };
                        window.ShowDialog();
                        if (uiFailure != null) throw uiFailure;
                        return window.Outcome;
                    });
            }
            catch (OperationCanceledException) { cancelled = true; }
            Assert(cancelled == cancel, "manual SFA dialog result reaches the exchange; cancelled=" + cancel);
            string responsePath;
            bool blocked = false;
            try { registry.TryAcquire(session, delegate { return vin; }, out responsePath); }
            catch (InvalidOperationException) { blocked = true; }
            Assert(blocked, "manual SFA cannot be imported before successful request export; cancelled=" + cancel);
            if (cancel) {
                Assert(export == null && !Directory.Exists(Path.Combine(sessions, request.RequestId)),
                    "manual SFA cancellation creates neither a saved response nor an export destination");
                return;
            }
            Assert(store.ReadReply(request, Path.Combine(sessions, request.RequestId)) == reply,
                "manual SFA submission preserves the complete encrypted response");
            Assert(VehicleBagStore.GetBag(vin) != null,
                "AuthWindow SaveReply saves verified reply into VehicleBagStore");
            VehicleBagStore.ClearBag(vin);
            string exported = Path.Combine(export, request.DefaultFileName);
            File.Copy(generated, exported);
            registry.Confirm(session, export, exported);
            registry.FinishCapture(session, export, true);
            object importScope = new object();
            Assert(registry.TryAcquire(session, delegate { return vin; }, out responsePath, importScope),
                "manual SFA becomes available to the import boundary after request export completes");
            Assert(File.ReadAllText(responsePath) == reply,
                "manual SFA import boundary receives the full response without conversion");
            bool wrongVehicle = false;
            try { registry.CheckParser(session, responsePath, delegate { return "TEST0000000000001"; }, true); }
            catch (InvalidOperationException) { wrongVehicle = true; }
            Assert(wrongVehicle, "manual SFA handoff rechecks the current vehicle before parsing");
            registry.CheckParser(session, responsePath, delegate { return vin; }, true);
            registry.CheckParser(session, responsePath, delegate { return vin; }, false);
            registry.Release(responsePath);
            registry.FinishNativeImport(session, importScope);
            Assert(!File.Exists(responsePath), "manual SFA handoff removes its plaintext response on exit");
            bool consumed = false;
            try { registry.TryAcquire(session, delegate { return vin; }, out responsePath); }
            catch (InvalidOperationException) { consumed = true; }
            Assert(consumed, "manual SFA response cannot be reused after the import scope ends");
            Assert(File.ReadAllText(generated) == input, "manual SFA leaves the generated request unchanged");
        }
    }

    private static void RunDeadlineWindow(int mode)
    {
        AuthRequest request = Request(false); bool prepared = false;
        string sessions = Path.Combine(root, "deadline-sessions-" + mode);
        AuthWindow window = new AuthWindow(request, new CaptureStore(sessions), delegate(string text) {
            prepared = true;
            Thread.Sleep(250);
            return new PreparedReply { TokenBytes = new byte[] { 1, 2, 3 } };
        }, CancellationToken.None, TimeSpan.FromMilliseconds(150));
        bool watchdogExpired = false;
        DispatcherTimer watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        watchdog.Tick += delegate { watchdogExpired = true; watchdog.Stop(); window.Close(); };
        window.Loaded += delegate {
            watchdog.Start();
            if (mode == 0) return;
            Children(window).OfType<TextBox>().Single().Text = "synthetic";
            if (mode == 1) Thread.Sleep(250);
            Click(window, "提交");
        };
        window.ShowDialog(); watchdog.Stop();
        Assert(!watchdogExpired && window.Outcome.Action == CaptureAction.TimedOut, "deadline closes reply dialog; mode=" + mode);
        Assert(!Directory.Exists(Path.Combine(sessions, request.RequestId)), "expired reply is not persisted; mode=" + mode);
        Assert(prepared == (mode == 2), "deadline guards both submission and parsing completion; mode=" + mode);
    }

    private static void RunCancelledWindow(bool alreadyCancelled)
    {
        using (CancellationTokenSource cancellation = new CancellationTokenSource()) {
            if (alreadyCancelled) cancellation.Cancel();
            AuthRequest request = Request(false); bool prepared = false;
            AuthWindow window = new AuthWindow(request, new CaptureStore(Path.Combine(root, "cancelled-sessions")), delegate(string text) { prepared = true; return null; }, cancellation.Token);
            DispatcherTimer timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            bool timedOut = false;
            timeout.Tick += delegate { timedOut = true; timeout.Stop(); window.Close(); };
            window.Loaded += delegate {
                timeout.Start();
                if (!alreadyCancelled) ThreadPool.QueueUserWorkItem(delegate { cancellation.Cancel(); });
            };
            window.ShowDialog(); timeout.Stop();
            Assert(!timedOut && window.Outcome.Action == CaptureAction.Cancelled, "native cancellation closes dialog; alreadyCancelled=" + alreadyCancelled);
            Assert(!prepared && !Directory.Exists(Path.Combine(root, "cancelled-sessions", request.RequestId)), "native cancellation performs no format preparation or persistence; alreadyCancelled=" + alreadyCancelled);
        }
    }

    private static void RunResultWindow(bool accepted, bool diagnostic, bool trueWithError)
    {
        Strings.CurrentLanguage = UiLanguage.ZhCn;
        var native = new BMW.Rheingold.CoreFramework.Contracts.BoolResultObject {
            Result = accepted || trueWithError, ErrorCode = accepted ? "" : (trueWithError ? "Exception" : "AST00011"), ErrorCodeInt = accepted ? 0 : 5,
            ErrorMessage = accepted ? "" : "Server response: Need authentication", StatusCode = accepted ? 0 : 401
        };
        AuthRequest request = Request(false);
        if (!diagnostic) request = AuthRequest.Create("SecureToken", request.Payload, request.PayloadBytes, request.Vin, "request.json");
        NativeResultData result = diagnostic ? NativeResultData.ReadSec4Diag(new Sec4DiagResultCompletion(request, native, native, accepted)) : NativeResultData.Read(native);
        NativeResultWindow window = new NativeResultWindow(request, result);
        Assert(window.ShowInTaskbar, "NativeResultWindow enables ShowInTaskbar by default");
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += delegate {
            timer.Stop();
            try {
                Assert(window.WindowStyle == WindowStyle.None && window.ResizeMode == ResizeMode.NoResize, "result window uses borderless popup style");
                if (accepted && !diagnostic) {
                    Click(window, "文/A");
                    Assert(window.Title == "SFA Security Auth", "result window 文/A click 1 switches to English");
                    Click(window, "文/A");
                    Assert(window.Title == "SFA セキュリティ認証", "result window 文/A click 2 switches to Japanese");
                    Click(window, "文/A");
                    Assert(window.Title == "SFA 安全令牌认证", "result window 文/A click 3 restores Chinese");
                }
                TextBlock status = Children(window).OfType<TextBlock>().Single(t => t.Name == "NativeVerdictStatus");
                Assert(status.FontWeight == FontWeights.Bold && status.Foreground == (accepted ? AuthStatus.Success : AuthStatus.Error),
                    "native verdict uses bold " + (accepted ? "green" : "red"));
                Assert(status.Text == (diagnostic ? (accepted ? "验证通过" : "验证失败") : (accepted ? "导入成功" : "导入失败")), "native verdict text follows original result");
                Assert(Children(window).OfType<TextBlock>().Any(t => t.Text == (diagnostic ? (accepted ? "诊断认证通过。" : "诊断认证失败。") :
                    (accepted ? "安全令牌已导入。" : "安全令牌导入失败。"))), "result operation label follows the bound request kind");
                if (!accepted) Assert(Children(window).OfType<TextBlock>().Any(t => t.Text == "错误代码：" + native.ErrorCode + " (5)") &&
                    Children(window).OfType<TextBlock>().Any(t => t.Text == native.ErrorMessage), "native code and message remain visible");
                window.UpdateLayout();
                RenderTargetBitmap screenshot = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                screenshot.Render(window);
                PngBitmapEncoder encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(screenshot));
                string name = diagnostic ? (trueWithError ? "sec4diag-result-true-with-error.png" : (accepted ? "sec4diag-result-success.png" : "sec4diag-result-error.png")) :
                    (accepted ? "native-result-success.png" : "native-result-error.png");
                using (FileStream file = File.Create(Path.Combine(root, name))) encoder.Save(file);
                Assert(native.Result == (accepted || trueWithError), "result presentation does not change native verdict");
            }
            catch (Exception error) { failure = error; }
            finally { window.Close(); }
        };
        window.Loaded += delegate { timer.Start(); };
        window.ShowDialog(); timer.Stop();
        if (failure != null) throw failure;
    }

    private static void CapturePhase1Badge(string kind, string payload, string fileName, string shotName)
    {
        Strings.CurrentLanguage = UiLanguage.ZhCn;
        UserSettings testSettings = new UserSettings { Language = "zh-CN", TimeoutSeconds = 600, WatchEnabled = false };
        AuthRequest request = AuthRequest.Create(kind, payload, Encoding.UTF8.GetBytes(payload), "TEST0000000000000", fileName);
        AuthWindow window = new AuthWindow(request, new CaptureStore(Path.Combine(root, "sessions")),
            delegate(string text) { return new PreparedReply(); },
            CancellationToken.None, AuthWindow.ReplyTimeout, testSettings);
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += async delegate {
            timer.Stop();
            try {
                await System.Threading.Tasks.Task.Delay(150);
                Assert(Children(window).OfType<TextBlock>().Any(t => t.Text == "TEST0000000000000"), kind + " dialog displays VIN");
                CaptureWindow(window, shotName);
                Click(window, "取消");
            }
            catch (Exception error) { failure = error; window.Close(); }
        };
        window.Loaded += delegate { timer.Start(); };
        window.ShowDialog(); timer.Stop();
        if (failure != null) throw failure;
    }

    private static void RunKdsMultiJsonStaging()
    {
        string vin = "TEST0000000000000";
        string watchDir = Path.Combine(root, "kds-ui-watch");
        Directory.CreateDirectory(watchDir);
        Strings.CurrentLanguage = UiLanguage.ZhCn;
        UserSettings testSettings = new UserSettings {
            Language = "zh-CN", TimeoutSeconds = 600, WatchEnabled = true, AutoExportToWatch = false, WatchDirectory = watchDir
        };
        string reqPayload = "{\"vin17\":\"" + vin + "\",\"flow\":\"KdsOffline\"}";
        AuthRequest request = AuthRequest.Create("KdsOffline", reqPayload, Encoding.UTF8.GetBytes(reqPayload), vin, "KdsRequest.json");
        AuthWindow window = new AuthWindow(request, new CaptureStore(Path.Combine(root, "sessions-kds-ui")),
            delegate(string text) { return new PreparedReply { KdsOfflineZipBytes = ReplyAdapter.ParseKdsOfflineArchive(request, text) }; },
            CancellationToken.None, AuthWindow.ReplyTimeout, testSettings);
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        string jsonText = "{\"VIN17\":\"" + vin + "\",\"MessageFormatVersion\":2,\"Token\":\"ok\"}";
        timer.Tick += async delegate {
            timer.Stop();
            try {
                TextBox box = Children(window).OfType<TextBox>().Single();
                File.WriteAllText(Path.Combine(watchDir, "KdsId_0x12_response.json"), jsonText, new UTF8Encoding(false));
                bool firstStaged = await WaitUntilAsync(delegate {
                    return box.Text.Contains("KdsId_0x12_response.json") &&
                        Children(window).OfType<TextBlock>().Any(t => t.Text == Strings.Get("StatusWatchStaged"));
                }, 5000);
                await System.Threading.Tasks.Task.Delay(150);
                Assert(firstStaged && window.IsVisible && window.Outcome.Action != CaptureAction.Saved,
                    "AuthWindow stages single KdsOffline .json without auto-submitting");
                Button saveButton = Children(window).OfType<Button>().Single(b => Convert.ToString(b.Content) == "提交");
                Assert(saveButton.IsEnabled && box.Text.Contains("KdsId_0x12_response.json") &&
                    Children(window).OfType<TextBlock>().Any(t => t.Text == Strings.Get("StatusWatchStaged")),
                    "AuthWindow keeps Submit enabled and shows StatusWatchStaged after single KdsOffline .json staging");

                File.WriteAllText(Path.Combine(watchDir, "KdsId_0x40_response.json"), jsonText, new UTF8Encoding(false));
                bool secondStaged = await WaitUntilAsync(delegate {
                    return box.Text.Contains("KdsId_0x40_response.json");
                }, 5000);
                await System.Threading.Tasks.Task.Delay(150);
                Assert(secondStaged && window.IsVisible && window.Outcome.Action != CaptureAction.Saved &&
                    box.Text.Contains("KdsId_0x12_response.json") && box.Text.Contains("KdsId_0x40_response.json"),
                    "AuthWindow stages both KdsOffline .json ECUs cleanly without auto-closing");
                Click(window, "提交");
            }
            catch (Exception error) { failure = error; window.Close(); }
        };
        window.Loaded += delegate { timer.Start(); };
        window.ShowDialog(); timer.Stop();
        if (failure != null) throw failure;
        Assert(window.Outcome.Action == CaptureAction.Saved && window.Outcome.Reply != null &&
            window.Outcome.Reply.KdsOfflineZipBytes != null, "AuthWindow submits staged multi-ECU KdsOffline archive");
        using (MemoryStream ms = new MemoryStream(window.Outcome.Reply.KdsOfflineZipBytes, false))
        using (ZipArchive arch = new ZipArchive(ms, ZipArchiveMode.Read)) {
            Assert(arch.Entries.Count == 2 && arch.GetEntry("KdsId_0x12_response.json") != null &&
                arch.GetEntry("KdsId_0x40_response.json") != null,
                "AuthWindow manual Submit delivers both KdsOffline ECUs intact");
        }
    }

    private static async System.Threading.Tasks.Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline) {
            if (condition()) return true;
            await System.Threading.Tasks.Task.Delay(50);
        }
        return condition();
    }
}
