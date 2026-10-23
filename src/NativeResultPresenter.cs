using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BMW.Rheingold.CoreFramework.Contracts;

namespace Bridge.IstaManualAuth
{
    internal sealed class NativeTokenImportScope
    {
        [ThreadStatic] private static NativeTokenImportScope current;
        internal readonly object Owner;
        internal readonly string Kind;
        internal readonly string PendingRequestId;
        private readonly NativeTokenImportScope parent;

        private NativeTokenImportScope(object owner,string kind,string pendingRequestId)
        {
            Owner = owner;
            Kind = kind;
            PendingRequestId = pendingRequestId;
            parent = current;
        }

        internal static object Begin(object owner,string kind="SecureToken",string pendingRequestId=null)
        {
            if (owner == null) return null;
            current = new NativeTokenImportScope(owner,kind,pendingRequestId);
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
        private ProtectionCaptureScope(object owner) {this.owner=owner;parent=current;}
        internal static object Begin(object owner)
        {
            if(owner==null) throw new InvalidOperationException("无法读取当前认证会话。");
            current=new ProtectionCaptureScope(owner);return current;
        }
        internal static bool IsCurrent(object owner) {return current!=null && Object.ReferenceEquals(current.owner,owner);}
        internal static void End(object scope)
        {
            ProtectionCaptureScope active=scope as ProtectionCaptureScope;
            if(active!=null && Object.ReferenceEquals(current,active)) current=active.parent;
        }
    }

    internal static class AuthStatus
    {
        internal static readonly SolidColorBrush Neutral = Brush(0x586a7e);
        internal static readonly SolidColorBrush Error = Brush(0xb42318);
        internal static readonly SolidColorBrush Success = Brush(0x137333);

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

        private NativeResultData(IBoolResultObject native)
        {
            Accepted = ReturnedResult = native.Result;
            ErrorCode = native.ErrorCode;
            ErrorCodeInt = native.ErrorCodeInt;
            ErrorMessage = native.ErrorMessage;
            Context = native.Context;
            Time = native.Time;
            StatusCode = native.StatusCode;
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
            IBoolResultObject native = value as IBoolResultObject;
            return native == null ? null : new NativeResultData(native);
        }
    }

    internal sealed class NativeResultWindow : Window
    {
        internal NativeResultWindow(AuthRequest request, NativeResultData result)
        {
            if (request == null) throw new ArgumentNullException("request");
            if (result == null) throw new ArgumentNullException("result");
            Title = "SFA 安全令牌认证";
            Width = 800; Height = 470; MinWidth = 760; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = AuthStatus.Brush(0xf3f5f7);
            Foreground = AuthStatus.Brush(0x182b43);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = root;

            Border header = new Border { Background = AuthStatus.Brush(0x142b45),
                BorderBrush = AuthStatus.Brush(0x1c69d4), BorderThickness = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(28, 16, 28, 16) };
            Grid heading = new Grid();
            heading.ColumnDefinitions.Add(new ColumnDefinition());
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel title = new StackPanel();
            title.Children.Add(new TextBlock { Text = "ISTA", FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = AuthStatus.Brush(0xbed2e8) });
            title.Children.Add(new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, Margin = new Thickness(0, 4, 0, 0) });
            heading.Children.Add(title);
            FrameworkElement brands = BrandHeader.Create();
            Grid.SetColumn(brands, 1); heading.Children.Add(brands);
            header.Child = heading; root.Children.Add(header);

            StackPanel details = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            details.Children.Add(new TextBlock { Text = "VIN  " + request.Vin, FontSize = 15,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 20) });
            bool diagnostic = request.Kind == "Sec4Diag";
            string verdict = diagnostic ? (result.Accepted ? "诊断认证通过。" : "诊断认证失败。")
                : (result.Accepted ? "安全令牌已导入。" : "安全令牌导入失败。");
            details.Children.Add(new TextBlock { Text = verdict,
                FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
            if (!result.Accepted) {
                string code = String.IsNullOrWhiteSpace(result.ErrorCode)
                    ? result.ErrorCodeInt.ToString(CultureInfo.InvariantCulture) : result.ErrorCode;
                if (!String.IsNullOrWhiteSpace(result.ErrorCode) && result.ErrorCodeInt != 0 &&
                    result.ErrorCode != result.ErrorCodeInt.ToString(CultureInfo.InvariantCulture))
                    code += " (" + result.ErrorCodeInt.ToString(CultureInfo.InvariantCulture) + ")";
                details.Children.Add(new TextBlock { Text = "错误代码：" + code, FontSize = 14,
                    FontWeight = FontWeights.Bold, Foreground = AuthStatus.Error, Margin = new Thickness(0, 0, 0, 10) });
                if (!String.IsNullOrWhiteSpace(result.ErrorMessage)) {
                    details.Children.Add(new TextBlock { Text = result.ErrorMessage, FontSize = 14,
                        TextWrapping = TextWrapping.Wrap });
                }
            }
            ScrollViewer scroll = new ScrollViewer { Content = details,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetRow(scroll, 1); root.Children.Add(scroll);

            Border footer = new Border { Background = Brushes.White, BorderBrush = AuthStatus.Brush(0xdbe1e8),
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(28, 16, 28, 16) };
            Grid actions = new Grid(); actions.ColumnDefinitions.Add(new ColumnDefinition());
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actions.Children.Add(new TextBlock { Name = "NativeVerdictStatus",
                Text = diagnostic ? (result.Accepted ? "验证通过" : "验证失败") : (result.Accepted ? "导入成功" : "导入失败"), FontSize = 15,
                FontWeight = FontWeights.Bold, Foreground = result.Accepted ? AuthStatus.Success : AuthStatus.Error,
                VerticalAlignment = VerticalAlignment.Center });
            Button close = AuthWindow.ActionButton("关闭", true);
            close.IsDefault = true; close.IsCancel = true;
            close.Click += delegate { Close(); };
            Grid.SetColumn(close, 1); actions.Children.Add(close); footer.Child = actions;
            Grid.SetRow(footer, 2); root.Children.Add(footer);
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
                // A presentation failure must leave the original ISTA result and popup path available.
                return false;
            }
        }

        internal static void Show(AuthRequest request, NativeResultData result)
        {
            Application app = Application.Current;
            Action show = delegate {
                NativeResultWindow window = new NativeResultWindow(request, result);
                if (app != null && app.MainWindow != null && app.MainWindow.IsVisible) window.Owner = app.MainWindow;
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
            if (failure != null) throw new InvalidOperationException("无法显示认证结果。", failure);
        }
    }
}
