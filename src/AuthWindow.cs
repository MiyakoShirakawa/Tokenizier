using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using QRCoder;
using QRCoder.Exceptions;

namespace Bridge.IstaManualAuth
{
    internal sealed class AuthWindow : Window
    {
        private readonly AuthRequest request;
        private readonly CaptureStore store;
        private readonly Func<string,PreparedReply> prepare;
        private readonly Border qrRegion;
        private readonly TextBox replyBox;
        private readonly TextBlock status;
        private readonly Button saveButton;
        private readonly CaptureOutcome outcome;
        private WebView2 webView;
        private string localDocumentUri;
        private bool closed;
        private bool saving;
        private CancellationTokenRegistration cancellationRegistration;
        internal static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(300);
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private readonly TimeSpan replyTimeout;
        private readonly CancellationToken cancellation;
        private readonly DispatcherTimer deadline;

        internal AuthWindow(AuthRequest request,CaptureStore store,Func<string,PreparedReply> prepare,CancellationToken cancellation=default(CancellationToken))
            : this(request, store, prepare, cancellation, ReplyTimeout) { }

        internal AuthWindow(AuthRequest request,CaptureStore store,Func<string,PreparedReply> prepare,CancellationToken cancellation,TimeSpan replyTimeout)
        {
            if (replyTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException("replyTimeout");
            this.replyTimeout = replyTimeout;
            this.cancellation = cancellation;
            deadline = new DispatcherTimer(DispatcherPriority.Send) { Interval = replyTimeout };
            deadline.Tick += delegate { deadline.Stop(); if (!closed) CloseExpired(); };
            if (request == null) throw new ArgumentNullException("request");
            if (store == null) throw new ArgumentNullException("store");
            if (prepare == null) throw new ArgumentNullException("prepare");
            this.request = request;
            this.store = store;
            this.prepare = prepare;
            Loaded+=delegate {
                TimeSpan remaining = replyTimeout - elapsed.Elapsed;
                deadline.Interval = remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : remaining;
                deadline.Start();
                cancellationRegistration=cancellation.Register(delegate {
                    try {Dispatcher.BeginInvoke((Action)delegate {if(!closed) Close();});}
                    catch(InvalidOperationException) { }
                });
            };
            outcome = new CaptureOutcome { Action = CaptureAction.Cancelled };

            Title = "SFA 安全令牌认证";
            Width = 800;
            Height = 680;
            MinWidth = 760;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ColorBrush(0xf3f5f7);
            Foreground = ColorBrush(0x182b43);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 14;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = root;

            Border header = new Border
            {
                Background = ColorBrush(0x142b45),
                BorderBrush = ColorBrush(0x1c69d4),
                BorderThickness = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(28, 16, 28, 16)
            };
            Grid headerContent = new Grid();
            headerContent.ColumnDefinitions.Add(new ColumnDefinition());
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel heading = new StackPanel();
            heading.Children.Add(new TextBlock { Text = "ISTA", FontSize = 12,
                FontWeight = FontWeights.SemiBold, Foreground = ColorBrush(0xbed2e8) });
            heading.Children.Add(new TextBlock { Text = "SFA 安全令牌认证", FontSize = 25,
                FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                Margin = new Thickness(0, 4, 0, 0) });
            headerContent.Children.Add(heading);
            FrameworkElement brand = BrandHeader.Create();
            Grid.SetColumn(brand, 1);
            headerContent.Children.Add(brand);
            header.Child = headerContent;
            root.Children.Add(header);

            if (!String.IsNullOrWhiteSpace(request.Vin))
            {
                Border vehicle = new Border { Background = Brushes.White,
                    BorderBrush = ColorBrush(0xdbe1e8), BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(28, 14, 28, 14) };
                StackPanel vin = new StackPanel { Orientation = Orientation.Horizontal };
                vin.Children.Add(new TextBlock { Text = "VIN", FontSize = 12,
                    Foreground = ColorBrush(0x687687), VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 18, 0) });
                vin.Children.Add(new TextBlock { Text = request.Vin, FontSize = 16,
                    FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Consolas, Segoe UI"),
                    Foreground = ColorBrush(0x182b43)
                });
                vehicle.Child = vin;
                Grid.SetRow(vehicle, 1);
                root.Children.Add(vehicle);
            }

            Grid body = new Grid { Margin = new Thickness(28, 22, 28, 24) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(body, 2);
            root.Children.Add(body);

            Grid requestPanel = new Grid();
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            requestPanel.Children.Add(SectionTitle("认证请求"));
            qrRegion = new Border
            {
                BorderBrush = ColorBrush(0xd6dde6),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Background = Brushes.White,
                MinHeight = 220,
                Child = QrMessage("正在准备认证请求…")
            };
            Grid.SetRow(qrRegion, 1);
            requestPanel.Children.Add(qrRegion);

            Grid requestActions = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            requestActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            Button copyButton = ActionButton("复制请求");
            copyButton.Click += CopyRequest;
            requestActions.Children.Add(copyButton);
            Button exportButton = ActionButton("导出请求");
            exportButton.Click += ExportRequest;
            Grid.SetColumn(exportButton, 2);
            requestActions.Children.Add(exportButton);
            Grid.SetRow(requestActions, 2);
            requestPanel.Children.Add(requestActions);
            body.Children.Add(requestPanel);

            Grid replyPanel = new Grid();
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            replyPanel.Children.Add(SectionTitle("认证回复"));

            replyBox = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MinHeight = 220,
                Padding = new Thickness(14),
                FontSize = 14,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                Foreground = ColorBrush(0x182b43),
                Background = Brushes.White,
                SelectionBrush = ColorBrush(0x1c69d4),
                CaretBrush = ColorBrush(0x1c69d4),
                Style = ReplyStyle()
            };
            replyBox.TextChanged += ReplyChanged;
            Grid.SetRow(replyBox, 1);
            replyPanel.Children.Add(replyBox);
            Grid.SetColumn(replyPanel, 2);
            body.Children.Add(replyPanel);

            Border footerRegion = new Border { Background = Brushes.White,
                BorderBrush = ColorBrush(0xdbe1e8), BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(28, 16, 28, 16) };
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            status = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Text = "等待回复",
                Foreground = AuthStatus.Neutral
            };
            footer.Children.Add(status);

