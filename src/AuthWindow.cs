using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using QRCoder;
using QRCoder.Exceptions;

namespace Bridge.IstaManualAuth
{
    internal sealed class AuthWindow : Window
    {
        internal static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(600);

        private readonly AuthRequest request;
        private readonly CaptureStore store;
        private readonly Func<string, PreparedReply> prepare;
        private readonly UserSettings settings;
        private readonly TimeSpan replyTimeout;
        private readonly CancellationToken cancellation;
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private readonly DispatcherTimer deadline;
        private readonly DispatcherTimer countdownTimer;
        private readonly CaptureOutcome outcome;

        private readonly TextBlock headerTitle;
        private readonly TextBlock kindBadge;
        private readonly TextBlock targetSummary;
        private readonly TextBlock sizeLabel;
        private readonly Border qrRegion;
        private readonly TextBox replyBox;
        private readonly Border replyFrame;
        private readonly TextBlock status;
        private readonly TextBlock countdownText;
        private readonly Button copyButton;
        private readonly Button exportButton;
        private readonly Button pasteButton;
        private readonly Button importButton;
        private readonly Button clearButton;
        private readonly CheckBox watchCheckBox;
        private readonly CheckBox autoExportCheckBox;
        private readonly TextBlock watchPathText;
        private readonly Button watchBrowseButton;
        private readonly Button cancelButton;
        private readonly Button saveButton;
        private readonly Button langToggleButton;
        private readonly Button headerCloseButton;

        private WatchFolderMonitor watchMonitor;
        private CancellationTokenRegistration cancellationRegistration;
        private bool closed;
        private bool saving;
        private bool suppressWatchEvent;
        private string lastStatusKey = "StatusWaiting";
        private string stagedReplyPayload;
        private bool updatingPreviewText;
        private string customStatusText;
        private bool statusError;
        private bool qrTooLarge;
        private bool qrFailed;

        internal AuthWindow(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare, CancellationToken cancellation = default(CancellationToken))
            : this(request, store, prepare, cancellation, ReplyTimeout, null) { }

        internal AuthWindow(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare, CancellationToken cancellation, TimeSpan replyTimeout)
            : this(request, store, prepare, cancellation, replyTimeout, null) { }

