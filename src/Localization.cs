using System;
using System.Collections.Generic;
using System.Globalization;

namespace Bridge.IstaManualAuth
{
    internal enum UiLanguage
    {
        ZhCn,
        EnUs,
        JaJp
    }

    internal static class Strings
    {
        private static UiLanguage current = DetectDefault();
        private static readonly object gate = new object();

        internal static event EventHandler LanguageChanged;

        internal static UiLanguage CurrentLanguage
        {
            get { lock (gate) return current; }
            set
            {
                bool changed = false;
                lock (gate) {
                    if (current != value) {
                        current = value;
                        changed = true;
                    }
                }
                if (changed) {
                    EventHandler handler = LanguageChanged;
                    if (handler != null) handler(null, EventArgs.Empty);
                }
            }
        }

        internal static UiLanguage DetectDefault()
        {
            string name = CultureInfo.CurrentUICulture.Name ?? String.Empty;
            if (name.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return UiLanguage.JaJp;
            if (name.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return UiLanguage.EnUs;
            return UiLanguage.ZhCn;
        }

        internal static UiLanguage ParseLanguage(string code)
        {
            if (String.Equals(code, "en-US", StringComparison.OrdinalIgnoreCase)) return UiLanguage.EnUs;
            if (String.Equals(code, "ja-JP", StringComparison.OrdinalIgnoreCase)) return UiLanguage.JaJp;
            if (String.Equals(code, "zh-CN", StringComparison.OrdinalIgnoreCase)) return UiLanguage.ZhCn;
            return DetectDefault();
        }

        internal static string LanguageCode(UiLanguage lang)
        {
            switch (lang) {
                case UiLanguage.EnUs: return "en-US";
                case UiLanguage.JaJp: return "ja-JP";
                default: return "zh-CN";
            }
        }

        private sealed class Entry
        {
            internal readonly string Zh;
            internal readonly string En;
            internal readonly string Ja;
            internal Entry(string zh, string en, string ja) { Zh = zh; En = en; Ja = ja; }
        }

        private static readonly Dictionary<string, Entry> Table = BuildTable();

        private static Dictionary<string, Entry> BuildTable()
        {
            Dictionary<string, Entry> t = new Dictionary<string, Entry>(StringComparer.Ordinal);
            t["WindowTitle"] = new Entry("SFA 安全令牌认证", "SFA Security Token Auth", "SFA セキュリティトークン認証");
            t["RequestSection"] = new Entry("认证请求", "Auth Request", "認証リクエスト");
            t["ReplySection"] = new Entry("认证回复", "Auth Reply", "認証レスポンス");
            t["CopyRequest"] = new Entry("复制请求", "Copy Request", "リクエストをコピー");
            t["ExportRequest"] = new Entry("导出请求", "Export Request", "リクエストを保存");
            t["PasteReply"] = new Entry("粘贴回复", "Paste", "貼り付け");
            t["ImportFile"] = new Entry("导入文件", "Import File", "ファイル読込");
            t["ClearReply"] = new Entry("清空", "Clear", "クリア");
            t["WatchLabel"] = new Entry("本地监听目录", "Local Watch Folder", "ローカル監視フォルダ");
            t["WatchNotSet"] = new Entry("未选择目录", "No folder selected", "フォルダ未選択");
            t["WatchBrowse"] = new Entry("选择目录…", "Browse…", "参照…");
            t["WatchAutoExport"] = new Entry("自动导出请求", "Auto-export request", "リクエスト自動出力");
            t["Cancel"] = new Entry("取消", "Cancel", "キャンセル");
            t["Submit"] = new Entry("提交验证", "Submit", "送信して確定");
            t["Close"] = new Entry("关闭", "Close", "閉じる");
            t["StatusWaiting"] = new Entry("等待回复", "Waiting for reply", "レスポンス待機中");
            t["StatusQrPreparing"] = new Entry("正在准备认证请求…", "Preparing request…", "リクエストを準備中…");
            t["StatusQrTooLarge"] = new Entry("请求内容较大，请复制或导出请求。", "Request is too large for QR; please copy or export.", "データが大きいためQRを表示できません。コピーまたは保存してください。");
            t["StatusQrFailed"] = new Entry("二维码生成失败，请复制或导出请求。", "QR generation failed; please copy or export.", "QR生成に失敗しました。コピーまたは保存してください。");
            t["StatusCopied"] = new Entry("请求已复制。", "Request copied.", "リクエストをコピーしました。");
            t["StatusCopyFailed"] = new Entry("复制失败，请重试。", "Copy failed, please retry.", "コピーに失敗しました。再試行してください。");
            t["StatusExported"] = new Entry("请求已导出。", "Request exported.", "リクエストを保存しました。");
            t["StatusExportFailed"] = new Entry("导出失败，请重试。", "Export failed, please retry.", "保存に失敗しました。再試行してください。");
            t["StatusExportTitle"] = new Entry("导出认证请求", "Export Auth Request", "認証リクエストの保存");
            t["StatusImportTitle"] = new Entry("导入认证回复 (.json / .zip)", "Import Auth Reply (.json / .zip)", "認証レスポンスの読込 (.json / .zip)");
            t["StatusImported"] = new Entry("已加载回复文件。", "Reply file loaded.", "レスポンスファイルを読み込みました。");
            t["StatusImportFailed"] = new Entry("无法读取回复文件，请确认文件格式。", "Cannot read reply file; check file format.", "レスポンスファイルを読み込めません。形式を確認してください。");
            t["StatusPasteEmpty"] = new Entry("剪贴板中没有文本内容。", "Clipboard contains no text.", "クリップボードにテキストがありません。");
            t["StatusPasted"] = new Entry("已从剪贴板粘贴回复。", "Pasted reply from clipboard.", "クリップボードから貼り付けました。");
            t["StatusWatchActive"] = new Entry("监听中，放入 .json / .zip 将自动导入", "Watching folder for .json / .zip reply", "監視中（.json / .zip 投入で自動読込）");
            t["StatusWatchMatched"] = new Entry("已从监听目录自动读取回复，正在提交…", "Auto-loaded reply from watch folder…", "監視フォルダから自動読込しました…");
            t["StatusWatchRejected"] = new Entry("监听目录文件校验未通过，继续等待匹配回复。", "Ignored non-matching file in watch folder.", "一致しないファイルをスキップし、待機を継続します。");
            t["StatusSaveFailed"] = new Entry("回复提交失败，请重试。", "Reply submission failed, please retry.", "送信に失敗しました。再試行してください。");
            t["CountdownPrefix"] = new Entry("剩余 ", "Remaining ", "残り ");
            t["FilterAll"] = new Entry("所有文件 (*.*)|*.*", "All Files (*.*)|*.*", "すべてのファイル (*.*)|*.*");
            t["FilterReply"] = new Entry("回复文件 (*.json;*.zip)|*.json;*.zip|所有文件 (*.*)|*.*", "Reply Files (*.json;*.zip)|*.json;*.zip|All Files (*.*)|*.*", "レスポンス (*.json;*.zip)|*.json;*.zip|すべてのファイル (*.*)|*.*");
            t["SelectWatchFolder"] = new Entry("选择本地回复监听目录", "Select local reply watch folder", "ローカル監視フォルダを選択");
            t["DropHint"] = new Entry("可粘贴回复 JSON，或将 .json / .zip 回复文件拖入此处", "Paste reply JSON or drop a .json / .zip reply file here", "レスポンスJSONを貼り付け、または .json / .zip をここにドロップ");

            t["KindSec4Diag"] = new Entry("诊断证书 (Sec4Diag)", "Diagnostic Cert (Sec4Diag)", "診断証明書 (Sec4Diag)");
            t["KindSecureToken"] = new Entry("ECU 安全令牌", "ECU Security Token", "ECU セキュリティトークン");
            t["KindSfaPackage"] = new Entry("SFA 整车令牌包", "SFA Vehicle Package", "SFA 車両パッケージ");
            t["KindSfaNewFeature"] = new Entry("SFA 新功能激活", "SFA New Feature", "SFA 新機能有効化");
            t["KindProtection"] = new Entry("编程保护车级令牌", "Programming Protection", "プログラミング保護トークン");
            t["KindKds"] = new Entry("组件防盗 / KDS 令牌", "Component Protection / KDS", "コンポーネント保護 / KDS");
            t["TargetsNone"] = new Entry("全车包", "Vehicle-wide", "車両全体");
            t["TargetsLabel"] = new Entry("目标", "Targets", "対象");
            t["SizeLabel"] = new Entry("大小", "Size", "サイズ");

            t["VerdictDiagPass"] = new Entry("诊断认证通过。", "Diagnostic authentication succeeded.", "診断認証に成功しました。");
            t["VerdictDiagFail"] = new Entry("诊断认证失败。", "Diagnostic authentication failed.", "診断認証に失敗しました。");
            t["VerdictTokenPass"] = new Entry("安全令牌已导入。", "Security token imported.", "セキュリティトークンを取り込みました。");
            t["VerdictTokenFail"] = new Entry("安全令牌导入失败。", "Security token import failed.", "セキュリティトークンの取込に失敗しました。");
            t["ErrorCodePrefix"] = new Entry("错误代码：", "Error code: ", "エラーコード：");
            t["BadgeDiagPass"] = new Entry("验证通过", "Verified", "認証成功");
            t["BadgeDiagFail"] = new Entry("验证失败", "Failed", "認証失敗");
            t["BadgeTokenPass"] = new Entry("导入成功", "Imported", "取込成功");
            t["BadgeTokenFail"] = new Entry("导入失败", "Failed", "取込失敗");

            t["ErrInvalidRequest"] = new Entry("无法生成认证请求。", "Cannot build authentication request.", "認証リクエストを生成できません。");
            t["ErrCannotReadRequest"] = new Entry("无法读取认证请求。", "Cannot read authentication request.", "認証リクエストを読み取れません。");
            t["ErrRequestChanged"] = new Entry("认证请求已改变，请重新生成。", "Request changed; please regenerate.", "リクエストが変更されました。再生成してください。");
            t["ErrReplyEmpty"] = new Entry("请填写认证回复。", "Please enter the authentication reply.", "認証レスポンスを入力してください。");
            t["ErrRequestExpired"] = new Entry("认证请求已失效。", "Authentication request expired.", "認証リクエストが無効になりました。");
            t["ErrDuplicateSave"] = new Entry("本次回复已保存。", "Reply already saved.", "このレスポンスは既に保存されています。");
            t["ErrRequestMismatch"] = new Entry("无法匹配认证请求。", "Cannot match authentication request.", "認証リクエストと一致しません。");
            t["ErrReplyIncomplete"] = new Entry("回复内容不完整。", "Reply content is incomplete.", "レスポンスの内容が不完全です。");
            t["ErrReplyFormat"] = new Entry("回复格式不正确。", "Invalid reply format.", "レスポンスの形式が正しくありません。");
            t["ErrRequestFormat"] = new Entry("请求格式不正确。", "Invalid request format.", "リクエストの形式が正しくありません。");
            t["ErrRequestIncomplete"] = new Entry("请求内容不完整。", "Request content is incomplete.", "リクエストの内容が不完全です。");
            t["ErrVehicleMismatch"] = new Entry("回复与当前车辆不匹配。", "Reply does not match current vehicle.", "現在の車両と一致しません。");
            t["ErrReqVehicleMismatch"] = new Entry("请求与当前车辆不匹配。", "Request does not match current vehicle.", "リクエストが現在の車両と一致しません。");
            t["ErrReplyMismatch"] = new Entry("回复与认证请求不匹配。", "Reply does not match request.", "リクエストの内容と一致しません。");
            t["ErrMissingTargets"] = new Entry("回复未包含全部请求目标。", "Reply is missing requested targets.", "要求された対象が一部不足しています。");
            t["ErrProtNeedOneFeature"] = new Entry("编程保护请求须包含功能。", "Programming protection request requires features.", "プログラミング保護リクエストに機能が含まれていません。");
            t["ErrProtTokenMismatch"] = new Entry("编程保护回复须包含对应的令牌。", "Programming protection reply must include matching tokens.", "プログラミング保護レスポンスに必要なトークンがありません。");
            t["ErrBusyAuth"] = new Entry("请先完成当前认证操作。", "Finish the active authentication first.", "現在の認証操作を完了してください。");
            t["ErrWaitTimeout"] = new Entry("等待认证回复超时。", "Timed out waiting for reply.", "認証レスポンスの待機がタイムアウトしました。");
            t["ErrCancelled"] = new Entry("认证已取消。", "Authentication cancelled.", "認証がキャンセルされました。");
            t["ErrOpenWindow"] = new Entry("无法打开认证窗口。", "Cannot open authentication window.", "認証ウィンドウを開けません。");
            t["ErrCannotReadVehicle"] = new Entry("无法读取当前车辆。", "Cannot read current vehicle.", "車両情報を読み取れません。");
            t["ErrCannotReadSession"] = new Entry("无法读取当前认证会话。", "Cannot read authentication session.", "認証セッションを読み取れません。");
            t["ErrFinishCurrentReq"] = new Entry("请先处理当前认证请求。", "Complete the pending request first.", "保留中のリクエストを先に処理してください。");
            t["ErrOpMismatch"] = new Entry("回复与当前操作不匹配。", "Reply does not match active operation.", "現在の操作と一致しません。");
            t["ErrReplyFileChanged"] = new Entry("回复文件已改变，请重新生成认证请求。", "Reply file changed; please regenerate.", "レスポンスファイルが変更されました。再生成してください。");
            t["ErrPlanningSession"] = new Entry("无法匹配编程会话。", "Cannot match programming session.", "プログラミングセッションが一致しません。");
            t["ErrPlanningBusy"] = new Entry("令牌数据正在处理中。", "Token data is already being processed.", "トークンデータを処理中です。");
            t["ErrPlanningFailed"] = new Entry("未能取得令牌数据。", "Failed to obtain token data.", "トークンデータを取得できませんでした。");
            t["ErrPlanningInvalid"] = new Entry("未取得可用的令牌数据。", "No usable token data received.", "有効なトークンデータが取得できませんでした。");
            t["ErrPlanningAlready"] = new Entry("令牌目标数据已处理。", "Token target data already processed.", "トークン対象データは既に処理済みです。");
            t["ErrPlanningIncomplete"] = new Entry("未取得完整的令牌目标数据。", "Incomplete token target data.", "トークン対象データが不完全です。");
            t["ErrPlanningChanged"] = new Entry("编程会话已改变，请重新取得令牌。", "Programming session changed; please retry.", "プログラミングセッションが変更されました。再取得してください。");
            t["ErrPlanningRead"] = new Entry("无法读取编程会话。", "Cannot read programming session.", "プログラミングセッションを読み取れません。");
            t["ErrResultWindow"] = new Entry("无法显示认证结果。", "Cannot show authentication result.", "認証結果を表示できません。");
            t["ErrZipTooLarge"] = new Entry("压缩包或回复文件过大。", "Archive or reply file is too large.", "ファイルサイズが大きすぎます。");
            t["ErrZipNoJson"] = new Entry("压缩包中未找到 JSON 回复文件。", "No JSON reply found inside archive.", "ZIP内にJSONファイルが見つかりません。");
            return t;
        }

        internal static string Get(string key)
        {
            Entry entry;
            if (!Table.TryGetValue(key, out entry)) return key;
            UiLanguage lang = CurrentLanguage;
            if (lang == UiLanguage.EnUs) return entry.En;
            if (lang == UiLanguage.JaJp) return entry.Ja;
            return entry.Zh;
        }
    }
}
