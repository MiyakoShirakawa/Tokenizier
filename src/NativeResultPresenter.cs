using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Bridge.IstaManualAuth
{
    internal sealed class NativeTokenImportScope
    {
        [ThreadStatic] private static NativeTokenImportScope current;
        internal readonly object Owner;
        internal readonly string Kind;
        internal readonly string PendingRequestId;
        private readonly NativeTokenImportScope parent;

        private NativeTokenImportScope(object owner, string kind, string pendingRequestId)
        {
            Owner = owner;
            Kind = kind;
            PendingRequestId = pendingRequestId;
            parent = current;
        }

        internal static object Begin(object owner, string kind = "SecureToken", string pendingRequestId = null)
        {
            if (owner == null) return null;
            current = new NativeTokenImportScope(owner, kind, pendingRequestId);
            return current;
        }

        internal static object Current(object owner)
        {
            return current != null && Object.ReferenceEquals(current.Owner, owner) ? current : null;
        }

        internal static void End(object scope)
        {
            NativeTokenImportScope active = scope as NativeTokenImportScope;
            if (active != null && Object.ReferenceEquals(current, active)) current = active.parent;
        }
    }

    internal sealed class ProtectionCaptureScope
    {
        [ThreadStatic] private static ProtectionCaptureScope current;
        private readonly object owner;
        private readonly ProtectionCaptureScope parent;
        private ProtectionCaptureScope(object owner) { this.owner = owner; parent = current; }
        internal static object Begin(object owner)
        {
            if (owner == null) throw new InvalidOperationException(Strings.Get("ErrCannotReadSession"));
            current = new ProtectionCaptureScope(owner); return current;
        }
        internal static bool IsCurrent(object owner) { return current != null && Object.ReferenceEquals(current.owner, owner); }
        internal static void End(object scope)
        {
            ProtectionCaptureScope active = scope as ProtectionCaptureScope;
            if (active != null && Object.ReferenceEquals(current, active)) current = active.parent;
        }
    }

    internal static class AuthStatus
    {
        internal static readonly SolidColorBrush Neutral = Brush(0x586a7e);
        internal static readonly SolidColorBrush Error = Brush(0xb42318);
        internal static readonly SolidColorBrush Success = Brush(0x137333);
        internal static readonly SolidColorBrush Warning = Brush(0xb45309);

        internal static SolidColorBrush Brush(int rgb)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }
    }

    internal sealed class NativeResultData
    {
        internal readonly bool Accepted;
        internal readonly bool ReturnedResult;
        internal readonly string ErrorCode;
        internal readonly int ErrorCodeInt;
        internal readonly string ErrorMessage;
        internal readonly string Context;
        internal readonly DateTime Time;
        internal readonly int StatusCode;

        private NativeResultData(bool returnedResult, string errorCode, int errorCodeInt, string errorMessage, string context, DateTime time, int statusCode)
        {
            Accepted = ReturnedResult = returnedResult;
            ErrorCode = errorCode;
            ErrorCodeInt = errorCodeInt;
            ErrorMessage = errorMessage;
            Context = context;
            Time = time;
            StatusCode = statusCode;
        }

        private NativeResultData(NativeResultData source, bool accepted)
        {
            Accepted = accepted;
            ReturnedResult = source.ReturnedResult;
            ErrorCode = source.ErrorCode;
            ErrorCodeInt = source.ErrorCodeInt;
            ErrorMessage = source.ErrorMessage;
            Context = source.Context;
            Time = source.Time;
            StatusCode = source.StatusCode;
        }

        private bool HasNativeError
        {
            get { return !ReturnedResult || ErrorCodeInt != 0 || !String.IsNullOrWhiteSpace(ErrorCode) || !String.IsNullOrWhiteSpace(ErrorMessage); }
        }

        internal static NativeResultData ReadSec4Diag(Sec4DiagResultCompletion completion)
        {
            if (completion == null) return null;
            NativeResultData final = Read(completion.NativeResult);
            if (final == null) return null;
            if (final.HasNativeError) return new NativeResultData(final, false);
            NativeResultData attempt = Read(completion.AttemptResult);
            if (attempt == null) return null;
            if (attempt.HasNativeError) return new NativeResultData(attempt, false);
            if (!completion.AuthorizationProof) return null;
            return final;
        }

        internal static NativeResultData Read(object value)
        {
            bool result;
            if (value == null || !NativeResultReader.TryReadBool(value, "Result", out result)) return null;
            string errorCode, errorMessage, context;
            int errorCodeInt, statusCode;
            DateTime time;
            NativeResultReader.TryReadString(value, "ErrorCode", out errorCode);
            NativeResultReader.TryReadInt(value, "ErrorCodeInt", out errorCodeInt);
            NativeResultReader.TryReadString(value, "ErrorMessage", out errorMessage);
            NativeResultReader.TryReadString(value, "Context", out context);
            NativeResultReader.TryReadDateTime(value, "Time", out time);
            NativeResultReader.TryReadInt(value, "StatusCode", out statusCode);
            return new NativeResultData(result, errorCode, errorCodeInt, errorMessage, context, time, statusCode);
        }
    }

    internal sealed class NativeResultWindow : Window
    {
        private readonly AuthRequest request;
        private readonly NativeResultData result;
        private readonly bool diagnostic;
        private readonly string errorCodeFormatted;
        private readonly TextBlock headerTitle;
        private readonly TextBlock verdictBlock;
        private readonly TextBlock errorCodeBlock;
        private readonly TextBlock badgeBlock;
        private readonly Button langToggleButton;
        private readonly Button closeButton;
        private bool closed;

        internal NativeResultWindow(AuthRequest request, NativeResultData result)
        {
            if (request == null) throw new ArgumentNullException("request");
            if (result == null) throw new ArgumentNullException("result");

            this.request = request;
            this.result = result;
            this.diagnostic = request.Kind == "Sec4Diag";

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Width = 540; Height = 290; MinWidth = 540; MinHeight = 290;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = true;
            Background = AuthStatus.Brush(0xf3f5f7);
            Foreground = AuthStatus.Brush(0x182b43);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = new Border {
                BorderThickness = new Thickness(1),
                BorderBrush = AuthStatus.Brush(0xb8c4d2),
                Background = AuthStatus.Brush(0xf3f5f7),
                Child = root
            };

            Border header = new Border {
                Background = AuthStatus.Brush(0x142b45),
                BorderThickness = new Thickness(0),
                Height = 46,
                Padding = new Thickness(20, 0, 0, 0)
            };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            Grid heading = new Grid();
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerTitle = new TextBlock {
                FontSize = 15, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
            };
            heading.Children.Add(headerTitle);

            StackPanel headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            headerRight.Children.Add(BrandHeader.Create());
            langToggleButton = AuthWindow.HeaderButton("文/A", false);
            langToggleButton.Width = 48;
            langToggleButton.Height = 46;
            langToggleButton.Click += delegate {
                UiLanguage next = Strings.NextLanguage(Strings.CurrentLanguage);
                Strings.CurrentLanguage = next;
                UserSettings saved = UserSettings.Load();
                saved.Language = Strings.LanguageCode(next);
                saved.Save();
            };
            headerRight.Children.Add(langToggleButton);
            Button headerClose = AuthWindow.HeaderButton("×", true);
            headerClose.Width = 46;
            headerClose.Height = 46;
            headerClose.Click += delegate { Close(); };
            headerRight.Children.Add(headerClose);
            Grid.SetColumn(headerRight, 1);
            heading.Children.Add(headerRight);
            header.Child = heading;
            root.Children.Add(header);

            StackPanel details = new StackPanel();
            details.Children.Add(new TextBlock {
                Text = "VIN  " + request.Vin, FontSize = 14,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 12)
            });
            verdictBlock = new TextBlock {
                FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10)
            };
            details.Children.Add(verdictBlock);

            if (!result.Accepted) {
                errorCodeFormatted = String.IsNullOrWhiteSpace(result.ErrorCode)
                    ? result.ErrorCodeInt.ToString(CultureInfo.InvariantCulture) : result.ErrorCode;
                if (!String.IsNullOrWhiteSpace(result.ErrorCode) && result.ErrorCodeInt != 0 &&
                    result.ErrorCode != result.ErrorCodeInt.ToString(CultureInfo.InvariantCulture))
                    errorCodeFormatted += " (" + result.ErrorCodeInt.ToString(CultureInfo.InvariantCulture) + ")";
                errorCodeBlock = new TextBlock {
                    FontSize = 13.5, FontWeight = FontWeights.Bold,
                    Foreground = AuthStatus.Error, Margin = new Thickness(0, 0, 0, 6)
                };
                details.Children.Add(errorCodeBlock);
                if (!String.IsNullOrWhiteSpace(result.ErrorMessage)) {
                    details.Children.Add(new TextBlock {
                        Text = result.ErrorMessage, FontSize = 13.5,
                        TextWrapping = TextWrapping.Wrap
                    });
                }
            }

            Border bodySurface = new Border {
                Background = Brushes.White,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Margin = new Thickness(20, 16, 20, 0),
                Padding = new Thickness(18, 16, 18, 16),
                Child = new ScrollViewer {
                    Content = details,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                }
            };
            Grid.SetRow(bodySurface, 1);
            root.Children.Add(bodySurface);

            Grid footer = new Grid { Margin = new Thickness(20, 14, 20, 16) };
            footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            badgeBlock = new TextBlock {
                Name = "NativeVerdictStatus",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = result.Accepted ? AuthStatus.Success : AuthStatus.Error,
                VerticalAlignment = VerticalAlignment.Center
            };
            footer.Children.Add(badgeBlock);
            closeButton = AuthWindow.ActionButton(String.Empty, true);
            closeButton.IsDefault = true;
            closeButton.IsCancel = true;
            closeButton.Click += delegate { Close(); };
            Grid.SetColumn(closeButton, 1);
            footer.Children.Add(closeButton);
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            ApplyLocalization();
            Strings.LanguageChanged += OnLanguageChanged;
            Loaded += OnLoaded;
            Closed += delegate {
                closed = true;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                Strings.LanguageChanged -= OnLanguageChanged;
            };
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            AuthWindow.EnsureWindowVisibleOnScreen(this);
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            Activate();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (closed) return;
            if (Dispatcher.CheckAccess()) AuthWindow.EnsureWindowVisibleOnScreen(this);
            else Dispatcher.BeginInvoke((Action)delegate { if (!closed) AuthWindow.EnsureWindowVisibleOnScreen(this); });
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
            langToggleButton.ToolTip = Strings.LanguageName(Strings.CurrentLanguage);
            verdictBlock.Text = diagnostic
                ? (result.Accepted ? Strings.Get("VerdictDiagPass") : Strings.Get("VerdictDiagFail"))
                : (result.Accepted ? Strings.Get("VerdictTokenPass") : Strings.Get("VerdictTokenFail"));
            if (errorCodeBlock != null) {
                errorCodeBlock.Text = Strings.Get("ErrorCodePrefix") + errorCodeFormatted;
            }
            badgeBlock.Text = diagnostic
                ? (result.Accepted ? Strings.Get("BadgeDiagPass") : Strings.Get("BadgeDiagFail"))
                : (result.Accepted ? Strings.Get("BadgeTokenPass") : Strings.Get("BadgeTokenFail"));
            closeButton.Content = Strings.Get("Close");
        }
    }

    internal static class NativeResultPresenter
    {
        internal static bool TryPresent(TokenReplyRegistry registry, object owner, object resultScope, Func<string> currentVin,
            object nativeResult, Action<AuthRequest, NativeResultData> show)
        {
            try {
                NativeResultData result = NativeResultData.Read(nativeResult);
                if (registry == null || result == null) return false;
                AuthRequest request;
                if (!registry.TryCompleteNativeResult(owner, resultScope, out request)) return false;
                if (!String.Equals(currentVin(), request.Vin, StringComparison.OrdinalIgnoreCase)) return false;
                show(request, result);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        internal static void Show(AuthRequest request, NativeResultData result)
        {
            UserSettings savedSettings = UserSettings.Load();
            if (savedSettings != null && !String.IsNullOrEmpty(savedSettings.Language)) {
                Strings.CurrentLanguage = Strings.ParseLanguage(savedSettings.Language);
            }
            Application app = Application.Current;
            Action show = delegate {
                NativeResultWindow window = new NativeResultWindow(request, result);
                if (app != null && app.MainWindow != null && app.MainWindow.IsVisible && app.MainWindow.WindowState != WindowState.Minimized) {
                    window.Owner = app.MainWindow;
                }
                window.ShowDialog();
            };
            if (app != null && !app.Dispatcher.HasShutdownStarted) {
                if (app.Dispatcher.CheckAccess()) show(); else app.Dispatcher.Invoke(show);
                return;
            }
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) { show(); return; }
            Exception failure = null;
            Thread thread = new Thread(delegate() { try { show(); } catch (Exception error) { failure = error; } });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
            if (failure != null) throw new InvalidOperationException(Strings.Get("ErrResultWindow"), failure);
        }
    }
}