        internal AuthWindow(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare, CancellationToken cancellation, TimeSpan replyTimeout, UserSettings settings)
        {
            if (replyTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException("replyTimeout");
            if (request == null) throw new ArgumentNullException("request");
            if (store == null) throw new ArgumentNullException("store");
            if (prepare == null) throw new ArgumentNullException("prepare");

            this.request = request;
            this.store = store;
            this.prepare = prepare;
            this.cancellation = cancellation;
            this.replyTimeout = replyTimeout;
            this.settings = settings ?? UserSettings.Load();
            if (settings == null && !String.IsNullOrEmpty(this.settings.Language)) {
                Strings.CurrentLanguage = Strings.ParseLanguage(this.settings.Language);
            }

            outcome = new CaptureOutcome { Action = CaptureAction.Cancelled };

            deadline = new DispatcherTimer(DispatcherPriority.Send) { Interval = replyTimeout };
            deadline.Tick += delegate { deadline.Stop(); if (!closed) CloseExpired(); };

            countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            countdownTimer.Tick += delegate { UpdateCountdown(); };

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Width = 740;
            Height = 520;
            MinWidth = 740;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ColorBrush(0xf3f5f7);
            Foreground = ColorBrush(0x182b43);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 13.5;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = root;

            Border header = new Border {
                Background = ColorBrush(0x142b45),
                BorderThickness = new Thickness(0),
                Height = 46,
                Padding = new Thickness(20, 0, 0, 0)
            };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            Grid headerContent = new Grid();
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            headerTitle = new TextBlock {
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            headerContent.Children.Add(headerTitle);

            StackPanel headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            headerRight.Children.Add(BrandHeader.Create());
            langToggleButton = HeaderButton("文/A", false);
            langToggleButton.Width = 48;
            langToggleButton.Height = 46;
            langToggleButton.Click += delegate {
                UiLanguage next = Strings.NextLanguage(Strings.CurrentLanguage);
                Strings.CurrentLanguage = next;
                this.settings.Language = Strings.LanguageCode(next);
                this.settings.Save();
            };
            headerRight.Children.Add(langToggleButton);
            headerCloseButton = HeaderButton("×", true);
            headerCloseButton.Width = 46;
            headerCloseButton.Height = 46;
            headerCloseButton.Click += delegate { Close(); };
            headerRight.Children.Add(headerCloseButton);
            Grid.SetColumn(headerRight, 1);
            headerContent.Children.Add(headerRight);
            header.Child = headerContent;
            root.Children.Add(header);

            Border infoBar = new Border {
                Background = Brushes.White,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Margin = new Thickness(20, 14, 20, 0),
                Padding = new Thickness(14, 8, 14, 8)
            };
            Grid infoGrid = new Grid();
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel vinPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!String.IsNullOrWhiteSpace(request.Vin)) {
                vinPanel.Children.Add(new TextBlock {
                    Text = "VIN",
                    FontSize = 12,
                    Foreground = ColorBrush(0x586a7e),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                vinPanel.Children.Add(new TextBlock {
                    Text = request.Vin,
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = new FontFamily("Consolas, Segoe UI"),
                    Foreground = ColorBrush(0x182b43),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                });
            }
            Border badgeBorder = new Border {
                Background = ColorBrush(0x1c69d4),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            kindBadge = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            badgeBorder.Child = kindBadge;
            vinPanel.Children.Add(badgeBorder);
            infoGrid.Children.Add(vinPanel);

            targetSummary = new TextBlock {
                FontSize = 12,
                Foreground = ColorBrush(0x586a7e),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(14, 0, 14, 0)
            };
            Grid.SetColumn(targetSummary, 1);
            infoGrid.Children.Add(targetSummary);

            sizeLabel = new TextBlock {
                FontSize = 12,
                Foreground = ColorBrush(0x586a7e),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(sizeLabel, 2);
            infoGrid.Children.Add(sizeLabel);

            infoBar.Child = infoGrid;
            Grid.SetRow(infoBar, 1);
            root.Children.Add(infoBar);

            Grid body = new Grid { Margin = new Thickness(20, 12, 20, 0) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(body, 2);
            root.Children.Add(body);

            Grid requestPanel = new Grid();
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            qrRegion = new Border {
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Background = Brushes.White,
                Padding = new Thickness(12),
                Child = QrMessage(Strings.Get("StatusQrPreparing"))
            };
            requestPanel.Children.Add(qrRegion);

            Grid requestActions = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            requestActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            copyButton = FlatToolButton();
            copyButton.Click += CopyRequest;
            requestActions.Children.Add(copyButton);
            exportButton = FlatToolButton();
            exportButton.Click += ExportRequest;
            Grid.SetColumn(exportButton, 2);
            requestActions.Children.Add(exportButton);
            Grid.SetRow(requestActions, 1);
            requestPanel.Children.Add(requestActions);
            body.Children.Add(requestPanel);

            Grid replyPanel = new Grid();
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            replyBox = new TextBox {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MinHeight = 200,
                Padding = new Thickness(12),
                FontSize = 13,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                Foreground = ColorBrush(0x182b43),
                Background = Brushes.Transparent,
                SelectionBrush = ColorBrush(0x1c69d4),
                CaretBrush = ColorBrush(0x1c69d4),
                AllowDrop = true,
                BorderThickness = new Thickness(0)
            };
            replyBox.TextChanged += ReplyChanged;
            replyBox.PreviewDragOver += ReplyDragOver;
            replyBox.DragLeave += ReplyDragLeave;
            replyBox.Drop += ReplyDrop;

            replyFrame = new Border {
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Background = Brushes.White,
                Child = replyBox
            };
            replyPanel.Children.Add(replyFrame);

            Grid replyTools = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            replyTools.ColumnDefinitions.Add(new ColumnDefinition());
            replyTools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            replyTools.ColumnDefinitions.Add(new ColumnDefinition());
            replyTools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            replyTools.ColumnDefinitions.Add(new ColumnDefinition());

            pasteButton = FlatToolButton();
            pasteButton.Click += PasteReply;
            replyTools.Children.Add(pasteButton);
            importButton = FlatToolButton();
            importButton.Click += ImportReplyFile;
            Grid.SetColumn(importButton, 2);
            replyTools.Children.Add(importButton);
            clearButton = FlatToolButton();
            clearButton.Click += delegate { replyBox.Clear(); };
            Grid.SetColumn(clearButton, 4);
            replyTools.Children.Add(clearButton);
            Grid.SetRow(replyTools, 1);
            replyPanel.Children.Add(replyTools);

            Grid.SetColumn(replyPanel, 2);
            body.Children.Add(replyPanel);

            Border watchBar = new Border {
                Background = Brushes.White,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Margin = new Thickness(20, 12, 20, 0),
                Padding = new Thickness(14, 6, 8, 6)
            };
            Grid watchGrid = new Grid();
            watchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            watchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            watchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            watchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            watchCheckBox = new CheckBox {
                IsChecked = this.settings.WatchEnabled,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0x182b43)
            };
            watchCheckBox.Checked += WatchSettingChanged;
            watchCheckBox.Unchecked += WatchSettingChanged;
            watchGrid.Children.Add(watchCheckBox);

            watchPathText = new TextBlock {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0),
                FontSize = 12,
                Foreground = ColorBrush(0x586a7e),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(watchPathText, 1);
            watchGrid.Children.Add(watchPathText);

            autoExportCheckBox = new CheckBox {
                IsChecked = this.settings.AutoExportToWatch,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12,
                Foreground = ColorBrush(0x182b43)
            };
            autoExportCheckBox.Checked += WatchSettingChanged;
            autoExportCheckBox.Unchecked += WatchSettingChanged;
            Grid.SetColumn(autoExportCheckBox, 2);
            watchGrid.Children.Add(autoExportCheckBox);

            watchBrowseButton = FlatToolButton(true);
            watchBrowseButton.Click += BrowseWatchFolder;
            Grid.SetColumn(watchBrowseButton, 3);
            watchGrid.Children.Add(watchBrowseButton);

            watchBar.Child = watchGrid;
            Grid.SetRow(watchBar, 3);
            root.Children.Add(watchBar);

            Grid footer = new Grid { Margin = new Thickness(20, 14, 20, 16) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            status = new TextBlock {
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = AuthStatus.Neutral
            };
            footer.Children.Add(status);

            countdownText = new TextBlock {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0),
                FontSize = 13,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0x586a7e)
            };
            Grid.SetColumn(countdownText, 1);
            footer.Children.Add(countdownText);

            StackPanel replyActions = new StackPanel { Orientation = Orientation.Horizontal };
            cancelButton = ActionButton(String.Empty);
            cancelButton.IsCancel = true;
            cancelButton.Click += delegate { Close(); };
            replyActions.Children.Add(cancelButton);
            saveButton = ActionButton(String.Empty, true);
            saveButton.Margin = new Thickness(8, 0, 0, 0);
            saveButton.IsEnabled = false;
            saveButton.Click += SaveReply;
            replyActions.Children.Add(saveButton);
            Grid.SetColumn(replyActions, 2);
            footer.Children.Add(replyActions);
            Grid.SetRow(footer, 4);
            root.Children.Add(footer);

            ApplyLocalization();
            Strings.LanguageChanged += OnLanguageChanged;

            Loaded += OnLoaded;
            Closed += WindowClosed;
        }

        internal CaptureOutcome Outcome { get { return outcome; } }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (closed) return;
            if (Dispatcher.CheckAccess()) ApplyLocalization();
            else Dispatcher.BeginInvoke((Action)ApplyLocalization);
        }

        private void ApplyLocalization()
        {
            Title = Strings.Get("WindowTitle");
            headerTitle.Text = Strings.Get("WindowTitle");
            langToggleButton.ToolTip = Strings.LanguageName(Strings.CurrentLanguage);
            copyButton.Content = Strings.Get("CopyRequest");
            exportButton.Content = Strings.Get("ExportRequest");
            pasteButton.Content = Strings.Get("PasteReply");
            importButton.Content = Strings.Get("ImportFile");
            clearButton.Content = Strings.Get("ClearReply");
            watchCheckBox.Content = Strings.Get("WatchLabel");
            autoExportCheckBox.Content = Strings.Get("WatchAutoExport");
            watchBrowseButton.Content = Strings.Get("WatchBrowse");
            watchPathText.Text = String.IsNullOrWhiteSpace(settings.WatchDirectory)
                ? Strings.Get("WatchNotSet") : settings.WatchDirectory;
            cancelButton.Content = Strings.Get("Cancel");
            saveButton.Content = Strings.Get("Submit");

            RequestSummary summary = RequestSummaryHelper.Summarize(request);
            kindBadge.Text = summary.KindLabel;
            targetSummary.Text = summary.TargetsSummary;
            sizeLabel.Text = summary.SizeLabel;

            if (qrTooLarge) qrRegion.Child = QrMessage(Strings.Get("StatusQrTooLarge"));
            else if (qrFailed) qrRegion.Child = QrMessage(Strings.Get("StatusQrFailed"));

            if (customStatusText != null) status.Text = customStatusText;
            else status.Text = Strings.Get(lastStatusKey);
            status.Foreground = statusError ? AuthStatus.Error : AuthStatus.Neutral;

            UpdateCountdown();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            TimeSpan remaining = replyTimeout - elapsed.Elapsed;
            deadline.Interval = remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : remaining;
            deadline.Start();
            countdownTimer.Start();
            UpdateCountdown();
            cancellationRegistration = cancellation.Register(delegate {
                try { Dispatcher.BeginInvoke((Action)delegate { if (!closed) Close(); }); }
                catch (InvalidOperationException) { }
            });
            RenderQr();
            RefreshWatchMonitor();
        }

        private void RenderQr()
        {
            qrTooLarge = false;
            qrFailed = false;
            try {
                using (QRCodeGenerator generator = new QRCodeGenerator())
                using (QRCodeData data = generator.CreateQrCode(request.Payload, QRCodeGenerator.ECCLevel.L))
                using (PngByteQRCode qr = new PngByteQRCode(data)) {
                    byte[] png = qr.GetGraphic(5, true);
                    BitmapImage bitmap = new BitmapImage();
                    using (MemoryStream ms = new MemoryStream(png, false)) {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = ms;
                        bitmap.EndInit();
                    }
                    bitmap.Freeze();
                    Image image = new Image {
                        Source = bitmap,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                    qrRegion.Child = image;
                }
            }
            catch (DataTooLongException) {
                qrTooLarge = true;
                qrRegion.Child = QrMessage(Strings.Get("StatusQrTooLarge"));
            }
            catch (Exception) {
                qrFailed = true;
                qrRegion.Child = QrMessage(Strings.Get("StatusQrFailed"));
            }
        }

        private void UpdateCountdown()
        {
            TimeSpan remaining = replyTimeout - elapsed.Elapsed;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            int totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
            int mins = totalSeconds / 60;
            int secs = totalSeconds % 60;
            countdownText.Text = mins.ToString("00", CultureInfo.InvariantCulture) + ":" + secs.ToString("00", CultureInfo.InvariantCulture);
            countdownText.Foreground = totalSeconds <= 60 ? AuthStatus.Warning : AuthStatus.Neutral;
        }

        private void WatchSettingChanged(object sender, RoutedEventArgs e)
        {
            if (closed || suppressWatchEvent) return;
            settings.WatchEnabled = watchCheckBox.IsChecked == true;
            settings.AutoExportToWatch = autoExportCheckBox.IsChecked == true;
            settings.Save();
            RefreshWatchMonitor();
        }

        private void BrowseWatchFolder(object sender, RoutedEventArgs e)
        {
            try {
                using (System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog()) {
                    dialog.Description = Strings.Get("SelectWatchFolder");
                    if (!String.IsNullOrWhiteSpace(settings.WatchDirectory) && Directory.Exists(settings.WatchDirectory))
                        dialog.SelectedPath = settings.WatchDirectory;
                    if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                    string prevDir = settings.WatchDirectory;
                    bool prevEnabled = settings.WatchEnabled;
                    settings.WatchDirectory = dialog.SelectedPath;
                    settings.WatchEnabled = true;
                    suppressWatchEvent = true;
                    try { watchCheckBox.IsChecked = true; }
                    finally { suppressWatchEvent = false; }
                    watchPathText.Text = settings.WatchDirectory;
                    settings.Save();
                    if (!RefreshWatchMonitor()) {
                        settings.WatchDirectory = prevDir ?? String.Empty;
                        settings.WatchEnabled = prevEnabled;
                        suppressWatchEvent = true;
                        try { watchCheckBox.IsChecked = prevEnabled; }
                        finally { suppressWatchEvent = false; }
                        watchPathText.Text = String.IsNullOrWhiteSpace(settings.WatchDirectory) ? Strings.Get("WatchNotSet") : settings.WatchDirectory;
                        settings.Save();
                        if (prevEnabled && !String.IsNullOrWhiteSpace(prevDir)) {
                            RefreshWatchMonitor();
                            SetStatusKey("StatusWatchFailed", true);
                        }
                    }
                }
            }
            catch (Exception) { }
        }

        private bool RefreshWatchMonitor()
        {
            StopWatchMonitor();
            if (closed || !settings.WatchEnabled)
                return true;
            if (String.IsNullOrWhiteSpace(settings.WatchDirectory) || !Directory.Exists(settings.WatchDirectory)) {
                DisableWatchWithStatus();
                return false;
            }
            try {
                watchMonitor = new WatchFolderMonitor(settings.WatchDirectory, request, settings.AutoExportToWatch, HandleWatchCandidates);
                SetStatusKey("StatusWatchActive", false);
                return true;
            }
            catch (Exception) {
                StopWatchMonitor();
                DisableWatchWithStatus();
                return false;
            }
        }

        private void DisableWatchWithStatus()
        {
            settings.WatchEnabled = false;
            suppressWatchEvent = true;
            try { watchCheckBox.IsChecked = false; }
            finally { suppressWatchEvent = false; }
            settings.Save();
            SetStatusKey("StatusWatchFailed", true);
        }

        private void StopWatchMonitor()
        {
            WatchFolderMonitor current = watchMonitor;
            watchMonitor = null;
            if (current != null) current.Dispose();
        }

        private void HandleWatchCandidates(string[] candidates)
        {
            Dispatcher.BeginInvoke((Action)delegate {
                if (closed || saving || ReplyExpired() || candidates == null) return;
                foreach (string candidate in candidates) {
                    if (String.IsNullOrWhiteSpace(candidate)) continue;
                    try {
                        PreparedReply test = prepare(candidate);
                        if (test == null) continue;
                        if (test.TokenBytes != null) Array.Clear(test.TokenBytes, 0, test.TokenBytes.Length);
                        LoadCandidatesIntoReplyBox(new[] { candidate });
                        bool stagedKds = IsStagedKdsJsonCandidate(candidate);
                        SetStatusKey(stagedKds ? "StatusWatchStaged" : "StatusWatchMatched", false);
                        if (!stagedKds)
                            SaveReply(this, new RoutedEventArgs());
                        return;
                    }
                    catch (Exception) { }
                }
                SetStatusKey("StatusWatchRejected", false);
            });
        }

        private static bool IsStagedKdsJsonCandidate(string candidate)
        {
            return !String.IsNullOrEmpty(candidate)
                && (candidate.StartsWith("{\"__bridgeBundle\":\"kdsjson\"", StringComparison.Ordinal)
                    || candidate.StartsWith("{\"__bridgeBundle\":\"kdsfiles\"", StringComparison.Ordinal));
        }

        private void PasteReply(object sender, RoutedEventArgs e)
        {
            string text;
            if (!ClipboardHelper.TryGetText(out text) || String.IsNullOrWhiteSpace(text)) {
                SetStatusKey("StatusPasteEmpty", true);
                return;
            }
            stagedReplyPayload = null;
            replyBox.Text = text;
            SetStatusKey("StatusPasted", false);
        }

        private void ImportReplyFile(object sender, RoutedEventArgs e)
        {
            try {
                OpenFileDialog dialog = new OpenFileDialog {
                    Title = Strings.Get("StatusImportTitle"),
                    Filter = request.Kind == "FscActivate" ? Strings.Get("FilterFscReply") : Strings.Get("FilterReply"),
                    Multiselect = request.Kind == "FscActivate" || request.Kind == "KdsOffline",
                    CheckFileExists = true
                };
                if (dialog.ShowDialog(this) != true) return;
                LoadCandidatesIntoReplyBox(ReplyFileLoader.LoadCandidatesForKind(dialog.FileNames, request.Kind));
            }
            catch (Exception ex) {
                SetCustomStatus(ex is InvalidOperationException ? ex.Message : Strings.Get("StatusImportFailed"), true);
            }
        }

        private void ReplyDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)) {
                e.Effects = DragDropEffects.Copy;
                replyFrame.Background = ColorBrush(0xe6ebf0);
            } else {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void ReplyDragLeave(object sender, DragEventArgs e)
        {
            replyFrame.Background = Brushes.White;
        }

        private void ReplyDrop(object sender, DragEventArgs e)
        {
            replyFrame.Background = Brushes.White;
            e.Handled = true;
            try {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
                    string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0) {
                        LoadCandidatesIntoReplyBox(ReplyFileLoader.LoadCandidatesForKind(files, request.Kind));
                        return;
                    }
                }
                if (e.Data.GetDataPresent(DataFormats.UnicodeText)) {
                    string text = e.Data.GetData(DataFormats.UnicodeText) as string;
                    if (!String.IsNullOrWhiteSpace(text)) {
                        stagedReplyPayload = null;
                        replyBox.Text = text;
                        SetStatusKey("StatusPasted", false);
                    }
                }
            }
            catch (Exception ex) {
                SetCustomStatus(ex is InvalidOperationException ? ex.Message : Strings.Get("StatusImportFailed"), true);
            }
        }

        private void LoadCandidatesIntoReplyBox(string[] candidates)
        {
            if (candidates == null || candidates.Length == 0) {
                SetStatusKey("StatusImportFailed", true);
                return;
            }
            string chosen = candidates[0];
            if (candidates.Length > 1) {
                foreach (string c in candidates) {
                    try {
                        PreparedReply p = prepare(c);
                        if (p != null) {
                            if (p.TokenBytes != null) Array.Clear(p.TokenBytes, 0, p.TokenBytes.Length);
                            chosen = c;
                            break;
                        }
                    }
                    catch (Exception) { }
                }
            }
            if (chosen != null && chosen.StartsWith("{\"__bridgeBundle\":", StringComparison.Ordinal)) {
                stagedReplyPayload = chosen;
                updatingPreviewText = true;
                try { replyBox.Text = Strings.Get("StatusMultiFilesSelected") + FormatBundlePreview(chosen); }
                finally { updatingPreviewText = false; }
            }
            else {
                stagedReplyPayload = null;
                replyBox.Text = chosen;
            }
            SetStatusKey("StatusImported", false);
        }

        private static string FormatBundlePreview(string bundleJson)
        {
            try {
                JsonObject obj = StrictJson.ParseObject(bundleJson);
                JsonArray files = RequestSummaryHelper.GetValueIgnoreCase(obj, "files") as JsonArray;
                if (files != null && files.Count > 0) {
                    System.Collections.Generic.List<string> names = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < files.Count && i < 6; i++) {
                        JsonObject item = files[i] as JsonObject;
                        string n = item != null ? RequestSummaryHelper.GetStringIgnoreCase(item, "name") : null;
                        if (!String.IsNullOrEmpty(n)) names.Add(n);
                    }
                    string joined = String.Join(", ", names.ToArray());
                    if (files.Count > names.Count) joined += " (+" + (files.Count - names.Count).ToString(CultureInfo.InvariantCulture) + ")";
                    return joined;
                }
                string single = RequestSummaryHelper.GetStringIgnoreCase(obj, "name");
                if (!String.IsNullOrEmpty(single)) return single;
            }
            catch (Exception) { }
            return "bundle";
        }

