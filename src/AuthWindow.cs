using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
        private readonly TextBlock requestSectionTitle;
        private readonly TextBlock replySectionTitle;
        private readonly Border qrRegion;
        private readonly TextBox replyBox;
        private readonly Border replyFrame;
        private readonly TextBlock dropHint;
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
        private readonly Button langZhButton;
        private readonly Button langEnButton;
        private readonly Button langJaButton;

        private WatchFolderMonitor watchMonitor;
        private CancellationTokenRegistration cancellationRegistration;
        private bool closed;
        private bool saving;
        private string lastStatusKey = "StatusWaiting";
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

            Width = 860;
            Height = 720;
            MinWidth = 780;
            MinHeight = 660;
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
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = root;

            Border header = new Border {
                Background = ColorBrush(0x142b45),
                BorderBrush = ColorBrush(0x1c69d4),
                BorderThickness = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(26, 14, 26, 14)
            };
            Grid headerContent = new Grid();
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel heading = new StackPanel();
            heading.Children.Add(new TextBlock {
                Text = "ISTA",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0xbed2e8)
            });
            headerTitle = new TextBlock {
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Margin = new Thickness(0, 3, 0, 0)
            };
            heading.Children.Add(headerTitle);
            headerContent.Children.Add(heading);

            StackPanel headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            StackPanel langSwitch = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            langZhButton = LangButton("中文", UiLanguage.ZhCn);
            langEnButton = LangButton("EN", UiLanguage.EnUs);
            langJaButton = LangButton("日本語", UiLanguage.JaJp);
            langSwitch.Children.Add(langZhButton);
            langSwitch.Children.Add(langEnButton);
            langSwitch.Children.Add(langJaButton);
            headerRight.Children.Add(langSwitch);
            headerRight.Children.Add(BrandHeader.Create());
            Grid.SetColumn(headerRight, 1);
            headerContent.Children.Add(headerRight);
            header.Child = headerContent;
            root.Children.Add(header);

            Border infoBar = new Border {
                Background = Brushes.White,
                BorderBrush = ColorBrush(0xdbe1e8),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(26, 10, 26, 10)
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
                    Foreground = ColorBrush(0x687687),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                });
                vinPanel.Children.Add(new TextBlock {
                    Text = request.Vin,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = new FontFamily("Consolas, Segoe UI"),
                    Foreground = ColorBrush(0x182b43),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 14, 0)
                });
            }
            Border badgeBorder = new Border {
                Background = ColorBrush(0xe8f1fc),
                BorderBrush = ColorBrush(0xc3daf7),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            kindBadge = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = ColorBrush(0x14509e) };
            badgeBorder.Child = kindBadge;
            vinPanel.Children.Add(badgeBorder);
            infoGrid.Children.Add(vinPanel);

            targetSummary = new TextBlock {
                FontSize = 12,
                Foreground = ColorBrush(0x47586b),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(16, 0, 16, 0)
            };
            Grid.SetColumn(targetSummary, 1);
            infoGrid.Children.Add(targetSummary);

            sizeLabel = new TextBlock {
                FontSize = 12,
                Foreground = ColorBrush(0x687687),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(sizeLabel, 2);
            infoGrid.Children.Add(sizeLabel);

            infoBar.Child = infoGrid;
            Grid.SetRow(infoBar, 1);
            root.Children.Add(infoBar);

            Grid body = new Grid { Margin = new Thickness(26, 18, 26, 16) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(body, 2);
            root.Children.Add(body);

            Grid requestPanel = new Grid();
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            requestPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            requestSectionTitle = SectionTitle();
            requestPanel.Children.Add(requestSectionTitle);
            qrRegion = new Border {
                BorderBrush = ColorBrush(0xd6dde6),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Background = Brushes.White,
                MinHeight = 220,
                Padding = new Thickness(12),
                Child = QrMessage(Strings.Get("StatusQrPreparing"))
            };
            Grid.SetRow(qrRegion, 1);
            requestPanel.Children.Add(qrRegion);

            Grid requestActions = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            requestActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            copyButton = ActionButton(String.Empty);
            copyButton.Click += CopyRequest;
            requestActions.Children.Add(copyButton);
            exportButton = ActionButton(String.Empty);
            exportButton.Click += ExportRequest;
            Grid.SetColumn(exportButton, 2);
            requestActions.Children.Add(exportButton);
            Grid.SetRow(requestActions, 2);
            requestPanel.Children.Add(requestActions);
            body.Children.Add(requestPanel);

            Grid replyPanel = new Grid();
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            replyPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid replyHeader = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            replyHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            replyHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            replySectionTitle = new TextBlock {
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0x182b43),
                VerticalAlignment = VerticalAlignment.Center
            };
            replyHeader.Children.Add(replySectionTitle);

            StackPanel replyTools = new StackPanel { Orientation = Orientation.Horizontal };
            pasteButton = MiniButton();
            pasteButton.Click += PasteReply;
            importButton = MiniButton();
            importButton.Margin = new Thickness(8, 0, 0, 0);
            importButton.Click += ImportReplyFile;
            clearButton = MiniButton();
            clearButton.Margin = new Thickness(8, 0, 0, 0);
            clearButton.Click += delegate { replyBox.Clear(); };
            replyTools.Children.Add(pasteButton);
            replyTools.Children.Add(importButton);
            replyTools.Children.Add(clearButton);
            Grid.SetColumn(replyTools, 1);
            replyHeader.Children.Add(replyTools);
            replyPanel.Children.Add(replyHeader);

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
                Background = Brushes.White,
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
                BorderBrush = ColorBrush(0xd6dde6),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Background = Brushes.White,
                Child = replyBox
            };
            Grid.SetRow(replyFrame, 1);
            replyPanel.Children.Add(replyFrame);

            dropHint = new TextBlock {
                FontSize = 11.5,
                Foreground = ColorBrush(0x687687),
                Margin = new Thickness(0, 6, 0, 0)
            };
            Grid.SetRow(dropHint, 2);
            replyPanel.Children.Add(dropHint);

            Grid.SetColumn(replyPanel, 2);
            body.Children.Add(replyPanel);

            Border watchBar = new Border {
                Background = ColorBrush(0xeef2f6),
                BorderBrush = ColorBrush(0xdbe1e8),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(26, 8, 26, 8)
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
                Foreground = ColorBrush(0x47586b),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(watchPathText, 1);
            watchGrid.Children.Add(watchPathText);

            autoExportCheckBox = new CheckBox {
                IsChecked = this.settings.AutoExportToWatch,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12,
                Foreground = ColorBrush(0x324559)
            };
            autoExportCheckBox.Checked += WatchSettingChanged;
            autoExportCheckBox.Unchecked += WatchSettingChanged;
            Grid.SetColumn(autoExportCheckBox, 2);
            watchGrid.Children.Add(autoExportCheckBox);

            watchBrowseButton = MiniButton();
            watchBrowseButton.Click += BrowseWatchFolder;
            Grid.SetColumn(watchBrowseButton, 3);
            watchGrid.Children.Add(watchBrowseButton);

            watchBar.Child = watchGrid;
            Grid.SetRow(watchBar, 3);
            root.Children.Add(watchBar);

            Border footerRegion = new Border {
                Background = Brushes.White,
                BorderBrush = ColorBrush(0xdbe1e8),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(26, 14, 26, 14)
            };
            Grid footer = new Grid();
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
                Margin = new Thickness(0, 0, 16, 0),
                FontSize = 12.5,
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
            saveButton.Margin = new Thickness(12, 0, 0, 0);
            saveButton.IsEnabled = false;
            saveButton.Click += SaveReply;
            replyActions.Children.Add(saveButton);
            Grid.SetColumn(replyActions, 2);
            footer.Children.Add(replyActions);
            footerRegion.Child = footer;
            Grid.SetRow(footerRegion, 4);
            root.Children.Add(footerRegion);

            ApplyLocalization();
            Strings.LanguageChanged += OnLanguageChanged;

            Loaded += OnLoaded;
            Closed += WindowClosed;
        }

        internal CaptureOutcome Outcome { get { return outcome; } }

        private Button LangButton(string text, UiLanguage language)
        {
            Button btn = new Button {
                Content = text,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(4, 0, 0, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Background = Brushes.Transparent,
                Foreground = ColorBrush(0xd4e2f2),
                BorderBrush = ColorBrush(0x4c749e),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += delegate {
                Strings.CurrentLanguage = language;
                settings.Language = Strings.LanguageCode(language);
                settings.Save();
            };
            return btn;
        }

        private void UpdateLangButtons()
        {
            UiLanguage cur = Strings.CurrentLanguage;
            StyleLang(langZhButton, cur == UiLanguage.ZhCn);
            StyleLang(langEnButton, cur == UiLanguage.EnUs);
            StyleLang(langJaButton, cur == UiLanguage.JaJp);
        }

        private static void StyleLang(Button button, bool active)
        {
            button.Background = active ? ColorBrush(0x1c69d4) : Brushes.Transparent;
            button.Foreground = active ? Brushes.White : ColorBrush(0xd4e2f2);
            button.BorderBrush = active ? ColorBrush(0x5da0f8) : ColorBrush(0x4c749e);
        }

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
            requestSectionTitle.Text = Strings.Get("RequestSection");
            replySectionTitle.Text = Strings.Get("ReplySection");
            copyButton.Content = Strings.Get("CopyRequest");
            exportButton.Content = Strings.Get("ExportRequest");
            pasteButton.Content = Strings.Get("PasteReply");
            importButton.Content = Strings.Get("ImportFile");
            clearButton.Content = Strings.Get("ClearReply");
            dropHint.Text = Strings.Get("DropHint");
            watchCheckBox.Content = Strings.Get("WatchLabel");
            autoExportCheckBox.Content = Strings.Get("WatchAutoExport");
            watchBrowseButton.Content = Strings.Get("WatchBrowse");
            watchPathText.Text = String.IsNullOrWhiteSpace(settings.WatchDirectory)
                ? Strings.Get("WatchNotSet") : settings.WatchDirectory;
            cancelButton.Content = Strings.Get("Cancel");
            saveButton.Content = Strings.Get("Submit");

            RequestSummary summary = RequestSummaryHelper.Summarize(request);
            kindBadge.Text = summary.KindLabel;
            targetSummary.Text = Strings.Get("TargetsLabel") + ": " + summary.TargetsSummary;
            sizeLabel.Text = Strings.Get("SizeLabel") + ": " + summary.SizeLabel;

            if (qrTooLarge) qrRegion.Child = QrMessage(Strings.Get("StatusQrTooLarge"));
            else if (qrFailed) qrRegion.Child = QrMessage(Strings.Get("StatusQrFailed"));

            if (customStatusText != null) status.Text = customStatusText;
            else status.Text = Strings.Get(lastStatusKey);
            status.Foreground = statusError ? AuthStatus.Error : AuthStatus.Neutral;

            UpdateLangButtons();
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
            countdownText.Text = Strings.Get("CountdownPrefix") + mins.ToString("00", CultureInfo.InvariantCulture) + ":" + secs.ToString("00", CultureInfo.InvariantCulture);
            countdownText.Foreground = totalSeconds <= 60 ? AuthStatus.Warning : AuthStatus.Neutral;
        }

        private void WatchSettingChanged(object sender, RoutedEventArgs e)
        {
            if (closed) return;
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
                    settings.WatchDirectory = dialog.SelectedPath;
                    settings.WatchEnabled = true;
                    watchCheckBox.IsChecked = true;
                    watchPathText.Text = settings.WatchDirectory;
                    settings.Save();
                    RefreshWatchMonitor();
                }
            }
            catch (Exception) { }
        }

        private void RefreshWatchMonitor()
        {
            StopWatchMonitor();
            if (closed || !settings.WatchEnabled || String.IsNullOrWhiteSpace(settings.WatchDirectory) || !Directory.Exists(settings.WatchDirectory))
                return;
            try {
                watchMonitor = new WatchFolderMonitor(settings.WatchDirectory, request, settings.AutoExportToWatch, HandleWatchCandidates);
                SetStatusKey("StatusWatchActive", false);
            }
            catch (Exception) { }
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
                        SetStatusKey("StatusWatchMatched", false);
                        replyBox.Text = candidate;
                        SaveReply(this, new RoutedEventArgs());
                        return;
                    }
                    catch (Exception) { }
                }
                SetStatusKey("StatusWatchRejected", false);
            });
        }

        private void PasteReply(object sender, RoutedEventArgs e)
        {
            string text;
            if (!ClipboardHelper.TryGetText(out text) || String.IsNullOrWhiteSpace(text)) {
                SetStatusKey("StatusPasteEmpty", true);
                return;
            }
            replyBox.Text = text;
            SetStatusKey("StatusPasted", false);
        }

        private void ImportReplyFile(object sender, RoutedEventArgs e)
        {
            try {
                OpenFileDialog dialog = new OpenFileDialog {
                    Title = Strings.Get("StatusImportTitle"),
                    Filter = Strings.Get("FilterReply"),
                    CheckFileExists = true
                };
                if (dialog.ShowDialog(this) != true) return;
                LoadCandidatesIntoReplyBox(ReplyFileLoader.LoadCandidateTexts(dialog.FileName));
            }
            catch (Exception ex) {
                SetCustomStatus(ex is InvalidOperationException ? ex.Message : Strings.Get("StatusImportFailed"), true);
            }
        }

        private void ReplyDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)) {
                e.Effects = DragDropEffects.Copy;
                replyFrame.BorderBrush = ColorBrush(0x1c69d4);
                replyFrame.BorderThickness = new Thickness(2);
            } else {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void ReplyDragLeave(object sender, DragEventArgs e)
        {
            replyFrame.BorderBrush = ColorBrush(0xd6dde6);
            replyFrame.BorderThickness = new Thickness(1);
        }

        private void ReplyDrop(object sender, DragEventArgs e)
        {
            replyFrame.BorderBrush = ColorBrush(0xd6dde6);
            replyFrame.BorderThickness = new Thickness(1);
            e.Handled = true;
            try {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
                    string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0) {
                        LoadCandidatesIntoReplyBox(ReplyFileLoader.LoadCandidateTexts(files[0]));
                        return;
                    }
                }
                if (e.Data.GetDataPresent(DataFormats.UnicodeText)) {
                    string text = e.Data.GetData(DataFormats.UnicodeText) as string;
                    if (!String.IsNullOrWhiteSpace(text)) {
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
            replyBox.Text = chosen;
            SetStatusKey("StatusImported", false);
        }

        private static SolidColorBrush ColorBrush(int rgb)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }

        private static TextBlock SectionTitle()
        {
            return new TextBlock {
                FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0x182b43), Margin = new Thickness(0, 0, 0, 10)
            };
        }

        private static Button MiniButton()
        {
            return new Button {
                Padding = new Thickness(10, 3, 10, 3),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Background = Brushes.White,
                Foreground = ColorBrush(0x182b43),
                BorderBrush = ColorBrush(0xc3cedb),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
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
            return new Button {
                Content = text,
                MinWidth = 108,
                MinHeight = 38,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(16, 7, 16, 7),
                Style = style
            };
        }

        private static TextBlock QrMessage(string text)
        {
            return new TextBlock {
                Text = text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(18),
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
            saveButton.IsEnabled = !saving && !String.IsNullOrWhiteSpace(replyBox.Text);
        }

        private void SaveReply(object sender, RoutedEventArgs e)
        {
            if (saving || String.IsNullOrWhiteSpace(replyBox.Text)) return;
            if (ReplyExpired()) { CloseExpired(); return; }
            saving = true;
            saveButton.IsEnabled = false;
            try {
                PreparedReply reply = prepare(replyBox.Text);
                if (reply == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                if (ReplyExpired()) {
                    if (reply.TokenBytes != null) Array.Clear(reply.TokenBytes, 0, reply.TokenBytes.Length);
                    CloseExpired(); return;
                }
                string directory;
                try {
                    directory = store.Save(request, replyBox.Text, delegate {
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
                hGlobal = IntPtr.Zero; // Owned by Windows after SetClipboardData succeeds.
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
