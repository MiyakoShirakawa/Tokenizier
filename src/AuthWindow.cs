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
        private readonly TextBlock step1Title;
        private readonly TextBlock step2Title;
        private readonly TextBlock step3Title;
        private readonly Border qrRegion;
        private readonly Border dropVisualPanel;
        private readonly TextBlock dropSummaryText;
        private readonly TextBox replyBox;
        private readonly Border replyFrame;
        private readonly TextBlock step3VinText;
        private readonly TextBlock step3CheckText;
        private readonly TextBlock status;
        private readonly TextBlock countdownText;
        private readonly Button copyButton;
        private readonly Button exportButton;
        private readonly Button toggleRawButton;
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
        private bool rawMode;
        private string lastStatusKey = "StatusWaiting";
        private string stagedReplyPayload;
        private string stagedBundleSummary;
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
            if (!String.IsNullOrEmpty(this.settings.Language)) {
                Strings.CurrentLanguage = Strings.ParseLanguage(this.settings.Language);
            }

            outcome = new CaptureOutcome { Action = CaptureAction.Cancelled };

            deadline = new DispatcherTimer(DispatcherPriority.Send) { Interval = replyTimeout };
            deadline.Tick += delegate { deadline.Stop(); if (!closed) CloseExpired(); };

            countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            countdownTimer.Tick += delegate { UpdateCountdown(); };

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Width = 820;
            Height = 540;
            MinWidth = 820;
            MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ColorBrush(0xf3f5f7);
            Foreground = ColorBrush(0x182b43);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 13.5;
            ShowInTaskbar = true;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = new Border {
                BorderThickness = new Thickness(1),
                BorderBrush = ColorBrush(0xb8c4d2),
                Background = ColorBrush(0xf3f5f7),
                Child = root
            };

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
                Margin = new Thickness(20, 12, 20, 0),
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
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            Grid.SetRow(body, 2);
            root.Children.Add(body);

            Border step1Card = new Border { Background = Brushes.White, Padding = new Thickness(12) };
            Grid step1Grid = new Grid();
            step1Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            step1Grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            step1Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            step1Title = new TextBlock {
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = ColorBrush(0x182b43),
                Margin = new Thickness(0, 0, 0, 8)
            };
            step1Grid.Children.Add(step1Title);

            qrRegion = new Border {
                BorderThickness = new Thickness(1),
                BorderBrush = ColorBrush(0xe2e7ed),
                Background = ColorBrush(0xf3f5f7),
                Padding = new Thickness(8),
                Child = QrMessage(Strings.Get("StatusQrPreparing"))
            };
            Grid.SetRow(qrRegion, 1);
            step1Grid.Children.Add(qrRegion);

            Grid requestActions = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            requestActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            requestActions.ColumnDefinitions.Add(new ColumnDefinition());
            copyButton = FlatToolButton(true);
            copyButton.Click += CopyRequest;
            requestActions.Children.Add(copyButton);
            exportButton = FlatToolButton(true);
            exportButton.Click += ExportRequest;
            Grid.SetColumn(exportButton, 2);
            requestActions.Children.Add(exportButton);
            Grid.SetRow(requestActions, 2);
            step1Grid.Children.Add(requestActions);
            step1Card.Child = step1Grid;
            body.Children.Add(step1Card);

            Border step2Card = new Border { Background = Brushes.White, Padding = new Thickness(12) };
            Grid step2Grid = new Grid();
            step2Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            step2Grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            step2Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid step2Header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            step2Header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            step2Header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            step2Title = new TextBlock {
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = ColorBrush(0x182b43),
                VerticalAlignment = VerticalAlignment.Center
            };
            step2Header.Children.Add(step2Title);
            toggleRawButton = FlatToolButton(true);
            toggleRawButton.MinHeight = 24;
            toggleRawButton.Padding = new Thickness(10, 0, 10, 0);
            toggleRawButton.FontSize = 11.5;
            toggleRawButton.Click += ToggleRawEditor;
            Grid.SetColumn(toggleRawButton, 1);
            step2Header.Children.Add(toggleRawButton);
            step2Grid.Children.Add(step2Header);

            Grid dropAreaHost = new Grid();
            replyBox = new TextBox {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(10),
                FontSize = 12,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                Foreground = ColorBrush(0x182b43),
                Background = Brushes.Transparent,
                SelectionBrush = ColorBrush(0x1c69d4),
                CaretBrush = ColorBrush(0x1c69d4),
                AllowDrop = true,
                BorderThickness = new Thickness(0),
                Visibility = Visibility.Collapsed
            };
            replyBox.TextChanged += ReplyChanged;
            replyBox.PreviewDragOver += ReplyDragOver;
            replyBox.DragLeave += ReplyDragLeave;
            replyBox.Drop += ReplyDrop;

            dropSummaryText = new TextBlock {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = ColorBrush(0x586a7e),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(14)
            };
            dropVisualPanel = new Border {
                Background = Brushes.Transparent,
                AllowDrop = true,
                Child = dropSummaryText
            };
            dropVisualPanel.PreviewDragOver += ReplyDragOver;
            dropVisualPanel.DragLeave += ReplyDragLeave;
            dropVisualPanel.Drop += ReplyDrop;

            dropAreaHost.Children.Add(dropVisualPanel);
            dropAreaHost.Children.Add(replyBox);

            replyFrame = new Border {
                BorderThickness = new Thickness(1.5),
                BorderBrush = ColorBrush(0xcad5e2),
                Background = ColorBrush(0xf3f5f7),
                AllowDrop = true,
                Child = dropAreaHost
            };
            replyFrame.PreviewDragOver += ReplyDragOver;
            replyFrame.DragLeave += ReplyDragLeave;
            replyFrame.Drop += ReplyDrop;
            Grid.SetRow(replyFrame, 1);
            step2Grid.Children.Add(replyFrame);

            Grid replyTools = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            replyTools.ColumnDefinitions.Add(new ColumnDefinition());
            replyTools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            replyTools.ColumnDefinitions.Add(new ColumnDefinition());
            replyTools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            replyTools.ColumnDefinitions.Add(new ColumnDefinition());

            importButton = FlatToolButton(true);
            importButton.Click += ImportReplyFile;
            replyTools.Children.Add(importButton);
            pasteButton = FlatToolButton(true);
            pasteButton.Click += PasteReply;
            Grid.SetColumn(pasteButton, 2);
            replyTools.Children.Add(pasteButton);
            clearButton = FlatToolButton(true);
            clearButton.Click += ClearAllInputs;
            Grid.SetColumn(clearButton, 4);
            replyTools.Children.Add(clearButton);
            Grid.SetRow(replyTools, 2);
            step2Grid.Children.Add(replyTools);
            step2Card.Child = step2Grid;
            Grid.SetColumn(step2Card, 2);
            body.Children.Add(step2Card);

            Border step3Card = new Border { Background = Brushes.White, Padding = new Thickness(12) };
            Grid step3Grid = new Grid();
            step3Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            step3Grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            step3Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            step3Title = new TextBlock {
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = ColorBrush(0x182b43),
                Margin = new Thickness(0, 0, 0, 8)
            };
            step3Grid.Children.Add(step3Title);

            Border step3StateBox = new Border {
                Background = ColorBrush(0xf3f5f7),
                BorderBrush = ColorBrush(0xe2e7ed),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10)
            };
            StackPanel step3StateStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            step3VinText = new TextBlock {
                FontSize = 12,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                Foreground = ColorBrush(0x586a7e),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 8)
            };
            step3CheckText = new TextBlock {
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = ColorBrush(0x586a7e),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            countdownText = new TextBlock {
                FontSize = 15,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontWeight = FontWeights.Bold,
                Foreground = ColorBrush(0x586a7e)
            };
            step3StateStack.Children.Add(step3VinText);
            step3StateStack.Children.Add(step3CheckText);
            step3StateStack.Children.Add(countdownText);
            step3StateBox.Child = step3StateStack;
            Grid.SetRow(step3StateBox, 1);
            step3Grid.Children.Add(step3StateBox);

            StackPanel step3Actions = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            saveButton = ActionButton(String.Empty, true);
            saveButton.IsEnabled = false;
            saveButton.Click += SaveReply;
            cancelButton = ActionButton(String.Empty);
            cancelButton.IsCancel = true;
            cancelButton.Margin = new Thickness(0, 6, 0, 0);
            cancelButton.Click += delegate { Close(); };
            step3Actions.Children.Add(saveButton);
            step3Actions.Children.Add(cancelButton);
            Grid.SetRow(step3Actions, 2);
            step3Grid.Children.Add(step3Actions);
            step3Card.Child = step3Grid;
            Grid.SetColumn(step3Card, 4);
            body.Children.Add(step3Card);

            Border watchBar = new Border {
                Background = Brushes.White,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Margin = new Thickness(20, 10, 20, 0),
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

            Grid footer = new Grid { Margin = new Thickness(20, 10, 20, 14) };
            status = new TextBlock {
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = AuthStatus.Neutral
            };
            footer.Children.Add(status);
            Grid.SetRow(footer, 4);
            root.Children.Add(footer);

            ApplyLocalization();
            Strings.LanguageChanged += OnLanguageChanged;

            PreviewKeyDown += OnAuthPreviewKeyDown;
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
            step1Title.Text = Strings.Get("Step1Title");
            step2Title.Text = Strings.Get("Step2Title");
            step3Title.Text = Strings.Get("Step3Title");
            copyButton.Content = Strings.Get("CopyRequest");
            exportButton.Content = Strings.Get("ExportRequest");
            toggleRawButton.Content = Strings.Get("ToggleRawBtn");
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
            step3VinText.Text = Strings.Get("Step3VinPrefix") + (String.IsNullOrWhiteSpace(request.Vin) ? "--" : request.Vin);

            RequestSummary summary = RequestSummaryHelper.Summarize(request);
            kindBadge.Text = summary.KindLabel;
            targetSummary.Text = summary.TargetsSummary;
            sizeLabel.Text = summary.SizeLabel;

            if (qrTooLarge) qrRegion.Child = QrMessage(Strings.Get("StatusQrTooLarge"));
            else if (qrFailed) qrRegion.Child = QrMessage(Strings.Get("StatusQrFailed"));

            if (customStatusText != null) status.Text = customStatusText;
            else status.Text = Strings.Get(lastStatusKey);
            status.Foreground = statusError ? AuthStatus.Error : AuthStatus.Neutral;

            RefreshStep2And3Visuals();
            UpdateCountdown();
        }

        private void ToggleRawEditor(object sender, RoutedEventArgs e)
        {
            rawMode = !rawMode;
            dropVisualPanel.Visibility = rawMode ? Visibility.Collapsed : Visibility.Visible;
            replyBox.Visibility = rawMode ? Visibility.Visible : Visibility.Collapsed;
            if (rawMode) {
                replyBox.Focus();
            }
        }

        private void ClearAllInputs(object sender, RoutedEventArgs e)
        {
            stagedReplyPayload = null;
            stagedBundleSummary = null;
            replyBox.Clear();
            SetStatusKey("StatusWaiting", false);
        }

        private void RefreshStep2And3Visuals()
        {
            bool hasPayload = !String.IsNullOrWhiteSpace(stagedReplyPayload ?? replyBox.Text);
            if (hasPayload) {
                if (!String.IsNullOrEmpty(stagedBundleSummary)) {
                    dropSummaryText.Text = Strings.Get("StatusMultiFilesSelected") + stagedBundleSummary;
                } else {
                    dropSummaryText.Text = Strings.Get(lastStatusKey == "StatusPasted" ? "StatusPasted" : "StatusImported");
                }
                dropSummaryText.Foreground = ColorBrush(0x137333);
            } else {
                dropSummaryText.Text = Strings.Get("DropWaiting");
                dropSummaryText.Foreground = ColorBrush(0x586a7e);
            }

            if (statusError) {
                step3CheckText.Text = Strings.Get("Step3Invalid");
                step3CheckText.Foreground = AuthStatus.Error;
            } else if (hasPayload) {
                step3CheckText.Text = Strings.Get("Step3Ready");
                step3CheckText.Foreground = ColorBrush(0x137333);
            } else {
                step3CheckText.Text = Strings.Get("Step3Pending");
                step3CheckText.Foreground = ColorBrush(0x586a7e);
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            EnsureWindowVisibleOnScreen(this);
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            Activate();
            TimeSpan remaining = replyTimeout - elapsed.Elapsed;
            deadline.Interval = remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : remaining;
            deadline.Start();
            countdownTimer.Start();
            UpdateCountdown();
            cancellationRegistration = cancellation.Register(delegate {
                try { Dispatcher.BeginInvoke((Action)delegate { if (!closed) Close(); }); }
                catch (InvalidOperationException) { }
            });
            RequestSummary summary = RequestSummaryHelper.Summarize(request);
            RequestHistoryStore.Record(request.Vin, request.Kind, request.DefaultFileName, summary.TargetsSummary, request.PayloadBytes);
            RenderQr();
            RefreshWatchMonitor();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (closed) return;
            if (Dispatcher.CheckAccess()) EnsureWindowVisibleOnScreen(this);
            else Dispatcher.BeginInvoke((Action)delegate { if (!closed) EnsureWindowVisibleOnScreen(this); });
        }

        internal static Rect ClampDipRectToWorkingArea(Rect windowDipRect, Rect workAreaDip)
        {
            double width = windowDipRect.Width > 0 ? windowDipRect.Width : 1;
            double height = windowDipRect.Height > 0 ? windowDipRect.Height : 1;
            double maxX = workAreaDip.Right - width;
            double maxY = workAreaDip.Bottom - height;
            double x = windowDipRect.Left;
            double y = windowDipRect.Top;
            if (maxX < workAreaDip.Left) x = workAreaDip.Left;
            else x = Math.Max(workAreaDip.Left, Math.Min(x, maxX));
            if (maxY < workAreaDip.Top) y = workAreaDip.Top;
            else y = Math.Max(workAreaDip.Top, Math.Min(y, maxY));
            return new Rect(x, y, width, height);
        }

        internal static void EnsureWindowVisibleOnScreen(Window window)
        {
            if (window == null) return;
            try {
                Matrix fromDevice = Matrix.Identity;
                Matrix toDevice = Matrix.Identity;
                PresentationSource source = PresentationSource.FromVisual(window);
                if (source != null && source.CompositionTarget != null) {
                    fromDevice = source.CompositionTarget.TransformFromDevice;
                    toDevice = source.CompositionTarget.TransformToDevice;
                }

                double winW = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
                double winH = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
                if (Double.IsNaN(winW) || winW <= 0) winW = window.MinWidth > 0 ? window.MinWidth : 540;
                if (Double.IsNaN(winH) || winH <= 0) winH = window.MinHeight > 0 ? window.MinHeight : 290;

                bool hasUsableOwner = window.Owner != null && window.Owner.IsVisible && window.Owner.WindowState != WindowState.Minimized;
                bool needsCenter = Double.IsNaN(window.Left) || Double.IsNaN(window.Top) ||
                    (!hasUsableOwner && window.WindowStartupLocation == WindowStartupLocation.CenterOwner);

                System.Windows.Forms.Screen targetScreen = null;
                if (hasUsableOwner && !Double.IsNaN(window.Owner.Left) && !Double.IsNaN(window.Owner.Top)) {
                    double ow = window.Owner.ActualWidth > 0 ? window.Owner.ActualWidth : window.Owner.Width;
                    double oh = window.Owner.ActualHeight > 0 ? window.Owner.ActualHeight : window.Owner.Height;
                    Point ownerCenterPx = toDevice.Transform(new Point(window.Owner.Left + (ow > 0 ? ow / 2.0 : 0), window.Owner.Top + (oh > 0 ? oh / 2.0 : 0)));
                    targetScreen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)Math.Round(ownerCenterPx.X), (int)Math.Round(ownerCenterPx.Y)));
                } else if (!needsCenter) {
                    Point topLeftPx = toDevice.Transform(new Point(window.Left, window.Top));
                    Point bottomRightPx = toDevice.Transform(new Point(window.Left + winW, window.Top + winH));
                    System.Drawing.Rectangle currentPx = new System.Drawing.Rectangle(
                        (int)Math.Round(topLeftPx.X),
                        (int)Math.Round(topLeftPx.Y),
                        Math.Max(1, (int)Math.Round(bottomRightPx.X - topLeftPx.X)),
                        Math.Max(1, (int)Math.Round(bottomRightPx.Y - topLeftPx.Y)));
                    System.Windows.Forms.Screen[] all = System.Windows.Forms.Screen.AllScreens;
                    for (int i = 0; i < all.Length; i++) {
                        System.Drawing.Rectangle inter = System.Drawing.Rectangle.Intersect(currentPx, all[i].WorkingArea);
                        if (inter.Width >= 64 && inter.Height >= 32) {
                            targetScreen = System.Windows.Forms.Screen.FromRectangle(currentPx);
                            break;
                        }
                    }
                }
                if (targetScreen == null) {
                    targetScreen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position)
                        ?? System.Windows.Forms.Screen.PrimaryScreen;
                }
                System.Drawing.Rectangle areaPx = targetScreen != null
                    ? targetScreen.WorkingArea
                    : new System.Drawing.Rectangle(0, 0, 1024, 768);

                Point workTopLeftDip = fromDevice.Transform(new Point(areaPx.Left, areaPx.Top));
                Point workBottomRightDip = fromDevice.Transform(new Point(areaPx.Right, areaPx.Bottom));
                Rect workAreaDip = new Rect(
                    workTopLeftDip.X,
                    workTopLeftDip.Y,
                    Math.Max(1, workBottomRightDip.X - workTopLeftDip.X),
                    Math.Max(1, workBottomRightDip.Y - workTopLeftDip.Y));

                double startX = needsCenter ? (workAreaDip.Left + (workAreaDip.Width - winW) / 2.0) : window.Left;
                double startY = needsCenter ? (workAreaDip.Top + (workAreaDip.Height - winH) / 2.0) : window.Top;
                Rect clamped = ClampDipRectToWorkingArea(new Rect(startX, startY, winW, winH), workAreaDip);
                if (needsCenter || Double.IsNaN(window.Left) || Math.Abs(window.Left - clamped.Left) >= 0.5) {
                    window.Left = clamped.Left;
                }
                if (needsCenter || Double.IsNaN(window.Top) || Math.Abs(window.Top - clamped.Top) >= 0.5) {
                    window.Top = clamped.Top;
                }
            }
            catch (Exception) { }
        }

        private void OnAuthPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (closed || saving) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control || e.Key != Key.V) return;
            bool hasFiles = false;
            System.Collections.Specialized.StringCollection fileDrop = null;
            try {
                if (Clipboard.ContainsFileDropList()) {
                    fileDrop = Clipboard.GetFileDropList();
                    hasFiles = fileDrop != null && fileDrop.Count > 0;
                }
            }
            catch (Exception) {
                hasFiles = false;
            }
            if (!hasFiles && replyBox.IsKeyboardFocusWithin && replyBox.Visibility == Visibility.Visible) {
                return;
            }
            e.Handled = true;
            if (hasFiles) {
                try {
                    string[] paths = new string[fileDrop.Count];
                    fileDrop.CopyTo(paths, 0);
                    LoadCandidatesIntoReplyBox(ReplyFileLoader.LoadCandidatesForKind(paths, request.Kind));
                }
                catch (Exception ex) {
                    SetCustomStatus(ex is InvalidOperationException ? ex.Message : Strings.Get("StatusImportFailed"), true);
                }
                return;
            }
            PasteReply(this, new RoutedEventArgs());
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
            countdownText.Foreground = totalSeconds <= 60 ? AuthStatus.Warning : ColorBrush(0x586a7e);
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
                    string normalizedDir;
                    string errKey;
                    if (!WorkbenchStorage.TryValidateWatchDirectory(dialog.SelectedPath, out normalizedDir, out errKey)) {
                        string statusKey = !String.IsNullOrEmpty(errKey) && Strings.Get(errKey) != errKey ? errKey : "StatusWatchFailed";
                        SetStatusKey(statusKey, true);
                        return;
                    }
                    if (!Directory.Exists(normalizedDir)) {
                        SetStatusKey("ErrWatchDirMissing", true);
                        return;
                    }
                    string prevDir = settings.WatchDirectory;
                    bool prevEnabled = settings.WatchEnabled;
                    settings.WatchDirectory = normalizedDir;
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
            string normalizedDir;
            string errKey;
            if (!WorkbenchStorage.TryValidateWatchDirectory(settings.WatchDirectory, out normalizedDir, out errKey) ||
                !Directory.Exists(normalizedDir)) {
                DisableWatchWithStatus();
                return false;
            }
            settings.WatchDirectory = normalizedDir;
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
                        if (!stagedKds) {
                            SaveReplyCore(false);
                            if (outcome.Action == CaptureAction.Saved) {
                                WorkbenchRuntimeStatus.RecordAutoFeed(request.Vin, request.Kind);
                            }
                        }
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
            stagedBundleSummary = null;
            replyBox.Text = text;
            SetStatusKey("StatusPasted", false);
        }

        private void ImportReplyFile(object sender, RoutedEventArgs e)
        {
            try {
                string fileFilter = request.Kind == "FscActivate"
                    ? Strings.Get("FilterFscReply")
                    : (request.Kind == "VehicleOrder" ? Strings.Get("FilterVoReply") : Strings.Get("FilterReply"));
                OpenFileDialog dialog = new OpenFileDialog {
                    Title = Strings.Get("StatusImportTitle"),
                    Filter = fileFilter,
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
                replyFrame.BorderBrush = ColorBrush(0x1c69d4);
            } else {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void ReplyDragLeave(object sender, DragEventArgs e)
        {
            replyFrame.Background = ColorBrush(0xf3f5f7);
            replyFrame.BorderBrush = ColorBrush(0xcad5e2);
        }

        private void ReplyDrop(object sender, DragEventArgs e)
        {
            replyFrame.Background = ColorBrush(0xf3f5f7);
            replyFrame.BorderBrush = ColorBrush(0xcad5e2);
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
                        stagedBundleSummary = null;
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
                stagedBundleSummary = FormatBundlePreview(chosen);
                updatingPreviewText = true;
                try { replyBox.Text = Strings.Get("StatusMultiFilesSelected") + stagedBundleSummary; }
                finally { updatingPreviewText = false; }
            } else {
                stagedReplyPayload = null;
                stagedBundleSummary = null;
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
                "#E6EBF0", "#D5DEE8", 0, onWhite ? 28 : 34, new Thickness(10, 0, 10, 0), 12.5);
        }

        internal static Button ActionButton(string text, bool primary = false)
        {
            return FlatButton(text,
                primary ? "#1C69D4" : "#FFFFFF",
                primary ? "#FFFFFF" : "#182B43",
                primary ? "#1555AC" : "#E6EBF0",
                primary ? "#10458B" : "#D5DEE8",
                primary ? 108 : 96, 34, new Thickness(12, 0, 12, 0), 13.5);
        }

        private static TextBlock QrMessage(string text)
        {
            return new TextBlock {
                Text = text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(10),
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
            if (!updatingPreviewText) {
                stagedReplyPayload = null;
                stagedBundleSummary = null;
                if (statusError) {
                    statusError = false;
                    customStatusText = null;
                    lastStatusKey = "StatusWaiting";
                    status.Text = Strings.Get(lastStatusKey);
                    status.Foreground = AuthStatus.Neutral;
                }
            }
            saveButton.IsEnabled = !saving && !String.IsNullOrWhiteSpace(stagedReplyPayload ?? replyBox.Text);
            RefreshStep2And3Visuals();
        }

        private void SaveReply(object sender, RoutedEventArgs e)
        {
            SaveReplyCore(true);
        }

        private void SaveReplyCore(bool saveToVehicleBag)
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
                if (saveToVehicleBag) {
                    VehicleBagStore.TrySaveVerifiedReply(request.Vin, request.Kind, rawReply);
                }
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
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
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
            RefreshStep2And3Visuals();
        }

        private void SetCustomStatus(string text, bool error)
        {
            customStatusText = text;
            statusError = error;
            status.Text = text;
            status.Foreground = error ? AuthStatus.Error : AuthStatus.Neutral;
            RefreshStep2And3Visuals();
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