        private static SolidColorBrush ColorBrush(int rgb)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }

        private static Button FlatButton(string text, string background, string foreground, string hover, string pressed,
            double minWidth, double minHeight, Thickness padding, double fontSize)
        {
            Style style = (Style)XamlReader.Parse(
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Setter Property='Background' Value='" + background + "'/><Setter Property='Foreground' Value='" + foreground + "'/>" +
                "<Setter Property='BorderThickness' Value='0'/><Setter Property='Cursor' Value='Hand'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
                "<Border x:Name='Frame' Background='{TemplateBinding Background}' BorderThickness='0' CornerRadius='0' Padding='{TemplateBinding Padding}'>" +
                "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/></Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Frame' Property='Background' Value='" + hover + "'/></Trigger>" +
                "<Trigger Property='IsPressed' Value='True'><Setter TargetName='Frame' Property='Background' Value='" + pressed + "'/></Trigger>" +
                "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='Frame' Property='Background' Value='#E2E7ED'/><Setter Property='Foreground' Value='#8A99AA'/></Trigger>" +
                "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
            return new Button {
                Content = text,
                MinWidth = minWidth,
                MinHeight = minHeight,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                Padding = padding,
                Style = style
            };
        }

        internal static Button HeaderButton(string text, bool isClose)
        {
            return FlatButton(text, "#142B45", "#FFFFFF",
                isClose ? "#B42318" : "#1E3B5C",
                isClose ? "#921B12" : "#1C69D4",
                46, 46, new Thickness(0), isClose ? 15 : 12.5);
        }

        private static Button FlatToolButton(bool onWhite = false)
        {
            return FlatButton(String.Empty, onWhite ? "#F3F5F7" : "#FFFFFF", "#182B43",
                "#E6EBF0", "#D5DEE8", 0, onWhite ? 28 : 34, new Thickness(12, 0, 12, 0), 12.5);
        }

        internal static Button ActionButton(string text, bool primary = false)
        {
            return FlatButton(text,
                primary ? "#1C69D4" : "#FFFFFF",
                primary ? "#FFFFFF" : "#182B43",
                primary ? "#1555AC" : "#E6EBF0",
                primary ? "#10458B" : "#D5DEE8",
                primary ? 108 : 96, 36, new Thickness(16, 0, 16, 0), 13.5);
        }

        private static TextBlock QrMessage(string text)
        {
            return new TextBlock {
                Text = text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(14),
                Foreground = ColorBrush(0x586a7e)
            };
        }

        private void CopyRequest(object sender, RoutedEventArgs e)
        {
            if (ClipboardHelper.TrySetText(request.Payload)) {
                SetStatusKey("StatusCopied", false);
            } else {
                SetStatusKey("StatusCopyFailed", true);
            }
        }

        private void ExportRequest(object sender, RoutedEventArgs e)
        {
            try {
                SaveFileDialog dialog = new SaveFileDialog {
                    Title = Strings.Get("StatusExportTitle"),
                    FileName = request.DefaultFileName,
                    Filter = Strings.Get("FilterAll"),
                    AddExtension = false
                };
                if (dialog.ShowDialog(this) != true) return;
                CaptureStore.ExportRequest(request, dialog.FileName);
                SetStatusKey("StatusExported", false);
            }
            catch (Exception) {
                SetStatusKey("StatusExportFailed", true);
            }
        }

        private void ReplyChanged(object sender, TextChangedEventArgs e)
        {
            if (!updatingPreviewText) stagedReplyPayload = null;
            saveButton.IsEnabled = !saving && !String.IsNullOrWhiteSpace(stagedReplyPayload ?? replyBox.Text);
        }

        private void SaveReply(object sender, RoutedEventArgs e)
        {
            string rawReply = stagedReplyPayload ?? replyBox.Text;
            if (saving || String.IsNullOrWhiteSpace(rawReply)) return;
            if (ReplyExpired()) { CloseExpired(); return; }
            saving = true;
            saveButton.IsEnabled = false;
            try {
                PreparedReply reply = prepare(rawReply);
                if (reply == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                if (ReplyExpired()) {
                    if (reply.TokenBytes != null) Array.Clear(reply.TokenBytes, 0, reply.TokenBytes.Length);
                    CloseExpired(); return;
                }
                string directory;
                try {
                    directory = store.Save(request, rawReply, delegate {
                        cancellation.ThrowIfCancellationRequested();
                        if (elapsed.Elapsed >= replyTimeout) throw new TimeoutException(Strings.Get("ErrWaitTimeout"));
                    });
                }
                catch { if (reply.TokenBytes != null) Array.Clear(reply.TokenBytes, 0, reply.TokenBytes.Length); throw; }
                outcome.SessionDirectory = directory;
                outcome.Reply = reply;
                outcome.Action = CaptureAction.Saved;
                Close();
            }
            catch (Exception error) {
                if (ReplyExpired()) { CloseExpired(); return; }
                SetCustomStatus(error is InvalidOperationException ? error.Message : Strings.Get("StatusSaveFailed"), true);
                saving = false;
                saveButton.IsEnabled = !String.IsNullOrWhiteSpace(stagedReplyPayload ?? replyBox.Text);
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
            Strings.LanguageChanged -= OnLanguageChanged;
            deadline.Stop();
            countdownTimer.Stop();
            elapsed.Stop();
            cancellationRegistration.Dispose();
            StopWatchMonitor();
        }

        private void SetStatusKey(string key, bool error)
        {
            lastStatusKey = key;
            customStatusText = null;
            statusError = error;
            status.Text = Strings.Get(key);
            status.Foreground = error ? AuthStatus.Error : AuthStatus.Neutral;
        }

        private void SetCustomStatus(string text, bool error)
        {
            customStatusText = text;
            statusError = error;
            status.Text = text;
            status.Foreground = error ? AuthStatus.Error : AuthStatus.Neutral;
        }
    }

    internal static class ClipboardHelper
    {
        private const uint CfUnicodeText = 13;
        private const uint GmemMoveable = 0x0002;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr newOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint format, IntPtr mem);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetClipboardData(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        private static bool OpenWithRetry()
        {
            for (int attempt = 0; attempt < 8; attempt++) {
                if (OpenClipboard(IntPtr.Zero)) return true;
                Thread.Sleep(25);
            }
            return false;
        }

        internal static bool TrySetText(string text)
        {
            if (text == null) return false;
            if (!OpenWithRetry()) return false;
            IntPtr hGlobal = IntPtr.Zero;
            try {
                if (!EmptyClipboard()) return false;
                char[] chars = new char[text.Length + 1];
                text.CopyTo(0, chars, 0, text.Length);
                chars[text.Length] = '\0';
                hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)(chars.Length * 2));
                if (hGlobal == IntPtr.Zero) return false;
                IntPtr locked = GlobalLock(hGlobal);
                if (locked == IntPtr.Zero) return false;
                try { Marshal.Copy(chars, 0, locked, chars.Length); }
                finally { GlobalUnlock(hGlobal); }
                if (SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero) return false;
                hGlobal = IntPtr.Zero;
                return true;
            }
            finally {
                CloseClipboard();
                if (hGlobal != IntPtr.Zero) GlobalFree(hGlobal);
            }
        }

        internal static bool TryGetText(out string text)
        {
            text = null;
            if (!IsClipboardFormatAvailable(CfUnicodeText)) return false;
            if (!OpenWithRetry()) return false;
            try {
                IntPtr handle = GetClipboardData(CfUnicodeText);
                if (handle == IntPtr.Zero) return false;
                IntPtr locked = GlobalLock(handle);
                if (locked == IntPtr.Zero) return false;
                try { text = Marshal.PtrToStringUni(locked); return text != null; }
                finally { GlobalUnlock(handle); }
            }
            finally {
                CloseClipboard();
            }
        }
    }
}
