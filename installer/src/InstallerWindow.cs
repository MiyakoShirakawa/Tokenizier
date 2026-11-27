using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Bridge.IstaManualAuth;

[assembly: AssemblyTitle("SFA安全认证补丁")]
[assembly: AssemblyProduct("SFA安全认证补丁")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace Bridge.SfaPatch
{
    internal static class InstallerText
    {
        private static string currentLang = DetectDefault();

        internal static string CurrentLanguage
        {
            get { return currentLang; }
            set { currentLang = Normalize(value); }
        }

        internal static string DetectDefault()
        {
            string saved = InstallerSettings.Load().Language;
            if (!String.IsNullOrEmpty(saved)) return Normalize(saved);
            string ui = CultureInfo.CurrentUICulture.Name ?? "";
            if (ui.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
            if (ui.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en-US";
            return "zh-CN";
        }

        private static string Normalize(string code)
        {
            if (String.Equals(code, "en-US", StringComparison.OrdinalIgnoreCase)) return "en-US";
            if (String.Equals(code, "ja-JP", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
            return "zh-CN";
        }

        internal static string NextLanguage(string code)
        {
            string norm = Normalize(code);
            if (norm == "zh-CN") return "en-US";
            if (norm == "en-US") return "ja-JP";
            return "zh-CN";
        }

        internal static string LanguageName(string code)
        {
            string norm = Normalize(code);
            if (norm == "en-US") return "English";
            if (norm == "ja-JP") return "日本語";
            return "中文";
        }

        internal static string Get(string key, string fallback = null)
        {
            string zh, en, ja;
            switch (key) {
                case "Title": zh = "ISTA 离线工作台"; en = "ISTA Offline Workbench"; ja = "ISTA オフラインワークベンチ"; break;
                case "TabWorkbench": zh = "工作台"; en = "Workbench"; ja = "ワークベンチ"; break;
                case "TabVerify": zh = "验包"; en = "Verify"; ja = "検証"; break;
                case "TabDeploy": zh = "部署"; en = "Deploy"; ja = "導入"; break;
                case "TabPatch": zh = "补丁"; en = "Patch"; ja = "パッチ"; break;
                case "TabOptimize": zh = "优化"; en = "Optimize"; ja = "最適化"; break;

                case "LaunchIstaBtn": zh = "启动 ISTA"; en = "Launch ISTA"; ja = "ISTA を起動"; break;
                case "BagTitle": zh = "车辆资料袋"; en = "Vehicle Bags"; ja = "車両バッグ"; break;
                case "BagAddBtn": zh = "添加文件"; en = "Add Files"; ja = "ファイル追加"; break;
                case "BagClearBtn": zh = "清空"; en = "Clear"; ja = "クリア"; break;
                case "BagOpenDirBtn": zh = "打开目录"; en = "Open Folder"; ja = "フォルダ"; break;
                case "BagEmpty": zh = "无已存资料"; en = "No bags"; ja = "登録なし"; break;
                case "BagFileCount": zh = "{0} 个文件"; en = "{0} files"; ja = "{0} 件"; break;
                case "BagImported": zh = "✓ {0} · {1} 个文件"; en = "✓ {0} · {1} files"; ja = "✓ {0} · {1} 件"; break;
                case "BagCleared": zh = "已清空"; en = "Cleared"; ja = "クリア済"; break;
                case "BagCountBadge": zh = "{0} 辆"; en = "{0} cars"; ja = "{0} 台"; break;
                case "ErrBagVinInvalid": zh = "请输入 17 位有效车架号。"; en = "Enter a valid 17-char VIN."; ja = "有効な17桁VINを入力してください。"; break;
                case "ErrBagNeedVin": zh = "未识别到 17 位 VIN，请先输入车架号。"; en = "VIN not found; enter 17-char VIN."; ja = "17桁VINを入力してください。"; break;
                case "ErrIstaExeMissing": zh = "未找到 ISTAGUI.exe，请检查 ISTA 目录。"; en = "ISTAGUI.exe not found; check ISTA path."; ja = "ISTAGUI.exe が見つかりません。"; break;
                case "ErrIstaLaunchFailed": zh = "无法启动 ISTA，请检查权限或路径。"; en = "Could not launch ISTA."; ja = "ISTA を起動できませんでした。"; break;
                case "WbWatchOn": zh = "监听：{0}"; en = "Watch: {0}"; ja = "監視：{0}"; break;
                case "WbWatchOff": zh = "监听：未启用"; en = "Watch: Off"; ja = "監視：無効"; break;
                case "VerifySaveBagBtn": zh = "存资料袋"; en = "Save Bag"; ja = "バッグ保存"; break;
                case "CapsuleExpandBtn": zh = "展开"; en = "Expand"; ja = "開く"; break;
                case "CapsuleRunning": zh = "ISTA 运行中 · 已喂入 {0}"; en = "ISTA Running · Fed {0}"; ja = "ISTA 実行中 · 投入 {0}"; break;
                case "CapsuleRunningVin": zh = "{0} · 已喂入 {1}"; en = "{0} · Fed {1}"; ja = "{0} · 投入 {1}"; break;

                case "DirLabel": zh = "ISTA"; en = "ISTA"; ja = "ISTA"; break;
                case "NoDirSelected": zh = "未选择"; en = "Not set"; ja = "未選択"; break;
                case "SelectFolderPrompt": zh = "请选择 ISTA 目录"; en = "Select ISTA folder"; ja = "ISTA フォルダを選択"; break;
                case "Browse": zh = "选择"; en = "Browse"; ja = "参照"; break;
                case "BrowseTitle": zh = "选择 ISTA 根目录"; en = "Select ISTA Root Folder"; ja = "ISTA ルートフォルダを選択"; break;
                case "Notices": zh = "许可"; en = "Notices"; ja = "ライセンス"; break;
                case "Install": zh = "安装"; en = "Install"; ja = "適用"; break;
                case "Restore": zh = "恢复"; en = "Restore"; ja = "復元"; break;
                case "Checking": zh = "检查中"; en = "Inspecting"; ja = "確認中"; break;
                case "Applying": zh = "安装中"; en = "Installing"; ja = "適用中"; break;
                case "Reverting": zh = "恢复中"; en = "Restoring"; ja = "復元中"; break;
                case "ModApplied": zh = "✓ 已适配"; en = "✓ Ready"; ja = "✓ 対応済"; break;
                case "ModNotPresent": zh = "— 无此模块"; en = "— Absent"; ja = "— 対象外"; break;
                case "ModUnsupported": zh = "✗ 不兼容"; en = "✗ Unsupported"; ja = "✗ 非対応"; break;

                case "Mod_SecureTokenAuto": zh = "ECU 自动令牌"; en = "Auto ECU Token"; ja = "ECU 自動トークン"; break;
                case "Mod_SecureTokenManual": zh = "ECU 手动接管"; en = "Manual ECU Handoff"; ja = "ECU 手動連携"; break;
                case "Mod_SfaPackage": zh = "SFA 整车包"; en = "SFA Package"; ja = "SFA パッケージ"; break;
                case "Mod_ProgrammingProtection": zh = "编程保护令牌"; en = "Protection Token"; ja = "保護トークン"; break;
                case "Mod_Sec4DiagDiagnostic": zh = "Sec4Diag 诊断"; en = "Sec4Diag Auth"; ja = "Sec4Diag 診断"; break;
                case "Mod_Sec4DiagPsdzAos": zh = "PSdZ AOS S29"; en = "PSdZ AOS S29"; ja = "PSdZ AOS S29"; break;
                case "Mod_SecureCoding": zh = "安全设码 2.0"; en = "Secure Coding 2.0"; ja = "セキュアコーディング"; break;
                case "Mod_EcuValidation": zh = "模块证书校验"; en = "ECU Cert Validation"; ja = "ECU 証明書検証"; break;
                case "Mod_FscImport": zh = "FSC / SWT 导入"; en = "FSC / SWT Import"; ja = "FSC / SWT 取込"; break;
                case "Mod_KdsOffline": zh = "KDS 离线防盗"; en = "KDS Offline"; ja = "KDS オフライン"; break;
                case "Mod_HddNavFsc": zh = "HDD 导航 FSC"; en = "HDD Nav FSC"; ja = "HDD ナビ FSC"; break;

                case "OptEnetTitle": zh = "ENET 网线编程解锁"; en = "Enable ENET Programming"; ja = "ENET ケーブルプログラミング有効化"; break;
                case "OptQuickTitle": zh = "显示隐藏安全与 FSC 入口"; en = "Show Hidden Security & FSC Actions"; ja = "非表示の安全・FSC メニュー表示"; break;
                case "OptDiagTitle": zh = "显示隐藏诊断与未知故障码"; en = "Show Hidden Diag & Unknown DTCs"; ja = "隠し診断項目・未知故障コード表示"; break;
                case "OptHygieneTitle": zh = "纯离线提速与关闭诊断上报"; en = "Offline Speedup, Mute Reports"; ja = "オフライン高速化・送信抑止"; break;
                case "OptStateOn": zh = "✓ 已启用"; en = "✓ Active"; ja = "✓ 有効"; break;
                case "OptStateOff": zh = "— 未启用"; en = "— Inactive"; ja = "— 未適用"; break;
                case "OptStatePartial": zh = "! 部分启用"; en = "! Partial"; ja = "! 一部適用"; break;
                case "OptApply": zh = "应用"; en = "Apply"; ja = "適用"; break;
                case "OptRestore": zh = "还原"; en = "Restore"; ja = "復元"; break;
                case "OptKeyCount": zh = "{0} 项"; en = "{0} keys"; ja = "{0} 項目"; break;
                case "OptReadyStatus": zh = ""; en = ""; ja = ""; break;
                case "OptNoneSelected": zh = "请先勾选需要应用的优化项。"; en = "Select at least one optimization group."; ja = "適用する最適化項目を選択してください。"; break;
                case "ErrOptBackupCorrupt": zh = "优化备份已损坏，请点击还原清除损坏记录。"; en = "Optimization backup is damaged; click Restore to clear."; ja = "最適化のバックアップが破損しています。復元で初期化できます。"; break;
                case "OptCorruptResetConfirm": zh = "优化备份已损坏，无法读取原始设置。\n是否重置全部优化项并清除损坏的备份？"; en = "The optimization backup is damaged and original values cannot be read.\nReset all optimization items and remove the damaged backup?"; ja = "最適化のバックアップが破損しているため元の設定を読み取れません。\n最適化項目を初期化して破損したバックアップを削除しますか？"; break;
                case "OptApplied": zh = "已应用 {0} 项注册表优化。"; en = "Applied {0} registry optimizations."; ja = "{0} 件の最適化を適用しました。"; break;
                case "OptRestored": zh = "已还原 {0} 项原始注册表设置。"; en = "Restored {0} original registry values."; ja = "{0} 件の元のレジストリ設定を復元しました。"; break;

                case "ToolWatchEnable": zh = "启用监听目录"; en = "Enable Watch Folder"; ja = "監視フォルダを有効化"; break;
                case "ToolAutoExport": zh = "自动导出请求"; en = "Auto-Export Requests"; ja = "要求を自動出力"; break;
                case "ToolTimeout": zh = "等待超时（秒）"; en = "Wait Timeout (sec)"; ja = "待機タイムアウト（秒）"; break;
                case "ToolSaveSettings": zh = "保存"; en = "Save"; ja = "保存"; break;
                case "ToolOpenDir": zh = "打开"; en = "Open"; ja = "開く"; break;
                case "ToolWatchBrowseTitle": zh = "选择本地监听文件夹"; en = "Select Watch Folder"; ja = "監視フォルダを選択"; break;
                case "ToolSettingsSaved": zh = "✓ 已保存"; en = "✓ Saved"; ja = "✓ 保存済"; break;
                case "ToolSettingsSaveFail": zh = "✗ 保存失败"; en = "✗ Save failed"; ja = "✗ 保存失敗"; break;
                case "ErrWatchDirRequired": zh = "请先选择监听目录。"; en = "Select a watch folder first."; ja = "監視フォルダを指定してください。"; break;
                case "ErrWatchDirInvalid": zh = "监听目录不能是网络路径、磁盘根目录或系统目录。"; en = "Watch folder cannot be network, drive root, or system directory."; ja = "ネットワーク・ドライブ直下・システムフォルダは指定できません。"; break;
                case "ErrWatchDirMissing": zh = "指定的监听目录不存在，请先创建或重新选择。"; en = "The specified watch folder does not exist."; ja = "指定された監視フォルダが存在しません。"; break;
                case "ErrWatchDirReparse": zh = "监听目录不能是符号链接或联接，请选择实际目录。"; en = "Watch folder cannot be a symbolic link or junction."; ja = "監視フォルダにリンクやジャンクションは指定できません。"; break;

                case "ToolVerifyTitle": zh = "离线包校验"; en = "Package Verify"; ja = "パッケージ検証"; break;
                case "ToolOpenFile": zh = "选择文件"; en = "Open File"; ja = "ファイル選択"; break;
                case "ToolInspectPaste": zh = "校验文本"; en = "Verify Text"; ja = "テキスト検証"; break;
                case "VerifyPass": zh = "✓ 校验通过"; en = "✓ VALID"; ja = "✓ 検証合格"; break;
                case "VerifyFail": zh = "✗ 校验未通过"; en = "✗ INVALID"; ja = "✗ 検証エラー"; break;
                case "VerifyEmpty": zh = "未选择文件"; en = "No package selected"; ja = "未選択"; break;
                case "VerifyFileFilter": zh = "离线包文件 (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt|所有文件 (*.*)|*.*"; en = "Offline Packages (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt|All Files (*.*)|*.*"; ja = "応答パッケージ (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt|すべてのファイル (*.*)|*.*"; break;

                case "StatusReady": zh = "就绪"; en = "Ready"; ja = "適用可能"; break;
                case "StatusApplied": zh = "已安装"; en = "Installed"; ja = "適用済"; break;
                case "StatusAlreadyApplied": zh = "已安装"; en = "Installed"; ja = "適用済"; break;
                case "StatusReverted": zh = "已恢复"; en = "Restored"; ja = "復元済"; break;
                case "StatusNotInstalled": zh = "未安装"; en = "Not installed"; ja = "未適用"; break;
                case "StatusDrift": zh = "文件已被改动，已停止操作。"; en = "Files were modified externally; stopped."; ja = "外部でファイルが変更されたため停止しました。"; break;
                case "StatusIncomplete": zh = "安装未完成，请恢复原版后重试。"; en = "Incomplete transaction; restore first."; ja = "未完了の状態です。先に復元してください。"; break;

                case "ErrIstaRunning": zh = "请关闭 ISTA 后重试。"; en = "Please close ISTA and retry."; ja = "ISTA を終了してから再試行してください。"; break;
                case "ErrOtherPatch": zh = "检测到其他补丁或备份记录，请先使用原补丁恢复原版。"; en = "Another patch or backup exists; revert it first."; ja = "別のパッチまたはバックアップがあります。先に復元してください。"; break;
                case "ErrBackupAcl": zh = "备份目录权限异常，已停止操作。"; en = "Backup folder permissions are untrusted; stopped."; ja = "バックアップフォルダの権限が不正なため停止しました。"; break;
                case "ErrBackupCorrupt": zh = "备份记录不完整，已停止操作。"; en = "Backup record is incomplete; stopped."; ja = "バックアップ記録が不完全なため停止しました。"; break;
                case "ErrIncompleteTx": zh = "安装未完成，请先恢复原版。"; en = "Incomplete installation; please restore first."; ja = "適用が未完了です。先に復元してください。"; break;
                case "ErrRecoveryFailed": zh = "恢复未完成。请保留 _manual-auth-backup 文件夹，停止使用 ISTA。"; en = "Recovery incomplete. Keep _manual-auth-backup and stop using ISTA."; ja = "復元に失敗しました。_manual-auth-backup を保持してください。"; break;
                case "ErrApplyRestored": zh = "安装失败，原文件已恢复。"; en = "Install failed; original files restored."; ja = "適用に失敗したため元のファイルを復元しました。"; break;
                case "ErrRevertRestored": zh = "恢复失败，文件已还原至操作前状态。"; en = "Restore failed; prior state preserved."; ja = "復元に失敗したため操作前の状態を維持しました。"; break;
                case "ErrFileMismatch": zh = "文件版本或内容不匹配，已停止操作。"; en = "File mismatch; operation stopped."; ja = "ファイルが一致しないため停止しました。"; break;
                case "ErrReparse": zh = "安装路径包含不受支持的链接，请使用 ISTA 的实际目录。"; en = "Unsupported link in path; use actual ISTA folder."; ja = "パスにリンクが含まれています。実際のフォルダを指定してください。"; break;
                case "ErrAccessDenied": zh = "无法写入目标位置，请以管理员身份运行并检查权限。"; en = "Access denied; check permissions."; ja = "書き込み権限がありません。管理者権限を確認してください。"; break;
                case "ErrOptAccessDenied": zh = "没有注册表写入权限，请以管理员身份运行。"; en = "Registry write permission denied; run as administrator."; ja = "レジストリへの書き込み権限がありません。管理者権限で実行してください。"; break;
                case "ErrOptFailed": zh = "未能写入或恢复系统配置。"; en = "Could not apply or restore system settings."; ja = "システム設定の適用または復元に失敗しました。"; break;
                case "ErrNotIstaDir": zh = "请选择包含 TesterGUI 文件夹的 ISTA 根目录。"; en = "Please select an ISTA root folder containing TesterGUI."; ja = "TesterGUI を含む ISTA ルートを選択してください。"; break;
                case "ErrNetworkDrive": zh = "不支持网络路径或映射盘，请选择本地磁盘上的 ISTA 目录。"; en = "Network paths are not supported. Select a local ISTA directory."; ja = "ネットワークパスは非対応です。ローカルディスクの ISTA フォルダを選択してください。"; break;
                case "ErrUnsupportedStructure": zh = "无法识别此版本的认证接入点，文件未修改。"; en = "Unsupported ISTA version structure; no files changed."; ja = "このバージョンの構成に対応していません（ファイル未変更）。"; break;
                case "ErrBusy": zh = "另一项补丁操作正在进行，请稍后重试。"; en = "Another patch operation is running."; ja = "別のパッチ処理が実行中です。"; break;
                case "ErrPowerShell": zh = "无法运行安装检查，请确认 Windows PowerShell 可用。"; en = "Cannot run installer check; verify Windows PowerShell."; ja = "確認スクリプトを実行できません。"; break;
                case "ErrGeneric": zh = "操作未完成。"; en = "Operation did not complete."; ja = "操作を完了できませんでした。"; break;

                case "PkgKind_Unknown": zh = "未识别类型"; en = "Unknown"; ja = "不明な形式"; break;
                case "PkgKind_SfaToken": zh = "SFA 整车/功能令牌"; en = "SFA Token Package"; ja = "SFA トークンパッケージ"; break;
                case "PkgKind_ProgrammingProtection": zh = "编程保护令牌"; en = "Programming Protection"; ja = "保護トークン"; break;
                case "PkgKind_Sec4Diag": zh = "Sec4Diag 诊断证书"; en = "Sec4Diag Certificate"; ja = "Sec4Diag 診断証明書"; break;
                case "PkgKind_SecureCodingJson": zh = "安全设码响应"; en = "Secure Coding Response"; ja = "セキュアコーディング応答"; break;
                case "PkgKind_SecureCodingNcdZip": zh = "安全设码离线包"; en = "Offline Coding Archive"; ja = "オフラインコーディングパッケージ"; break;
                case "PkgKind_EcuValidation": zh = "ECU 模块证书响应"; en = "ECU Cert Validation"; ja = "ECU 証明書検証応答"; break;
                case "PkgKind_FscSwt": zh = "FSC / SWT 激活码"; en = "FSC / SWT Activation"; ja = "FSC / SWT 有効化コード"; break;
                case "PkgKind_KdsOffline": zh = "KDS 离线防盗响应"; en = "KDS Offline"; ja = "KDS オフライン応答"; break;
                case "PkgKind_X509Certificate": zh = "X.509 数字证书"; en = "X.509 Certificate"; ja = "X.509 証明書"; break;

                case "PkgCert_NotApplicable": zh = "无"; en = "None"; ja = "なし"; break;
                case "PkgCert_Valid": zh = "有效"; en = "Valid"; ja = "有効"; break;
                case "PkgCert_ExpiringSoon": zh = "即将过期"; en = "Expiring Soon"; ja = "期限間近"; break;
                case "PkgCert_NotYetValid": zh = "尚未生效"; en = "Not Yet Valid"; ja = "有効期間前"; break;
                case "PkgCert_Expired": zh = "已过期"; en = "Expired"; ja = "期限切れ"; break;
                case "PkgCert_Invalid": zh = "格式无效"; en = "Invalid"; ja = "不正"; break;

                case "PkgCertRole_leaf": zh = "终端证书"; en = "Device Cert"; ja = "本体証明書"; break;
                case "PkgCertRole_chain": zh = "证书链 #{0}"; en = "Chain #{0}"; ja = "チェーン #{0}"; break;
                case "PkgCertRole_pem": zh = "PEM 证书"; en = "PEM Cert"; ja = "PEM 証明書"; break;
                case "PkgCertRole_x509": zh = "X.509 证书"; en = "X.509 Cert"; ja = "X.509 証明書"; break;
                case "PkgCertRole_fsc": zh = "FSC 签名证书"; en = "FSC Cert"; ja = "FSC 証明書"; break;
                case "PkgCertRole_ecu": zh = "ECU #{0}"; en = "ECU #{0}"; ja = "ECU #{0}"; break;

                case "PkgLabelKind": zh = "类型"; en = "Type"; ja = "種別"; break;
                case "PkgLabelValid": zh = "状态"; en = "Status"; ja = "判定"; break;
                case "PkgLabelVin": zh = "VIN"; en = "VIN"; ja = "VIN"; break;
                case "PkgLabelItems": zh = "条目数"; en = "Items"; ja = "件数"; break;
                case "PkgLabelStatus": zh = "返回状态"; en = "Result"; ja = "結果"; break;
                case "PkgLabelTargets": zh = "目标范围"; en = "Targets"; ja = "対象"; break;
                case "PkgLabelCert": zh = "证书"; en = "Certificates"; ja = "証明書"; break;
                case "PkgLabelErrors": zh = "错误"; en = "Errors"; ja = "エラー"; break;
                case "PkgLabelWarnings": zh = "提示"; en = "Warnings"; ja = "注意"; break;
                case "PkgValidYes": zh = "通过"; en = "Valid"; ja = "合格"; break;
                case "PkgValidNo": zh = "未通过"; en = "Invalid"; ja = "不合格"; break;
                case "PkgStatusOk": zh = "正常"; en = "OK"; ja = "正常"; break;
                case "PkgStatusCode": zh = "异常（{0}）"; en = "Code {0}"; ja = "コード {0}"; break;
                case "PkgVinMatch": zh = "一致"; en = "Match"; ja = "一致"; break;
                case "PkgVinMismatch": zh = "不匹配"; en = "Mismatch"; ja = "不一致"; break;
                case "PkgMoreCount": zh = "（另 {0} 项）"; en = " (+{0} more)"; ja = "（他 {0} 件）"; break;

                case "ErrPkgPathEmpty": zh = "未指定文件路径。"; en = "File path is empty."; ja = "ファイルパスが空です。"; break;
                case "ErrPkgPathInvalid": zh = "文件路径无效。"; en = "File path is invalid."; ja = "ファイルパスが正しくありません。"; break;
                case "ErrPkgNotFound": zh = "找不到指定文件。"; en = "File not found."; ja = "ファイルが見つかりません。"; break;
                case "ErrPkgReparse": zh = "不支持通过符号链接或联接路径读取文件。"; en = "Cannot inspect files through symbolic links or junctions."; ja = "リンクやジャンクション経由のファイルは検証できません。"; break;
                case "ErrPkgEmpty": zh = "输入内容为空。"; en = "Input content is empty."; ja = "入力内容が空です。"; break;
                case "ErrPkgTooLarge": zh = "文件或文本超过 16 MB 上限。"; en = "Payload exceeds the 16 MB limit."; ja = "サイズが 16 MB 上限を超えています。"; break;
                case "ErrPkgReadFail": zh = "无法读取文件，请检查占用或权限。"; en = "Could not read file; check permissions."; ja = "ファイルを読み取れません。権限やロック状態を確認してください。"; break;
                case "ErrPkgPemInvalid": zh = "PEM 证书内容无效。"; en = "Invalid PEM certificate."; ja = "PEM 証明書の形式が正しくありません。"; break;
                case "ErrPkgUnknownFormat": zh = "无法识别的内容格式，请提供有效响应文件。"; en = "Unrecognized format; provide a valid response file."; ja = "対応していない形式です。有効な応答データを指定してください。"; break;
                case "ErrPkgJsonInvalid": zh = "文本格式无效，请确认内容完整无误。"; en = "Invalid syntax; verify full content."; ja = "データ形式が不正です。内容を確認してください。"; break;
                case "ErrPkgJsonSchema": zh = "该文件不符合支持的离线响应格式。"; en = "Payload does not match any supported offline response format."; ja = "対応するオフライン応答形式ではありません。"; break;
                case "ErrPkgIsRequest": zh = "这是请求文件，不是服务器下发的响应数据包。"; en = "This is a request file, not a response package."; ja = "これは応答データではなく要求ファイルです。"; break;
                case "ErrPkgVinConflict": zh = "包内存在不一致的车架号：{0} 与 {1}。"; en = "Conflicting VIN values found: {0} vs {1}."; ja = "パッケージ内の車台番号が矛盾しています：{0} / {1}。"; break;
                case "ErrPkgVinMissing": zh = "需要核对车架号 {0}，但数据包内未包含车架号。"; en = "Expected VIN {0}, but the package contains no VIN."; ja = "車台番号 {0} の確認が必要ですが、データ内に含まれていません。"; break;
                case "ErrPkgVinMismatch": zh = "车架号不匹配：预期 {0}，包内为 {1}。"; en = "VIN mismatch: expected {0}, found {1}."; ja = "車台番号が一致しません（指定：{0}、データ内：{1}）。"; break;
                case "ErrPkgSec4DiagVinMissing": zh = "诊断认证响应缺少车架号。"; en = "Diagnostic auth response is missing VIN."; ja = "診断認証応答に車台番号がありません。"; break;
                case "ErrPkgSec4DiagCertMissing": zh = "诊断认证响应缺少主证书。"; en = "Diagnostic auth response is missing certificate data."; ja = "診断認証応答に証明書データがありません。"; break;
                case "ErrPkgSec4DiagChainMissing": zh = "诊断认证响应缺少有效证书链。"; en = "Diagnostic auth response is missing certificate chain."; ja = "診断認証応答に証明書チェーンがありません。"; break;
                case "ErrPkgSec4DiagChainEmpty": zh = "证书链第 {0} 项为空。"; en = "Certificate chain item #{0} is empty."; ja = "証明書チェーンの {0} 番目が空です。"; break;
                case "ErrPkgScVinMissing": zh = "安全设码响应缺少车架号。"; en = "Secure coding response is missing VIN."; ja = "セキュアコーディング応答に車台番号がありません。"; break;
                case "ErrPkgScNoNcd": zh = "安全设码响应缺少设码数据条目。"; en = "Secure coding response contains no coding entries."; ja = "セキュアコーディング応答にコーディングデータがありません。"; break;
                case "ErrPkgScItemInvalid": zh = "设码数据第 {0} 项格式无效。"; en = "Coding entry #{0} is invalid."; ja = "コーディングデータ {0} 番目の形式が不正です。"; break;
                case "ErrPkgScTargetMissing": zh = "设码数据第 {0} 项缺少完整模块识别码。"; en = "Coding entry #{0} lacks complete module identifiers."; ja = "コーディングデータ {0} 番目にモジュール識別子が不足しています。"; break;
                case "ErrPkgScEmptyNcd": zh = "设码数据第 {0} 项数据内容为空。"; en = "Coding entry #{0} has empty payload."; ja = "コーディングデータ {0} 番目のデータが空です。"; break;
                case "ErrPkgEcuValErrCode": zh = "模块证书响应返回错误码 {0}。"; en = "ECU validation returned error code {0}."; ja = "ECU 証明書応答がエラーコード {0} を返しました。"; break;
                case "ErrPkgEcuValNoItems": zh = "模块证书响应内没有证书或绑定项。"; en = "ECU validation response contains no certificates or bindings."; ja = "ECU 証明書応答に証明書・バインディング情報がありません。"; break;
                case "ErrPkgStatusFail": zh = "数据包状态标记为失败（{0}）。"; en = "Package status indicates failure ({0})."; ja = "パッケージ状態が失敗を示しています（{0}）。"; break;
                case "ErrPkgTokenVinMissing": zh = "令牌响应缺少车架号。"; en = "Token response is missing VIN."; ja = "トークン応答に車台番号がありません。"; break;
                case "ErrPkgTokenVersion": zh = "令牌响应版本号无效。"; en = "Token response format version is invalid."; ja = "トークン応答のバージョン番号が不正です。"; break;
                case "ErrPkgTokenStatusOverall": zh = "令牌响应缺少有效的总体状态信息。"; en = "Token response is missing valid status information."; ja = "トークン応答に有効なステータス情報がありません。"; break;
                case "ErrPkgTokenNoPkg": zh = "令牌响应缺少令牌列表。"; en = "Token response is missing token list."; ja = "トークン応答にトークン一覧がありません。"; break;
                case "ErrPkgTokenEmptyPkg": zh = "令牌列表为空。"; en = "Token list is empty."; ja = "トークン一覧が空です。"; break;
                case "ErrPkgTokenItemInvalid": zh = "令牌列表第 {0} 项格式或内容不完整。"; en = "Token item #{0} is invalid or incomplete."; ja = "トークン {0} 番目の形式または内容が不正です。"; break;
                case "ErrPkgTokenMissingFeature": zh = "令牌列表第 {0} 项缺少功能编号。"; en = "Token item #{0} is missing feature identifier."; ja = "トークン {0} 番目に機能番号がありません。"; break;
                case "ErrPkgZipEmpty": zh = "ZIP 压缩包内没有文件。"; en = "ZIP archive is empty."; ja = "ZIP アーカイブが空です。"; break;
                case "ErrPkgZipTooMany": zh = "ZIP 压缩包条目数超出上限（最多 {0} 项）。"; en = "ZIP archive exceeds maximum entry count ({0})."; ja = "ZIP 内のファイル数が上限（{0} 件）を超えています。"; break;
                case "ErrPkgZipEntryPath": zh = "压缩包内存在不安全或无效的路径名（{0}）。"; en = "ZIP archive contains an unsafe or invalid path ({0})."; ja = "ZIP 内に不正なパス（{0}）が含まれています。"; break;
                case "ErrPkgZipEntryTooLarge": zh = "压缩包内单个文件超出 16 MB 上限（{0}）。"; en = "ZIP entry exceeds the 16 MB limit ({0})."; ja = "ZIP 内のファイル（{0}）が 16 MB 上限を超えています。"; break;
                case "ErrPkgZipTotalTooLarge": zh = "压缩包解压总大小超出 {0} MB 上限。"; en = "ZIP uncompressed total size exceeds the {0} MB limit."; ja = "ZIP 展開後の合計サイズが {0} MB 上限を超えています。"; break;
                case "ErrPkgZipEmptyNcd": zh = "压缩包内的设码文件为空（{0}）。"; en = "Empty coding file inside archive ({0})."; ja = "ZIP 内のコーディングファイルが空です（{0}）。"; break;
                case "ErrPkgZipNoNcd": zh = "压缩包内没有有效的设码文件。"; en = "Archive contains no valid coding files."; ja = "ZIP 内に有効なコーディングファイルがありません。"; break;
                case "ErrPkgZipNoFiles": zh = "压缩包内未找到可识别的响应文件。"; en = "ZIP archive contains no recognized response files."; ja = "ZIP 内に認識可能な応答ファイルがありません。"; break;
                case "ErrPkgZipUnknownEntry": zh = "设码压缩包包含无法识别的文件（{0}）。"; en = "Coding archive contains unsupported file ({0})."; ja = "コーディングアーカイブに非対応ファイル（{0}）が含まれています。"; break;
                case "ErrPkgZipInvalid": zh = "ZIP 压缩包已损坏或结构无效。"; en = "ZIP archive is corrupted or invalid."; ja = "ZIP アーカイブが破損しているか無効です。"; break;
                case "ErrPkgZipBadUtf8": zh = "压缩包内文本编码格式无效。"; en = "Archive text entry encoding is invalid."; ja = "ZIP 内のテキスト文字コードが不正です。"; break;
                case "ErrPkgXmlInvalid": zh = "XML 内容格式无效或包含禁止声明。"; en = "XML content is invalid or contains prohibited declarations."; ja = "XML 構文が不正または禁止された宣言を含んでいます。"; break;
                case "ErrPkgXmlAppMismatch": zh = "应用编号（{0}）与内嵌激活码（{1}）不一致。"; en = "Application number ({0}) does not match embedded activation data ({1})."; ja = "アプリ番号（{0}）が内包データ（{1}）と一致しません。"; break;
                case "ErrPkgXmlUiMismatch": zh = "升级索引（{0}）与内嵌激活码（{1}）不一致。"; en = "Upgrade index ({0}) does not match embedded activation data ({1})."; ja = "アップグレード番号（{0}）が内包データ（{1}）と一致しません。"; break;
                case "ErrPkgFscInvalid": zh = "FSC 激活码数据结构不完整或无效。"; en = "FSC activation payload is malformed or incomplete."; ja = "FSC アクティベーションデータが不正または不足しています。"; break;
                case "ErrPkgFscTooShort": zh = "二进制 FSC 长度不足（最小 179 字节）。"; en = "Binary FSC payload is shorter than minimum 179 bytes."; ja = "バイナリ FSC の長さが最小サイズ（179 バイト）未満です。"; break;
                case "ErrPkgFscNeedCert": zh = "二进制 FSC 需要同包提供配套签名证书（.der/.cer/.crt）。"; en = "Binary FSC requires a companion certificate (.der/.cer/.crt)."; ja = "バイナリ FSC には検証用証明書（.der/.cer/.crt）の同梱が必要です。"; break;
                case "ErrPkgFscBadSig": zh = "FSC 签名未能通过证书校验。"; en = "FSC signature failed verification against the certificate."; ja = "FSC の署名が証明書で検証できませんでした。"; break;
                case "ErrPkgCertInvalid": zh = "证书内容无效（{0}）。"; en = "Certificate data is invalid ({0})."; ja = "証明書データ（{0}）が不正です。"; break;
                case "ErrPkgCertNotYetValid": zh = "证书“{0}”尚未生效（生效日 {1}）。"; en = "Certificate '{0}' is not yet valid (starts {1})."; ja = "証明書「{0}」は有効期間前です（開始 {1}）。"; break;
                case "ErrPkgCertExpired": zh = "证书“{0}”已过期（到期日 {1}）。"; en = "Certificate '{0}' has expired (expired {1})."; ja = "証明書「{0}」は期限切れです（期限 {1}）。"; break;

                case "WarnPkgNonZeroOverall": zh = "返回状态代码 {0}，部分项目可能未就绪。"; en = "Result code is {0}; some items may not apply."; ja = "結果コード {0} のため一部適用されない場合があります。"; break;
                case "WarnPkgNoFpXml": zh = "设码压缩包未包含车辆配置档案。"; en = "Precomputed coding archive has no vehicle order file."; ja = "コーディングアーカイブに車両構成ファイルが含まれていません。"; break;
                case "WarnPkgCertSoon": zh = "证书“{0}”将在 {1} 天内过期（{2}）。"; en = "Certificate '{0}' expires within {1} days ({2})."; ja = "証明書「{0}」は {1} 日以内に期限切れとなります（{2}）。"; break;
                case "WarnPkgCertUnparsed": zh = "未能解析部分证书信息（{0}）。"; en = "Could not inspect certificate details ({0})."; ja = "証明書情報（{0}）の一部を読み取れませんでした。"; break;

                default: return fallback ?? key;
            }
            if (currentLang == "en-US") return en;
            if (currentLang == "ja-JP") return ja;
            return zh;
        }
    }

    internal sealed class InstallerWindow : Form
    {
        private static readonly Color NavyHeader = Color.FromArgb(20, 43, 69);
        private static readonly Color NavyHover = Color.FromArgb(30, 59, 92);
        private static readonly Color PrimaryBlue = Color.FromArgb(28, 105, 212);
        private static readonly Color PrimaryHover = Color.FromArgb(21, 85, 172);
        private static readonly Color PrimaryDown = Color.FromArgb(16, 69, 139);
        private static readonly Color CanvasGray = Color.FromArgb(243, 245, 247);
        private static readonly Color DividerGray = Color.FromArgb(226, 231, 237);
        private static readonly Color SecondaryHover = Color.FromArgb(230, 235, 240);
        private static readonly Color SecondaryDown = Color.FromArgb(213, 222, 232);
        private static readonly Color DisabledBg = Color.FromArgb(226, 231, 237);
        private static readonly Color DisabledFg = Color.FromArgb(138, 153, 170);
        private static readonly Color TextPrimary = Color.FromArgb(24, 43, 67);
        private static readonly Color TextMuted = Color.FromArgb(88, 106, 126);
        private static readonly Color StatusGreen = Color.FromArgb(19, 115, 51);
        private static readonly Color StatusAmber = Color.FromArgb(180, 83, 9);
        private static readonly Color StatusRed = Color.FromArgb(180, 35, 24);
        private static readonly Color CloseDown = Color.FromArgb(146, 27, 18);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private InstallerEngine engine;
        private readonly IstaOptimizer optimizer;
        private readonly IIstaLauncher launcher;
        private readonly ToolTip toolTip = new ToolTip();

        private readonly Label headerTitle;
        private readonly Button langToggle, headerClose;
        private readonly Button[] tabButtons = new Button[3];
        private readonly Panel[] tabIndicators = new Panel[3];
        private readonly Panel[] tabPanels = new Panel[3];
        private int activeTabIndex;

        private readonly Label wbIstaStatusLabel, wbIstaPathLabel, wbWatchSummaryLabel;
        private readonly Button launchIstaBtn;
        private readonly LinkLabel wbNoticeLink;
        private readonly Label bagTitleLabel, bagCountLabel, bagEmptyLabel, bagStatusLabel;
        private readonly TextBox bagVinBox;
        private readonly Button bagAddBtn, bagClearBtn, bagOpenDirBtn;
        private readonly ListBox bagListBox;
        private readonly List<VehicleBagSummary> currentBags = new List<VehicleBagSummary>();
        private string lastBagStatusKind = String.Empty;
        private string lastBagVin = String.Empty;
        private int lastBagItemCount;
        private InspectedNotice lastBagErrorNotice;
        private string lastBagErrorKey = String.Empty;

        private CapsuleWindow activeCapsule;
        private bool closingFromCapsule;

        private readonly CheckBox chkWatchEnabled, chkAutoExport;
        private readonly TextBox watchDirBox;
        private readonly Button watchBrowseBtn, watchOpenBtn, settingsSaveBtn;
        private readonly Label timeoutLabel, settingsStatusLabel;
        private readonly NumericUpDown timeoutInput;
        private string lastSettingsStatusKey;
        private bool lastSettingsError;

        private readonly Label verifyTitleLabel, verifyBadgeLabel, verifyVinLabel;
        private readonly TextBox verifyVinBox, verifyInputBox, verifyResultBox;
        private readonly Button verifyOpenBtn, verifyInspectBtn, verifySaveBagBtn;
        private InspectedPackageReport lastInspectReport;
        private string[] lastInspectedFilePaths;

        private readonly Button[] deploySubButtons = new Button[2];
        private readonly Panel[] deploySubIndicators = new Panel[2];
        private readonly Panel[] deploySubPanels = new Panel[2];
        private int activeDeploySubTabIndex;

        private readonly Label dirTitleLabel, versionLabel, status;
        private readonly TextBox pathBox;
        private readonly Button browse, install, restore;
        private readonly LinkLabel notice;
        private readonly TableLayoutPanel moduleGrid;
        private readonly Dictionary<string, Label> moduleNameLabels = new Dictionary<string, Label>();
        private readonly Dictionary<string, Label> moduleStatusLabels = new Dictionary<string, Label>();
        private readonly List<Font> ownedFonts = new List<Font>();
        private string selectedRoot;

        private readonly Dictionary<OptimizationGroupId, CheckBox> optChecks = new Dictionary<OptimizationGroupId, CheckBox>();
        private readonly Dictionary<OptimizationGroupId, Label> optCounts = new Dictionary<OptimizationGroupId, Label>();
        private readonly Dictionary<OptimizationGroupId, Label> optStates = new Dictionary<OptimizationGroupId, Label>();
        private readonly Label optStatus;
        private readonly Button optApply, optRestore;
        private string lastOptStatusKey = "OptReadyStatus";
        private int lastOptCount;
        private bool lastOptError;

        internal bool Busy { get; private set; }
        internal OperationResult LastResult { get; private set; }
        internal int ActiveTabIndex { get { return activeTabIndex; } }
        internal int ActiveDeploySubTabIndex { get { return activeDeploySubTabIndex; } }
        internal CapsuleWindow ActiveCapsule { get { return activeCapsule; } }
        internal bool AutoConfirmCorruptBackupResetForTest { get; set; }

        private Font MakeFont(string familyName, float size, FontStyle style)
        {
            Font f = new Font(familyName, size, style);
            ownedFonts.Add(f);
            return f;
        }

        private Font MakeFont(Font prototype, FontStyle style)
        {
            Font f = new Font(prototype, style);
            ownedFonts.Add(f);
            return f;
        }

        private Font MakeFont(FontFamily family, float size, FontStyle style)
        {
            Font f = new Font(family, size, style);
            ownedFonts.Add(f);
            return f;
        }

        internal InstallerWindow(string root)
            : this(root, null, null)
        {
        }

        internal InstallerWindow(string root, IstaOptimizer optimizer)
            : this(root, optimizer, null)
        {
        }

        internal InstallerWindow(string root, IstaOptimizer optimizer, IIstaLauncher launcher)
        {
            this.optimizer = optimizer ?? new IstaOptimizer();
            this.launcher = launcher ?? new RealIstaLauncher();

            string detected = IstaPathDetector.DetectBest(root);
            selectedRoot = detected;
            if (detected != null) {
                try { engine = new InstallerEngine(detected); }
                catch (Exception) { engine = null; selectedRoot = null; }
            }

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(600, 560);
            MinimumSize = new Size(600, 560);
            MaximumSize = new Size(600, 560);
            Font = MakeFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = CanvasGray;
            ForeColor = TextPrimary;
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Escape && !Busy) Close();
            };

            TableLayoutPanel rootLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, Padding = Padding.Empty };
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(rootLayout);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = NavyHeader, Margin = Padding.Empty, Padding = Padding.Empty };
            TableLayoutPanel headerGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            headerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));

            headerTitle = new Label {
                Dock = DockStyle.Fill,
                Font = MakeFont(Font.FontFamily, 11.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Padding = new Padding(20, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            headerTitle.MouseDown += BeginDrag;
            headerGrid.MouseDown += BeginDrag;
            header.MouseDown += BeginDrag;
            headerGrid.Controls.Add(headerTitle, 0, 0);

            langToggle = HeaderButton("文/A", false);
            langToggle.Click += delegate {
                string next = InstallerText.NextLanguage(InstallerText.CurrentLanguage);
                InstallerText.CurrentLanguage = next;
                InstallerSettings.SaveFields(next, null);
                ApplyLocalization();
            };
            headerGrid.Controls.Add(langToggle, 1, 0);

            headerClose = HeaderButton("×", true);
            headerClose.Click += delegate { if (!Busy) Close(); };
            headerGrid.Controls.Add(headerClose, 2, 0);

            header.Controls.Add(headerGrid);
            rootLayout.Controls.Add(header, 0, 0);

            Panel tabStripWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = Padding.Empty };
            TableLayoutPanel tabStrip = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.White };
            tabStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tabStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            tabStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            tabStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));

            for (int t = 0; t < 3; t++) {
                int idx = t;
                Panel cell = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = Padding.Empty };
                Panel ind = new Panel { Dock = DockStyle.Bottom, Height = 2, BackColor = DividerGray, Margin = Padding.Empty };
                Button tabBtn = new Button {
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.White,
                    ForeColor = TextMuted,
                    Font = MakeFont(Font, FontStyle.Bold),
                    Margin = Padding.Empty,
                    TabStop = true
                };
                tabBtn.FlatAppearance.BorderSize = 0;
                tabBtn.FlatAppearance.MouseOverBackColor = CanvasGray;
                tabBtn.FlatAppearance.MouseDownBackColor = DividerGray;
                tabBtn.Click += delegate { if (!Busy) SelectTab(idx); };
                cell.Controls.Add(tabBtn);
                cell.Controls.Add(ind);
                tabButtons[idx] = tabBtn;
                tabIndicators[idx] = ind;
                tabStrip.Controls.Add(cell, idx, 0);
            }
            tabStripWrap.Controls.Add(tabStrip);
            rootLayout.Controls.Add(tabStripWrap, 0, 1);

            Panel tabHost = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty, Padding = Padding.Empty };
            rootLayout.Controls.Add(tabHost, 0, 2);

            Panel wbRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty };
            TableLayoutPanel wbOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 12), Margin = Padding.Empty, ColumnCount = 1, RowCount = 4 };
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            Panel wbLaunchCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16, 12, 14, 12), Margin = Padding.Empty };
            TableLayoutPanel wbLaunchGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            wbLaunchGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbLaunchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            wbLaunchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));

            TableLayoutPanel wbInfoCol = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 12, 0) };
            wbInfoCol.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
            wbInfoCol.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
            wbIstaStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            wbIstaPathLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            wbInfoCol.Controls.Add(wbIstaStatusLabel, 0, 0);
            wbInfoCol.Controls.Add(wbIstaPathLabel, 0, 1);
            wbLaunchGrid.Controls.Add(wbInfoCol, 0, 0);

            launchIstaBtn = FlatButton("", true);
            launchIstaBtn.Margin = new Padding(0, 3, 0, 3);
            launchIstaBtn.Click += delegate { LaunchIstaAndFold(1000); };
            wbLaunchGrid.Controls.Add(launchIstaBtn, 1, 0);
            wbLaunchCard.Controls.Add(wbLaunchGrid);
            wbOuter.Controls.Add(wbLaunchCard, 0, 0);
            wbOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            Panel bagCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16, 12, 14, 12), Margin = Padding.Empty };
            TableLayoutPanel bagGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

            TableLayoutPanel bagHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
            bagHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 158));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));

            bagTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            bagCountLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            Label bagVinLbl = new Label { Dock = DockStyle.Fill, Text = "VIN", ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = new Padding(0, 0, 4, 0) };
            Panel bagVinWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = new Padding(0, 2, 8, 2), Padding = new Padding(6, 5, 6, 3) };
            bagVinBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, MaxLength = 17, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 9f, FontStyle.Regular) };
            bagVinWrap.Controls.Add(bagVinBox);
            bagAddBtn = FlatButton("", true);
            bagAddBtn.Margin = new Padding(0, 1, 0, 1);
            bagAddBtn.Click += delegate { AddBagFilesDialog(); };

            bagHeader.Controls.Add(bagTitleLabel, 0, 0);
            bagHeader.Controls.Add(bagCountLabel, 1, 0);
            bagHeader.Controls.Add(bagVinLbl, 2, 0);
            bagHeader.Controls.Add(bagVinWrap, 3, 0);
            bagHeader.Controls.Add(bagAddBtn, 4, 0);
            bagGrid.Controls.Add(bagHeader, 0, 0);

            Panel bagListWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = new Padding(0, 8, 0, 8), Padding = new Padding(6) };
            bagListBox = new ListBox {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = CanvasGray,
                ForeColor = TextPrimary,
                Font = MakeFont("Consolas", 9.5f, FontStyle.Regular),
                IntegralHeight = false
            };
            bagListBox.SelectedIndexChanged += delegate {
                int idx = bagListBox.SelectedIndex;
                if (idx >= 0 && idx < currentBags.Count) {
                    bagVinBox.Text = currentBags[idx].Vin;
                }
            };
            bagEmptyLabel = new Label {
                Dock = DockStyle.Fill,
                ForeColor = TextMuted,
                Font = MakeFont(Font, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter
            };
            bagListWrap.Controls.Add(bagEmptyLabel);
            bagListWrap.Controls.Add(bagListBox);
            bagGrid.Controls.Add(bagListWrap, 0, 1);

            TableLayoutPanel bagFooter = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            bagFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
            bagStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            bagClearBtn = FlatButton("", false, true);
            bagClearBtn.Margin = new Padding(6, 1, 6, 1);
            bagClearBtn.Click += delegate { ClearSelectedOrAllBags(); };
            bagOpenDirBtn = FlatButton("", false, true);
            bagOpenDirBtn.Margin = new Padding(0, 1, 0, 1);
            bagOpenDirBtn.Click += delegate { OpenBagsFolder(); };
            bagFooter.Controls.Add(bagStatusLabel, 0, 0);
            bagFooter.Controls.Add(bagClearBtn, 1, 0);
            bagFooter.Controls.Add(bagOpenDirBtn, 2, 0);
            bagGrid.Controls.Add(bagFooter, 0, 2);

            bagCard.Controls.Add(bagGrid);
            wbOuter.Controls.Add(bagCard, 0, 2);

            TableLayoutPanel wbBottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 6, 0, 0) };
            wbBottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            wbBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            wbWatchSummaryLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            wbNoticeLink = new LinkLabel { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, LinkColor = TextMuted, ActiveLinkColor = PrimaryBlue, LinkBehavior = LinkBehavior.HoverUnderline };
            wbNoticeLink.LinkClicked += delegate { ShowNotices(); };
            wbBottom.Controls.Add(wbWatchSummaryLabel, 0, 0);
            wbBottom.Controls.Add(wbNoticeLink, 1, 0);
            wbOuter.Controls.Add(wbBottom, 0, 3);

            wbRoot.Controls.Add(wbOuter);
            tabPanels[0] = wbRoot;
            tabHost.Controls.Add(wbRoot);

            Panel verifyTabRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel toolsOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 14), Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
            toolsOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 168));
            toolsOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
            toolsOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel settingsCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14, 10, 14, 8), Margin = Padding.Empty };
            TableLayoutPanel settingsGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            chkWatchEnabled = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextPrimary };
            settingsGrid.Controls.Add(chkWatchEnabled, 0, 0);

            TableLayoutPanel watchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            watchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
            Panel watchBoxWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = new Padding(0, 2, 6, 2), Padding = new Padding(8, 6, 8, 4) };
            watchDirBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, Font = MakeFont("Consolas", 9f, FontStyle.Regular) };
            watchBoxWrap.Controls.Add(watchDirBox);
            watchBrowseBtn = FlatButton("", false, true);
            watchBrowseBtn.Margin = new Padding(0, 2, 6, 2);
            watchBrowseBtn.Click += delegate { BrowseWatchFolder(); };
            watchOpenBtn = FlatButton("", false, true);
            watchOpenBtn.Margin = new Padding(0, 2, 0, 2);
            watchOpenBtn.Click += delegate { OpenWatchFolder(); };
            watchRow.Controls.Add(watchBoxWrap, 0, 0);
            watchRow.Controls.Add(watchBrowseBtn, 1, 0);
            watchRow.Controls.Add(watchOpenBtn, 2, 0);
            settingsGrid.Controls.Add(watchRow, 0, 1);

            chkAutoExport = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = TextPrimary };
            settingsGrid.Controls.Add(chkAutoExport, 0, 2);

            TableLayoutPanel timeoutRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            timeoutRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 172));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            timeoutLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextPrimary, TextAlign = ContentAlignment.MiddleLeft };
            timeoutInput = new NumericUpDown { Dock = DockStyle.Fill, Minimum = 60, Maximum = 3600, Increment = 30, Value = 600, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 4, 0, 2) };
            settingsSaveBtn = FlatButton("", true);
            settingsSaveBtn.Margin = new Padding(0, 2, 0, 2);
            settingsSaveBtn.Click += delegate { SaveToolSettings(); };
            timeoutRow.Controls.Add(timeoutLabel, 0, 0);
            timeoutRow.Controls.Add(timeoutInput, 1, 0);
            timeoutRow.Controls.Add(new Panel { Dock = DockStyle.Fill }, 2, 0);
            timeoutRow.Controls.Add(settingsSaveBtn, 3, 0);
            settingsGrid.Controls.Add(timeoutRow, 0, 3);

            settingsStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            settingsGrid.Controls.Add(settingsStatusLabel, 0, 4);
            settingsCard.Controls.Add(settingsGrid);
            toolsOuter.Controls.Add(settingsCard, 0, 0);
            toolsOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            Panel verifyCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10), Margin = Padding.Empty };
            TableLayoutPanel verifyGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TableLayoutPanel verifyHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            verifyHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            verifyHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            verifyHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            verifyTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            verifyBadgeLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, ForeColor = TextMuted };
            verifyHeader.Controls.Add(verifyTitleLabel, 0, 0);
            verifyHeader.Controls.Add(verifyBadgeLabel, 1, 0);
            verifyGrid.Controls.Add(verifyHeader, 0, 0);

            TableLayoutPanel verifyBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
            verifyBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
            verifyVinLabel = new Label { Dock = DockStyle.Fill, Text = "VIN", Margin = Padding.Empty, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            Panel vinBoxWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = new Padding(0, 2, 0, 2), Padding = new Padding(6, 6, 6, 4) };
            verifyVinBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, MaxLength = 17, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            vinBoxWrap.Controls.Add(verifyVinBox);
            verifyOpenBtn = FlatButton("", false, true);
            verifyOpenBtn.Margin = new Padding(0, 2, 6, 2);
            verifyOpenBtn.Click += delegate { OpenPackageFileDialog(); };
            verifyInspectBtn = FlatButton("", true);
            verifyInspectBtn.Margin = new Padding(0, 2, 6, 2);
            verifyInspectBtn.Click += delegate { RunTextInspection(); };
            verifySaveBagBtn = FlatButton("", false, true);
            verifySaveBagBtn.Enabled = false;
            verifySaveBagBtn.Margin = new Padding(0, 2, 0, 2);
            verifySaveBagBtn.Click += delegate { SaveInspectedToBag(); };
            verifyBar.Controls.Add(verifyVinLabel, 0, 0);
            verifyBar.Controls.Add(vinBoxWrap, 1, 0);
            verifyBar.Controls.Add(new Panel { Dock = DockStyle.Fill }, 2, 0);
            verifyBar.Controls.Add(verifyOpenBtn, 3, 0);
            verifyBar.Controls.Add(verifyInspectBtn, 4, 0);
            verifyBar.Controls.Add(verifySaveBagBtn, 5, 0);
            verifyGrid.Controls.Add(verifyBar, 0, 1);

            Panel inputWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = new Padding(0, 4, 0, 4), Padding = new Padding(8, 5, 8, 5) };
            verifyInputBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, MaxLength = 0, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            inputWrap.Controls.Add(verifyInputBox);
            verifyGrid.Controls.Add(inputWrap, 0, 2);

            Panel resultWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty, Padding = new Padding(8, 5, 8, 5) };
            verifyResultBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            resultWrap.Controls.Add(verifyResultBox);
            verifyGrid.Controls.Add(resultWrap, 0, 3);
            verifyCard.Controls.Add(verifyGrid);
            toolsOuter.Controls.Add(verifyCard, 0, 2);
            verifyTabRoot.Controls.Add(toolsOuter);
            tabPanels[1] = verifyTabRoot;
            tabHost.Controls.Add(verifyTabRoot);

            Panel deployRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel deployLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            deployLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            deployLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel deploySubBar = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = new Padding(20, 0, 20, 0) };
            TableLayoutPanel deploySubGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, BackColor = Color.White };
            deploySubGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            deploySubGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            deploySubGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            deploySubGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            for (int s = 0; s < 2; s++) {
                int subIdx = s;
                Panel cell = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty };
                Panel ind = new Panel { Dock = DockStyle.Bottom, Height = 2, BackColor = DividerGray, Margin = Padding.Empty };
                Button subBtn = new Button {
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.White,
                    ForeColor = TextMuted,
                    Font = MakeFont(Font, FontStyle.Bold),
                    Margin = Padding.Empty,
                    TabStop = true
                };
                subBtn.FlatAppearance.BorderSize = 0;
                subBtn.FlatAppearance.MouseOverBackColor = CanvasGray;
                subBtn.FlatAppearance.MouseDownBackColor = DividerGray;
                subBtn.Click += delegate { if (!Busy) SelectDeploySubTab(subIdx); };
                cell.Controls.Add(subBtn);
                cell.Controls.Add(ind);
                deploySubButtons[subIdx] = subBtn;
                deploySubIndicators[subIdx] = ind;
                deploySubGrid.Controls.Add(cell, subIdx, 0);
            }
            deploySubBar.Controls.Add(deploySubGrid);
            deployLayout.Controls.Add(deploySubBar, 0, 0);

            Panel deployHost = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty };
            deployLayout.Controls.Add(deployHost, 0, 1);

            Panel patchRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty };
            TableLayoutPanel patchLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            patchLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            patchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            TableLayoutPanel patchContent = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 10, 20, 4), Margin = Padding.Empty, ColumnCount = 1, RowCount = 4 };
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            TableLayoutPanel dirHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            dirHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dirHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            dirHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            dirTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            versionLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight };
            dirHeader.Controls.Add(dirTitleLabel, 0, 0);
            dirHeader.Controls.Add(versionLabel, 1, 0);
            patchContent.Controls.Add(dirHeader, 0, 0);

            TableLayoutPanel pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            pathRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));

            Panel pathPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.None, Margin = new Padding(0, 2, 8, 2), Padding = new Padding(10, 6, 10, 4) };
            pathBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ReadOnly = true, TabStop = false, BackColor = Color.White, ForeColor = ForeColor, Font = MakeFont("Consolas", 9.5f, FontStyle.Regular) };
            pathPanel.Controls.Add(pathBox);

            browse = FlatButton("", false);
            browse.Margin = new Padding(0, 2, 0, 2);
            browse.Click += delegate { BrowseFolder(); };
            pathRow.Controls.Add(pathPanel, 0, 0);
            pathRow.Controls.Add(browse, 1, 0);
            patchContent.Controls.Add(pathRow, 0, 1);

            Panel moduleBox = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.None, Padding = new Padding(14, 6, 14, 6), Margin = new Padding(0, 6, 0, 0) };
            moduleGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 11 };
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            string[] modIds = { "SecureTokenAuto", "SecureTokenManual", "SfaPackage", "ProgrammingProtection", "Sec4DiagDiagnostic", "Sec4DiagPsdzAos", "SecureCoding", "EcuValidation", "FscImport", "KdsOffline", "HddNavFsc" };
            for (int i = 0; i < modIds.Length; i++) {
                moduleGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / modIds.Length));
                Label nameLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
                Label statLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted };
                moduleNameLabels[modIds[i]] = nameLbl;
                moduleStatusLabels[modIds[i]] = statLbl;
                moduleGrid.Controls.Add(nameLbl, 0, i);
                moduleGrid.Controls.Add(statLbl, 1, i);
            }
            moduleBox.Controls.Add(moduleGrid);
            patchContent.Controls.Add(moduleBox, 0, 2);

            status = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 2, 0, 0) };
            patchContent.Controls.Add(status, 0, 3);
            patchLayout.Controls.Add(patchContent, 0, 0);

            TableLayoutPanel patchFooter = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = CanvasGray, Padding = new Padding(20, 4, 20, 10), Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
            patchFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 8));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            notice = new LinkLabel { AutoSize = true, Anchor = AnchorStyles.Left, LinkColor = TextMuted, ActiveLinkColor = PrimaryBlue, LinkBehavior = LinkBehavior.HoverUnderline };
            notice.LinkClicked += delegate { ShowNotices(); };
            patchFooter.Controls.Add(notice, 0, 0);
            restore = FlatButton("", false);
            install = FlatButton("", true);
            install.Enabled = restore.Enabled = false;
            restore.Click += delegate { Start("Revert"); };
            install.Click += delegate { Start("Apply"); };
            patchFooter.Controls.Add(restore, 1, 0);
            patchFooter.Controls.Add(install, 3, 0);
            patchLayout.Controls.Add(patchFooter, 0, 1);
            patchRoot.Controls.Add(patchLayout);
            deploySubPanels[0] = patchRoot;
            deployHost.Controls.Add(patchRoot);

            Panel optRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel optOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 12), Margin = Padding.Empty, ColumnCount = 1, RowCount = 4 };
            optOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 216));
            optOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            optOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            optOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

            Panel optCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16, 10, 16, 10), Margin = Padding.Empty };
            TableLayoutPanel optGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4, Margin = Padding.Empty };
            optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16));
            optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));

            OptimizationGroupId[] optGroups = new OptimizationGroupId[] {
                OptimizationGroupId.EnetProgramming,
                OptimizationGroupId.OfflineQuickActions,
                OptimizationGroupId.DiagnosticEnhancements,
                OptimizationGroupId.OfflineHygiene
            };
            for (int i = 0; i < optGroups.Length; i++) {
                OptimizationGroupId gid = optGroups[i];
                optGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
                CheckBox cb = new CheckBox {
                    Dock = DockStyle.Fill,
                    Checked = true,
                    ForeColor = TextPrimary,
                    Font = MakeFont(Font, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                Label countLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight };
                Label stateLbl = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
                optChecks[gid] = cb;
                optCounts[gid] = countLbl;
                optStates[gid] = stateLbl;
                optGrid.Controls.Add(cb, 0, i);
                optGrid.Controls.Add(countLbl, 1, i);
                optGrid.Controls.Add(stateLbl, 2, i);
            }
            optCard.Controls.Add(optGrid);
            optOuter.Controls.Add(optCard, 0, 0);
            optOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            optStatus = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            optOuter.Controls.Add(optStatus, 0, 2);

            TableLayoutPanel optFooter = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 1 };
            optFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            optFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            optFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            optFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            optRestore = FlatButton("", false);
            optRestore.Margin = new Padding(0, 0, 8, 0);
            optRestore.Click += delegate { ExecuteOptimizeRestore(); };
            optApply = FlatButton("", true);
            optApply.Click += delegate { ExecuteOptimizeApply(); };
            optFooter.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0);
            optFooter.Controls.Add(optRestore, 1, 0);
            optFooter.Controls.Add(optApply, 2, 0);
            optOuter.Controls.Add(optFooter, 0, 3);
            optRoot.Controls.Add(optOuter);
            deploySubPanels[1] = optRoot;
            deployHost.Controls.Add(optRoot);

            deployRoot.Controls.Add(deployLayout);
            tabPanels[2] = deployRoot;
            tabHost.Controls.Add(deployRoot);

            LoadSettingsIntoToolsTab();
            RefreshOptimizeStatus();
            RefreshVehicleBags();
            SelectDeploySubTab(0);
            SelectTab(0);
            ApplyLocalization();

            Shown += delegate {
                pathBox.SelectionLength = 0;
                pathBox.SelectionStart = 0;
                if (engine != null) Start("Inspect");
                else {
                    status.ForeColor = TextMuted;
                    status.Text = InstallerText.Get("SelectFolderPrompt");
                    RenderWorkbenchSummary();
                }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (Busy) {
                    e.Cancel = true;
                    return;
                }
                CloseActiveCapsule(false);
            };
        }

        internal void SelectTab(int index)
        {
            if (index < 0 || index > 2) return;
            activeTabIndex = index;
            for (int i = 0; i < 3; i++) {
                bool active = (i == index);
                tabPanels[i].Visible = active;
                tabButtons[i].ForeColor = active ? PrimaryBlue : TextMuted;
                tabIndicators[i].BackColor = active ? PrimaryBlue : DividerGray;
            }
            if (index == 0) {
                RefreshVehicleBags();
                RenderWorkbenchSummary();
            } else if (index == 2 && activeDeploySubTabIndex == 1) {
                RefreshOptimizeStatus();
            }
        }

        internal void SelectDeploySubTab(int index)
        {
            if (index < 0 || index > 1) return;
            activeDeploySubTabIndex = index;
            for (int i = 0; i < 2; i++) {
                bool active = (i == index);
                deploySubPanels[i].Visible = active;
                deploySubButtons[i].ForeColor = active ? PrimaryBlue : TextMuted;
                deploySubIndicators[i].BackColor = active ? PrimaryBlue : DividerGray;
            }
            if (index == 1) RefreshOptimizeStatus();
        }

        internal void LaunchIstaForTest(int pollIntervalMs)
        {
            LaunchIstaAndFold(pollIntervalMs);
        }

        internal VehicleBagImportResult ImportFilesToBagForTest(string[] files, string expectedVin)
        {
            VehicleBagImportResult res = VehicleBagStore.ImportFiles(files, expectedVin);
            ApplyBagImportResult(res);
            return res;
        }

        internal void ClearBagsForTest()
        {
            VehicleBagStore.ClearAllBags();
            lastBagStatusKind = "cleared";
            RefreshVehicleBags();
        }

        internal VehicleBagImportResult TriggerSaveInspectToBagForTest()
        {
            return SaveInspectedToBag();
        }

        internal void SetToolsInputsForTest(string pasteText, string expectedVin)
        {
            verifyVinBox.Text = expectedVin ?? "";
            verifyInputBox.Text = pasteText ?? "";
            lastInspectedFilePaths = null;
        }

        internal void TriggerOptimizeApplyForTest()
        {
            ExecuteOptimizeApply();
        }

        internal void TriggerOptimizeRestoreForTest()
        {
            ExecuteOptimizeRestore();
        }

        internal void TriggerSaveSettingsForTest()
        {
            SaveToolSettings();
        }

        internal void TriggerTextInspectForTest()
        {
            RunTextInspection();
        }

        internal InspectedPackageReport LastInspectReport
        {
            get { return lastInspectReport; }
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }

        private Button HeaderButton(string text, bool isClose)
        {
            Button btn = new Button {
                Text = text,
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = NavyHeader,
                Margin = Padding.Empty,
                Font = MakeFont(Font.FontFamily, isClose ? 11.5f : 9f, FontStyle.Bold),
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = isClose ? StatusRed : NavyHover;
            btn.FlatAppearance.MouseDownBackColor = isClose ? CloseDown : PrimaryBlue;
            return btn;
        }

        private void ApplyLocalization()
        {
            Text = InstallerText.Get("Title");
            headerTitle.Text = InstallerText.Get("Title");
            toolTip.SetToolTip(langToggle, InstallerText.LanguageName(InstallerText.CurrentLanguage));
            tabButtons[0].Text = InstallerText.Get("TabWorkbench");
            tabButtons[1].Text = InstallerText.Get("TabVerify");
            tabButtons[2].Text = InstallerText.Get("TabDeploy");
            deploySubButtons[0].Text = InstallerText.Get("TabPatch");
            deploySubButtons[1].Text = InstallerText.Get("TabOptimize");

            launchIstaBtn.Text = InstallerText.Get("LaunchIstaBtn");
            bagTitleLabel.Text = InstallerText.Get("BagTitle");
            bagAddBtn.Text = InstallerText.Get("BagAddBtn");
            bagClearBtn.Text = InstallerText.Get("BagClearBtn");
            bagOpenDirBtn.Text = InstallerText.Get("BagOpenDirBtn");
            bagEmptyLabel.Text = InstallerText.Get("BagEmpty");
            wbNoticeLink.Text = InstallerText.Get("Notices");
            RenderBagList();
            RenderWorkbenchSummary();

            dirTitleLabel.Text = InstallerText.Get("DirLabel");
            browse.Text = InstallerText.Get("Browse");
            notice.Text = InstallerText.Get("Notices");
            install.Text = InstallerText.Get("Install");
            restore.Text = InstallerText.Get("Restore");
            pathBox.Text = selectedRoot ?? InstallerText.Get("NoDirSelected");
            pathBox.SelectionLength = 0;
            pathBox.SelectionStart = 0;
            foreach (KeyValuePair<string, Label> pair in moduleNameLabels) {
                pair.Value.Text = InstallerText.Get("Mod_" + pair.Key, pair.Key);
            }
            if (LastResult == null && engine == null) {
                status.ForeColor = TextMuted;
                status.Text = InstallerText.Get("SelectFolderPrompt");
            }

            RenderResult(LastResult);

            optChecks[OptimizationGroupId.EnetProgramming].Text = InstallerText.Get("OptEnetTitle");
            optChecks[OptimizationGroupId.OfflineQuickActions].Text = InstallerText.Get("OptQuickTitle");
            optChecks[OptimizationGroupId.DiagnosticEnhancements].Text = InstallerText.Get("OptDiagTitle");
            optChecks[OptimizationGroupId.OfflineHygiene].Text = InstallerText.Get("OptHygieneTitle");
            optApply.Text = InstallerText.Get("OptApply");
            optRestore.Text = InstallerText.Get("OptRestore");
            RefreshOptimizeStatus();
            RenderOptimizeFeedback();

            chkWatchEnabled.Text = InstallerText.Get("ToolWatchEnable");
            watchBrowseBtn.Text = InstallerText.Get("Browse");
            watchOpenBtn.Text = InstallerText.Get("ToolOpenDir");
            chkAutoExport.Text = InstallerText.Get("ToolAutoExport");
            timeoutLabel.Text = InstallerText.Get("ToolTimeout");
            settingsSaveBtn.Text = InstallerText.Get("ToolSaveSettings");
            RenderSettingsFeedback();

            verifyTitleLabel.Text = InstallerText.Get("ToolVerifyTitle");
            verifyOpenBtn.Text = InstallerText.Get("ToolOpenFile");
            verifyInspectBtn.Text = InstallerText.Get("ToolInspectPaste");
            verifySaveBagBtn.Text = InstallerText.Get("VerifySaveBagBtn");
            RenderInspectResult();

            if (activeCapsule != null && !activeCapsule.IsDisposed) {
                activeCapsule.ApplyLocalization();
            }
        }

        private void LaunchIstaAndFold(int pollIntervalMs)
        {
            if (Busy) return;
            if (activeCapsule != null && !activeCapsule.IsDisposed) {
                activeCapsule.Activate();
                return;
            }
            string errorKey;
            IIstaProcessWatcher watcher = launcher.LaunchOrAttach(selectedRoot, out errorKey);
            if (watcher == null) {
                lastBagStatusKind = "key";
                lastBagErrorKey = errorKey ?? "ErrIstaLaunchFailed";
                RenderBagStatus();
                return;
            }

            CapsuleWindow capsule = new CapsuleWindow(watcher, pollIntervalMs);
            activeCapsule = capsule;
            capsule.ExpandRequested += delegate {
                if (activeCapsule == capsule && !capsule.IsDisposed) {
                    capsule.Close();
                }
            };
            capsule.IstaExited += delegate {
                closingFromCapsule = true;
            };
            capsule.FormClosed += delegate {
                bool exitAll = closingFromCapsule || capsule.ExitedWithIsta;
                closingFromCapsule = false;
                if (activeCapsule == capsule) activeCapsule = null;
                capsule.Dispose();
                if (IsDisposed) return;
                if (exitAll) {
                    Close();
                } else {
                    Show();
                    Activate();
                    RefreshVehicleBags();
                    RenderWorkbenchSummary();
                }
            };

            Hide();
            capsule.Show();
        }

        private void CloseActiveCapsule(bool exitParent)
        {
            CapsuleWindow c = activeCapsule;
            if (c == null) return;
            activeCapsule = null;
            closingFromCapsule = exitParent;
            if (!c.IsDisposed) {
                try { c.Close(); }
                catch (Exception) { }
                c.Dispose();
            }
        }

        private void RenderWorkbenchSummary()
        {
            wbIstaPathLabel.Text = selectedRoot ?? InstallerText.Get("NoDirSelected");
            if (LastResult != null && !String.IsNullOrEmpty(LastResult.messageKey)) {
                string msg = InstallerText.Get(LastResult.messageKey, LastResult.message);
                if (!String.IsNullOrWhiteSpace(LastResult.istaVersion)) {
                    msg += " · " + LastResult.istaVersion;
                }
                wbIstaStatusLabel.Text = msg;
                wbIstaStatusLabel.ForeColor = LastResult.ok ? StatusGreen : StatusRed;
            } else if (engine != null) {
                wbIstaStatusLabel.Text = InstallerText.Get("StatusReady");
                wbIstaStatusLabel.ForeColor = TextPrimary;
            } else {
                wbIstaStatusLabel.Text = InstallerText.Get("SelectFolderPrompt");
                wbIstaStatusLabel.ForeColor = TextMuted;
            }

            InstallerSettings s = InstallerSettings.Load();
            if (s.WatchEnabled && !String.IsNullOrWhiteSpace(s.WatchDirectory)) {
                wbWatchSummaryLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("WbWatchOn"), s.WatchDirectory);
            } else {
                wbWatchSummaryLabel.Text = InstallerText.Get("WbWatchOff");
            }
        }

        private void RefreshVehicleBags()
        {
            currentBags.Clear();
            IList<VehicleBagSummary> loaded = VehicleBagStore.ListBags();
            for (int i = 0; i < loaded.Count; i++) {
                currentBags.Add(loaded[i]);
            }
            RenderBagList();
        }

        private void RenderBagList()
        {
            bagCountLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagCountBadge"), currentBags.Count);
            bagListBox.Items.Clear();
            for (int i = 0; i < currentBags.Count; i++) {
                VehicleBagSummary bag = currentBags[i];
                string countText = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagFileCount"), bag.Items.Count);
                string certTag = bag.HasExpiredCert
                    ? " · " + InstallerText.Get("PkgCert_Expired")
                    : (bag.HasExpiringSoonCert ? " · " + InstallerText.Get("PkgCert_ExpiringSoon") : "");
                string updated = bag.UpdatedUtc != DateTime.MinValue
                    ? bag.UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                    : "";
                bagListBox.Items.Add(bag.Vin + "   " + countText + certTag + (String.IsNullOrEmpty(updated) ? "" : "   " + updated));
            }
            bool empty = currentBags.Count == 0;
            bagEmptyLabel.Visible = empty;
            bagListBox.Visible = !empty;
            bagClearBtn.Enabled = !Busy && !empty;
            RenderBagStatus();
        }

        private void RenderBagStatus()
        {
            if (lastBagStatusKind == "imported") {
                bagStatusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagImported"), lastBagVin, lastBagItemCount);
                bagStatusLabel.ForeColor = StatusGreen;
            } else if (lastBagStatusKind == "cleared") {
                bagStatusLabel.Text = InstallerText.Get("BagCleared");
                bagStatusLabel.ForeColor = StatusGreen;
            } else if (lastBagStatusKind == "notice" && lastBagErrorNotice != null) {
                bagStatusLabel.Text = FormatInspectedNotice(lastBagErrorNotice);
                bagStatusLabel.ForeColor = StatusRed;
            } else if (lastBagStatusKind == "key" && !String.IsNullOrEmpty(lastBagErrorKey)) {
                bagStatusLabel.Text = InstallerText.Get(lastBagErrorKey);
                bagStatusLabel.ForeColor = StatusRed;
            } else {
                bagStatusLabel.Text = String.Empty;
                bagStatusLabel.ForeColor = StatusGreen;
            }
        }

        private void AddBagFilesDialog()
        {
            if (Busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog()) {
                dlg.Filter = InstallerText.Get("VerifyFileFilter");
                dlg.Multiselect = true;
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.FileNames == null || dlg.FileNames.Length == 0) return;
                string expectedVin = bagVinBox.Text == null ? "" : bagVinBox.Text.Trim();
                VehicleBagImportResult res = VehicleBagStore.ImportFiles(dlg.FileNames, expectedVin);
                ApplyBagImportResult(res);
            }
        }

        private void ApplyBagImportResult(VehicleBagImportResult res)
        {
            if (res == null) return;
            if (res.Ok) {
                lastBagStatusKind = "imported";
                lastBagVin = res.Vin ?? String.Empty;
                lastBagItemCount = res.Summary != null ? res.Summary.Items.Count : res.AddedCount;
                if (!String.IsNullOrEmpty(res.Vin)) bagVinBox.Text = res.Vin;
            } else {
                lastBagStatusKind = "notice";
                lastBagErrorNotice = new InspectedNotice(res.ErrorCode, res.ErrorCode, res.ErrorArgs);
            }
            RefreshVehicleBags();
        }

        private void ClearSelectedOrAllBags()
        {
            if (Busy) return;
            int idx = bagListBox.SelectedIndex;
            if (idx >= 0 && idx < currentBags.Count) {
                VehicleBagStore.ClearBag(currentBags[idx].Vin);
            } else {
                VehicleBagStore.ClearAllBags();
            }
            lastBagStatusKind = "cleared";
            RefreshVehicleBags();
        }

        private void OpenBagsFolder()
        {
            if (Busy) return;
            try {
                WorkbenchStorage.TryEnsureSharedProtectedRoot();
                string dir = WorkbenchStorage.VehicleBagsRoot;
                if (Directory.Exists(dir)) {
                    using (Process.Start("explorer.exe", "\"" + dir + "\"")) { }
                }
            }
            catch (Exception) { }
        }

        private VehicleBagImportResult SaveInspectedToBag()
        {
            if (Busy || lastInspectReport == null || !lastInspectReport.IsValid) return null;
            string expectedVin = verifyVinBox.Text == null ? "" : verifyVinBox.Text.Trim();
            if (String.IsNullOrEmpty(expectedVin) && !String.IsNullOrEmpty(lastInspectReport.Vin) && VehicleBagStore.IsValidVin17(lastInspectReport.Vin)) {
                expectedVin = lastInspectReport.Vin;
            }
            VehicleBagImportResult res;
            if (lastInspectedFilePaths != null && lastInspectedFilePaths.Length > 0) {
                res = VehicleBagStore.ImportFiles(lastInspectedFilePaths, expectedVin);
            } else {
                string rawText = verifyInputBox.Text ?? "";
                string ext = rawText.TrimStart().StartsWith("<", StringComparison.Ordinal) ? ".xml" : ".json";
                string tempFile = Path.Combine(Path.GetTempPath(), "verified-" + Guid.NewGuid().ToString("N") + ext);
                try {
                    File.WriteAllText(tempFile, rawText, new UTF8Encoding(false));
                    res = VehicleBagStore.ImportFiles(new[] { tempFile }, expectedVin);
                }
                finally {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); }
                    catch (Exception) { }
                }
            }
            ApplyBagImportResult(res);
            if (res.Ok) {
                verifyBadgeLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagImported"), res.Vin, res.Summary != null ? res.Summary.Items.Count : res.AddedCount);
                verifyBadgeLabel.ForeColor = StatusGreen;
            } else {
                InspectedNotice noticeItem = new InspectedNotice(res.ErrorCode, res.ErrorCode, res.ErrorArgs);
                verifyBadgeLabel.Text = FormatInspectedNotice(noticeItem);
                verifyBadgeLabel.ForeColor = StatusRed;
            }
            return res;
        }

        private void BrowseFolder()
        {
            if (Busy) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog()) {
                dialog.Description = InstallerText.Get("BrowseTitle");
                if (!String.IsNullOrEmpty(selectedRoot) && Directory.Exists(selectedRoot))
                    dialog.SelectedPath = selectedRoot;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try {
                    InstallerEngine next = new InstallerEngine(dialog.SelectedPath);
                    if (engine != null) engine.Dispose();
                    engine = next;
                    selectedRoot = next.Root;
                    pathBox.Text = selectedRoot;
                    pathBox.SelectionLength = 0;
                    pathBox.SelectionStart = 0;
                    InstallerSettings.SaveFields(null, selectedRoot);
                    Start("Inspect");
                }
                catch (Exception ex) {
                    status.ForeColor = StatusRed;
                    string errKey = ex.Data != null ? (ex.Data["ErrorKey"] as string) : null;
                    status.Text = !String.IsNullOrEmpty(errKey)
                        ? InstallerText.Get(errKey, ex.Message)
                        : (ex is InvalidDataException ? InstallerText.Get("ErrNotIstaDir") : ex.Message);
                }
            }
        }

        private void LoadSettingsIntoToolsTab()
        {
            InstallerSettings s = InstallerSettings.Load();
            chkWatchEnabled.Checked = s.WatchEnabled;
            watchDirBox.Text = s.WatchDirectory ?? "";
            chkAutoExport.Checked = s.AutoExportToWatch;
            int timeout = s.TimeoutSeconds;
            if (timeout < 60) timeout = 60;
            if (timeout > 3600) timeout = 3600;
            timeoutInput.Value = timeout;
        }

        private void BrowseWatchFolder()
        {
            if (Busy) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog()) {
                dialog.Description = InstallerText.Get("ToolWatchBrowseTitle");
                string cur = watchDirBox.Text == null ? "" : watchDirBox.Text.Trim();
                if (!String.IsNullOrEmpty(cur) && Directory.Exists(cur)) dialog.SelectedPath = cur;
                if (dialog.ShowDialog(this) == DialogResult.OK) {
                    watchDirBox.Text = dialog.SelectedPath;
                }
            }
        }

        private void OpenWatchFolder()
        {
            if (Busy) return;
            string errKey = null;
            string rawDir = watchDirBox.Text == null ? "" : watchDirBox.Text.Trim();
            if (String.IsNullOrEmpty(rawDir) || !InstallerSettings.ValidateWatchDirectory(rawDir, true, out errKey)) {
                lastSettingsStatusKey = String.IsNullOrEmpty(rawDir) ? "ErrWatchDirRequired" : errKey;
                lastSettingsError = true;
                RenderSettingsFeedback();
                return;
            }
            string dir = InstallerSettings.NormalizeWatchDirectory(rawDir);
            watchDirBox.Text = dir;
            if (!Directory.Exists(dir)) {
                lastSettingsStatusKey = "ErrWatchDirMissing";
                lastSettingsError = true;
                RenderSettingsFeedback();
                return;
            }
            try {
                using (Process.Start("explorer.exe", "\"" + dir + "\"")) { }
            }
            catch (Exception) { }
        }

        private void SaveToolSettings()
        {
            string errKey;
            string rawDir = watchDirBox.Text == null ? "" : watchDirBox.Text.Trim();
            if (!InstallerSettings.ValidateWatchDirectory(rawDir, chkWatchEnabled.Checked, out errKey)) {
                lastSettingsStatusKey = errKey;
                lastSettingsError = true;
                RenderSettingsFeedback();
                return;
            }
            string dir = InstallerSettings.NormalizeWatchDirectory(rawDir);
            watchDirBox.Text = dir;
            InstallerSettings next = new InstallerSettings {
                Language = InstallerText.CurrentLanguage,
                LastIstaPath = selectedRoot ?? InstallerSettings.Load().LastIstaPath,
                WatchEnabled = chkWatchEnabled.Checked,
                WatchDirectory = dir,
                AutoExportToWatch = chkAutoExport.Checked,
                TimeoutSeconds = (int)timeoutInput.Value
            };
            bool ok = InstallerSettings.SaveAll(next);
            lastSettingsStatusKey = ok ? "ToolSettingsSaved" : "ToolSettingsSaveFail";
            lastSettingsError = !ok;
            RenderSettingsFeedback();
            RenderWorkbenchSummary();
        }

        private void RenderSettingsFeedback()
        {
            if (String.IsNullOrEmpty(lastSettingsStatusKey)) {
                settingsStatusLabel.Text = "";
                toolTip.SetToolTip(settingsStatusLabel, "");
                return;
            }
            string text = InstallerText.Get(lastSettingsStatusKey);
            settingsStatusLabel.Text = text;
            settingsStatusLabel.ForeColor = lastSettingsError ? StatusRed : StatusGreen;
            toolTip.SetToolTip(settingsStatusLabel, text);
        }

        private void RefreshOptimizeStatus()
        {
            OptimizationGroupStatus[] statuses = optimizer.GetGroupStatuses();
            for (int i = 0; i < statuses.Length; i++) {
                OptimizationGroupStatus s = statuses[i];
                Label cnt;
                if (optCounts.TryGetValue(s.GroupId, out cnt)) {
                    cnt.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("OptKeyCount"), s.TotalCount);
                }
                Label lbl;
                if (optStates.TryGetValue(s.GroupId, out lbl)) {
                    if (s.State == OptimizationGroupState.Enabled) {
                        lbl.Text = InstallerText.Get("OptStateOn");
                        lbl.ForeColor = StatusGreen;
                    } else if (s.State == OptimizationGroupState.Partial) {
                        lbl.Text = InstallerText.Get("OptStatePartial");
                        lbl.ForeColor = StatusAmber;
                    } else {
                        lbl.Text = InstallerText.Get("OptStateOff");
                        lbl.ForeColor = TextMuted;
                    }
                }
            }
            BackupInspection backupInfo = optimizer.InspectBackup();
            optRestore.Enabled = !Busy && backupInfo.Health != BackupHealth.None;
            if (backupInfo.Health == BackupHealth.Corrupt &&
                lastOptStatusKey != "ErrIstaRunning" &&
                lastOptStatusKey != "ErrOptAccessDenied" &&
                lastOptStatusKey != "ErrOptFailed") {
                lastOptStatusKey = "ErrOptBackupCorrupt";
                lastOptError = true;
            } else if (backupInfo.Health != BackupHealth.Corrupt && lastOptStatusKey == "ErrOptBackupCorrupt") {
                lastOptStatusKey = "OptReadyStatus";
                lastOptError = false;
            }
            RenderOptimizeFeedback();
        }

        private void ExecuteOptimizeApply()
        {
            if (Busy) return;
            List<OptimizationGroupId> selected = new List<OptimizationGroupId>();
            foreach (KeyValuePair<OptimizationGroupId, CheckBox> kv in optChecks) {
                if (kv.Value.Checked) selected.Add(kv.Key);
            }
            if (selected.Count == 0) {
                lastOptStatusKey = "OptNoneSelected";
                lastOptError = true;
                RefreshOptimizeStatus();
                RenderOptimizeFeedback();
                return;
            }
            try {
                int applied = optimizer.ApplyGroups(selected);
                lastOptStatusKey = "OptApplied";
                lastOptCount = applied;
                lastOptError = false;
            }
            catch (Exception ex) {
                CaptureOptimizeError(ex);
            }
            RefreshOptimizeStatus();
            RenderOptimizeFeedback();
        }

        private void ExecuteOptimizeRestore()
        {
            if (Busy) return;
            bool resetIfCorrupt = false;
            BackupInspection backupInfo = optimizer.InspectBackup();
            if (backupInfo.Health == BackupHealth.Corrupt) {
                if (!AutoConfirmCorruptBackupResetForTest) {
                    DialogResult dr = MessageBox.Show(
                        this,
                        InstallerText.Get("OptCorruptResetConfirm"),
                        InstallerText.Get("Title"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);
                    if (dr != DialogResult.Yes) return;
                }
                resetIfCorrupt = true;
            }
            try {
                int restored = optimizer.RestoreAll(resetIfCorrupt);
                lastOptStatusKey = "OptRestored";
                lastOptCount = restored;
                lastOptError = false;
            }
            catch (Exception ex) {
                CaptureOptimizeError(ex);
            }
            RefreshOptimizeStatus();
            RenderOptimizeFeedback();
        }

        private void CaptureOptimizeError(Exception ex)
        {
            lastOptError = true;
            if (ex is InvalidOperationException && ex.Message == "ErrIstaRunning") {
                lastOptStatusKey = "ErrIstaRunning";
            } else if (ex is OptimizationBackupCorruptException) {
                lastOptStatusKey = "ErrOptBackupCorrupt";
            } else if (ex is UnauthorizedAccessException || ex is Win32Exception || ex is System.Security.SecurityException) {
                lastOptStatusKey = "ErrOptAccessDenied";
            } else {
                lastOptStatusKey = "ErrOptFailed";
            }
        }

        private void RenderOptimizeFeedback()
        {
            if (lastOptStatusKey == "OptApplied" || lastOptStatusKey == "OptRestored") {
                optStatus.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get(lastOptStatusKey), lastOptCount);
                optStatus.ForeColor = StatusGreen;
                return;
            }
            optStatus.Text = InstallerText.Get(lastOptStatusKey);
            optStatus.ForeColor = lastOptError ? StatusRed : TextMuted;
        }

        private void OpenPackageFileDialog()
        {
            if (Busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog()) {
                dlg.Filter = InstallerText.Get("VerifyFileFilter");
                dlg.Multiselect = false;
                if (dlg.ShowDialog(this) == DialogResult.OK) {
                    InspectPackageFile(dlg.FileName);
                }
            }
        }

        private void InspectPackageFile(string filePath)
        {
            string expectedVin = verifyVinBox.Text == null ? "" : verifyVinBox.Text.Trim();
            lastInspectedFilePaths = new[] { filePath };
            try {
                lastInspectReport = PackageInspector.InspectFile(filePath, expectedVin);
            }
            catch (Exception) {
                lastInspectedFilePaths = null;
                InspectedPackageReport err = new InspectedPackageReport();
                err.ErrorItems.Add(new InspectedNotice("ErrPkgReadFail", InstallerText.Get("ErrPkgReadFail")));
                err.Errors.Add(InstallerText.Get("ErrPkgReadFail"));
                lastInspectReport = err;
            }
            RenderInspectResult();
        }

        private void RunTextInspection()
        {
            string expectedVin = verifyVinBox.Text == null ? "" : verifyVinBox.Text.Trim();
            lastInspectedFilePaths = null;
            try {
                lastInspectReport = PackageInspector.InspectText(verifyInputBox.Text, expectedVin);
            }
            catch (Exception) {
                InspectedPackageReport err = new InspectedPackageReport();
                err.ErrorItems.Add(new InspectedNotice("ErrPkgReadFail", InstallerText.Get("ErrPkgReadFail")));
                err.Errors.Add(InstallerText.Get("ErrPkgReadFail"));
                lastInspectReport = err;
            }
            RenderInspectResult();
        }

        private void RenderInspectResult()
        {
            verifySaveBagBtn.Enabled = !Busy && lastInspectReport != null && lastInspectReport.IsValid;
            if (lastInspectReport == null) {
                verifyBadgeLabel.Text = "";
                verifyBadgeLabel.ForeColor = TextMuted;
                verifyResultBox.Text = InstallerText.Get("VerifyEmpty");
                return;
            }
            verifyBadgeLabel.Text = InstallerText.Get(lastInspectReport.IsValid ? "VerifyPass" : "VerifyFail");
            verifyBadgeLabel.ForeColor = lastInspectReport.IsValid ? StatusGreen : StatusRed;

            StringBuilder sb = new StringBuilder();
            sb.Append(InstallerText.Get("PkgLabelKind")).Append(": ")
              .Append(InstallerText.Get("PkgKind_" + lastInspectReport.Kind.ToString(), lastInspectReport.Kind.ToString()));
            sb.Append(" | ").Append(InstallerText.Get("PkgLabelValid")).Append(": ")
              .Append(InstallerText.Get(lastInspectReport.IsValid ? "PkgValidYes" : "PkgValidNo"));

            if (!String.IsNullOrEmpty(lastInspectReport.Vin)) {
                sb.AppendLine();
                sb.Append(InstallerText.Get("PkgLabelVin")).Append(": ").Append(lastInspectReport.Vin);
                if (lastInspectReport.VinMatched.HasValue) {
                    sb.Append(" (").Append(InstallerText.Get(lastInspectReport.VinMatched.Value ? "PkgVinMatch" : "PkgVinMismatch")).Append(")");
                }
            }
            if (lastInspectReport.ItemCount > 0) {
                sb.AppendLine();
                sb.Append(InstallerText.Get("PkgLabelItems")).Append(": ").Append(lastInspectReport.ItemCount.ToString(CultureInfo.InvariantCulture));
            }
            if (!String.IsNullOrEmpty(lastInspectReport.OverallStatus)) {
                sb.Append(lastInspectReport.ItemCount > 0 ? " | " : Environment.NewLine);
                sb.Append(InstallerText.Get("PkgLabelStatus")).Append(": ").Append(FormatPackageOverallStatus(lastInspectReport.OverallStatus));
            }
            if (lastInspectReport.TargetIds.Count > 0) {
                sb.AppendLine();
                sb.Append(InstallerText.Get("PkgLabelTargets")).Append(": ");
                int limit = Math.Min(12, lastInspectReport.TargetIds.Count);
                for (int i = 0; i < limit; i++) {
                    if (i > 0) sb.Append(", ");
                    sb.Append(lastInspectReport.TargetIds[i]);
                }
                if (lastInspectReport.TargetIds.Count > limit) {
                    sb.Append(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("PkgMoreCount"), lastInspectReport.TargetIds.Count - limit));
                }
            }
            if (lastInspectReport.Certificates.Count > 0) {
                sb.AppendLine();
                sb.Append(InstallerText.Get("PkgLabelCert")).Append(": ")
                  .Append(InstallerText.Get("PkgCert_" + lastInspectReport.CertValidity.ToString(), lastInspectReport.CertValidity.ToString()));
                for (int i = 0; i < lastInspectReport.Certificates.Count; i++) {
                    InspectedCertInfo c = lastInspectReport.Certificates[i];
                    sb.AppendLine();
                    sb.Append("  [").Append(FormatCertRole(c.Role)).Append("] ")
                      .Append(InstallerText.Get("PkgCert_" + c.Validity.ToString(), c.Validity.ToString()))
                      .Append(" ").Append(c.NotAfterUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }
            }
            for (int i = 0; i < lastInspectReport.ErrorItems.Count; i++) {
                sb.AppendLine();
                sb.Append(InstallerText.Get("PkgLabelErrors")).Append(": ").Append(FormatInspectedNotice(lastInspectReport.ErrorItems[i]));
            }
            for (int i = 0; i < lastInspectReport.WarningItems.Count; i++) {
                sb.AppendLine();
                sb.Append(InstallerText.Get("PkgLabelWarnings")).Append(": ").Append(FormatInspectedNotice(lastInspectReport.WarningItems[i]));
            }
            verifyResultBox.Text = sb.ToString();
        }

        private static string FormatCertRole(string role)
        {
            if (String.IsNullOrEmpty(role)) return "";
            if (role == "leaf" || role == "pem" || role == "x509" || role == "fsc") {
                return InstallerText.Get("PkgCertRole_" + role, role);
            }
            if (role.StartsWith("chain:", StringComparison.Ordinal)) {
                return String.Format(CultureInfo.InvariantCulture, InstallerText.Get("PkgCertRole_chain"), role.Substring(6));
            }
            if (role.StartsWith("ecu:", StringComparison.Ordinal)) {
                return String.Format(CultureInfo.InvariantCulture, InstallerText.Get("PkgCertRole_ecu"), role.Substring(4));
            }
            return role;
        }

        private static string FormatPackageOverallStatus(string rawStatus)
        {
            if (String.IsNullOrWhiteSpace(rawStatus)) return string.Empty;
            string clean = rawStatus.Trim();
            if (clean == "0" || clean == "0200" || String.Equals(clean, "OK", StringComparison.OrdinalIgnoreCase)) {
                return InstallerText.Get("PkgStatusOk");
            }
            return String.Format(CultureInfo.InvariantCulture, InstallerText.Get("PkgStatusCode"), clean);
        }

        private static string FormatInspectedNotice(InspectedNotice item)
        {
            if (item == null) return "";
            string tpl = InstallerText.Get(item.Code, "");
            if (String.IsNullOrEmpty(tpl) || tpl == item.Code) {
                return InstallerText.Get("ErrPkgReadFail");
            }
            string[] rawArgs = (item.Args != null && item.Args.Length > 0)
                ? item.Args
                : (item.Code == "ErrPkgZipTotalTooLarge" ? new[] { "16" } : null);
            if (rawArgs != null && rawArgs.Length > 0 && tpl.IndexOf("{0}", StringComparison.Ordinal) >= 0) {
                try {
                    object[] objArgs = new object[rawArgs.Length];
                    for (int i = 0; i < rawArgs.Length; i++) objArgs[i] = rawArgs[i] ?? "";
                    if (item.Code == "ErrPkgCertInvalid" || item.Code == "ErrPkgCertNotYetValid" ||
                        item.Code == "ErrPkgCertExpired" || item.Code == "WarnPkgCertSoon" ||
                        item.Code == "WarnPkgCertUnparsed") {
                        objArgs[0] = FormatCertRole(rawArgs[0]);
                    }
                    return String.Format(CultureInfo.InvariantCulture, tpl, objArgs);
                }
                catch (FormatException) {
                    return tpl;
                }
            }
            return tpl;
        }

        private Button FlatButton(string text, bool primary, bool onWhiteCard = false)
        {
            Button button = new Button {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                FlatStyle = FlatStyle.Flat,
                Font = MakeFont(Font, FontStyle.Bold)
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = primary ? PrimaryHover : SecondaryHover;
            button.FlatAppearance.MouseDownBackColor = primary ? PrimaryDown : SecondaryDown;
            Action syncState = delegate {
                button.BackColor = !button.Enabled ? DisabledBg : (primary ? PrimaryBlue : (onWhiteCard ? CanvasGray : Color.White));
                button.ForeColor = !button.Enabled ? DisabledFg : (primary ? Color.White : TextPrimary);
            };
            button.EnabledChanged += delegate { syncState(); };
            syncState();
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                CloseActiveCapsule(false);
                if (engine != null) engine.Dispose();
                toolTip.Dispose();
                for (int i = 0; i < ownedFonts.Count; i++) {
                    if (ownedFonts[i] != null) ownedFonts[i].Dispose();
                }
                ownedFonts.Clear();
            }
            base.Dispose(disposing);
        }

        private void SetInteractiveButtonsEnabled(bool enabled)
        {
            langToggle.Enabled = enabled;
            headerClose.Enabled = enabled;
            browse.Enabled = enabled;
            for (int i = 0; i < 3; i++) tabButtons[i].Enabled = enabled;
            for (int i = 0; i < 2; i++) deploySubButtons[i].Enabled = enabled;
            launchIstaBtn.Enabled = enabled;
            bagAddBtn.Enabled = enabled;
            bagClearBtn.Enabled = enabled && currentBags.Count > 0;
            bagOpenDirBtn.Enabled = enabled;
            optApply.Enabled = enabled;
            optRestore.Enabled = enabled && optimizer.InspectBackup().Health != BackupHealth.None;
            watchBrowseBtn.Enabled = enabled;
            watchOpenBtn.Enabled = enabled;
            settingsSaveBtn.Enabled = enabled;
            verifyOpenBtn.Enabled = enabled;
            verifyInspectBtn.Enabled = enabled;
            verifySaveBagBtn.Enabled = enabled && lastInspectReport != null && lastInspectReport.IsValid;
            if (!enabled) {
                install.Enabled = false;
                restore.Enabled = false;
            }
        }

        internal void Start(string action)
        {
            if (Busy || engine == null) return;
            Busy = true;
            SetInteractiveButtonsEnabled(false);
            status.ForeColor = TextMuted;
            status.Text = action == "Apply" ? InstallerText.Get("Applying") :
                action == "Revert" ? InstallerText.Get("Reverting") : InstallerText.Get("Checking");

            InstallerEngine activeEngine = engine;
            BackgroundWorker worker = new BackgroundWorker();
            worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = activeEngine.Execute(action); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                Busy = false;
                SetInteractiveButtonsEnabled(true);
                if (e.Error == null) {
                    LastResult = (OperationResult)e.Result;
                } else {
                    LastResult = OperationResult.Failure(InstallerText.Get("ErrGeneric"), "ErrGeneric");
                    LastResult.error = e.Error.Message;
                }
                RenderResult(LastResult);
                if (LastResult != null) {
                    install.Enabled = LastResult.canInstall;
                    restore.Enabled = LastResult.canRestore;
                }
                worker.Dispose();
            };
            worker.RunWorkerAsync();
        }

        private void RenderResult(OperationResult res)
        {
            if (res == null) {
                versionLabel.Text = "";
                foreach (Label lbl in moduleStatusLabels.Values) {
                    lbl.Text = "—";
                    lbl.ForeColor = TextMuted;
                }
                RenderWorkbenchSummary();
                return;
            }
            versionLabel.Text = String.IsNullOrWhiteSpace(res.istaVersion) ? "" : res.istaVersion;
            if (!String.IsNullOrEmpty(res.messageKey))
                status.Text = InstallerText.Get(res.messageKey, res.message);
            else
                status.Text = res.message ?? "";
            status.ForeColor = res.ok ? StatusGreen : StatusRed;

            Dictionary<string, ModuleReport> map = new Dictionary<string, ModuleReport>();
            if (res.modules != null) {
                foreach (ModuleReport mr in res.modules) if (mr != null && mr.id != null) map[mr.id] = mr;
            }
            foreach (KeyValuePair<string, Label> pair in moduleStatusLabels) {
                ModuleReport mr;
                if (!map.TryGetValue(pair.Key, out mr)) {
                    pair.Value.Text = "—";
                    pair.Value.ForeColor = TextMuted;
                } else if (mr.status == "Applied") {
                    pair.Value.Text = InstallerText.Get("ModApplied");
                    pair.Value.ForeColor = StatusGreen;
                } else if (mr.status == "Unsupported") {
                    pair.Value.Text = InstallerText.Get("ModUnsupported");
                    pair.Value.ForeColor = StatusRed;
                } else {
                    pair.Value.Text = InstallerText.Get("ModNotPresent");
                    pair.Value.ForeColor = TextMuted;
                }
            }
            RenderWorkbenchSummary();
        }

        private void ShowNotices()
        {
            using (Font titleFont = new Font(Font.FontFamily, 10.5f, FontStyle.Bold))
            using (Font closeFont = new Font(Font.FontFamily, 11.5f, FontStyle.Bold))
            using (Font boxFont = new Font("Consolas", 9.5f))
            using (Form noticeForm = new Form {
                FormBorderStyle = FormBorderStyle.None,
                Text = InstallerText.Get("Notices"),
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(640, 440),
                BackColor = CanvasGray,
                ForeColor = TextPrimary,
                Font = Font,
                KeyPreview = true
            }) {
                noticeForm.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) noticeForm.Close(); };
                TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                TableLayoutPanel bar = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = NavyHeader, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
                Label barTitle = new Label {
                    Dock = DockStyle.Fill, Text = InstallerText.Get("Notices"),
                    Font = titleFont,
                    ForeColor = Color.White, Padding = new Padding(16, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft
                };
                MouseEventHandler dragNotice = delegate(object s, MouseEventArgs e) {
                    if (e.Button != MouseButtons.Left) return;
                    ReleaseCapture();
                    SendMessage(noticeForm.Handle, 0xA1, 0x2, 0);
                };
                barTitle.MouseDown += dragNotice;
                bar.MouseDown += dragNotice;
                bar.Controls.Add(barTitle, 0, 0);

                Button barClose = new Button {
                    Text = "×",
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    ForeColor = Color.White,
                    BackColor = NavyHeader,
                    Margin = Padding.Empty,
                    Font = closeFont,
                    TabStop = false
                };
                barClose.FlatAppearance.BorderSize = 0;
                barClose.FlatAppearance.MouseOverBackColor = StatusRed;
                barClose.FlatAppearance.MouseDownBackColor = CloseDown;
                barClose.Click += delegate { noticeForm.Close(); };
                bar.Controls.Add(barClose, 1, 0);
                grid.Controls.Add(bar, 0, 0);

                Panel textWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16), Margin = new Padding(16) };
                EmbeddedFile file = Array.Find(PayloadCatalog.Files, f => f.Name == "THIRD-PARTY-NOTICES.txt");
                TextBox box = new TextBox {
                    Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, TabStop = false,
                    BackColor = Color.White, ForeColor = TextPrimary,
                    ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
                    Font = boxFont, Text = Encoding.UTF8.GetString(PackageWorkspace.Resource(file))
                };
                textWrap.Controls.Add(box);
                grid.Controls.Add(textWrap, 0, 1);
                noticeForm.Controls.Add(grid);
                noticeForm.ShowDialog(this);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try {
                using (InstallerWindow window = new InstallerWindow(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)))
                    Application.Run(window);
            }
            catch (Exception error) {
                string message;
                if (error is InvalidDataException) message = error.Message;
                else if (error is IOException) message = InstallerText.Get("ErrNotIstaDir");
                else if (error is UnauthorizedAccessException || error is Win32Exception) message = InstallerText.Get("ErrAccessDenied");
                else message = InstallerText.Get("ErrGeneric");
                MessageBox.Show(message, InstallerText.Get("Title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