            StackPanel replyActions = new StackPanel { Orientation = Orientation.Horizontal };
            Button cancelButton = ActionButton("取消");
            cancelButton.IsCancel = true;
            cancelButton.Click += delegate { Close(); };
            replyActions.Children.Add(cancelButton);
            saveButton = ActionButton("提交验证", true);
            saveButton.Margin = new Thickness(12, 0, 0, 0);
            saveButton.IsEnabled = false;
            saveButton.Click += SaveReply;
            replyActions.Children.Add(saveButton);
            Grid.SetColumn(replyActions, 1);
            footer.Children.Add(replyActions);
            footerRegion.Child = footer;
            Grid.SetRow(footerRegion, 3);
            root.Children.Add(footerRegion);

            Loaded += InitializeQr;
            Closed += WindowClosed;
        }

        internal CaptureOutcome Outcome { get { return outcome; } }

        private static SolidColorBrush ColorBrush(int rgb)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }

        private static TextBlock SectionTitle(string text)
        {
            return new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0x182b43), Margin = new Thickness(0, 0, 0, 12) };
        }

        private static Style ReplyStyle()
        {
            return (Style)XamlReader.Parse(
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>" +
                "<Setter Property='BorderBrush' Value='#D6DDE6'/><Setter Property='BorderThickness' Value='1'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>" +
                "<Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='2'>" +
                "<ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' Focusable='False'/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#1C69D4'/></Trigger>" +
                "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
        }

        internal static Button ActionButton(string text, bool primary = false)
        {
            string background = primary ? "#1C69D4" : "#FFFFFF";
            string foreground = primary ? "#FFFFFF" : "#182B43";
            string border = primary ? "#1C69D4" : "#AEBCCC";
            string hover = primary ? "#1555AC" : "#EEF4FB";
            string pressed = primary ? "#10458B" : "#DEEAF8";
            Style style = (Style)XamlReader.Parse(
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Setter Property='Background' Value='" + background + "'/><Setter Property='Foreground' Value='" + foreground + "'/>" +
                "<Setter Property='BorderBrush' Value='" + border + "'/><Setter Property='BorderThickness' Value='1'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
                "<Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='2' Padding='{TemplateBinding Padding}'>" +
                "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/></Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Frame' Property='Background' Value='" + hover + "'/><Setter TargetName='Frame' Property='BorderBrush' Value='#1C69D4'/></Trigger>" +
                "<Trigger Property='IsPressed' Value='True'><Setter TargetName='Frame' Property='Background' Value='" + pressed + "'/></Trigger>" +
                "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#4D94F4'/><Setter TargetName='Frame' Property='BorderThickness' Value='2'/></Trigger>" +
                "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='Frame' Property='Background' Value='" + (primary ? "#DBE6F5" : "#F3F5F7") + "'/>" +
                "<Setter TargetName='Frame' Property='BorderBrush' Value='#DBE2EB'/><Setter Property='Foreground' Value='#8194AC'/></Trigger>" +
                "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
            return new Button
            {
                Content = text,
                MinWidth = 112,
                MinHeight = 40,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(18, 8, 18, 8),
                Style = style
            };
        }

        private static TextBlock QrMessage(string text)
        {
            return new TextBlock
            {
                Text = text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24),
                Foreground = ColorBrush(0x586a7e)
            };
        }

        private async void InitializeQr(object sender, RoutedEventArgs e)
        {
            Loaded -= InitializeQr;
            string qrImage = null;
            string message = null;
            try
            {
                using (QRCodeGenerator generator = new QRCodeGenerator())
                using (QRCodeData data = generator.CreateQrCode(request.Payload, QRCodeGenerator.ECCLevel.L))
                using (PngByteQRCode qr = new PngByteQRCode(data))
                {
                    qrImage = Convert.ToBase64String(qr.GetGraphic(4, true));
                }
            }
            catch (DataTooLongException)
            {
                message = "请求内容较大，请导出请求。";
            }
            catch (Exception)
            {
                message = "二维码生成失败，请导出请求。";
            }

            try
            {
                string profileDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BridgeMobility", "IstaManualAuth", "WebView2");
                Directory.CreateDirectory(profileDirectory);
                webView = new WebView2 { AllowDrop = false };
                qrRegion.Child = webView;
                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, profileDirectory, null);
                if (closed) return;
                await webView.EnsureCoreWebView2Async(environment);
                if (closed) return;

                CoreWebView2 core = webView.CoreWebView2;
                CoreWebView2Settings settings = core.Settings;
                settings.AreDevToolsEnabled = false;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDefaultScriptDialogsEnabled = false;
                settings.AreBrowserAcceleratorKeysEnabled = false;
                settings.AreHostObjectsAllowed = false;
                settings.IsWebMessageEnabled = false;
                settings.IsScriptEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.IsGeneralAutofillEnabled = false;
                settings.IsPasswordAutosaveEnabled = false;
                settings.IsPinchZoomEnabled = false;
                settings.IsSwipeNavigationEnabled = false;
                core.NavigationStarting += BlockNavigation;
                core.FrameNavigationStarting += BlockNavigation;
                core.NewWindowRequested += delegate(object eventSender, CoreWebView2NewWindowRequestedEventArgs args)
                {
                    args.Handled = true;
                };
                core.DownloadStarting += delegate(object eventSender, CoreWebView2DownloadStartingEventArgs args)
                {
                    args.Cancel = true;
                };
                core.PermissionRequested += delegate(object eventSender, CoreWebView2PermissionRequestedEventArgs args)
                {
                    args.State = CoreWebView2PermissionState.Deny;
                };
                string html = QrHtml(qrImage, message);
                localDocumentUri = "data:text/html;charset=utf-8;base64," +
                    Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(html));
                core.NavigateToString(html);
            }
            catch (Exception)
            {
                if (!closed)
                {
                    DisposeWebView();
                    qrRegion.Child = QrMessage(message ?? "二维码无法显示，请复制或导出请求。");
                }
            }
        }

        private void BlockNavigation(object sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (!String.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(args.Uri, localDocumentUri, StringComparison.Ordinal))
                args.Cancel = true;
        }

        private static string QrHtml(string qrImage, string message)
        {
            string content = qrImage == null
                ? "<p>" + System.Net.WebUtility.HtmlEncode(message) + "</p>"
                : "<img alt=\"认证请求二维码\" src=\"data:image/png;base64," + qrImage + "\">";
            return "<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">" +
                "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\">" +
                "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
                "<style>html,body{height:100%;margin:0;background:#fff}body{display:flex;align-items:center;justify-content:center;overflow:hidden;font:14px 'Microsoft YaHei UI','Segoe UI',sans-serif;color:#586a7e}img{width:252px;height:auto;max-width:calc(100% - 24px);max-height:calc(100% - 24px);object-fit:contain;image-rendering:pixelated}p{margin:24px;text-align:center;line-height:1.7}</style>" +
                "</head><body>" + content + "</body></html>";
        }

        private void CopyRequest(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(request.Payload);
                SetStatus("请求已复制。", false);
            }
            catch (Exception)
            {
                SetStatus("复制失败，请重试。", true);
            }
        }

        private void ExportRequest(object sender, RoutedEventArgs e)
        {
            try
            {
                SaveFileDialog dialog = new SaveFileDialog
                {
                    Title = "导出认证请求",
                    FileName = request.DefaultFileName,
                    Filter = "所有文件 (*.*)|*.*",
                    AddExtension = false
                };
                if (dialog.ShowDialog(this) != true) return;
                CaptureStore.ExportRequest(request, dialog.FileName);
                SetStatus("请求已导出。", false);
            }
            catch (Exception)
            {
                SetStatus("导出失败，请重试。", true);
            }
        }

        private void ReplyChanged(object sender, TextChangedEventArgs e)
        {
            saveButton.IsEnabled = !saving && !String.IsNullOrWhiteSpace(replyBox.Text);
        }

        private void SaveReply(object sender, RoutedEventArgs e)
        {
            if (saving || String.IsNullOrWhiteSpace(replyBox.Text)) return;
            if (ReplyExpired()) { CloseExpired(); return; }
            saving = true;
            saveButton.IsEnabled = false;
            try
            {
                PreparedReply reply=prepare(replyBox.Text);
                if(reply==null) throw new InvalidOperationException("回复内容不完整。");
                if (ReplyExpired()) {
                    if(reply.TokenBytes!=null) Array.Clear(reply.TokenBytes,0,reply.TokenBytes.Length);
                    CloseExpired(); return;
                }
                string directory;
                try {directory = store.Save(request, replyBox.Text, delegate {
                    cancellation.ThrowIfCancellationRequested();
                    if (elapsed.Elapsed >= replyTimeout) throw new TimeoutException("等待认证回复超时。");
                });}
                catch {if(reply.TokenBytes!=null) Array.Clear(reply.TokenBytes,0,reply.TokenBytes.Length); throw;}
                outcome.SessionDirectory = directory;
                outcome.Reply=reply;
                outcome.Action = CaptureAction.Saved;
                Close();
            }
            catch (Exception error)
            {
                if (ReplyExpired()) { CloseExpired(); return; }
                SetStatus(error is InvalidOperationException ? error.Message : "回复提交失败，请重试。", true);
                saving = false;
                saveButton.IsEnabled = !String.IsNullOrWhiteSpace(replyBox.Text);
            }
        }

        private void CloseExpired()
        {
            if (!cancellation.IsCancellationRequested) outcome.Action = CaptureAction.TimedOut;
            Close();
        }

        private bool ReplyExpired()
        {
            return cancellation.IsCancellationRequested || elapsed.Elapsed >= replyTimeout;
        }

        private void WindowClosed(object sender, EventArgs e)
        {
            closed = true;
            deadline.Stop();
            elapsed.Stop();
            cancellationRegistration.Dispose();
            DisposeWebView();
        }

        private void SetStatus(string text, bool error)
        {
            status.Text = text;
            status.Foreground = error ? AuthStatus.Error : AuthStatus.Neutral;
        }

        private void DisposeWebView()
        {
            WebView2 current = webView;
            webView = null;
            if (current == null) return;
            try { current.Dispose(); }
            catch (Exception) { }
        }
    }
}
