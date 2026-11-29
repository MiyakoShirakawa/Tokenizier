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

        internal static UiLanguage NextLanguage(UiLanguage lang)
        {
            switch (lang) {
                case UiLanguage.ZhCn: return UiLanguage.EnUs;
                case UiLanguage.EnUs: return UiLanguage.JaJp;
                default: return UiLanguage.ZhCn;
            }
        }

        internal static string LanguageName(UiLanguage lang)
        {
            switch (lang) {
                case UiLanguage.EnUs: return "English";
                case UiLanguage.JaJp: return "日本語";
                default: return "中文";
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
            t["WindowTitle"] = new Entry("SFA 安全令牌认证", "SFA Security Auth", "SFA セキュリティ認証");
            t["CopyRequest"] = new Entry("复制", "Copy", "コピー");
            t["ExportRequest"] = new Entry("导出", "Export", "保存");
            t["PasteReply"] = new Entry("粘贴", "Paste", "貼付");
            t["ImportFile"] = new Entry("导入", "Import", "読込");
            t["ClearReply"] = new Entry("清空", "Clear", "クリア");
            t["ToggleRawBtn"] = new Entry("原文", "Raw", "原文");
            t["Step1Title"] = new Entry("1. 发送请求", "1. Send Request", "1. 要求送信");
            t["Step2Title"] = new Entry("2. 拖入回复", "2. Drop Reply", "2. 応答読込");
            t["Step3Title"] = new Entry("3. 核对提交", "3. Submit", "3. 確認・送信");
            t["DropWaiting"] = new Entry("待导入", "Waiting", "待機中");
            t["Step3VinPrefix"] = new Entry("VIN：", "VIN: ", "VIN：");
            t["Step3Pending"] = new Entry("待导入", "Pending", "待機中");
            t["Step3Ready"] = new Entry("已就绪", "Ready", "準備完了");
            t["Step3Invalid"] = new Entry("格式无效", "Invalid", "形式エラー");
            t["WatchLabel"] = new Entry("监听目录", "Watch", "監視");
            t["WatchNotSet"] = new Entry("未设置", "Not set", "未設定");
            t["WatchBrowse"] = new Entry("选择", "Browse", "参照");
            t["WatchAutoExport"] = new Entry("自动导出", "Auto-export", "自動出力");
            t["Cancel"] = new Entry("取消", "Cancel", "キャンセル");
            t["Submit"] = new Entry("提交", "Submit", "送信");
            t["Close"] = new Entry("关闭", "Close", "閉じる");
            t["StatusWaiting"] = new Entry("等待回复", "Waiting", "待機中");
            t["StatusQrPreparing"] = new Entry("生成中", "Preparing", "準備中");
            t["StatusQrTooLarge"] = new Entry("请求过大，请复制或导出", "Too large for QR — copy or export", "QR上限超過（コピー/保存）");
            t["StatusQrFailed"] = new Entry("二维码不可用，请复制或导出", "QR unavailable — copy or export", "QR不可（コピー/保存）");
            t["StatusCopied"] = new Entry("已复制", "Copied", "コピー済");
            t["StatusCopyFailed"] = new Entry("复制失败", "Copy failed", "コピー失敗");
            t["StatusExported"] = new Entry("已导出", "Exported", "保存済");
            t["StatusExportFailed"] = new Entry("导出失败", "Export failed", "保存失敗");
            t["StatusExportTitle"] = new Entry("导出请求", "Export Request", "リクエスト保存");
            t["StatusImportTitle"] = new Entry("导入回复", "Import Reply", "レスポンス読込");
            t["StatusImported"] = new Entry("已导入", "Imported", "読込済");
            t["StatusImportFailed"] = new Entry("文件格式无效", "Invalid file", "形式エラー");
            t["StatusPasteEmpty"] = new Entry("剪贴板为空", "Clipboard empty", "空のクリップボード");
            t["StatusPasted"] = new Entry("已粘贴", "Pasted", "貼付済");
            t["StatusWatchActive"] = new Entry("监听中", "Watching", "監視中");
            t["StatusWatchFailed"] = new Entry("监听目录不可用，已关闭自动监听。", "Watch folder unavailable; auto-watch disabled.", "監視フォルダを利用できないため自動監視を無効にしました。");
            t["ErrWatchDirRequired"] = new Entry("请先选择监听目录。", "Select a watch folder first.", "監視フォルダを指定してください。");
            t["ErrWatchDirInvalid"] = new Entry("监听目录不能是网络路径、磁盘根目录或系统目录。", "Watch folder cannot be network, drive root, or system directory.", "ネットワーク・ドライブ直下・システムフォルダは指定できません。");
            t["ErrWatchDirIsta"] = new Entry("监听目录不能设在 ISTA 目录内。", "Watch folder cannot be inside the ISTA directory.", "ISTA フォルダ内は監視フォルダに指定できません。");
            t["ErrWatchDirMissing"] = new Entry("指定的监听目录不存在。", "The specified watch folder does not exist.", "指定された監視フォルダが存在しません。");
            t["ErrWatchDirReparse"] = new Entry("监听目录不能是符号链接或联接。", "Watch folder cannot be a symbolic link or junction.", "監視フォルダにリンクやジャンクションは指定できません。");
            t["StatusWatchMatched"] = new Entry("已自动读取，提交中", "Auto-submitting", "自動送信中");
            t["StatusWatchStaged"] = new Entry("已读取，确认后提交", "Loaded, click Submit", "読込済・送信してください");
            t["StatusWatchRejected"] = new Entry("已忽略不匹配文件", "Ignored non-matching file", "不一致ファイルをスキップ");
            t["StatusSaveFailed"] = new Entry("提交失败", "Submit failed", "送信失敗");
            t["FilterAll"] = new Entry("所有文件 (*.*)|*.*", "All Files (*.*)|*.*", "すべてのファイル (*.*)|*.*");
            t["FilterReply"] = new Entry("回复文件 (*.json;*.zip)|*.json;*.zip|所有文件 (*.*)|*.*", "Reply Files (*.json;*.zip)|*.json;*.zip|All Files (*.*)|*.*", "レスポンス (*.json;*.zip)|*.json;*.zip|すべてのファイル (*.*)|*.*");
            t["FilterVoReply"] = new Entry("配置单文件 (*.xml;*.json;*.zip)|*.xml;*.json;*.zip|所有文件 (*.*)|*.*", "Vehicle Order Files (*.xml;*.json;*.zip)|*.xml;*.json;*.zip|All Files (*.*)|*.*", "車両オーダー (*.xml;*.json;*.zip)|*.xml;*.json;*.zip|すべてのファイル (*.*)|*.*");
            t["FilterFscReply"] = new Entry("FSC 文件 (*.xml;*.fsc;*.der;*.cer;*.crt;*.zip)|*.xml;*.fsc;*.der;*.cer;*.crt;*.zip|所有文件 (*.*)|*.*", "FSC Files (*.xml;*.fsc;*.der;*.cer;*.crt;*.zip)|*.xml;*.fsc;*.der;*.cer;*.crt;*.zip|All Files (*.*)|*.*", "FSC ファイル (*.xml;*.fsc;*.der;*.cer;*.crt;*.zip)|*.xml;*.fsc;*.der;*.cer;*.crt;*.zip|すべてのファイル (*.*)|*.*");
            t["SelectWatchFolder"] = new Entry("监听目录", "Watch Folder", "監視フォルダ");

            t["KindSec4Diag"] = new Entry("Sec4Diag", "Sec4Diag", "Sec4Diag");
            t["KindSecureToken"] = new Entry("ECU 令牌", "ECU Token", "ECU トークン");
            t["KindSfaPackage"] = new Entry("SFA 整车包", "SFA Package", "SFA パッケージ");
            t["KindSfaNewFeature"] = new Entry("SFA 新功能", "SFA Feature", "SFA 新機能");
            t["KindProtection"] = new Entry("编程保护", "Protection", "保護トークン");
            t["KindKds"] = new Entry("KDS 令牌", "KDS Token", "KDS トークン");
            t["BadgeKdsOffline"] = new Entry("KDS 离线防盗", "KDS Offline", "KDS オフライン");
            t["KindSecureCoding"] = new Entry("安全设码", "Secure Coding", "セキュアコーディング");
            t["KindEcuValidation"] = new Entry("模块证书", "ECU Validation", "ECU 証明書");
            t["KindFscActivate"] = new Entry("FSC 激活码", "FSC / SWT", "FSC アクティベーション");
            t["KindVehicleOrder"] = new Entry("车辆配置单", "Vehicle Order", "車両オーダー");
            t["KindBlankRescue"] = new Entry("网关救援", "Gateway Rescue", "ゲートウェイ復旧");
            t["TargetsNone"] = new Entry("全车包", "Vehicle-wide", "車両全体");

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
            t["ErrZipTooManyFiles"] = new Entry("压缩包内文件过多。", "Archive contains too many files.", "ZIP 内のファイルが多すぎます。");
            t["ErrZipNoJson"] = new Entry("压缩包中未找到 JSON 回复文件。", "No JSON reply found inside archive.", "ZIP内にJSONファイルが見つかりません。");
            t["ErrZipNoNcd"] = new Entry("压缩包中未找到 .ncd 文件。", "No .ncd files found inside archive.", "ZIP内に .ncd ファイルが見つかりません。");
            t["ErrZipNoFsc"] = new Entry("压缩包中未找到有效 FSC 文件。", "No valid FSC files found inside archive.", "ZIP内に有効な FSC ファイルが見つかりません。");
            t["ErrFscNeedCert"] = new Entry("导入 .fsc 文件时请同时提供对应证书 (.der/.cer/.crt)。", "Raw .fsc file requires a companion certificate (.der/.cer/.crt).", ".fsc ファイルの読込には証明書 (.der/.cer/.crt) が必要です。");
            t["ErrFscInvalid"] = new Entry("FSC 数据无效或校验失败。", "FSC data is invalid or verification failed.", "FSC データまたは署名が不正です。");
            t["ErrFscMismatch"] = new Entry("FSC 与当前车辆或所需功能不匹配。", "FSC does not match current vehicle or required features.", "FSC が現在の車両または必要な機能と一致しません。");
            t["ErrScStatus"] = new Entry("安全设码响应状态无效。", "Secure coding reply status is invalid.", "セキュアコーディングのステータスが不正です。");
            t["ErrEcuValStatus"] = new Entry("证书校验响应无效或状态失败。", "ECU validation reply is invalid.", "ECU 証明書のレスポンスが不正です。");
            t["ErrVoInvalid"] = new Entry("配置单格式无效。", "Vehicle order format is invalid.", "車両オーダーの形式が正しくありません。");
            t["ErrRescueInvalid"] = new Entry("救援档案格式无效。", "Rescue profile format is invalid.", "復旧プロファイルの形式が正しくありません。");
            t["StatusMultiFilesSelected"] = new Entry("已载入文件：", "Loaded files: ", "読込済ファイル：");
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
