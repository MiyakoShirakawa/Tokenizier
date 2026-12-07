using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Bridge.IstaManualAuth;

[assembly: AssemblyTitle("ISTA离线工作台")]
[assembly: AssemblyProduct("ISTA离线工作台")]
[assembly: AssemblyVersion("2.2.1.0")]
[assembly: AssemblyFileVersion("2.2.1.0")]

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
                case "TabPatch": zh = "补丁"; en = "Patch"; ja = "パッチ"; break;
                case "TabOptimize": zh = "优化"; en = "Optimize"; ja = "最適化"; break;
                case "TabTools": zh = "扩展"; en = "Tools"; ja = "拡張"; break;
                case "TabExtVci": zh = "连接"; en = "VCI"; ja = "接続"; break;
                case "TabExtSdp": zh = "数据包"; en = "SDP"; ja = "データ"; break;
                case "TabExtVo": zh = "改配"; en = "FA / VO"; ja = "構成変更"; break;
                case "TabExtRescue": zh = "急救"; en = "Rescue"; ja = "GW復旧"; break;

                case "LaunchIstaBtn": zh = "启动 ISTA"; en = "Launch ISTA"; ja = "ISTA を起動"; break;
                case "BagTitle": zh = "车辆资料袋"; en = "Vehicle Bags"; ja = "車両バッグ"; break;
                case "BagAddBtn": zh = "添加文件"; en = "Add Files"; ja = "ファイル追加"; break;
                case "BagPasteBtn": zh = "粘贴导入"; en = "Paste"; ja = "貼付取込"; break;
                case "BagExportBtn": zh = "导出归档"; en = "Export ZIP"; ja = "ZIP保存"; break;
                case "BagDeleteBtn": zh = "删除所选"; en = "Delete"; ja = "選択削除"; break;
                case "BagClearAllBtn": zh = "全部清空"; en = "Clear All"; ja = "全削除"; break;
                case "BagOpenDirBtn": zh = "打开目录"; en = "Open Folder"; ja = "フォルダ"; break;
                case "BagEmpty": zh = "无已存资料"; en = "No bags"; ja = "登録なし"; break;
                case "BagFileCount": zh = "{0} 个文件"; en = "{0} files"; ja = "{0} 件"; break;
                case "BagImported": zh = "✓ {0} · {1} 个文件"; en = "✓ {0} · {1} files"; ja = "✓ {0} · {1} 件"; break;
                case "BagExported": zh = "✓ 已导出 {0} 个文件"; en = "✓ Exported {0} files"; ja = "✓ {0} 件を書き出しました"; break;
                case "BagCleared": zh = "已清空"; en = "Cleared"; ja = "クリア済"; break;
                case "BagDeleted": zh = "已删除"; en = "Deleted"; ja = "削除済"; break;
                case "BagCountBadge": zh = "{0} 辆"; en = "{0} cars"; ja = "{0} 台"; break;
                case "BagCertAlert": zh = "! {0} 辆车的证书已过期或即将过期"; en = "! {0} bag(s) have expired or expiring certificates"; ja = "! {0} 台の証明書が期限切れまたは期限間近です"; break;
                case "BagDetailsTitle": zh = "资料袋详情"; en = "Bag Details"; ja = "バッグ詳細"; break;
                case "BagExportZipFilter": zh = "ZIP 压缩包 (*.zip)|*.zip"; en = "ZIP Archive (*.zip)|*.zip"; ja = "ZIP アーカイブ (*.zip)|*.zip"; break;
                case "ConfirmClearAllBags": zh = "确定清空全部车辆的资料袋吗？此操作无法撤销。"; en = "Clear all vehicle bags? This cannot be undone."; ja = "すべての車両バッグを削除しますか？元に戻せません。"; break;
                case "ConfirmUnpatchedLaunch": zh = "当前 ISTA 尚未安装离线补丁。\n是否前往「补丁」页一键部署？"; en = "Offline patch is not installed for this ISTA.\nOpen the Patch tab to deploy now?"; ja = "この ISTA にはパッチが未適用です。\nパッチ画面へ移動して導入しますか？"; break;

                case "WbPatchOn": zh = "✓ 补丁：已安装"; en = "✓ Patch: Installed"; ja = "✓ パッチ：適用済"; break;
                case "WbPatchUpgrade": zh = "! 补丁：可更新"; en = "! Patch: Update"; ja = "! パッチ：更新可"; break;
                case "WbPatchOff": zh = "! 补丁：未安装"; en = "! Patch: Not installed"; ja = "! パッチ：未適用"; break;
                case "WbOptSummary": zh = "优化 {0}/6"; en = "Opt {0}/6"; ja = "最適化 {0}/6"; break;
                case "WbWatchOn": zh = "监听：{0}"; en = "Watch: {0}"; ja = "監視：{0}"; break;
                case "WbWatchOff": zh = "监听：未启用"; en = "Watch: Off"; ja = "監視：無効"; break;

                case "RecentReqBtn": zh = "最近请求"; en = "Requests"; ja = "履歴"; break;
                case "RecentReqTitle": zh = "最近认证请求"; en = "Recent Requests"; ja = "最近の認証リクエスト"; break;
                case "RecentReqEmpty": zh = "暂无请求记录"; en = "No recent requests"; ja = "履歴はありません"; break;
                case "ReqExportBtn": zh = "导出"; en = "Export"; ja = "保存"; break;
                case "ReqCopyBtn": zh = "复制"; en = "Copy"; ja = "コピー"; break;
                case "ReqClearBtn": zh = "清空"; en = "Clear"; ja = "クリア"; break;
                case "ReqCopied": zh = "✓ 已复制"; en = "✓ Copied"; ja = "✓ コピー済"; break;
                case "ReqExported": zh = "✓ 已导出"; en = "✓ Exported"; ja = "✓ 保存済"; break;
                case "ReqJsonFilter": zh = "JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*"; en = "JSON Files (*.json)|*.json|All Files (*.*)|*.*"; ja = "JSON ファイル (*.json)|*.json|すべてのファイル (*.*)|*.*"; break;

                case "ErrBagVinInvalid": zh = "请输入 17 位有效车架号。"; en = "Enter a valid 17-char VIN."; ja = "有効な17桁VINを入力してください。"; break;
                case "ErrBagNeedVin": zh = "未识别到 17 位 VIN，请先输入车架号。"; en = "VIN not found; enter 17-char VIN."; ja = "17桁VINを入力してください。"; break;
                case "ErrPasteEmpty": zh = "剪贴板中没有可用的文件或内容。"; en = "Clipboard has no usable files or text."; ja = "クリップボードに有効なデータがありません。"; break;
                case "ErrIstaExeMissing": zh = "未找到 ISTAGUI.exe，请检查 ISTA 目录。"; en = "ISTAGUI.exe not found; check ISTA path."; ja = "ISTAGUI.exe が見つかりません。"; break;
                case "ErrIstaLaunchFailed": zh = "无法启动 ISTA，请检查权限或路径。"; en = "Could not launch ISTA."; ja = "ISTA を起動できませんでした。"; break;
                case "VerifySaveBagBtn": zh = "存资料袋"; en = "Save Bag"; ja = "バッグ保存"; break;
                case "VerifyFileTag": zh = "[文件] "; en = "[File] "; ja = "[ファイル] "; break;
                case "CapsuleExpandBtn": zh = "展开"; en = "Expand"; ja = "開く"; break;
                case "CapsuleRunning": zh = "ISTA 运行中 · 已喂入 {0}"; en = "ISTA Running · Fed {0}"; ja = "ISTA 実行中 · 投入 {0}"; break;
                case "CapsuleRunningVin": zh = "{0} · 已喂入 {1}"; en = "{0} · Fed {1}"; ja = "{0} · 投入 {1}"; break;

                case "DirLabel": zh = "ISTA"; en = "ISTA"; ja = "ISTA"; break;
                case "NoDirSelected": zh = "未选择"; en = "Not set"; ja = "未選択"; break;
                case "SelectFolderPrompt": zh = "请选择 ISTA 目录"; en = "Select ISTA folder"; ja = "ISTA フォルダを選択"; break;
                case "BrowseTitle": zh = "请选择 ISTA 根目录"; en = "Select ISTA root folder"; ja = "ISTA ルートフォルダを選択"; break;
                case "Browse": zh = "选择"; en = "Browse"; ja = "参照"; break;
                case "Notices": zh = "许可"; en = "Notices"; ja = "ライセンス"; break;
                case "Install": zh = "安装"; en = "Install"; ja = "適用"; break;
                case "DeployOneClickBtn": zh = "一键部署"; en = "Deploy All"; ja = "一括導入"; break;
                case "DeployUpgradeBtn": zh = "更新"; en = "Update"; ja = "更新"; break;
                case "CreateShortcutBtn": zh = "快捷方式"; en = "Shortcut"; ja = "ショートカット"; break;
                case "ShortcutCreated": zh = "✓ 已创建桌面快捷方式"; en = "✓ Desktop shortcut created"; ja = "✓ ショートカットを作成しました"; break;
                case "Restore": zh = "恢复"; en = "Restore"; ja = "復元"; break;
                case "Close": zh = "关闭"; en = "Close"; ja = "閉じる"; break;
                case "Checking": zh = "检查中"; en = "Inspecting"; ja = "確認中"; break;
                case "Applying": zh = "安装中"; en = "Installing"; ja = "適用中"; break;
                case "Reverting": zh = "恢复中"; en = "Restoring"; ja = "復元中"; break;
                case "ModApplied": zh = "✓ 已适配"; en = "✓ Ready"; ja = "✓ 対応済"; break;
                case "ModNotPresent": zh = "— 无此模块"; en = "— Absent"; ja = "— 対象外"; break;
                case "ModUnsupported": zh = "✗ 不兼容"; en = "✗ Unsupported"; ja = "✗ 非対応"; break;

                case "DeployChkOpt": zh = "同步启用 4 组常规离线优化"; en = "Also enable 4 standard optimizations"; ja = "4種の基本最適化を同時に適用"; break;
                case "DeployChkShortcut": zh = "创建桌面快捷方式"; en = "Create desktop shortcut"; ja = "デスクトップにショートカット作成"; break;
                case "DeployChkRestoreOpt": zh = "恢复时同步还原优化与连接数据配置"; en = "Also restore optimizations, VCI & SDP"; ja = "復元時に最適化・接続・データ設定も戻す"; break;
                case "StatusUpgradeReady": zh = "检测到新版补丁，可直接更新。"; en = "Update available; ready to upgrade."; ja = "新しいパッチへ更新できます。"; break;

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
                case "Mod_VehicleOrderOffline": zh = "配置单导入"; en = "VO Import"; ja = "VO 取込"; break;
                case "Mod_ZgwOfflineRescue": zh = "网关离线急救"; en = "GW Rescue"; ja = "GW 復旧"; break;
                case "Mod_FastaOfflineGuard": zh = "离线会话防护"; en = "Offline FASTA"; ja = "オフライン FASTA"; break;

                case "OptEnetTitle": zh = "ENET 网线编程解锁"; en = "Enable ENET Programming"; ja = "ENET ケーブルプログラミング有効化"; break;
                case "OptQuickTitle": zh = "显示隐藏安全与 FSC 入口"; en = "Show Hidden Security & FSC Actions"; ja = "非表示の安全・FSC メニュー表示"; break;
                case "OptDiagTitle": zh = "显示隐藏诊断与未知故障码"; en = "Show Hidden Diag & Unknown DTCs"; ja = "隠し診断項目・未知故障コード表示"; break;
                case "OptHygieneTitle": zh = "纯离线提速与关闭诊断上报"; en = "Offline Speedup, Mute Reports"; ja = "オフライン高速化・送信抑止"; break;
                case "OptEnetDesc": zh = "解除纯 ENET 网线直连执行编程与设码措施计划的限制。"; en = "Allows executing programming plans directly over an ENET cable."; ja = "ENET ケーブル接続でのプログラミング措置計画の実行制限を解除します。"; break;
                case "OptQuickDesc": zh = "在车辆管理与特殊操作中直接显示 SFA、设码、证书、KDS 与导航 FSC 入口。"; en = "Surfaces SFA, coding, cert, KDS, and navigation FSC actions directly."; ja = "車両管理画面に SFA・コーディング・証明書・KDS・ナビ FSC 項目を表示します。"; break;
                case "OptDiagDesc": zh = "显示隐藏诊断对象、未知故障码、完整测试路径及故障内存专家视图。"; en = "Shows hidden diagnostic nodes, unknown faults, full paths, and expert view."; ja = "非表示診断項目・未知故障コード・完全パス・エキスパート表示を有効化します。"; break;
                case "OptHygieneDesc": zh = "强制纯离线模式并关闭 FASTA、TRIC、OBFCM、Speedlink 与 NTP 联网等待。"; en = "Enforces offline mode and mutes FASTA, TRIC, OBFCM, Speedlink, and NTP waits."; ja = "純オフライン固定にし、FASTA・TRIC・OBFCM・Speedlink・NTP 通信を抑止します。"; break;
                case "OptSingleTitle": zh = "单模块编程与设码切换"; en = "Single-Module Programming & Coding"; ja = "単体モジュール書換・コーディング切替"; break;
                case "OptSingleDesc": zh = "在编程计划中开放单个控制单元的刷写与设码勾选，无需整车捆绑执行。"; en = "Allows selecting individual ECU flash and coding actions in the plan."; ja = "プラン画面で個別ユニットの書換・コーディング選択を許可します。"; break;
                case "OptBenchTitle": zh = "桌面低电压限制解除"; en = "Bench Low-Voltage Bypass"; ja = "ベンチ低電圧制限解除"; break;
                case "OptBenchDesc": zh = "下调诊断与编程最低电压门槛并跳过端子检查，适用于桌面单模块作业。"; en = "Lowers minimum voltage limits and skips terminal checks for bench setups."; ja = "診断・書換時の最低電圧閾値を緩和し、ベンチ作業での制限を解除します。"; break;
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
                case "OptPreset5mBtn": zh = "5分"; en = "5m"; ja = "5分"; break;
                case "OptPreset10mBtn": zh = "10分"; en = "10m"; ja = "10分"; break;
                case "OptPreset30mBtn": zh = "30分"; en = "30m"; ja = "30分"; break;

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
                case "ErrWatchDirIsta": zh = "监听目录不能设在 ISTA 目录内。"; en = "Watch folder cannot be inside the ISTA directory."; ja = "ISTA フォルダ内は監視フォルダに指定できません。"; break;
                case "ErrWatchDirMissing": zh = "指定的监听目录不存在，请先创建或重新选择。"; en = "The specified watch folder does not exist."; ja = "指定された監視フォルダが存在しません。"; break;
                case "ErrWatchDirReparse": zh = "监听目录不能是符号链接或联接，请选择实际目录。"; en = "Watch folder cannot be a symbolic link or junction."; ja = "監視フォルダにリンクやジャンクションは指定できません。"; break;

                case "ToolVerifyTitle": zh = "离线包校验"; en = "Package Verify"; ja = "パッケージ検証"; break;
                case "ToolOpenFile": zh = "选择文件"; en = "Open File"; ja = "ファイル選択"; break;
                case "ToolInspectPaste": zh = "校验文本"; en = "Verify Text"; ja = "テキスト検証"; break;
                case "VerifyPass": zh = "✓ 校验通过"; en = "✓ VALID"; ja = "✓ 検証合格"; break;
                case "VerifyFail": zh = "✗ 校验未通过"; en = "✗ INVALID"; ja = "✗ 検証エラー"; break;
                case "VerifyEmpty": zh = "未选择文件"; en = "No package selected"; ja = "未選択"; break;
                case "VerifyFileFilter": zh = "离线包文件 (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt;*.txt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt;*.txt|所有文件 (*.*)|*.*"; en = "Offline Packages (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt;*.txt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt;*.txt|All Files (*.*)|*.*"; ja = "応答パッケージ (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt;*.txt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt;*.txt|すべてのファイル (*.*)|*.*"; break;
                case "BagFileFilter": zh = "离线包文件 (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt|所有文件 (*.*)|*.*"; en = "Offline Packages (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt|All Files (*.*)|*.*"; ja = "応答パッケージ (*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt)|*.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt|すべてのファイル (*.*)|*.*"; break;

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
                case "ErrUpgradeRestored": zh = "更新失败，已恢复原补丁版本。"; en = "Update failed; previous patch restored."; ja = "更新に失敗したため以前のパッチを復元しました。"; break;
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

                case "BagPill_Sfa": zh = "SFA"; en = "SFA"; ja = "SFA"; break;
                case "BagPill_Kds": zh = "KDS"; en = "KDS"; ja = "KDS"; break;
                case "BagPill_Prot": zh = "保护"; en = "Prot"; ja = "保護"; break;
                case "BagPill_Diag": zh = "诊断"; en = "Diag"; ja = "診断"; break;
                case "BagPill_Coding": zh = "设码"; en = "Coding"; ja = "コーディング"; break;
                case "BagPill_Ecu": zh = "证书"; en = "Cert"; ja = "ECU"; break;
                case "BagPill_Fsc": zh = "FSC"; en = "FSC"; ja = "FSC"; break;
                case "BagPill_X509": zh = "X509"; en = "X509"; ja = "X509"; break;
                case "BagPill_Vo": zh = "配置"; en = "VO"; ja = "VO"; break;
                case "BagPill_Rescue": zh = "急救"; en = "Rescue"; ja = "復旧"; break;

                case "PkgKind_Unknown": zh = "未识别类型"; en = "Unknown"; ja = "不明な形式"; break;
                case "PkgKind_SfaToken": zh = "SFA 整车/功能令牌"; en = "SFA Token Package"; ja = "SFA トークンパッケージ"; break;
                case "PkgKind_ProgrammingProtection": zh = "编程保护令牌"; en = "Programming Protection"; ja = "保護トークン"; break;
                case "PkgKind_Sec4Diag": zh = "Sec4Diag 诊断证书"; en = "Sec4Diag Certificate"; ja = "Sec4Diag 診断証明書"; break;
                case "PkgKind_SecureCodingJson": zh = "安全设码响应"; en = "Secure Coding Response"; ja = "セキュアコーディング応答"; break;
                case "PkgKind_SecureCodingNcdZip": zh = "安全设码离线包"; en = "Offline Coding Archive"; ja = "コーディングパッケージ"; break;
                case "PkgKind_EcuValidation": zh = "ECU 模块证书响应"; en = "ECU Cert Validation"; ja = "ECU 証明書検証応答"; break;
                case "PkgKind_FscSwt": zh = "FSC / SWT 激活码"; en = "FSC / SWT Activation"; ja = "FSC / SWT 有効化コード"; break;
                case "PkgKind_KdsOffline": zh = "KDS 离线防盗响应"; en = "KDS Offline"; ja = "KDS オフライン応答"; break;
                case "PkgKind_X509Certificate": zh = "X.509 数字证书"; en = "X.509 Certificate"; ja = "X.509 証明書"; break;
                case "PkgKind_IbacActivationCode": zh = "15 位 IBAC 激活码"; en = "15-Digit IBAC Code"; ja = "15桁 IBAC 有効化コード"; break;
                case "PkgKind_VehicleOrderXml": zh = "车辆配置单"; en = "Vehicle Order"; ja = "車両オーダー"; break;
                case "PkgKind_BlankGatewayRescue": zh = "网关离线急救档案"; en = "Gateway Rescue Profile"; ja = "ゲートウェイ復旧プロファイル"; break;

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
                case "PkgCertRole_ibac": zh = "IBAC 有效期"; en = "IBAC Validity"; ja = "IBAC 有効期限"; break;

                case "PkgLabelKind": zh = "类型"; en = "Type"; ja = "種別"; break;
                case "PkgLabelValid": zh = "状态"; en = "Status"; ja = "判定"; break;
                case "PkgLabelVin": zh = "VIN"; en = "VIN"; ja = "VIN"; break;
                case "PkgLabelVinCheck": zh = "VIN 核对"; en = "VIN Check"; ja = "VIN 照合"; break;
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
                case "PkgIbacTarget": zh = "工单 {0} · v{1}"; en = "Order {0} (v{1})"; ja = "オーダー {0} · v{1}"; break;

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
                case "ErrPkgIbacVinRequired": zh = "校验 IBAC 激活码前需在上方填写车架号（17 位或后 7 位）。"; en = "Enter the 17-char VIN or last 7 characters to verify an IBAC code."; ja = "IBAC コードの検証には車台番号（17桁または下7桁）の入力が必要です。"; break;
                case "ErrPkgIbacFormat": zh = "IBAC 激活码须为 15 位有效字符（A-Z、2-7）。"; en = "IBAC code must be 15 valid characters (A-Z, 2-7)."; ja = "IBAC コードは 15 桁の有効文字（A-Z、2-7）で入力してください。"; break;
                case "ErrPkgIbacKeyVersion": zh = "不支持的 IBAC 密钥版本（{0}）。"; en = "Unsupported IBAC key version ({0})."; ja = "未対応の IBAC キーバージョン（{0}）です。"; break;
                case "ErrPkgIbacInvalid": zh = "IBAC 激活码校验未通过，请核对激活码与车架号是否匹配。"; en = "IBAC verification failed; check that the code matches the VIN."; ja = "IBAC コードの検証に失敗しました。コードと車台番号を確認してください。"; break;
                case "ErrPkgIbacOrderFormat": zh = "IBAC 工单码格式无效（需为 4 位十六进制，如 0084）。"; en = "Invalid IBAC order code format (expected 4 hex digits, e.g. 0084)."; ja = "IBAC オーダーコードの形式が不正です（4桁の16進数、例：0084）。"; break;
                case "ErrPkgIbacOrderMismatch": zh = "IBAC 工单码不匹配：预期 {0}，解码为 {1}。"; en = "IBAC order code mismatch: expected {0}, decoded {1}."; ja = "IBAC オーダーコードが一致しません（指定：{0}、復号：{1}）。"; break;
                case "ErrPkgIbacExpired": zh = "IBAC 激活码已过期（到期日 {0}）。"; en = "IBAC code has expired (expired {0})."; ja = "IBAC コードは有効期限切れです（期限 {0}）。"; break;

                case "WarnPkgNonZeroOverall": zh = "返回状态代码 {0}，部分项目可能未就绪。"; en = "Result code is {0}; some items may not apply."; ja = "結果コード {0} のため一部適用されない場合があります。"; break;
                case "WarnPkgNoFpXml": zh = "设码压缩包未包含车辆配置档案。"; en = "Precomputed coding archive has no vehicle order file."; ja = "コーディングアーカイブに車両構成ファイルが含まれていません。"; break;
                case "WarnPkgCertSoon": zh = "证书“{0}”将在 {1} 天内过期（{2}）。"; en = "Certificate '{0}' expires within {1} days ({2})."; ja = "証明書「{0}」は {1} 日以内に期限切れとなります（{2}）。"; break;
                case "WarnPkgCertUnparsed": zh = "未能解析部分证书信息（{0}）。"; en = "Could not inspect certificate details ({0})."; ja = "証明書情報（{0}）の一部を読み取れませんでした。"; break;
                case "WarnPkgIbacSoon": zh = "IBAC 激活码将在 {0} 天内过期（{1}）。"; en = "IBAC code expires within {0} days ({1})."; ja = "IBAC コードは {0} 日以内に期限切れとなります（{1}）。"; break;
                case "WarnPkgVoNoVin": zh = "车辆配置单未包含车架号，导入资料袋前请填写车架号。"; en = "Vehicle order has no embedded VIN; enter a VIN before saving."; ja = "車両オーダーに車台番号が含まれていません。保存前に車台番号を入力してください。"; break;

                case "ErrVoEmpty": zh = "车辆配置单内容为空。"; en = "Vehicle order content is empty."; ja = "車両オーダーが空です。"; break;
                case "ErrVoTooLarge": zh = "车辆配置单超过 1 MB 上限。"; en = "Vehicle order exceeds the 1 MB limit."; ja = "車両オーダーが 1 MB 上限を超えています。"; break;
                case "ErrVoInvalid": zh = "车辆配置单格式无效或缺少必填字段。"; en = "Vehicle order format is invalid or incomplete."; ja = "車両オーダーの形式が不正または必須項目が不足しています。"; break;
                case "ErrVoVinInvalid": zh = "车辆配置单中的 17 位车架号格式无效。"; en = "Vehicle order contains an invalid 17-char VIN."; ja = "車両オーダー内の17桁車台番号が不正です。"; break;

                case "ErrRescueEmpty": zh = "急救档案内容为空。"; en = "Rescue profile is empty."; ja = "復旧プロファイルが空です。"; break;
                case "ErrRescueTooLarge": zh = "急救档案超过 2 MB 上限。"; en = "Rescue profile exceeds the 2 MB limit."; ja = "復旧プロファイルが 2 MB 上限を超えています。"; break;
                case "ErrRescueJsonInvalid": zh = "急救档案格式无效。"; en = "Rescue profile syntax is invalid."; ja = "復旧プロファイルの形式が不正です。"; break;
                case "ErrRescueSchema": zh = "不支持的急救档案格式标识。"; en = "Unsupported rescue profile schema."; ja = "未対応の復旧プロファイル形式です。"; break;
                case "ErrRescueVinInvalid": zh = "请输入有效的 17 位车架号。"; en = "Enter a valid 17-char VIN."; ja = "有効な17桁車台番号を入力してください。"; break;
                case "ErrRescueSeriesInvalid": zh = "请输入有效的车系代码（如 G20）。"; en = "Enter a valid series code (e.g. G20)."; ja = "有効な車系コード（例：G20）を入力してください。"; break;
                case "ErrRescueTypeKeyInvalid": zh = "请输入有效的 4 位车型码（如 5U91）。"; en = "Enter a valid 4-char type key (e.g. 5U91)."; ja = "有効な4桁型式コード（例：5U91）を入力してください。"; break;
                case "ErrRescueILevelInvalid": zh = "请输入有效的出厂 I 级（如 S18A-24-07-530）。"; en = "Enter a valid build I-Level (e.g. S18A-24-07-530)."; ja = "有効な出荷 I-Level（例：S18A-24-07-530）を入力してください。"; break;
                case "ErrRescueTargetILevelInvalid": zh = "目标 I 级格式无效。"; en = "Target I-Level format is invalid."; ja = "目標 I-Level の形式が不正です。"; break;
                case "ErrRescueEcuListInvalid": zh = "模块十六进制地址格式无效（如 10, 12, 40）。"; en = "Invalid ECU hex address (e.g. 10, 12, 40)."; ja = "ECU 16進アドレスの形式が不正です（例：10, 12, 40）。"; break;
                case "ErrRescueSvkInvalid": zh = "附加的软件版本列表格式无效。"; en = "Attached software version list is invalid."; ja = "添付されたソフトウェアバージョン一覧が不正です。"; break;
                case "ErrRescueFaXmlInvalid": zh = "附加的配置单 XML 格式无效。"; en = "Attached vehicle order XML is invalid."; ja = "添付された車両オーダー XML が不正です。"; break;
                case "ErrRescueFaVinMismatch": zh = "附加配置单中的车架号与当前填写不一致。"; en = "Attached vehicle order VIN does not match the entered VIN."; ja = "添付された車両オーダーの車台番号が入力値と一致しません。"; break;
                case "ErrRescueSvtXmlInvalid": zh = "附加的 SVT XML 格式无效。"; en = "Attached SVT XML is invalid."; ja = "添付された SVT XML が不正です。"; break;

                case "VciEnvTitle": zh = "当前连接环境"; en = "Connection Environment"; ja = "現在の接続環境"; break;
                case "VciModeLabel": zh = "连接方式"; en = "Connection Mode"; ja = "接続方式"; break;
                case "VciHostLabel": zh = "主机地址"; en = "Host"; ja = "ホスト"; break;
                case "VciPortLabel": zh = "端口"; en = "Port"; ja = "ポート"; break;
                case "VciComLabel": zh = "串口"; en = "COM Port"; ja = "COMポート"; break;
                case "VciSuppressLoss": zh = "抑制掉线弹窗"; en = "Mute VCI disconnect popup"; ja = "接続切断ポップアップを抑止"; break;
                case "VciCheckBtn": zh = "自检"; en = "Check"; ja = "点検"; break;
                case "VciApplyBtn": zh = "应用"; en = "Apply"; ja = "適用"; break;
                case "VciRestoreBtn": zh = "还原"; en = "Restore"; ja = "復元"; break;
                case "VciModeUnknown": zh = "未配置"; en = "Unconfigured"; ja = "未設定"; break;
                case "VciChecked": zh = "✓ 环境检查完成"; en = "✓ Environment inspected"; ja = "✓ 環境点検が完了しました"; break;
                case "VciApplied": zh = "✓ 已应用连接配置"; en = "✓ VCI configuration applied"; ja = "✓ 接続設定を適用しました"; break;
                case "VciRestored": zh = "✓ 已还原连接配置（{0} 项）"; en = "✓ Restored VCI config ({0} items)"; ja = "✓ 接続設定を復元しました（{0} 件）"; break;
                case "VciEnvModeLine": zh = "当前模式：{0}  |  接口：{1}  |  EDIABAS.INI：{2}"; en = "Mode: {0}  |  Interface: {1}  |  EDIABAS.INI: {2}"; ja = "モード：{0}  |  IF：{1}  |  EDIABAS.INI：{2}"; break;
                case "VciEnvNicLine": zh = "以太网卡：{0}"; en = "Ethernet NICs: {0}"; ja = "有線LAN：{0}"; break;
                case "VciEnvComLine": zh = "可用串口：{0}"; en = "COM Ports: {0}"; ja = "利用可能 COM：{0}"; break;
                case "VciEnvPtLine": zh = "J2534 驱动：{0}"; en = "J2534 Drivers: {0}"; ja = "J2534 ドライバ：{0}"; break;
                case "VciNoneDetected": zh = "无"; en = "None"; ja = "なし"; break;
                case "VciReadyTag": zh = "就绪"; en = "Ready"; ja = "準備完了"; break;
                case "VciMissingTag": zh = "缺失"; en = "Missing"; ja = "未検出"; break;
                case "ErrVciNeedIsta": zh = "请先在「补丁」页选择有效的 ISTA 目录。"; en = "Select a valid ISTA directory on the Patch tab first."; ja = "先に「パッチ」タブで ISTA フォルダを選択してください。"; break;
                case "ErrVciEdiabasMissing": zh = "未找到 EDIABAS.INI，请确认 ISTA 目录完整。"; en = "EDIABAS.INI not found in the selected ISTA directory."; ja = "EDIABAS.INI が見つかりません。"; break;
                case "ErrVciInvalidParam": zh = "连接参数无效，请检查主机地址、端口或串口号。"; en = "Invalid connection parameters; check host, port, or COM port."; ja = "接続設定が不正です。ホスト・ポート・COM 番号を確認してください。"; break;
                case "ErrVciFailed": zh = "连接配置操作失败，请关闭 ISTA 并检查权限。"; en = "VCI operation failed; close ISTA and check permissions."; ja = "接続設定の適用・復元に失敗しました。権限を確認してください。"; break;

                case "SdpStatusTitle": zh = "PSdZData 数据库状态"; en = "PSdZData Status"; ja = "PSdZData 状態"; break;
                case "SdpBadgeExternal": zh = "外部挂载"; en = "External"; ja = "外部マウント"; break;
                case "SdpBadgeBuiltin": zh = "内置目录"; en = "Built-in"; ja = "標準配置"; break;
                case "SdpBadgeMissing": zh = "未检测到"; en = "Missing"; ja = "未検出"; break;
                case "SdpStatsLine": zh = "SWE：{0} 个（{1}） · 车系目录：{2}"; en = "SWE: {0} ({1}) · MainSeries: {2}"; ja = "SWE：{0} 件（{1}） · 車系：{2}"; break;
                case "SdpBrowseTitle": zh = "选择外部 psdzdata 目录或其上级目录"; en = "Select external psdzdata folder or its parent"; ja = "外部 psdzdata または親フォルダを選択"; break;
                case "SdpBrowseBtn": zh = "选择"; en = "Browse"; ja = "参照"; break;
                case "SdpMountBtn": zh = "挂载"; en = "Mount"; ja = "マウント"; break;
                case "SdpRestoreBtn": zh = "还原"; en = "Restore"; ja = "復元"; break;
                case "SdpMounted": zh = "✓ 已挂载外部数据包"; en = "✓ External PSdZData mounted"; ja = "✓ 外部データをマウントしました"; break;
                case "SdpRestored": zh = "✓ 已还原默认数据包路径"; en = "✓ Restored default PSdZData path"; ja = "✓ 既定データパスを復元しました"; break;
                case "SdpCheckTitle": zh = "缺包预检"; en = "SWE Pre-Check"; ja = "欠損 SWE 点検"; break;
                case "SdpSelectPlanBtn": zh = "选择计划"; en = "Select Plan"; ja = "計画選択"; break;
                case "SdpExportBtn": zh = "导出清单"; en = "Export"; ja = "一覧保存"; break;
                case "SdpPlanFilter": zh = "措施计划 / SVT / 设码请求 (*.xml;*.json)|*.xml;*.json|所有文件 (*.*)|*.*"; en = "Plan / SVT / Coding Request (*.xml;*.json)|*.xml;*.json|All Files (*.*)|*.*"; ja = "計画 / SVT / コーディング (*.xml;*.json)|*.xml;*.json|すべてのファイル (*.*)|*.*"; break;
                case "SdpExportFilter": zh = "文本清单 (*.txt)|*.txt|JSON 报告 (*.json)|*.json"; en = "Text Report (*.txt)|*.txt|JSON Report (*.json)|*.json"; ja = "テキスト (*.txt)|*.txt|JSON (*.json)|*.json"; break;
                case "SdpCheckEmpty": zh = "未选择措施计划或 SVT 文件"; en = "No plan or SVT selected"; ja = "計画ファイル未選択"; break;
                case "SdpCheckComplete": zh = "✓ 完整 · {0}/{1} 就绪"; en = "✓ Complete · {0}/{1} present"; ja = "✓ 完備 · {0}/{1} 存在"; break;
                case "SdpCheckMissing": zh = "! 缺失 {0} 项 · 已就绪 {1}/{2}"; en = "! {0} missing · {1}/{2} present"; ja = "! 欠損 {0} 件 · 存在 {1}/{2}"; break;
                case "SdpExported": zh = "✓ 已导出缺包清单"; en = "✓ Missing list exported"; ja = "✓ 欠損一覧を保存しました"; break;
                case "SdpRepFileLbl": zh = "计划文件"; en = "Plan File"; ja = "計画ファイル"; break;
                case "SdpRepKindLbl": zh = "文件类型"; en = "Plan Type"; ja = "計画種別"; break;
                case "SdpRepDirLbl": zh = "数据目录"; en = "SWE Folder"; ja = "SWE フォルダ"; break;
                case "SdpRepMissingHdr": zh = "缺失项目（{0} 项）："; en = "Missing items ({0}):"; ja = "欠損項目（{0} 件）："; break;
                case "SdpRepAllReady": zh = "所需软件包均已齐全。"; en = "All required software files are present."; ja = "必要なデータファイルはすべて揃っています。"; break;
                case "SdpPlanKind_TalXml": zh = "编程措施计划 (TAL)"; en = "Measures Plan (TAL)"; ja = "措置計画 (TAL)"; break;
                case "SdpPlanKind_SvtXml": zh = "车辆目标配置 (SVT)"; en = "Vehicle Targets (SVT)"; ja = "目標構成 (SVT)"; break;
                case "SdpPlanKind_SecureCodingJson": zh = "安全设码请求"; en = "Secure Coding Request"; ja = "セキュアコーディング要求"; break;
                case "SdpPlanKind_Unknown": zh = "未识别格式"; en = "Unknown Format"; ja = "不明な形式"; break;
                case "ErrSdpPathEmpty": zh = "请先选择外部数据包目录。"; en = "Select an external PSdZData directory first."; ja = "外部データフォルダを選択してください。"; break;
                case "ErrSdpNetworkPath": zh = "不支持网络路径或映射盘，请选择本地目录。"; en = "Network paths are not supported; choose a local folder."; ja = "ネットワークパスは非対応です。ローカルフォルダを指定してください。"; break;
                case "ErrSdpPathInvalid": zh = "数据包路径格式无效。"; en = "PSdZData path is invalid."; ja = "データパスが正しくありません。"; break;
                case "ErrSdpDriveRoot": zh = "不能直接挂载磁盘根目录，请选择子文件夹。"; en = "Drive roots cannot be mounted; select a subfolder."; ja = "ドライブ直下は指定できません。サブフォルダを選択してください。"; break;
                case "ErrSdpNotFound": zh = "指定的目录不存在。"; en = "Selected directory does not exist."; ja = "指定されたフォルダが存在しません。"; break;
                case "ErrSdpReparse": zh = "不支持符号链接或联接目录。"; en = "Symbolic links and junctions are not supported."; ja = "リンクやジャンクションは指定できません。"; break;
                case "ErrSdpSystemDir": zh = "不能选择系统目录作为数据包路径。"; en = "System directories cannot be used."; ja = "システムフォルダは指定できません。"; break;
                case "ErrSdpInsideIsta": zh = "外部数据包目录不能位于 ISTA 目录内。"; en = "External directory cannot be inside the ISTA root."; ja = "外部データフォルダは ISTA フォルダ外に配置してください。"; break;
                case "ErrSdpMissingMarkers": zh = "目录中未找到有效的 psdzdata 结构（需含 swe / mainseries / kiswb）。"; en = "Valid psdzdata structure not found (needs swe / mainseries / kiswb)."; ja = "有効な psdzdata 構成が見つかりません。"; break;
                case "ErrSdpCheckFailed": zh = "未能解析所选计划文件，请确认为有效 TAL / SVT XML 或设码请求。"; en = "Could not parse plan file; provide a valid TAL / SVT XML or coding request."; ja = "計画ファイルを解析できませんでした。有効な TAL / SVT / コーディング要求を指定してください。"; break;

                case "VoLoadBtn": zh = "读取文件"; en = "Load File"; ja = "ファイル読込"; break;
                case "VoPasteBtn": zh = "粘贴解析"; en = "Paste"; ja = "貼付解析"; break;
                case "VoSaveBagBtn": zh = "存资料袋"; en = "Save Bag"; ja = "バッグ保存"; break;
                case "VoSaveIstaBtn": zh = "导出 ISTA"; en = "Save ISTA"; ja = "ISTA保存"; break;
                case "VoSaveEsysBtn": zh = "导出 E-Sys"; en = "Save E-Sys"; ja = "E-Sys保存"; break;
                case "VoFileFilter": zh = "配置单文件 (*.xml;*.fa;*.txt)|*.xml;*.fa;*.txt|所有文件 (*.*)|*.*"; en = "Vehicle Order (*.xml;*.fa;*.txt)|*.xml;*.fa;*.txt|All Files (*.*)|*.*"; ja = "車両オーダー (*.xml;*.fa;*.txt)|*.xml;*.fa;*.txt|すべてのファイル (*.*)|*.*"; break;
                case "VoXmlSaveFilter": zh = "XML 文件 (*.xml)|*.xml"; en = "XML File (*.xml)|*.xml"; ja = "XML ファイル (*.xml)|*.xml"; break;
                case "VoSeriesLbl": zh = "车系"; en = "Series"; ja = "車系"; break;
                case "VoTypeKeyLbl": zh = "车型码"; en = "TypeKey"; ja = "型式"; break;
                case "VoDateLbl": zh = "生产期"; en = "Build"; ja = "製造期"; break;
                case "VoPaintLbl": zh = "漆号"; en = "Paint"; ja = "塗装"; break;
                case "VoUpholLbl": zh = "内饰"; en = "Trim"; ja = "内装"; break;
                case "VoSaLbl": zh = "SA 选装码"; en = "SA Codes"; ja = "SA コード"; break;
                case "VoEWordLbl": zh = "E-Word"; en = "E-Word"; ja = "E-Word"; break;
                case "VoHoWordLbl": zh = "HO-Word"; en = "HO-Word"; ja = "HO-Word"; break;
                case "VoDiffNone": zh = "未改动"; en = "No changes"; ja = "変更なし"; break;
                case "VoDiffSummary": zh = "已修改 {0} 处（基本信息 {1} · +{2} / -{3}）"; en = "{0} change(s) (Header {1} · +{2} / -{3})"; ja = "{0} 件変更（基本項目 {1} · +{2} / -{3}）"; break;
                case "VoFmtEsys": zh = "E-Sys 配置"; en = "E-Sys XML"; ja = "E-Sys XML"; break;
                case "VoFmtIsta": zh = "ISTA 配置"; en = "ISTA XML"; ja = "ISTA XML"; break;
                case "VoFmtCompact": zh = "紧凑文本"; en = "FA String"; ja = "FA 文字列"; break;
                case "VoLoaded": zh = "✓ 已解析配置单"; en = "✓ Vehicle order loaded"; ja = "✓ 車両オーダーを読み込みました"; break;
                case "VoExported": zh = "✓ 已导出配置单"; en = "✓ Vehicle order exported"; ja = "✓ 車両オーダーを保存しました"; break;
                case "VoSavedBag": zh = "✓ 已存入车辆资料袋"; en = "✓ Saved to vehicle bag"; ja = "✓ 車両バッグに保存しました"; break;
                case "ErrVoOptionCode": zh = "选项代码格式无效（须为 3–4 位字母或数字）：{0}"; en = "Invalid option code (3-4 alphanumeric chars): {0}"; ja = "オプションコードが不正です（3〜4桁英数字）：{0}"; break;

                case "RescueTitle": zh = "网关离线急救档案"; en = "Gateway Rescue Profile"; ja = "ゲートウェイ復旧プロファイル"; break;
                case "RescueBuildILvlLbl": zh = "出厂 I 级"; en = "Build I-Lvl"; ja = "出荷 I-Level"; break;
                case "RescueTargetILvlLbl": zh = "目标 I 级"; en = "Target I-Lvl"; ja = "目標 I-Level"; break;
                case "RescueEcuLbl": zh = "模块十六进制地址（可选，如 10, 12, 40）"; en = "ECU Hex Addresses (Optional, e.g. 10, 12, 40)"; ja = "ECU 16進アドレス（任意、例：10, 12, 40）"; break;
                case "RescueAttachBtn": zh = "附加文件"; en = "Attach"; ja = "添付"; break;
                case "RescueClearAttachBtn": zh = "清除"; en = "Clear"; ja = "クリア"; break;
                case "RescueAttachNone": zh = "未附加 VO / SVT 文件"; en = "No VO / SVT attached"; ja = "VO / SVT 未添付"; break;
                case "RescueAttachStatus": zh = "已附加：{0}"; en = "Attached: {0}"; ja = "添付済：{0}"; break;
                case "RescueAttachFilter": zh = "VO / SVT XML (*.xml)|*.xml|所有文件 (*.*)|*.*"; en = "VO / SVT XML (*.xml)|*.xml|All Files (*.*)|*.*"; ja = "VO / SVT XML (*.xml)|*.xml|すべてのファイル (*.*)|*.*"; break;
                case "RescuePreviewLbl": zh = "档案预览"; en = "Profile Preview"; ja = "プレビュー"; break;
                case "RescuePrevVin": zh = "车架号"; en = "VIN"; ja = "車台番号"; break;
                case "RescuePrevModel": zh = "车系 / 车型码"; en = "Series / TypeKey"; ja = "車系 / 型式"; break;
                case "RescuePrevBuild": zh = "出厂 I 级"; en = "Build I-Level"; ja = "出荷 I-Level"; break;
                case "RescuePrevTarget": zh = "目标 I 级"; en = "Target I-Level"; ja = "目標 I-Level"; break;
                case "RescuePrevEcus": zh = "模块地址（{0} 个）"; en = "ECU Addresses ({0})"; ja = "ECU アドレス（{0} 件）"; break;
                case "RescuePrevAttach": zh = "附加文件"; en = "Attachments"; ja = "添付ファイル"; break;
                case "RescuePrevReady": zh = "档案校验通过，可直接存入资料袋或导出。"; en = "Profile validated and ready to save or export."; ja = "プロファイル確認済み（保存 / 出力可能）。"; break;
                case "RescueSaveBagBtn": zh = "存资料袋"; en = "Save Bag"; ja = "バッグ保存"; break;
                case "RescueExportBtn": zh = "导出档案"; en = "Export"; ja = "保存"; break;
                case "RescueExportFilter": zh = "急救档案 (*.json)|*.json"; en = "Rescue Profile (*.json)|*.json"; ja = "復旧プロファイル (*.json)|*.json"; break;
                case "RescueSavedBag": zh = "✓ 急救档案已存入资料袋"; en = "✓ Rescue profile saved to bag"; ja = "✓ 復旧プロファイルをバッグへ保存しました"; break;
                case "RescueExported": zh = "✓ 已导出急救档案"; en = "✓ Rescue profile exported"; ja = "✓ 復旧プロファイルを保存しました"; break;
                case "RescueAttachedOk": zh = "✓ 已附加 XML 文件"; en = "✓ XML attached"; ja = "✓ XML を添付しました"; break;
                case "ErrRescueAttachUnknown": zh = "仅支持附加有效的车辆配置单 XML 或 SVT XML。"; en = "Only valid vehicle order XML or SVT XML can be attached."; ja = "有効な車両オーダー XML または SVT XML のみ添付できます。"; break;

                default: return fallback ?? key;
            }
            if (currentLang == "en-US") return en;
            if (currentLang == "ja-JP") return ja;
            return zh;
        }

        internal static string LocalizeRuntimeKind(string rawKind)
        {
            if (String.IsNullOrWhiteSpace(rawKind)) return String.Empty;
            switch (rawKind.Trim()) {
                case "SecureToken":
                case "SfaToken":
                case "SfaNewFeature":
                case "SfaPackage":
                    return Get("BagPill_Sfa");
                case "ProgrammingProtection":
                    return Get("BagPill_Prot");
                case "Sec4Diag":
                    return Get("BagPill_Diag");
                case "SecureCoding":
                    return Get("BagPill_Coding");
                case "EcuValidation":
                    return Get("BagPill_Ecu");
                case "FscActivate":
                case "ActivateHeadUnit":
                case "HddDownloadFsc":
                    return Get("BagPill_Fsc");
                case "KdsToken":
                case "KdsOffline":
                    return Get("BagPill_Kds");
                case "HddNavFsc":
                    return "HDD FSC";
                case "VehicleOrder":
                    return Get("BagPill_Vo");
                case "BlankGatewayRescue":
                    return Get("BagPill_Rescue");
                default:
                    return rawKind.Trim();
            }
        }
    }

    internal sealed class SingleInstanceCoordinator : IDisposable
    {
        private Mutex instanceMutex;
        private EventWaitHandle wakeEvent;
        private RegisteredWaitHandle registeredWait;
        private bool ownsMutex;
        private bool disposed;

        internal bool IsPrimaryInstance
        {
            get { return ownsMutex; }
        }

        internal static SingleInstanceCoordinator AcquireOrSignalExisting(
            string mutexName,
            string eventName,
            Action onWakeSignal)
        {
            SingleInstanceCoordinator coord = new SingleInstanceCoordinator();
            bool createdNew;
            Mutex mutex = new Mutex(false, mutexName, out createdNew);
            bool acquired = false;
            try {
                acquired = mutex.WaitOne(0, false);
            }
            catch (AbandonedMutexException) {
                acquired = true;
            }
            EventWaitHandle evt = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            if (!acquired) {
                try { evt.Set(); }
                catch (Exception) { }
                evt.Dispose();
                mutex.Dispose();
                return coord;
            }
            coord.instanceMutex = mutex;
            coord.wakeEvent = evt;
            coord.ownsMutex = true;
            if (onWakeSignal != null) {
                coord.registeredWait = ThreadPool.RegisterWaitForSingleObject(
                    evt,
                    delegate(object state, bool timedOut) {
                        if (!timedOut && !coord.disposed) {
                            try { onWakeSignal(); }
                            catch (Exception) { }
                        }
                    },
                    null,
                    -1,
                    false);
            }
            return coord;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (registeredWait != null) {
                try { registeredWait.Unregister(null); }
                catch (Exception) { }
                registeredWait = null;
            }
            if (wakeEvent != null) {
                try { wakeEvent.Dispose(); }
                catch (Exception) { }
                wakeEvent = null;
            }
            if (instanceMutex != null) {
                if (ownsMutex) {
                    try { instanceMutex.ReleaseMutex(); }
                    catch (Exception) { }
                    ownsMutex = false;
                }
                try { instanceMutex.Dispose(); }
                catch (Exception) { }
                instanceMutex = null;
            }
        }
    }

    internal sealed class InstallerWindow : Form
    {
        internal const string SingleInstanceMutexName = @"Local\BridgeMobility.IstaWorkbench.Instance";
        internal const string SingleInstanceWakeEventName = @"Local\BridgeMobility.IstaWorkbench.Activate";
        internal static bool DisableSingleInstanceForTest { get; set; }

        private static readonly Color NavyHeader = Color.FromArgb(20, 43, 69);
        private static readonly Color NavyHover = Color.FromArgb(30, 59, 92);
        private static readonly Color PrimaryBlue = Color.FromArgb(28, 105, 212);
        private static readonly Color PrimaryHover = Color.FromArgb(21, 85, 172);
        private static readonly Color PrimaryDown = Color.FromArgb(16, 69, 139);
        private static readonly Color CanvasGray = Color.FromArgb(243, 245, 247);
        private static readonly Color DividerGray = Color.FromArgb(226, 231, 237);
        private static readonly Color OuterBorderGray = Color.FromArgb(184, 196, 210);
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
        private static readonly Color AlertBgAmber = Color.FromArgb(254, 243, 199);
        private static readonly Color AlertBgRed = Color.FromArgb(254, 226, 226);
        private static readonly Color PillBgBlue = Color.FromArgb(224, 236, 255);
        private static readonly Color SelectedRowBg = Color.FromArgb(232, 240, 254);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        private InstallerEngine engine;
        private readonly IstaOptimizer optimizer;
        private readonly IIstaLauncher launcher;
        private readonly VciConfigManager vciManager;
        private readonly SdpDataManager sdpManager;
        private readonly ToolTip toolTip = new ToolTip();
        private readonly float dpiScale;

        private readonly Label headerTitle;
        private readonly Button langToggle, headerMinimize, headerClose;
        private readonly Button[] tabButtons = new Button[5];
        private readonly Panel[] tabIndicators = new Panel[5];
        private readonly Panel[] tabPanels = new Panel[5];
        private int activeTabIndex;
        private bool userSelectedTab;
        private bool initialInspectDone;

        private readonly TableLayoutPanel wbOuter;
        private readonly Label wbIstaStatusLabel, wbIstaPathLabel, wbLaunchErrorLabel, wbWatchSummaryLabel;
        private readonly Button launchIstaBtn;
        private readonly LinkLabel wbRecentReqLink, wbNoticeLink;
        private readonly Panel bagAlertPanel;
        private readonly Label bagAlertLabel;
        private readonly Label bagTitleLabel, bagCountLabel, bagEmptyLabel, bagStatusLabel;
        private readonly TextBox bagVinBox;
        private readonly Button bagAddBtn, bagPasteBtn, bagExportBtn, bagDeleteBtn, bagClearAllBtn, bagOpenDirBtn;
        private readonly ListBox bagListBox;
        private readonly List<VehicleBagSummary> currentBags = new List<VehicleBagSummary>();
        private string lastBagStatusKind = String.Empty;
        private string lastBagVin = String.Empty;
        private int lastBagItemCount;
        private InspectedNotice lastBagErrorNotice;
        private string lastBagErrorKey = String.Empty;
        private string lastLaunchErrorKey = String.Empty;

        private CapsuleWindow activeCapsule;
        private bool closingFromCapsule;
        private bool parentClosing;

        private readonly CheckBox chkWatchEnabled, chkAutoExport;
        private readonly TextBox watchDirBox, timeoutBox;
        private readonly Button watchBrowseBtn, watchOpenBtn, preset5mBtn, preset10mBtn, preset30mBtn;
        private readonly Label timeoutLabel, settingsStatusLabel;
        private string lastSettingsStatusKey;
        private bool lastSettingsError;
        private bool suppressSettingsEvents;

        private readonly Label verifyTitleLabel, verifyBadgeLabel, verifyVinLabel;
        private readonly Label verifySumKindTitle, verifySumKindVal, verifySumVinTitle, verifySumVinVal, verifySumCertTitle, verifySumCertVal;
        private readonly TextBox verifyVinBox, verifyInputBox, verifyResultBox;
        private readonly Button verifyOpenBtn, verifyInspectBtn, verifySaveBagBtn;
        private InspectedPackageReport lastInspectReport;
        private string[] lastInspectedFilePaths;
        private bool verifyShowingFileBanner;
        private bool suppressVerifyInputChange;

        private readonly Label dirTitleLabel, versionLabel, pathDisplayLabel, status;
        private readonly Button browse, install, restore;
        private readonly LinkLabel notice;
        private readonly CheckBox chkDeployIncludeOpt, chkDeployCreateShortcut, chkDeployRestoreOpt;
        private BackupHealth prevOptBackupHealth = BackupHealth.None;
        private readonly Dictionary<string, Label> moduleNameLabels = new Dictionary<string, Label>();
        private readonly Dictionary<string, Label> moduleStatusLabels = new Dictionary<string, Label>();
        private readonly List<Font> ownedFonts = new List<Font>();
        private string selectedRoot;

        private readonly Dictionary<OptimizationGroupId, CheckBox> optChecks = new Dictionary<OptimizationGroupId, CheckBox>();
        private readonly Dictionary<OptimizationGroupId, Label> optDescs = new Dictionary<OptimizationGroupId, Label>();
        private readonly Dictionary<OptimizationGroupId, Label> optCounts = new Dictionary<OptimizationGroupId, Label>();
        private readonly Dictionary<OptimizationGroupId, Label> optStates = new Dictionary<OptimizationGroupId, Label>();
        private readonly Label optStatus;
        private readonly Button optApply, optRestore;
        private string lastOptStatusKey = "OptReadyStatus";
        private int lastOptCount;
        private bool lastOptError;
        private bool optChecksInitialized;

        private readonly Button[] extSubButtons = new Button[4];
        private readonly Panel[] extSubIndicators = new Panel[4];
        private readonly Panel[] extSubPanels = new Panel[4];
        private int activeExtSubIndex;

        private Label vciEnvTitleLabel, vciActiveModeBadge, vciModeLabel, vciHostLabel, vciPortLabel, vciComLabel, vciStatusLabel;
        private TextBox vciEnvSummaryBox, vciIcomHostBox, vciIcomPortBox;
        private RadioButton vciRadEnet, vciRadIcom, vciRadDcan, vciRadJ2534;
        private ComboBox vciDcanComBox;
        private CheckBox vciSuppressLossChk;
        private Button vciCheckBtn, vciApplyBtn, vciRestoreBtn;
        private VciEnvironmentReport lastVciReport;
        private string lastVciStatusKey = String.Empty;
        private int lastVciRestoreCount;
        private bool lastVciError;

        private Label sdpStatusTitleLabel, sdpMountBadge, sdpActivePathLabel, sdpStatsLabel, sdpMountStatusLabel;
        private Label sdpCheckTitleLabel, sdpCheckSummaryLabel;
        private TextBox sdpExtPathBox, sdpCheckResultBox;
        private Button sdpBrowseBtn, sdpMountBtn, sdpRestoreBtn, sdpSelectPlanBtn, sdpExportBtn;
        private SdpDatabaseReport lastSdpReport;
        private MissingSweReport lastMissingSweReport;
        private string lastSdpMountStatusKey = String.Empty;
        private bool lastSdpMountError;
        private string lastSdpCheckErrorKey = String.Empty;

        private Label voFormatBadge, voSeriesLbl, voTypeKeyLbl, voDateLbl, voPaintLbl, voUpholLbl, voSaLbl, voEWordLbl, voHoWordLbl, voDiffSummaryLabel, voStatusLabel;
        private TextBox voVinBox, voSeriesBox, voTypeKeyBox, voDateBox, voPaintBox, voUpholBox, voSaBox, voEWordBox, voHoWordBox;
        private Button voLoadBtn, voPasteBtn, voSaveBagBtn, voSaveIstaBtn, voSaveEsysBtn;
        private VehicleOrderData voBaseline;
        private VehicleOrderFormat lastVoSourceFormat = VehicleOrderFormat.Unknown;
        private bool suppressVoEditEvents;
        private string lastVoStatusKey = String.Empty;
        private string lastVoStatusArg = String.Empty;
        private bool lastVoError;

        private Label rescueTitleLabel, rescueSeriesLbl, rescueTypeKeyLbl, rescueBuildILvlLbl, rescueTargetILvlLbl, rescueEcuLbl, rescueAttachLabel, rescuePreviewLbl, rescueStatusLabel;
        private TextBox rescueVinBox, rescueSeriesBox, rescueTypeKeyBox, rescueBuildILevelBox, rescueTargetILevelBox, rescueEcuBox, rescuePreviewBox;
        private Button rescueAttachBtn, rescueClearAttachBtn, rescueSaveBagBtn, rescueExportBtn;
        private string rescueAttachedFaXml = String.Empty;
        private string rescueAttachedSvtXml = String.Empty;
        private string lastRescueStatusKey = String.Empty;
        private bool lastRescueError;

        internal bool Busy { get; private set; }
        internal OperationResult LastResult { get; private set; }
        internal int ActiveTabIndex { get { return activeTabIndex; } }
        internal int ActiveExtSubTabIndex { get { return activeExtSubIndex; } }
        internal CapsuleWindow ActiveCapsule { get { return activeCapsule; } }
        internal bool AutoConfirmCorruptBackupResetForTest { get; set; }
        internal bool AutoConfirmClearAllForTest { get; set; }
        internal string ExecutablePathOverrideForTest { get; set; }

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
            : this(root, null, null, null, null)
        {
        }

        internal InstallerWindow(string root, IstaOptimizer optimizer)
            : this(root, optimizer, null, null, null)
        {
        }

        internal InstallerWindow(string root, IstaOptimizer optimizer, IIstaLauncher launcher)
            : this(root, optimizer, launcher, null, null)
        {
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x00020000 | 0x00080000;
                return cp;
            }
        }

        private int S(int px)
        {
            return DpiHelper.Scale(px, dpiScale);
        }

        private Padding SPad(int left, int top, int right, int bottom)
        {
            return DpiHelper.ScalePadding(left, top, right, bottom, dpiScale);
        }

        internal InstallerWindow(string root, IstaOptimizer optimizer, IIstaLauncher launcher, VciConfigManager vciManager, SdpDataManager sdpManager)
        {
            this.optimizer = optimizer ?? new IstaOptimizer();
            this.launcher = launcher ?? new RealIstaLauncher();
            this.vciManager = vciManager ?? new VciConfigManager();
            this.sdpManager = sdpManager ?? new SdpDataManager();
            this.dpiScale = DpiHelper.GetScaleFactor();

            string detected = IstaPathDetector.DetectBest(root);
            selectedRoot = detected;
            if (detected != null) {
                try { engine = new InstallerEngine(detected); }
                catch (Exception) { engine = null; selectedRoot = null; }
            }

            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            Size winSize = DpiHelper.ScaleSize(620, 580, dpiScale);
            ClientSize = winSize;
            MinimumSize = winSize;
            MaximumSize = winSize;
            Bounds = DpiHelper.CenterInWorkingArea(winSize, DpiHelper.GetCursorWorkingArea());
            Font = MakeFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            BackColor = CanvasGray;
            ForeColor = TextPrimary;
            KeyPreview = true;
            KeyDown += OnWindowKeyDown;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            Panel outerFrame = new Panel { Dock = DockStyle.Fill, BackColor = OuterBorderGray, Padding = new Padding(1), Margin = Padding.Empty };
            Controls.Add(outerFrame);

            TableLayoutPanel rootLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = CanvasGray };
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(46)));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(38)));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outerFrame.Controls.Add(rootLayout);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = NavyHeader, Margin = Padding.Empty, Padding = Padding.Empty };
            TableLayoutPanel headerGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            headerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(102)));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(48)));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(44)));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(46)));

            headerTitle = new Label {
                Dock = DockStyle.Fill,
                Font = MakeFont(Font.FontFamily, 11.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Padding = SPad(18, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            headerTitle.MouseDown += BeginDrag;
            headerGrid.MouseDown += BeginDrag;
            header.MouseDown += BeginDrag;
            headerGrid.Controls.Add(headerTitle, 0, 0);

            Panel brandBox = new Panel { Dock = DockStyle.Fill, BackColor = NavyHeader, Margin = Padding.Empty };
            brandBox.Paint += PaintBrandLogos;
            brandBox.MouseDown += BeginDrag;
            headerGrid.Controls.Add(brandBox, 1, 0);

            langToggle = HeaderButton("文/A", false);
            langToggle.Click += delegate {
                string next = InstallerText.NextLanguage(InstallerText.CurrentLanguage);
                InstallerText.CurrentLanguage = next;
                InstallerSettings.SaveFields(next, null);
                ApplyLocalization();
            };
            headerGrid.Controls.Add(langToggle, 2, 0);

            headerMinimize = HeaderButton("—", false);
            headerMinimize.Click += delegate { if (!Busy) WindowState = FormWindowState.Minimized; };
            headerGrid.Controls.Add(headerMinimize, 3, 0);

            headerClose = HeaderButton("×", true);
            headerClose.Click += delegate { if (!Busy) Close(); };
            headerGrid.Controls.Add(headerClose, 4, 0);

            header.Controls.Add(headerGrid);
            rootLayout.Controls.Add(header, 0, 0);

            Panel tabStripWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = Padding.Empty };
            TableLayoutPanel tabStrip = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.White };
            tabStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int c = 0; c < 5; c++) {
                tabStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
            }

            for (int t = 0; t < 5; t++) {
                int idx = t;
                Panel cell = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = Padding.Empty };
                Panel ind = new Panel { Dock = DockStyle.Bottom, Height = Math.Max(2, S(2)), BackColor = DividerGray, Margin = Padding.Empty };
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
            wbOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = SPad(18, 12, 18, 10), Margin = Padding.Empty, ColumnCount = 1, RowCount = 5 };
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(80)));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(8)));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));

            Panel wbLaunchCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 10), Margin = Padding.Empty };
            TableLayoutPanel wbLaunchGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            wbLaunchGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbLaunchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            wbLaunchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(124)));

            TableLayoutPanel wbInfoCol = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = SPad(0, 0, 12, 0) };
            wbInfoCol.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));
            wbInfoCol.RowStyles.Add(new RowStyle(SizeType.Absolute, S(20)));
            wbInfoCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbIstaStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Cursor = Cursors.Hand };
            wbIstaStatusLabel.Click += delegate {
                if (IsConfirmedPatchedState(LastResult)) {
                    SelectTab(3);
                } else {
                    SelectTab(2);
                }
            };
            wbIstaPathLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular), TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
            wbIstaPathLabel.Click += delegate { SelectTab(2); };
            wbIstaPathLabel.SizeChanged += delegate {
                if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)delegate { if (!IsDisposed) UpdateWorkbenchPathLabel(); });
            };
            wbLaunchErrorLabel = new Label { Dock = DockStyle.Fill, ForeColor = StatusRed, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            wbInfoCol.Controls.Add(wbIstaStatusLabel, 0, 0);
            wbInfoCol.Controls.Add(wbIstaPathLabel, 0, 1);
            wbInfoCol.Controls.Add(wbLaunchErrorLabel, 0, 2);
            wbLaunchGrid.Controls.Add(wbInfoCol, 0, 0);

            launchIstaBtn = FlatButton("", true);
            launchIstaBtn.Margin = SPad(0, 6, 0, 6);
            launchIstaBtn.Click += delegate { LaunchIstaInteractive(); };
            wbLaunchGrid.Controls.Add(launchIstaBtn, 1, 0);
            wbLaunchCard.Controls.Add(wbLaunchGrid);
            wbOuter.Controls.Add(wbLaunchCard, 0, 0);
            wbOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            bagAlertPanel = new Panel { Dock = DockStyle.Fill, BackColor = AlertBgAmber, Padding = SPad(12, 0, 12, 0), Margin = SPad(0, 0, 0, 6), Visible = false, Cursor = Cursors.Hand };
            bagAlertLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), ForeColor = StatusAmber, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Cursor = Cursors.Hand };
            EventHandler selectAlertBag = delegate { SelectFirstAlertBag(); };
            bagAlertPanel.Click += selectAlertBag;
            bagAlertLabel.Click += selectAlertBag;
            bagAlertPanel.Controls.Add(bagAlertLabel);
            wbOuter.Controls.Add(bagAlertPanel, 0, 2);

            Panel bagCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 10), Margin = Padding.Empty };
            TableLayoutPanel bagGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(32)));
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            bagGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));

            TableLayoutPanel bagHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
            bagHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(44)));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(132)));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(106)));
            bagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(86)));

            bagTitleLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = SPad(0, 0, 8, 0), Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            bagCountLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            Label bagVinLbl = new Label { Dock = DockStyle.Fill, Text = "VIN", ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            Panel bagVinWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 2, 6, 2), Padding = SPad(4, 5, 4, 3) };
            bagVinBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, MaxLength = 17, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 9f, FontStyle.Regular) };
            bagVinWrap.Controls.Add(bagVinBox);
            bagAddBtn = FlatButton("", true);
            bagAddBtn.Margin = SPad(0, 1, 6, 1);
            bagAddBtn.Click += delegate { AddBagFilesDialog(); };
            bagPasteBtn = FlatButton("", false, true);
            bagPasteBtn.Margin = SPad(0, 1, 0, 1);
            bagPasteBtn.Click += delegate { PasteIntoBag(); };

            bagHeader.Controls.Add(bagTitleLabel, 0, 0);
            bagHeader.Controls.Add(bagCountLabel, 1, 0);
            bagHeader.Controls.Add(bagVinLbl, 2, 0);
            bagHeader.Controls.Add(bagVinWrap, 3, 0);
            bagHeader.Controls.Add(bagAddBtn, 4, 0);
            bagHeader.Controls.Add(bagPasteBtn, 5, 0);
            bagGrid.Controls.Add(bagHeader, 0, 0);

            Panel bagListWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 8, 0, 8), Padding = SPad(4, 4, 4, 4) };
            bagListBox = new ListBox {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = CanvasGray,
                ForeColor = TextPrimary,
                Font = MakeFont("Consolas", 9f, FontStyle.Regular),
                IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = S(32)
            };
            bagListBox.DrawItem += DrawBagListItem;
            bagListBox.SelectedIndexChanged += delegate {
                int idx = bagListBox.SelectedIndex;
                if (idx >= 0 && idx < currentBags.Count) {
                    bagVinBox.Text = currentBags[idx].Vin;
                }
                UpdateBagActionButtons();
            };
            bagListBox.DoubleClick += delegate {
                int idx = bagListBox.SelectedIndex;
                if (idx >= 0 && idx < currentBags.Count) {
                    ShowBagDetailsDialog(currentBags[idx]);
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

            TableLayoutPanel bagFooter = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
            bagFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(98)));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(88)));
            bagFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(106)));
            bagStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            bagExportBtn = FlatButton("", false, true);
            bagExportBtn.Margin = SPad(4, 1, 4, 1);
            bagExportBtn.Click += delegate { ExportSelectedBagDialog(); };
            bagDeleteBtn = FlatButton("", false, true);
            bagDeleteBtn.Margin = SPad(0, 1, 4, 1);
            bagDeleteBtn.Click += delegate { DeleteSelectedBag(); };
            bagClearAllBtn = FlatButton("", false, true);
            bagClearAllBtn.Margin = SPad(0, 1, 4, 1);
            bagClearAllBtn.Click += delegate { ClearAllBagsInteractive(); };
            bagOpenDirBtn = FlatButton("", false, true);
            bagOpenDirBtn.Margin = SPad(0, 1, 0, 1);
            bagOpenDirBtn.Click += delegate { OpenBagsFolder(); };
            bagFooter.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0);
            bagFooter.Controls.Add(bagExportBtn, 1, 0);
            bagFooter.Controls.Add(bagDeleteBtn, 2, 0);
            bagFooter.Controls.Add(bagClearAllBtn, 3, 0);
            bagFooter.Controls.Add(bagOpenDirBtn, 4, 0);
            bagGrid.Controls.Add(bagFooter, 0, 2);
            bagGrid.Controls.Add(bagStatusLabel, 0, 3);

            bagCard.Controls.Add(bagGrid);
            wbOuter.Controls.Add(bagCard, 0, 3);

            TableLayoutPanel wbBottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = SPad(0, 4, 0, 0) };
            wbBottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wbBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            wbBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(124)));
            wbBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(86)));
            wbWatchSummaryLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Cursor = Cursors.Hand };
            wbWatchSummaryLabel.Click += delegate { SelectTab(1); };
            wbRecentReqLink = new LinkLabel { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, LinkColor = PrimaryBlue, ActiveLinkColor = PrimaryHover, LinkBehavior = LinkBehavior.HoverUnderline };
            wbRecentReqLink.LinkClicked += delegate { ShowRecentRequestsDialog(); };
            wbNoticeLink = new LinkLabel { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, LinkColor = TextMuted, ActiveLinkColor = PrimaryBlue, LinkBehavior = LinkBehavior.HoverUnderline };
            wbNoticeLink.LinkClicked += delegate { ShowNotices(); };
            wbBottom.Controls.Add(wbWatchSummaryLabel, 0, 0);
            wbBottom.Controls.Add(wbRecentReqLink, 1, 0);
            wbBottom.Controls.Add(wbNoticeLink, 2, 0);
            wbOuter.Controls.Add(wbBottom, 0, 4);

            wbRoot.Controls.Add(wbOuter);
            tabPanels[0] = wbRoot;
            tabHost.Controls.Add(wbRoot);

            Panel verifyTabRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel toolsOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = SPad(18, 12, 18, 10), Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
            toolsOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(104)));
            toolsOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(8)));
            toolsOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel settingsCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 8, 14, 6), Margin = Padding.Empty };
            TableLayoutPanel settingsGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            settingsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(26)));

            TableLayoutPanel watchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            watchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(184)));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(76)));
            watchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(70)));
            chkWatchEnabled = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextPrimary };
            chkWatchEnabled.CheckedChanged += delegate { if (!suppressSettingsEvents) SaveToolSettings(); };
            Panel watchBoxWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 2, 6, 2), Padding = SPad(8, 5, 8, 3) };
            watchDirBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, Font = MakeFont("Consolas", 9f, FontStyle.Regular) };
            watchDirBox.Leave += delegate { if (!suppressSettingsEvents) SaveToolSettings(); };
            watchDirBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter && !suppressSettingsEvents) { e.SuppressKeyPress = true; SaveToolSettings(); } };
            watchBoxWrap.Controls.Add(watchDirBox);
            watchBrowseBtn = FlatButton("", false, true);
            watchBrowseBtn.Margin = SPad(0, 2, 6, 2);
            watchBrowseBtn.Click += delegate { BrowseWatchFolder(); };
            watchOpenBtn = FlatButton("", false, true);
            watchOpenBtn.Margin = SPad(0, 2, 0, 2);
            watchOpenBtn.Click += delegate { OpenWatchFolder(); };
            watchRow.Controls.Add(chkWatchEnabled, 0, 0);
            watchRow.Controls.Add(watchBoxWrap, 1, 0);
            watchRow.Controls.Add(watchBrowseBtn, 2, 0);
            watchRow.Controls.Add(watchOpenBtn, 3, 0);
            settingsGrid.Controls.Add(watchRow, 0, 0);

            TableLayoutPanel timeoutRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 1, Margin = Padding.Empty };
            timeoutRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(164)));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(168)));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(58)));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(48)));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(52)));
            timeoutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(50)));
            chkAutoExport = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = TextPrimary };
            chkAutoExport.CheckedChanged += delegate { if (!suppressSettingsEvents) SaveToolSettings(); };
            timeoutLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextPrimary, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 6, 0) };
            Panel timeoutWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 3, 6, 3), Padding = SPad(6, 4, 6, 2) };
            timeoutBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, MaxLength = 4, TextAlign = HorizontalAlignment.Center, Font = MakeFont("Consolas", 9.5f, FontStyle.Bold), Text = "600" };
            timeoutBox.KeyPress += delegate(object s, KeyPressEventArgs e) {
                if (!Char.IsControl(e.KeyChar) && !Char.IsDigit(e.KeyChar)) e.Handled = true;
            };
            timeoutBox.Leave += delegate { if (!suppressSettingsEvents) SaveToolSettings(); };
            timeoutBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter && !suppressSettingsEvents) { e.SuppressKeyPress = true; SaveToolSettings(); } };
            timeoutWrap.Controls.Add(timeoutBox);
            preset5mBtn = FlatButton("", false, true);
            preset5mBtn.Margin = SPad(0, 3, 4, 3);
            preset5mBtn.Click += delegate { ApplyTimeoutPreset(300); };
            preset10mBtn = FlatButton("", false, true);
            preset10mBtn.Margin = SPad(0, 3, 4, 3);
            preset10mBtn.Click += delegate { ApplyTimeoutPreset(600); };
            preset30mBtn = FlatButton("", false, true);
            preset30mBtn.Margin = SPad(0, 3, 0, 3);
            preset30mBtn.Click += delegate { ApplyTimeoutPreset(1800); };
            timeoutRow.Controls.Add(chkAutoExport, 0, 0);
            timeoutRow.Controls.Add(new Panel { Dock = DockStyle.Fill }, 1, 0);
            timeoutRow.Controls.Add(timeoutLabel, 2, 0);
            timeoutRow.Controls.Add(timeoutWrap, 3, 0);
            timeoutRow.Controls.Add(preset5mBtn, 4, 0);
            timeoutRow.Controls.Add(preset10mBtn, 5, 0);
            timeoutRow.Controls.Add(preset30mBtn, 6, 0);
            settingsGrid.Controls.Add(timeoutRow, 0, 1);

            settingsStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            settingsGrid.Controls.Add(settingsStatusLabel, 0, 2);
            settingsCard.Controls.Add(settingsGrid);
            toolsOuter.Controls.Add(settingsCard, 0, 0);
            toolsOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            Panel verifyCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 10), Margin = Padding.Empty };
            TableLayoutPanel verifyGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(62)));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(44)));
            verifyGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TableLayoutPanel verifyHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            verifyHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            verifyHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            verifyHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            verifyTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            verifyBadgeLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, ForeColor = TextMuted };
            verifyHeader.Controls.Add(verifyTitleLabel, 0, 0);
            verifyHeader.Controls.Add(verifyBadgeLabel, 1, 0);
            verifyGrid.Controls.Add(verifyHeader, 0, 0);

            TableLayoutPanel verifyBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
            verifyBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(42)));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(138)));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(106)));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(106)));
            verifyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(94)));
            verifyVinLabel = new Label { Dock = DockStyle.Fill, Text = "VIN", Margin = Padding.Empty, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            Panel vinBoxWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 2, 0, 2), Padding = SPad(6, 6, 6, 4) };
            verifyVinBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, MaxLength = 17, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            verifyVinBox.TextChanged += delegate {
                if (suppressVerifyInputChange) return;
                InvalidateVerifyReport();
            };
            vinBoxWrap.Controls.Add(verifyVinBox);
            verifyOpenBtn = FlatButton("", false, true);
            verifyOpenBtn.Margin = SPad(0, 2, 6, 2);
            verifyOpenBtn.Click += delegate { OpenPackageFileDialog(); };
            verifyInspectBtn = FlatButton("", true);
            verifyInspectBtn.Margin = SPad(0, 2, 6, 2);
            verifyInspectBtn.Click += delegate { RunTextInspection(); };
            verifySaveBagBtn = FlatButton("", false, true);
            verifySaveBagBtn.Enabled = false;
            verifySaveBagBtn.Margin = SPad(0, 2, 0, 2);
            verifySaveBagBtn.Click += delegate { SaveInspectedToBag(); };
            verifyBar.Controls.Add(verifyVinLabel, 0, 0);
            verifyBar.Controls.Add(vinBoxWrap, 1, 0);
            verifyBar.Controls.Add(new Panel { Dock = DockStyle.Fill }, 2, 0);
            verifyBar.Controls.Add(verifyOpenBtn, 3, 0);
            verifyBar.Controls.Add(verifyInspectBtn, 4, 0);
            verifyBar.Controls.Add(verifySaveBagBtn, 5, 0);
            verifyGrid.Controls.Add(verifyBar, 0, 1);

            Panel inputWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 4, 0, 4), Padding = SPad(8, 5, 8, 5) };
            verifyInputBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, MaxLength = 0, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            verifyInputBox.KeyPress += delegate(object s, KeyPressEventArgs e) {
                if (verifyShowingFileBanner && !Char.IsControl(e.KeyChar)) {
                    suppressVerifyInputChange = true;
                    try { verifyInputBox.Clear(); }
                    finally { suppressVerifyInputChange = false; }
                    verifyShowingFileBanner = false;
                    lastInspectedFilePaths = null;
                    InvalidateVerifyReport();
                }
            };
            verifyInputBox.TextChanged += delegate {
                if (suppressVerifyInputChange) return;
                verifyShowingFileBanner = false;
                lastInspectedFilePaths = null;
                InvalidateVerifyReport();
            };
            inputWrap.Controls.Add(verifyInputBox);
            verifyGrid.Controls.Add(inputWrap, 0, 2);

            TableLayoutPanel verifySummaryBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = SPad(0, 0, 0, 4) };
            verifySummaryBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            verifySummaryBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            verifySummaryBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(6)));
            verifySummaryBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            verifySummaryBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(6)));
            verifySummaryBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));

            verifySummaryBar.Controls.Add(BuildSummaryCell(out verifySumKindTitle, out verifySumKindVal), 0, 0);
            verifySummaryBar.Controls.Add(BuildSummaryCell(out verifySumVinTitle, out verifySumVinVal), 2, 0);
            verifySummaryBar.Controls.Add(BuildSummaryCell(out verifySumCertTitle, out verifySumCertVal), 4, 0);
            verifyGrid.Controls.Add(verifySummaryBar, 0, 3);

            Panel resultWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty, Padding = SPad(8, 5, 8, 5) };
            verifyResultBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            resultWrap.Controls.Add(verifyResultBox);
            verifyGrid.Controls.Add(resultWrap, 0, 4);
            verifyCard.Controls.Add(verifyGrid);
            toolsOuter.Controls.Add(verifyCard, 0, 2);
            verifyTabRoot.Controls.Add(toolsOuter);
            tabPanels[1] = verifyTabRoot;
            tabHost.Controls.Add(verifyTabRoot);

            Panel patchRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel patchLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            patchLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            patchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(46)));

            TableLayoutPanel patchContent = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = SPad(18, 10, 18, 4), Margin = Padding.Empty, ColumnCount = 1, RowCount = 6 };
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, S(209)));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, S(8)));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Absolute, S(96)));
            patchContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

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
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));

            Panel pathPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.None, Margin = SPad(0, 2, 8, 2), Padding = SPad(10, 0, 10, 0) };
            pathDisplayLabel = new Label { Dock = DockStyle.Fill, BackColor = Color.White, ForeColor = TextPrimary, Font = MakeFont("Consolas", 9.5f, FontStyle.Regular), TextAlign = ContentAlignment.MiddleLeft };
            pathDisplayLabel.SizeChanged += delegate {
                if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)delegate { if (!IsDisposed) UpdatePatchPathDisplay(); });
            };
            pathPanel.Controls.Add(pathDisplayLabel);

            browse = FlatButton("", false);
            browse.Margin = SPad(0, 2, 0, 2);
            browse.Click += delegate { BrowseFolder(); };
            pathRow.Controls.Add(pathPanel, 0, 0);
            pathRow.Controls.Add(browse, 1, 0);
            patchContent.Controls.Add(pathRow, 0, 1);

            Panel moduleBox = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.None, Padding = SPad(14, 8, 14, 8), Margin = SPad(0, 4, 0, 0) };
            TableLayoutPanel moduleGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 7, Margin = Padding.Empty };
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(114)));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(12)));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            moduleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(114)));
            string[] modIds = { "SecureTokenAuto", "SecureTokenManual", "SfaPackage", "ProgrammingProtection", "Sec4DiagDiagnostic", "Sec4DiagPsdzAos", "SecureCoding", "EcuValidation", "FscImport", "KdsOffline", "HddNavFsc", "VehicleOrderOffline", "ZgwOfflineRescue", "FastaOfflineGuard" };
            for (int r = 0; r < 7; r++) {
                moduleGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(27)));
            }
            for (int i = 0; i < modIds.Length; i++) {
                int colOffset = i < 7 ? 0 : 3;
                int row = i < 7 ? i : i - 7;
                Label nameLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
                Label statLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted };
                moduleNameLabels[modIds[i]] = nameLbl;
                moduleStatusLabels[modIds[i]] = statLbl;
                moduleGrid.Controls.Add(nameLbl, colOffset, row);
                moduleGrid.Controls.Add(statLbl, colOffset + 1, row);
            }
            moduleBox.Controls.Add(moduleGrid);
            patchContent.Controls.Add(moduleBox, 0, 2);
            patchContent.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 3);

            Panel deployOptsCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 6, 14, 6), Margin = Padding.Empty };
            TableLayoutPanel deployOptsGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            deployOptsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
            deployOptsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
            deployOptsGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
            chkDeployIncludeOpt = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, Checked = true, ForeColor = TextPrimary, Font = MakeFont(Font, FontStyle.Bold) };
            chkDeployIncludeOpt.CheckedChanged += delegate { UpdatePatchPrimaryButtonText(); };
            chkDeployCreateShortcut = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, Checked = true, ForeColor = TextPrimary };
            chkDeployRestoreOpt = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, Checked = true, ForeColor = TextPrimary };
            chkDeployRestoreOpt.CheckedChanged += delegate { UpdateActionButtonsEnabled(); };
            deployOptsGrid.Controls.Add(chkDeployIncludeOpt, 0, 0);
            deployOptsGrid.Controls.Add(chkDeployCreateShortcut, 0, 1);
            deployOptsGrid.Controls.Add(chkDeployRestoreOpt, 0, 2);
            deployOptsCard.Controls.Add(deployOptsGrid);
            patchContent.Controls.Add(deployOptsCard, 0, 4);

            status = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, Margin = SPad(0, 4, 0, 0), AutoEllipsis = true };
            patchContent.Controls.Add(status, 0, 5);
            patchLayout.Controls.Add(patchContent, 0, 0);

            TableLayoutPanel patchFooter = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = CanvasGray, Padding = SPad(18, 2, 18, 10), Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
            patchFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(96)));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(8)));
            patchFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(124)));
            notice = new LinkLabel { AutoSize = true, Anchor = AnchorStyles.Left, LinkColor = TextMuted, ActiveLinkColor = PrimaryBlue, LinkBehavior = LinkBehavior.HoverUnderline };
            notice.LinkClicked += delegate { ShowNotices(); };
            patchFooter.Controls.Add(notice, 0, 0);
            restore = FlatButton("", false);
            install = FlatButton("", true);
            install.Enabled = restore.Enabled = false;
            restore.Click += delegate { Start("Revert"); };
            install.Click += delegate {
                if (IsShortcutRepairMode()) {
                    CreateShortcutForPatchedRoot();
                    return;
                }
                Start("Apply");
            };
            patchFooter.Controls.Add(restore, 1, 0);
            patchFooter.Controls.Add(install, 3, 0);
            patchLayout.Controls.Add(patchFooter, 0, 1);
            patchRoot.Controls.Add(patchLayout);
            tabPanels[2] = patchRoot;
            tabHost.Controls.Add(patchRoot);

            Panel optRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel optOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = SPad(18, 10, 18, 8), Margin = Padding.Empty, ColumnCount = 1, RowCount = 4 };
            optOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(404)));
            optOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            optOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(26)));
            optOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(36)));

            Panel optCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 6, 14, 6), Margin = Padding.Empty };
            TableLayoutPanel optGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 12, Margin = Padding.Empty };
            optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));
            optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));

            OptimizationGroupId[] optGroups = new OptimizationGroupId[] {
                OptimizationGroupId.EnetProgramming,
                OptimizationGroupId.OfflineQuickActions,
                OptimizationGroupId.DiagnosticEnhancements,
                OptimizationGroupId.OfflineHygiene,
                OptimizationGroupId.SingleModuleProgramming,
                OptimizationGroupId.BenchLowVoltage
            };
            for (int i = 0; i < optGroups.Length; i++) {
                OptimizationGroupId gid = optGroups[i];
                int topRow = i * 2;
                int descRow = i * 2 + 1;
                optGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(26)));
                optGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(38)));
                CheckBox cb = new CheckBox {
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty,
                    UseMnemonic = false,
                    Checked = i < 4,
                    ForeColor = TextPrimary,
                    Font = MakeFont(Font, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                Label countLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight };
                Label stateLbl = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
                Label descLbl = new Label {
                    Dock = DockStyle.Fill,
                    ForeColor = TextMuted,
                    Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Regular),
                    Padding = SPad(20, 0, 0, 2),
                    TextAlign = ContentAlignment.TopLeft
                };
                optChecks[gid] = cb;
                optCounts[gid] = countLbl;
                optStates[gid] = stateLbl;
                optDescs[gid] = descLbl;
                optGrid.Controls.Add(cb, 0, topRow);
                optGrid.Controls.Add(countLbl, 1, topRow);
                optGrid.Controls.Add(stateLbl, 2, topRow);
                optGrid.SetColumnSpan(descLbl, 3);
                optGrid.Controls.Add(descLbl, 0, descRow);
            }
            optCard.Controls.Add(optGrid);
            optOuter.Controls.Add(optCard, 0, 0);
            optOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            optStatus = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            optOuter.Controls.Add(optStatus, 0, 2);

            TableLayoutPanel optFooter = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 1 };
            optFooter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            optFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            optFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(110)));
            optFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(116)));
            optRestore = FlatButton("", false);
            optRestore.Margin = SPad(0, 0, 8, 0);
            optRestore.Click += delegate { ExecuteOptimizeRestore(); };
            optApply = FlatButton("", true);
            optApply.Click += delegate { ExecuteOptimizeApply(); };
            optFooter.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0);
            optFooter.Controls.Add(optRestore, 1, 0);
            optFooter.Controls.Add(optApply, 2, 0);
            optOuter.Controls.Add(optFooter, 0, 3);
            optRoot.Controls.Add(optOuter);
            tabPanels[3] = optRoot;
            tabHost.Controls.Add(optRoot);

            Panel toolsTabRoot = BuildToolsTab();
            tabPanels[4] = toolsTabRoot;
            tabHost.Controls.Add(toolsTabRoot);

            EnsureWorkbenchStorageIfNeeded(false);

            LoadSettingsIntoToolsTab();
            RefreshOptimizeStatus();
            RefreshVehicleBags();
            SelectExtSubTab(0);
            SelectTabInternal(0);
            DisableMnemonics(this);
            ApplyLocalization();

            Shown += delegate {
                BringWindowToForeground(false);
                UpdatePatchPathDisplay();
                UpdateWorkbenchPathLabel();
                if (engine != null) Start("Inspect");
                else {
                    status.ForeColor = TextMuted;
                    status.Text = InstallerText.Get("SelectFolderPrompt");
                    if (!userSelectedTab) SelectTabInternal(2);
                    RenderWorkbenchSummary();
                    UpdateActionButtonsEnabled();
                }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (Busy) {
                    e.Cancel = true;
                    return;
                }
                parentClosing = true;
                CloseActiveCapsule(false);
            };
        }

        private void EnsureWorkbenchStorageIfNeeded(bool forceForPatched)
        {
            try {
                bool shouldEnsure = forceForPatched || Directory.Exists(WorkbenchStorage.WorkbenchRoot);
                if (!shouldEnsure && !String.IsNullOrEmpty(selectedRoot)) {
                    string helperDll = Path.Combine(selectedRoot, @"TesterGUI\bin\Release\Bridge.IstaManualAuth.dll");
                    shouldEnsure = File.Exists(helperDll);
                }
                if (!shouldEnsure) return;
                if (WorkbenchStorage.IsAdministrator()) {
                    WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
                } else {
                    WorkbenchStorage.TryEnsureSharedProtectedRoot();
                }
            }
            catch (Exception) { }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired) {
                try { BeginInvoke((Action)delegate { EnsureVisibleOnScreen(false); }); }
                catch (Exception) { }
            } else {
                EnsureVisibleOnScreen(false);
            }
        }

        internal void EnsureVisibleOnScreen(bool forceCursorScreen)
        {
            if (IsDisposed || WindowState == FormWindowState.Minimized) return;
            Rectangle area = DpiHelper.GetBestWorkingAreaForWindow(Bounds, forceCursorScreen);
            Rectangle clamped = DpiHelper.ClampToWorkingArea(Bounds, area);
            if (clamped.Location != Location) {
                Location = clamped.Location;
            }
        }

        private void BringWindowToForeground(bool forceCursorScreen)
        {
            if (IsDisposed) return;
            if (WindowState == FormWindowState.Minimized || (IsHandleCreated && IsIconic(Handle))) {
                if (IsHandleCreated) ShowWindow(Handle, 9);
                WindowState = FormWindowState.Normal;
            }
            EnsureVisibleOnScreen(forceCursorScreen);
            bool prevTopMost = TopMost;
            TopMost = true;
            BringToFront();
            Activate();
            if (IsHandleCreated) {
                SetForegroundWindow(Handle);
            }
            TopMost = prevTopMost;
        }

        internal void RestoreAndActivateFromExternalSignal()
        {
            if (IsDisposed || parentClosing) return;
            if (activeCapsule != null && !activeCapsule.IsDisposed) {
                CloseActiveCapsule(false);
            }
            if (!Visible) {
                Show();
            }
            BringWindowToForeground(true);
            if (!lastSettingsError) {
                LoadSettingsIntoToolsTab();
            }
            RefreshVehicleBags();
            RenderWorkbenchSummary();
            UpdateActionButtonsEnabled();
        }

        private Panel BuildSummaryCell(out Label titleLbl, out Label valLbl)
        {
            Panel cell = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Padding = SPad(8, 4, 8, 4), Margin = Padding.Empty };
            TableLayoutPanel tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, S(16)));
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            titleLbl = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font.FontFamily, 8f, FontStyle.Regular), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            valLbl = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), ForeColor = TextPrimary, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            tbl.Controls.Add(titleLbl, 0, 0);
            tbl.Controls.Add(valLbl, 0, 1);
            cell.Controls.Add(tbl);
            return cell;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && !Busy) {
                if (ActiveControl is TextBoxBase) return;
                Close();
                return;
            }
            if (e.Control && e.KeyCode == Keys.V && !Busy) {
                if (activeTabIndex == 0) {
                    if (bagVinBox.Focused && !ClipboardHasFileDrop()) return;
                    e.SuppressKeyPress = true;
                    PasteIntoBag();
                } else if (activeTabIndex == 1) {
                    bool hasFiles = ClipboardHasFileDrop();
                    if (!hasFiles && (verifyVinBox.Focused || watchDirBox.Focused || timeoutBox.Focused)) {
                        return;
                    }
                    e.SuppressKeyPress = true;
                    if (!hasFiles && verifyInputBox.Focused && !verifyShowingFileBanner &&
                        !String.IsNullOrWhiteSpace(verifyInputBox.Text) &&
                        verifyInputBox.SelectionLength < verifyInputBox.TextLength) {
                        verifyInputBox.Paste();
                        RunTextInspection();
                        return;
                    }
                    PasteIntoVerify();
                }
            }
        }

        private static bool ClipboardHasFileDrop()
        {
            try {
                return Clipboard.ContainsFileDropList();
            }
            catch (Exception) {
                return false;
            }
        }

        internal void SelectTab(int index)
        {
            userSelectedTab = true;
            SelectTabInternal(index);
        }

        private void SelectTabInternal(int index)
        {
            if (index < 0 || index > 4) return;
            activeTabIndex = index;
            for (int i = 0; i < 5; i++) {
                bool active = (i == index);
                tabPanels[i].Visible = active;
                tabButtons[i].ForeColor = active ? PrimaryBlue : TextMuted;
                tabIndicators[i].BackColor = active ? PrimaryBlue : DividerGray;
            }
            if (index == 0) {
                RefreshVehicleBags();
                RenderWorkbenchSummary();
                UpdateWorkbenchPathLabel();
            } else if (index == 1) {
                if (!lastSettingsError && !watchDirBox.Focused && !timeoutBox.Focused) {
                    LoadSettingsIntoToolsTab();
                }
            } else if (index == 2) {
                UpdatePatchPathDisplay();
                UpdateDeployRestoreOptCheckbox();
                UpdatePatchPrimaryButtonText();
                UpdateActionButtonsEnabled();
            } else if (index == 3) {
                RefreshOptimizeStatus();
            } else if (index == 4) {
                if (activeExtSubIndex == 0 && lastVciReport == null) {
                    InspectVciEnvironment(false);
                } else if (activeExtSubIndex == 1 && lastSdpReport == null) {
                    ScanSdpDatabase(false);
                }
                UpdateToolsActionButtons();
            }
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

        internal VehicleBagImportResult TriggerPasteBagForTest(string rawText, string expectedVin)
        {
            bagVinBox.Text = expectedVin ?? "";
            VehicleBagImportResult res = ImportTextToBag(rawText, expectedVin);
            ApplyBagImportResult(res);
            return res;
        }

        internal int TriggerExportBagArchiveForTest(string vin, string destZipPath)
        {
            return VehicleBagStore.ExportBagArchive(vin, destZipPath);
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
            suppressVerifyInputChange = true;
            try {
                verifyVinBox.Text = expectedVin ?? "";
                verifyInputBox.Text = pasteText ?? "";
            }
            finally { suppressVerifyInputChange = false; }
            verifyShowingFileBanner = false;
            lastInspectedFilePaths = null;
            InvalidateVerifyReport();
        }

        private void InvalidateVerifyReport()
        {
            if (lastInspectReport == null) return;
            lastInspectReport = null;
            RenderInspectResult();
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

        internal void InspectFilesForTest(string[] filePaths)
        {
            InspectPackageFiles(filePaths);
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

        private void PaintBrandLogos(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cy = ((Control)sender).ClientSize.Height / 2;

            using (Pen whitePen = new Pen(Color.White, 1.3f * dpiScale))
            using (Pen thinPen = new Pen(Color.White, 1.0f * dpiScale))
            using (Pen divPen = new Pen(Color.FromArgb(59, 83, 110), 1f * dpiScale))
            using (Brush whiteBrush = new SolidBrush(Color.White))
            using (Font rrFont = new Font("Times New Roman", 7.5f, FontStyle.Bold))
            using (Font miniFont = new Font("Arial", 5.5f, FontStyle.Bold)) {
                int bx = S(12);
                int br = S(9);
                int bInner = S(5);
                g.DrawEllipse(whitePen, bx - br, cy - br, br * 2, br * 2);
                g.DrawEllipse(thinPen, bx - bInner, cy - bInner, bInner * 2, bInner * 2);
                g.FillPie(whiteBrush, bx - bInner, cy - bInner, bInner * 2, bInner * 2, 180, 90);
                g.FillPie(whiteBrush, bx - bInner, cy - bInner, bInner * 2, bInner * 2, 0, 90);

                g.DrawLine(divPen, S(28), cy - S(7), S(28), cy + S(7));

                int mx = S(51);
                g.DrawLine(thinPen, S(34), cy - S(3), S(43), cy - S(3));
                g.DrawLine(thinPen, S(36), cy, S(43), cy);
                g.DrawLine(thinPen, S(38), cy + S(3), S(44), cy + S(3));
                g.DrawLine(thinPen, S(59), cy - S(3), S(68), cy - S(3));
                g.DrawLine(thinPen, S(59), cy, S(66), cy);
                g.DrawLine(thinPen, S(58), cy + S(3), S(64), cy + S(3));
                g.DrawEllipse(whitePen, mx - S(8), cy - S(6), S(16), S(12));
                SizeF ms = g.MeasureString("M", miniFont);
                g.DrawString("M", miniFont, whiteBrush, mx - ms.Width / 2f, cy - ms.Height / 2f);

                g.DrawLine(divPen, S(74), cy - S(7), S(74), cy + S(7));

                int rx = S(82);
                g.DrawRectangle(thinPen, rx, cy - S(9), S(12), S(18));
                g.DrawLine(thinPen, rx, cy - S(5), rx + S(12), cy - S(5));
                g.DrawLine(thinPen, rx, cy + S(5), rx + S(12), cy + S(5));
                g.DrawString("R", rrFont, whiteBrush, rx + S(1), cy - S(6));
                g.DrawString("R", rrFont, whiteBrush, rx + S(3), cy - S(4));
            }
        }

        private static void DisableMnemonics(Control root)
        {
            if (root == null) return;
            Label lbl = root as Label;
            if (lbl != null) {
                lbl.UseMnemonic = false;
            } else {
                ButtonBase btn = root as ButtonBase;
                if (btn != null) {
                    btn.UseMnemonic = false;
                }
            }
            for (int i = 0; i < root.Controls.Count; i++) {
                DisableMnemonics(root.Controls[i]);
            }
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
                TabStop = false,
                UseMnemonic = false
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
            tabButtons[2].Text = InstallerText.Get("TabPatch");
            tabButtons[3].Text = InstallerText.Get("TabOptimize");
            tabButtons[4].Text = InstallerText.Get("TabTools");

            launchIstaBtn.Text = InstallerText.Get("LaunchIstaBtn");
            bagTitleLabel.Text = InstallerText.Get("BagTitle");
            bagAddBtn.Text = InstallerText.Get("BagAddBtn");
            bagPasteBtn.Text = InstallerText.Get("BagPasteBtn");
            bagExportBtn.Text = InstallerText.Get("BagExportBtn");
            bagDeleteBtn.Text = InstallerText.Get("BagDeleteBtn");
            bagClearAllBtn.Text = InstallerText.Get("BagClearAllBtn");
            bagOpenDirBtn.Text = InstallerText.Get("BagOpenDirBtn");
            bagEmptyLabel.Text = InstallerText.Get("BagEmpty");
            wbNoticeLink.Text = InstallerText.Get("Notices");
            RenderBagList();
            RenderWorkbenchSummary();
            UpdateWorkbenchPathLabel();

            dirTitleLabel.Text = InstallerText.Get("DirLabel");
            browse.Text = InstallerText.Get("Browse");
            notice.Text = InstallerText.Get("Notices");
            restore.Text = InstallerText.Get("Restore");
            chkDeployIncludeOpt.Text = InstallerText.Get("DeployChkOpt");
            chkDeployCreateShortcut.Text = InstallerText.Get("DeployChkShortcut");
            chkDeployRestoreOpt.Text = InstallerText.Get("DeployChkRestoreOpt");
            UpdatePatchPathDisplay();
            UpdatePatchPrimaryButtonText();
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
            optChecks[OptimizationGroupId.SingleModuleProgramming].Text = InstallerText.Get("OptSingleTitle");
            optChecks[OptimizationGroupId.BenchLowVoltage].Text = InstallerText.Get("OptBenchTitle");
            optDescs[OptimizationGroupId.EnetProgramming].Text = InstallerText.Get("OptEnetDesc");
            optDescs[OptimizationGroupId.OfflineQuickActions].Text = InstallerText.Get("OptQuickDesc");
            optDescs[OptimizationGroupId.DiagnosticEnhancements].Text = InstallerText.Get("OptDiagDesc");
            optDescs[OptimizationGroupId.OfflineHygiene].Text = InstallerText.Get("OptHygieneDesc");
            optDescs[OptimizationGroupId.SingleModuleProgramming].Text = InstallerText.Get("OptSingleDesc");
            optDescs[OptimizationGroupId.BenchLowVoltage].Text = InstallerText.Get("OptBenchDesc");
            optApply.Text = InstallerText.Get("OptApply");
            optRestore.Text = InstallerText.Get("OptRestore");
            RefreshOptimizeStatus();
            RenderOptimizeFeedback();

            chkWatchEnabled.Text = InstallerText.Get("ToolWatchEnable");
            watchBrowseBtn.Text = InstallerText.Get("Browse");
            watchOpenBtn.Text = InstallerText.Get("ToolOpenDir");
            chkAutoExport.Text = InstallerText.Get("ToolAutoExport");
            timeoutLabel.Text = InstallerText.Get("ToolTimeout");
            preset5mBtn.Text = InstallerText.Get("OptPreset5mBtn");
            preset10mBtn.Text = InstallerText.Get("OptPreset10mBtn");
            preset30mBtn.Text = InstallerText.Get("OptPreset30mBtn");
            RenderSettingsFeedback();

            verifyTitleLabel.Text = InstallerText.Get("ToolVerifyTitle");
            verifyOpenBtn.Text = InstallerText.Get("ToolOpenFile");
            verifyInspectBtn.Text = InstallerText.Get("ToolInspectPaste");
            verifySaveBagBtn.Text = InstallerText.Get("VerifySaveBagBtn");
            verifySumKindTitle.Text = InstallerText.Get("PkgLabelKind");
            verifySumVinTitle.Text = InstallerText.Get("PkgLabelVinCheck");
            verifySumCertTitle.Text = InstallerText.Get("PkgLabelCert");
            RenderInspectResult();

            ApplyToolsLocalization();

            if (activeCapsule != null && !activeCapsule.IsDisposed) {
                activeCapsule.ApplyLocalization();
            }
        }

        private static bool IsConfirmedUnpatchedState(OperationResult r)
        {
            if (r == null || !r.ok) return false;
            return r.status == "Ready" ||
                   r.status == "Reverted" ||
                   r.status == "AlreadyReverted" ||
                   r.status == "NotInstalled";
        }

        private static bool IsConfirmedPatchedState(OperationResult r)
        {
            if (r == null || !r.ok) return false;
            return r.status == "Applied" || r.status == "AlreadyApplied";
        }

        private bool IsShortcutRepairMode()
        {
            if (!IsConfirmedPatchedState(LastResult)) return false;
            if (String.IsNullOrEmpty(selectedRoot)) return false;
            return !ShortcutCreator.HasWorkbenchShortcut(selectedRoot);
        }

        private bool HasAnyEnvBackup()
        {
            return optimizer.InspectBackup().Health != BackupHealth.None ||
                   vciManager.InspectBackup().Health != BackupHealth.None ||
                   sdpManager.InspectBackup().Health != BackupHealth.None;
        }

        private bool CanExecuteCompositeRestore()
        {
            if (Busy) return false;
            if (engine != null && LastResult != null && LastResult.canRestore) return true;
            if (engine != null && !IsConfirmedUnpatchedState(LastResult)) return false;
            if (chkDeployRestoreOpt != null && chkDeployRestoreOpt.Checked && HasAnyEnvBackup()) return true;
            if (!String.IsNullOrEmpty(selectedRoot) && ShortcutCreator.HasOwnedArtifacts(selectedRoot)) return true;
            return false;
        }

        private void UpdateActionButtonsEnabled()
        {
            if (install != null) {
                install.Enabled = !Busy && ((LastResult != null && LastResult.canInstall && engine != null) || IsShortcutRepairMode());
            }
            if (restore != null) {
                restore.Enabled = CanExecuteCompositeRestore();
            }
        }

        private void CreateShortcutForPatchedRoot()
        {
            if (Busy || String.IsNullOrEmpty(selectedRoot)) return;
            try {
                string exeSelf = ExecutablePathOverrideForTest ?? Assembly.GetExecutingAssembly().Location;
                ShortcutCreator.DeployWorkbenchBinary(selectedRoot, exeSelf);
                bool ok = ShortcutCreator.TryCreateOwnedWorkbenchShortcut(selectedRoot, exeSelf, InstallerText.Get("Title"));
                status.ForeColor = ok ? StatusGreen : StatusRed;
                status.Text = InstallerText.Get(ok ? "ShortcutCreated" : "ErrAccessDenied");
            }
            catch (Exception) {
                status.ForeColor = StatusRed;
                status.Text = InstallerText.Get("ErrAccessDenied");
            }
            UpdatePatchPrimaryButtonText();
            UpdateActionButtonsEnabled();
        }

        private void UpdatePatchPrimaryButtonText()
        {
            if (IsShortcutRepairMode()) {
                install.Text = InstallerText.Get("CreateShortcutBtn");
            } else if (LastResult != null && LastResult.ok && LastResult.status == "UpgradeReady") {
                install.Text = InstallerText.Get("DeployUpgradeBtn");
            } else if (chkDeployIncludeOpt != null && chkDeployIncludeOpt.Checked) {
                install.Text = InstallerText.Get("DeployOneClickBtn");
            } else {
                install.Text = InstallerText.Get("Install");
            }
        }

        private void UpdateDeployRestoreOptCheckbox()
        {
            if (chkDeployRestoreOpt == null) return;
            BackupInspection info = optimizer.InspectBackup();
            BackupInspection vciInfo = vciManager.InspectBackup();
            BackupInspection sdpInfo = sdpManager.InspectBackup();
            bool hasVciOrSdp = vciInfo.Health != BackupHealth.None || sdpInfo.Health != BackupHealth.None;
            bool hasBackup = info.Health != BackupHealth.None || hasVciOrSdp;
            chkDeployRestoreOpt.Enabled = !Busy && hasBackup;
            if (!hasBackup) {
                chkDeployRestoreOpt.Checked = false;
            } else if (info.Health == BackupHealth.Corrupt) {
                if (prevOptBackupHealth != BackupHealth.Corrupt) {
                    chkDeployRestoreOpt.Checked = false;
                }
            } else if (info.Health == BackupHealth.Valid && prevOptBackupHealth != BackupHealth.Valid) {
                chkDeployRestoreOpt.Checked = true;
            } else if (info.Health == BackupHealth.None && hasVciOrSdp && prevOptBackupHealth == BackupHealth.None) {
                chkDeployRestoreOpt.Checked = true;
            }
            prevOptBackupHealth = info.Health != BackupHealth.None ? info.Health : (hasVciOrSdp ? BackupHealth.Valid : BackupHealth.None);
            UpdateActionButtonsEnabled();
        }

        private void UpdatePatchPathDisplay()
        {
            if (pathDisplayLabel == null) return;
            string raw = selectedRoot ?? InstallerText.Get("NoDirSelected");
            toolTip.SetToolTip(pathDisplayLabel, selectedRoot ?? String.Empty);
            pathDisplayLabel.Text = FormatMiddlePath(raw, pathDisplayLabel);
        }

        private void UpdateWorkbenchPathLabel()
        {
            if (wbIstaPathLabel == null) return;
            string raw = selectedRoot ?? InstallerText.Get("NoDirSelected");
            toolTip.SetToolTip(wbIstaPathLabel, selectedRoot ?? String.Empty);
            wbIstaPathLabel.Text = FormatMiddlePath(raw, wbIstaPathLabel);
        }

        private static string FormatMiddlePath(string path, Label target)
        {
            if (String.IsNullOrEmpty(path)) return String.Empty;
            TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int maxWidth = target != null && target.ClientSize.Width > 0 ? Math.Max(60, target.ClientSize.Width - 6) : 360;
            if (target == null || TextRenderer.MeasureText(path, target.Font, new Size(int.MaxValue, int.MaxValue), flags).Width <= maxWidth) {
                return path;
            }
            if (path.Length <= 16) return path;
            for (int keepRight = Math.Min(26, path.Length / 2); keepRight >= 8; keepRight -= 2) {
                for (int keepLeft = Math.Min(24, path.Length - keepRight - 3); keepLeft >= 6; keepLeft -= 2) {
                    string candidate = path.Substring(0, keepLeft) + "..." + path.Substring(path.Length - keepRight);
                    if (TextRenderer.MeasureText(candidate, target.Font, new Size(int.MaxValue, int.MaxValue), flags).Width <= maxWidth) {
                        return candidate;
                    }
                }
            }
            return path.Substring(0, 6) + "..." + path.Substring(path.Length - 8);
        }

        private void LaunchIstaInteractive()
        {
            if (Busy) return;
            if (engine == null) {
                lastLaunchErrorKey = "SelectFolderPrompt";
                RenderWorkbenchSummary();
                SelectTab(2);
                return;
            }
            if (LastResult != null && LastResult.canInstall && LastResult.status != "UpgradeReady") {
                DialogResult dr = MessageBox.Show(
                    this,
                    InstallerText.Get("ConfirmUnpatchedLaunch"),
                    InstallerText.Get("Title"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (dr == DialogResult.Yes) {
                    SelectTab(2);
                    return;
                }
            }
            LaunchIstaAndFold(1000);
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
                lastLaunchErrorKey = errorKey ?? "ErrIstaLaunchFailed";
                RenderWorkbenchSummary();
                return;
            }
            lastLaunchErrorKey = String.Empty;
            RenderWorkbenchSummary();

            CapsuleWindow capsule = new CapsuleWindow(watcher, pollIntervalMs, Bounds);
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
                if (IsDisposed || Disposing || parentClosing) return;
                if (exitAll) {
                    Close();
                } else {
                    Show();
                    BringWindowToForeground(false);
                    if (!lastSettingsError) {
                        LoadSettingsIntoToolsTab();
                    }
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

        private int CountEnabledOptGroups()
        {
            OptimizationGroupStatus[] statuses = optimizer.GetGroupStatuses();
            int enabled = 0;
            for (int i = 0; i < statuses.Length; i++) {
                if (statuses[i].State == OptimizationGroupState.Enabled) enabled++;
            }
            return enabled;
        }

        private void RenderWorkbenchSummary()
        {
            UpdateWorkbenchPathLabel();
            int optOn = CountEnabledOptGroups();
            string optText = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("WbOptSummary"), optOn);
            if (LastResult != null && !LastResult.ok) {
                wbIstaStatusLabel.Text = !String.IsNullOrEmpty(LastResult.messageKey)
                    ? InstallerText.Get(LastResult.messageKey, LastResult.message)
                    : (String.IsNullOrWhiteSpace(LastResult.message) ? InstallerText.Get("ErrGeneric") : LastResult.message);
                wbIstaStatusLabel.ForeColor = StatusRed;
            } else if (IsConfirmedPatchedState(LastResult)) {
                string ver = String.IsNullOrWhiteSpace(LastResult.istaVersion) ? "" : (" · " + LastResult.istaVersion);
                wbIstaStatusLabel.Text = InstallerText.Get("WbPatchOn") + " · " + optText + ver;
                wbIstaStatusLabel.ForeColor = StatusGreen;
            } else if (LastResult != null && LastResult.ok && LastResult.status == "UpgradeReady") {
                string ver = String.IsNullOrWhiteSpace(LastResult.istaVersion) ? "" : (" · " + LastResult.istaVersion);
                wbIstaStatusLabel.Text = InstallerText.Get("WbPatchUpgrade") + " · " + optText + ver;
                wbIstaStatusLabel.ForeColor = StatusAmber;
            } else if (IsConfirmedUnpatchedState(LastResult)) {
                string ver = !String.IsNullOrWhiteSpace(LastResult.istaVersion) ? (" · " + LastResult.istaVersion) : "";
                wbIstaStatusLabel.Text = InstallerText.Get("WbPatchOff") + " · " + optText + ver;
                wbIstaStatusLabel.ForeColor = StatusAmber;
            } else if (engine != null) {
                wbIstaStatusLabel.Text = InstallerText.Get("Checking");
                wbIstaStatusLabel.ForeColor = TextMuted;
            } else {
                wbIstaStatusLabel.Text = InstallerText.Get("SelectFolderPrompt");
                wbIstaStatusLabel.ForeColor = StatusAmber;
            }

            wbLaunchErrorLabel.Text = String.IsNullOrEmpty(lastLaunchErrorKey) ? String.Empty : InstallerText.Get(lastLaunchErrorKey);

            InstallerSettings s = InstallerSettings.Load();
            if (s.WatchEnabled && !String.IsNullOrWhiteSpace(s.WatchDirectory)) {
                wbWatchSummaryLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("WbWatchOn"), s.WatchDirectory);
            } else {
                wbWatchSummaryLabel.Text = InstallerText.Get("WbWatchOff");
            }

            int recentCount = RequestHistoryStore.ListRecent().Count;
            wbRecentReqLink.Text = recentCount > 0
                ? (InstallerText.Get("RecentReqBtn") + " (" + recentCount.ToString(CultureInfo.InvariantCulture) + ")")
                : InstallerText.Get("RecentReqBtn");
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
            bagListBox.BeginUpdate();
            bagListBox.Items.Clear();
            int alertCount = 0;
            bool anyExpired = false;
            for (int i = 0; i < currentBags.Count; i++) {
                VehicleBagSummary bag = currentBags[i];
                if (bag.HasExpiredCert) { alertCount++; anyExpired = true; }
                else if (bag.HasExpiringSoonCert) { alertCount++; }
                bagListBox.Items.Add(bag.Vin);
            }
            bagListBox.EndUpdate();

            bool empty = currentBags.Count == 0;
            bagEmptyLabel.Visible = empty;
            bagListBox.Visible = !empty;

            if (alertCount > 0) {
                bagAlertPanel.Visible = true;
                bagAlertPanel.BackColor = anyExpired ? AlertBgRed : AlertBgAmber;
                bagAlertLabel.ForeColor = anyExpired ? StatusRed : StatusAmber;
                bagAlertLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagCertAlert"), alertCount);
                wbOuter.RowStyles[2].Height = S(32);
            } else {
                bagAlertPanel.Visible = false;
                wbOuter.RowStyles[2].Height = 0;
            }

            UpdateBagActionButtons();
            RenderBagStatus();
        }

        private void UpdateBagActionButtons()
        {
            bool hasSelection = bagListBox.SelectedIndex >= 0 && bagListBox.SelectedIndex < currentBags.Count;
            bool hasAny = currentBags.Count > 0;
            bagExportBtn.Enabled = !Busy && hasSelection;
            bagDeleteBtn.Enabled = !Busy && hasSelection;
            bagClearAllBtn.Enabled = !Busy && hasAny;
        }

        private void SelectFirstAlertBag()
        {
            for (int i = 0; i < currentBags.Count; i++) {
                if (currentBags[i].HasExpiredCert || currentBags[i].HasExpiringSoonCert) {
                    bagListBox.SelectedIndex = i;
                    return;
                }
            }
        }

        private void DrawBagListItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= currentBags.Count) return;
            VehicleBagSummary bag = currentBags[e.Index];
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = selected ? SelectedRowBg : (e.Index % 2 == 0 ? Color.White : CanvasGray);
            using (SolidBrush bgBrush = new SolidBrush(bg)) {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }
            using (Pen sepPen = new Pen(DividerGray, 1f)) {
                e.Graphics.DrawLine(sepPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }

            int x = e.Bounds.Left + S(8);
            int y = e.Bounds.Top;
            int h = e.Bounds.Height;

            string vin = bag.Vin ?? String.Empty;
            string prefix = vin.Length == 17 ? vin.Substring(0, 10) : vin;
            string tail = vin.Length == 17 ? vin.Substring(10) : String.Empty;
            using (Font vinNormFont = new Font("Consolas", 9f, FontStyle.Regular))
            using (Font vinBoldFont = new Font("Consolas", 9.5f, FontStyle.Bold))
            using (Font pillFont = new Font(Font.FontFamily, 7.5f, FontStyle.Bold))
            using (Font metaFont = new Font(Font.FontFamily, 8f, FontStyle.Regular)) {
                int prefixW = TextRenderer.MeasureText(e.Graphics, prefix, vinNormFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(e.Graphics, prefix, vinNormFont, new Rectangle(x, y, prefixW + S(4), h), TextMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
                x += prefixW;
                if (!String.IsNullOrEmpty(tail)) {
                    int tailW = TextRenderer.MeasureText(e.Graphics, tail, vinBoldFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(e.Graphics, tail, vinBoldFont, new Rectangle(x, y, tailW + S(4), h), TextPrimary, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
                    x += tailW;
                }
                x += S(10);

                string timeText = bag.UpdatedUtc != DateTime.MinValue
                    ? bag.UpdatedUtc.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
                    : String.Empty;
                int rightX = e.Bounds.Right - S(8);
                if (!String.IsNullOrEmpty(timeText)) {
                    int tw = TextRenderer.MeasureText(e.Graphics, timeText, metaFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(4);
                    rightX -= tw;
                    TextRenderer.DrawText(e.Graphics, timeText, metaFont, new Rectangle(rightX, y, tw, h), TextMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                    rightX -= S(6);
                }

                string certText = String.Empty;
                Color certColor = StatusGreen;
                bool hasCert = false;
                for (int c = 0; c < bag.Items.Count; c++) {
                    if (bag.Items[c].CertValidity != CertValidityState.NotApplicable) {
                        hasCert = true;
                        break;
                    }
                }
                if (bag.HasExpiredCert) {
                    certText = InstallerText.Get("PkgCert_Expired");
                    certColor = StatusRed;
                } else if (bag.HasExpiringSoonCert) {
                    certText = InstallerText.Get("PkgCert_ExpiringSoon");
                    certColor = StatusAmber;
                } else if (hasCert) {
                    certText = InstallerText.Get("PkgCert_Valid");
                    certColor = StatusGreen;
                }
                if (!String.IsNullOrEmpty(certText)) {
                    int cw = TextRenderer.MeasureText(e.Graphics, certText, pillFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(6);
                    rightX -= cw;
                    TextRenderer.DrawText(e.Graphics, certText, pillFont, new Rectangle(rightX, y, cw, h), certColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                    rightX -= S(6);
                }

                int pillH = S(20);
                int pillY = y + Math.Max(0, (h - pillH) / 2);
                List<string> pills = BuildBagKindPills(bag);
                using (SolidBrush pillBg = new SolidBrush(PillBgBlue)) {
                    for (int p = 0; p < pills.Count; p++) {
                        string label = pills[p];
                        int pw = TextRenderer.MeasureText(e.Graphics, label, pillFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(10);
                        if (x + pw > rightX) {
                            string moreText = "+" + (pills.Count - p).ToString(CultureInfo.InvariantCulture);
                            int moreW = TextRenderer.MeasureText(e.Graphics, moreText, pillFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + S(8);
                            if (x + moreW <= rightX) {
                                e.Graphics.FillRectangle(pillBg, x, pillY, moreW, pillH);
                                TextRenderer.DrawText(e.Graphics, moreText, pillFont, new Rectangle(x, pillY, moreW, pillH), PrimaryBlue, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                            }
                            break;
                        }
                        e.Graphics.FillRectangle(pillBg, x, pillY, pw, pillH);
                        TextRenderer.DrawText(e.Graphics, label, pillFont, new Rectangle(x, pillY, pw, pillH), PrimaryBlue, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                        x += pw + S(4);
                    }
                }
            }
        }

        private static List<string> BuildBagKindPills(VehicleBagSummary bag)
        {
            List<string> pills = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bag.Items.Count; i++) {
                string key;
                switch (bag.Items[i].Kind) {
                    case InspectedPackageKind.SfaToken: key = "BagPill_Sfa"; break;
                    case InspectedPackageKind.KdsOffline: key = "BagPill_Kds"; break;
                    case InspectedPackageKind.ProgrammingProtection: key = "BagPill_Prot"; break;
                    case InspectedPackageKind.Sec4Diag: key = "BagPill_Diag"; break;
                    case InspectedPackageKind.SecureCodingJson:
                    case InspectedPackageKind.SecureCodingNcdZip: key = "BagPill_Coding"; break;
                    case InspectedPackageKind.EcuValidation: key = "BagPill_Ecu"; break;
                    case InspectedPackageKind.FscSwt: key = "BagPill_Fsc"; break;
                    case InspectedPackageKind.X509Certificate: key = "BagPill_X509"; break;
                    case InspectedPackageKind.VehicleOrderXml: key = "BagPill_Vo"; break;
                    case InspectedPackageKind.BlankGatewayRescue: key = "BagPill_Rescue"; break;
                    default: key = null; break;
                }
                if (key == null) continue;
                string label = InstallerText.Get(key);
                if (seen.Add(label)) pills.Add(label);
            }
            return pills;
        }

        private void RenderBagStatus()
        {
            if (lastBagStatusKind == "imported") {
                bagStatusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagImported"), lastBagVin, lastBagItemCount);
                bagStatusLabel.ForeColor = StatusGreen;
            } else if (lastBagStatusKind == "exported") {
                bagStatusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("BagExported"), lastBagItemCount);
                bagStatusLabel.ForeColor = StatusGreen;
            } else if (lastBagStatusKind == "cleared") {
                bagStatusLabel.Text = InstallerText.Get("BagCleared");
                bagStatusLabel.ForeColor = StatusGreen;
            } else if (lastBagStatusKind == "deleted") {
                bagStatusLabel.Text = InstallerText.Get("BagDeleted");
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
            toolTip.SetToolTip(bagStatusLabel, bagStatusLabel.Text);
        }

        private void AddBagFilesDialog()
        {
            if (Busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog()) {
                dlg.Filter = InstallerText.Get("BagFileFilter");
                dlg.Multiselect = true;
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.FileNames == null || dlg.FileNames.Length == 0) return;
                string expectedVin = bagVinBox.Text == null ? "" : bagVinBox.Text.Trim();
                VehicleBagImportResult res = VehicleBagStore.ImportFiles(dlg.FileNames, expectedVin);
                ApplyBagImportResult(res);
            }
        }

        private void PasteIntoBag()
        {
            if (Busy) return;
            string expectedVin = bagVinBox.Text == null ? "" : bagVinBox.Text.Trim();
            try {
                if (Clipboard.ContainsFileDropList()) {
                    StringCollection col = Clipboard.GetFileDropList();
                    if (col != null && col.Count > 0) {
                        string[] paths = new string[col.Count];
                        col.CopyTo(paths, 0);
                        ApplyBagImportResult(VehicleBagStore.ImportFiles(paths, expectedVin));
                        return;
                    }
                }
                if (Clipboard.ContainsText()) {
                    string text = Clipboard.GetText();
                    if (!String.IsNullOrWhiteSpace(text)) {
                        ApplyBagImportResult(ImportTextToBag(text, expectedVin));
                        return;
                    }
                }
            }
            catch (Exception) { }
            lastBagStatusKind = "key";
            lastBagErrorKey = "ErrPasteEmpty";
            RenderBagStatus();
        }

        private static VehicleBagImportResult ImportTextToBag(string rawText, string expectedVin)
        {
            if (String.IsNullOrWhiteSpace(rawText)) {
                return new VehicleBagImportResult { Ok = false, ErrorCode = "ErrPkgEmpty" };
            }
            byte[] payloadBytes;
            string ext;
            if (!PackageInspector.TryMaterializeTextPayload(rawText, out payloadBytes, out ext) ||
                payloadBytes == null || payloadBytes.Length == 0) {
                return new VehicleBagImportResult { Ok = false, ErrorCode = "ErrPkgUnknownFormat" };
            }
            if (String.IsNullOrEmpty(ext) || ext[0] != '.') {
                ext = ".bin";
            }
            string tempFile = Path.Combine(Path.GetTempPath(), "bag-paste-" + Guid.NewGuid().ToString("N") + ext);
            try {
                File.WriteAllBytes(tempFile, payloadBytes);
                return VehicleBagStore.ImportFiles(new[] { tempFile }, expectedVin);
            }
            finally {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); }
                catch (Exception) { }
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

        private void ExportSelectedBagDialog()
        {
            if (Busy) return;
            int idx = bagListBox.SelectedIndex;
            if (idx < 0 || idx >= currentBags.Count) return;
            VehicleBagSummary bag = currentBags[idx];
            using (SaveFileDialog dlg = new SaveFileDialog()) {
                dlg.Filter = InstallerText.Get("BagExportZipFilter");
                dlg.FileName = bag.Vin + "_Bag.zip";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try {
                    int count = VehicleBagStore.ExportBagArchive(bag.Vin, dlg.FileName);
                    if (count > 0) {
                        lastBagStatusKind = "exported";
                        lastBagItemCount = count;
                    } else {
                        lastBagStatusKind = "key";
                        lastBagErrorKey = "ErrPkgEmpty";
                    }
                }
                catch (Exception) {
                    lastBagStatusKind = "key";
                    lastBagErrorKey = "ErrPkgReadFail";
                }
                RenderBagStatus();
            }
        }

        private void DeleteSelectedBag()
        {
            if (Busy) return;
            int idx = bagListBox.SelectedIndex;
            if (idx < 0 || idx >= currentBags.Count) return;
            VehicleBagStore.ClearBag(currentBags[idx].Vin);
            lastBagStatusKind = "deleted";
            RefreshVehicleBags();
        }

        private void ClearAllBagsInteractive()
        {
            if (Busy || currentBags.Count == 0) return;
            if (!AutoConfirmClearAllForTest) {
                DialogResult dr = MessageBox.Show(
                    this,
                    InstallerText.Get("ConfirmClearAllBags"),
                    InstallerText.Get("Title"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (dr != DialogResult.Yes) return;
            }
            VehicleBagStore.ClearAllBags();
            lastBagStatusKind = "cleared";
            RefreshVehicleBags();
        }

        private void OpenBagsFolder()
        {
            if (Busy) return;
            try {
                int idx = bagListBox.SelectedIndex;
                if (idx >= 0 && idx < currentBags.Count) {
                    string[] bagDirs = VehicleBagStore.GetExistingBagDirectories(currentBags[idx].Vin);
                    if (bagDirs != null && bagDirs.Length > 0 && Directory.Exists(bagDirs[0])) {
                        using (Process.Start("explorer.exe", "\"" + bagDirs[0] + "\"")) { }
                        return;
                    }
                }
                string sharedRoot = WorkbenchStorage.VehicleBagsRoot;
                string userRoot = WorkbenchStorage.UserVehicleBagsRoot;
                bool sharedHasBags = Directory.Exists(sharedRoot) && Directory.GetDirectories(sharedRoot).Length > 0;
                bool userHasBags = Directory.Exists(userRoot) && Directory.GetDirectories(userRoot).Length > 0;
                if (!sharedHasBags && userHasBags) {
                    using (Process.Start("explorer.exe", "\"" + userRoot + "\"")) { }
                    return;
                }
                if (Directory.Exists(sharedRoot)) {
                    using (Process.Start("explorer.exe", "\"" + sharedRoot + "\"")) { }
                    return;
                }
                if (Directory.Exists(userRoot)) {
                    using (Process.Start("explorer.exe", "\"" + userRoot + "\"")) { }
                    return;
                }
                if (WorkbenchStorage.TryEnsureSharedProtectedRoot() && Directory.Exists(sharedRoot)) {
                    using (Process.Start("explorer.exe", "\"" + sharedRoot + "\"")) { }
                }
            }
            catch (Exception) { }
        }

        private void ShowBagDetailsDialog(VehicleBagSummary bag)
        {
            if (bag == null) return;
            using (Font titleFont = new Font(Font.FontFamily, 10.5f, FontStyle.Bold))
            using (Font closeFont = new Font(Font.FontFamily, 11.5f, FontStyle.Bold))
            using (Font boxFont = new Font("Consolas", 9.5f))
            using (Form dlg = new Form {
                FormBorderStyle = FormBorderStyle.None,
                AutoScaleMode = AutoScaleMode.None,
                Text = InstallerText.Get("BagDetailsTitle"),
                StartPosition = FormStartPosition.CenterParent,
                Size = DpiHelper.ScaleSize(540, 360, dpiScale),
                BackColor = OuterBorderGray,
                ForeColor = TextPrimary,
                Font = Font,
                Padding = new Padding(1),
                KeyPreview = true
            }) {
                dlg.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) dlg.Close(); };
                TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = CanvasGray };
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(40)));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                TableLayoutPanel bar = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = NavyHeader, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(42)));
                Label barTitle = new Label {
                    Dock = DockStyle.Fill,
                    Text = InstallerText.Get("BagDetailsTitle") + " · " + bag.Vin,
                    Font = titleFont,
                    ForeColor = Color.White,
                    Padding = new Padding(14, 0, 0, 0),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                MouseEventHandler drag = delegate(object s, MouseEventArgs e) {
                    if (e.Button != MouseButtons.Left) return;
                    ReleaseCapture();
                    SendMessage(dlg.Handle, 0xA1, 0x2, 0);
                };
                barTitle.MouseDown += drag;
                bar.MouseDown += drag;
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
                barClose.Click += delegate { dlg.Close(); };
                bar.Controls.Add(barClose, 1, 0);
                grid.Controls.Add(bar, 0, 0);

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < bag.Items.Count; i++) {
                    VehicleBagItem item = bag.Items[i];
                    if (i > 0) sb.AppendLine();
                    sb.Append(item.FileName)
                      .Append(" | ")
                      .Append(InstallerText.Get("PkgKind_" + item.Kind.ToString(), item.Kind.ToString()))
                      .Append(" (")
                      .Append(item.ItemCount.ToString(CultureInfo.InvariantCulture))
                      .Append(")");
                    if (item.CertValidity != CertValidityState.NotApplicable) {
                        sb.Append(" | ").Append(InstallerText.Get("PkgCert_" + item.CertValidity.ToString(), item.CertValidity.ToString()));
                        if (item.NotAfterUtc != DateTime.MinValue) {
                            sb.Append(" ").Append(item.NotAfterUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                        }
                    }
                }
                Panel textWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14), Margin = new Padding(14) };
                TextBox box = new TextBox {
                    Multiline = true,
                    ReadOnly = true,
                    BorderStyle = BorderStyle.None,
                    TabStop = false,
                    BackColor = Color.White,
                    ForeColor = TextPrimary,
                    ScrollBars = ScrollBars.Vertical,
                    Dock = DockStyle.Fill,
                    Font = boxFont,
                    Text = sb.ToString()
                };
                textWrap.Controls.Add(box);
                grid.Controls.Add(textWrap, 0, 1);
                dlg.Controls.Add(grid);
                DisableMnemonics(dlg);
                dlg.ShowDialog(this);
            }
        }

        private void ShowRecentRequestsDialog()
        {
            using (Font titleFont = new Font(Font.FontFamily, 10.5f, FontStyle.Bold))
            using (Font closeFont = new Font(Font.FontFamily, 11.5f, FontStyle.Bold))
            using (Font listFont = new Font("Consolas", 9f))
            using (Form dlg = new Form {
                FormBorderStyle = FormBorderStyle.None,
                AutoScaleMode = AutoScaleMode.None,
                Text = InstallerText.Get("RecentReqTitle"),
                StartPosition = FormStartPosition.CenterParent,
                Size = DpiHelper.ScaleSize(580, 400, dpiScale),
                BackColor = OuterBorderGray,
                ForeColor = TextPrimary,
                Font = Font,
                Padding = new Padding(1),
                KeyPreview = true
            }) {
                dlg.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) dlg.Close(); };
                TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, BackColor = CanvasGray };
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(40)));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(46)));

                TableLayoutPanel bar = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = NavyHeader, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(42)));
                Label barTitle = new Label {
                    Dock = DockStyle.Fill,
                    Text = InstallerText.Get("RecentReqTitle"),
                    Font = titleFont,
                    ForeColor = Color.White,
                    Padding = new Padding(14, 0, 0, 0),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                MouseEventHandler drag = delegate(object s, MouseEventArgs e) {
                    if (e.Button != MouseButtons.Left) return;
                    ReleaseCapture();
                    SendMessage(dlg.Handle, 0xA1, 0x2, 0);
                };
                barTitle.MouseDown += drag;
                bar.MouseDown += drag;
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
                barClose.Click += delegate { dlg.Close(); };
                bar.Controls.Add(barClose, 1, 0);
                grid.Controls.Add(bar, 0, 0);

                Panel bodyWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(10), Margin = new Padding(14, 12, 14, 6) };
                ListBox listBox = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = TextPrimary, Font = listFont, IntegralHeight = false };
                Label emptyLbl = new Label { Dock = DockStyle.Fill, Text = InstallerText.Get("RecentReqEmpty"), ForeColor = TextMuted, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter };
                bodyWrap.Controls.Add(emptyLbl);
                bodyWrap.Controls.Add(listBox);
                grid.Controls.Add(bodyWrap, 0, 1);

                TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = SPad(14, 4, 14, 10), ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));

                Label reqStatus = new Label { Dock = DockStyle.Fill, ForeColor = StatusGreen, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
                Button clearBtn = FlatButton(InstallerText.Get("ReqClearBtn"), false);
                clearBtn.Margin = new Padding(4, 0, 4, 0);
                Button copyBtn = FlatButton(InstallerText.Get("ReqCopyBtn"), false);
                copyBtn.Margin = new Padding(0, 0, 4, 0);
                Button exportBtn = FlatButton(InstallerText.Get("ReqExportBtn"), true);
                exportBtn.Margin = new Padding(0, 0, 4, 0);
                Button closeBtn = FlatButton(InstallerText.Get("Close"), false);

                List<RecentRequestEntry> entries = new List<RecentRequestEntry>();
                Action reloadList = delegate {
                    entries.Clear();
                    entries.AddRange(RequestHistoryStore.ListRecent());
                    listBox.Items.Clear();
                    for (int i = 0; i < entries.Count; i++) {
                        RecentRequestEntry en = entries[i];
                        string t = en.CreatedUtc != DateTime.MinValue ? en.CreatedUtc.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
                        string kindText = InstallerText.LocalizeRuntimeKind(en.Kind);
                        string line = t + "  " + (String.IsNullOrEmpty(en.Vin) ? "-----------------" : en.Vin) + "  " + kindText + "  " + en.TargetsSummary;
                        listBox.Items.Add(line);
                    }
                    bool hasItems = entries.Count > 0;
                    emptyLbl.Visible = !hasItems;
                    listBox.Visible = hasItems;
                    clearBtn.Enabled = hasItems;
                    copyBtn.Enabled = listBox.SelectedIndex >= 0;
                    exportBtn.Enabled = listBox.SelectedIndex >= 0;
                    if (hasItems && listBox.SelectedIndex < 0) listBox.SelectedIndex = 0;
                };

                listBox.SelectedIndexChanged += delegate {
                    bool sel = listBox.SelectedIndex >= 0 && listBox.SelectedIndex < entries.Count;
                    copyBtn.Enabled = sel;
                    exportBtn.Enabled = sel;
                };
                copyBtn.Click += delegate {
                    int idx = listBox.SelectedIndex;
                    if (idx < 0 || idx >= entries.Count) return;
                    string text = RequestHistoryStore.ReadPayloadText(entries[idx].Id);
                    if (!String.IsNullOrEmpty(text)) {
                        try { Clipboard.SetText(text); reqStatus.ForeColor = StatusGreen; reqStatus.Text = InstallerText.Get("ReqCopied"); }
                        catch (Exception) { }
                    }
                };
                exportBtn.Click += delegate {
                    int idx = listBox.SelectedIndex;
                    if (idx < 0 || idx >= entries.Count) return;
                    using (SaveFileDialog sfd = new SaveFileDialog()) {
                        sfd.Filter = InstallerText.Get("ReqJsonFilter");
                        sfd.FileName = String.IsNullOrEmpty(entries[idx].DefaultFileName) ? "request.json" : entries[idx].DefaultFileName;
                        if (sfd.ShowDialog(dlg) == DialogResult.OK) {
                            if (RequestHistoryStore.ExportEntry(entries[idx].Id, sfd.FileName)) {
                                reqStatus.ForeColor = StatusGreen;
                                reqStatus.Text = InstallerText.Get("ReqExported");
                            }
                        }
                    }
                };
                clearBtn.Click += delegate {
                    RequestHistoryStore.ClearAll();
                    reloadList();
                    reqStatus.Text = String.Empty;
                };
                closeBtn.Click += delegate { dlg.Close(); };

                footer.Controls.Add(reqStatus, 0, 0);
                footer.Controls.Add(clearBtn, 1, 0);
                footer.Controls.Add(copyBtn, 2, 0);
                footer.Controls.Add(exportBtn, 3, 0);
                footer.Controls.Add(closeBtn, 4, 0);
                grid.Controls.Add(footer, 0, 2);

                reloadList();
                dlg.Controls.Add(grid);
                DisableMnemonics(dlg);
                dlg.ShowDialog(this);
                RenderWorkbenchSummary();
            }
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
                res = ImportTextToBag(verifyInputBox.Text ?? "", expectedVin);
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
                    LastResult = null;
                    lastVciReport = null;
                    lastSdpReport = null;
                    lastMissingSweReport = null;
                    UpdatePatchPathDisplay();
                    UpdateWorkbenchPathLabel();
                    InstallerSettings.SaveFields(null, selectedRoot);
                    Start("Inspect");
                }
                catch (Exception ex) {
                    status.ForeColor = StatusRed;
                    string errKey = ex.Data != null ? (ex.Data["ErrorKey"] as string) : null;
                    if (!String.IsNullOrEmpty(errKey)) {
                        status.Text = InstallerText.Get(errKey);
                    } else if (ex is InvalidDataException) {
                        status.Text = InstallerText.Get("ErrNotIstaDir");
                    } else if (ex is UnauthorizedAccessException || ex is Win32Exception) {
                        status.Text = InstallerText.Get("ErrAccessDenied");
                    } else {
                        status.Text = InstallerText.Get("ErrGeneric");
                    }
                }
            }
        }

        private void LoadSettingsIntoToolsTab()
        {
            suppressSettingsEvents = true;
            try {
                InstallerSettings s = InstallerSettings.Load();
                chkWatchEnabled.Checked = s.WatchEnabled;
                watchDirBox.Text = s.WatchDirectory ?? "";
                chkAutoExport.Checked = s.AutoExportToWatch;
                int timeout = s.TimeoutSeconds;
                if (timeout < 60) timeout = 60;
                if (timeout > 3600) timeout = 3600;
                timeoutBox.Text = timeout.ToString(CultureInfo.InvariantCulture);
            }
            finally {
                suppressSettingsEvents = false;
            }
        }

        private void ApplyTimeoutPreset(int seconds)
        {
            suppressSettingsEvents = true;
            try { timeoutBox.Text = seconds.ToString(CultureInfo.InvariantCulture); }
            finally { suppressSettingsEvents = false; }
            SaveToolSettings();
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
                    SaveToolSettings();
                }
            }
        }

        private void OpenWatchFolder()
        {
            if (Busy) return;
            string errKey = null;
            string dir = null;
            string rawDir = watchDirBox.Text == null ? "" : watchDirBox.Text.Trim();
            if (!WorkbenchStorage.TryValidateWatchDirectory(rawDir, out dir, out errKey)) {
                lastSettingsStatusKey = String.IsNullOrEmpty(errKey) ? "ErrWatchDirInvalid" : errKey;
                lastSettingsError = true;
                RenderSettingsFeedback();
                return;
            }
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
            int timeoutVal = 600;
            if (!Int32.TryParse((timeoutBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out timeoutVal)) {
                timeoutVal = 600;
            }
            if (timeoutVal < 60) timeoutVal = 60;
            if (timeoutVal > 3600) timeoutVal = 3600;
            suppressSettingsEvents = true;
            try { timeoutBox.Text = timeoutVal.ToString(CultureInfo.InvariantCulture); }
            finally { suppressSettingsEvents = false; }

            string errKey = null;
            string dir = "";
            string rawDir = watchDirBox.Text == null ? "" : watchDirBox.Text.Trim();
            if (chkWatchEnabled.Checked) {
                bool validWatch = WorkbenchStorage.TryValidateWatchDirectory(rawDir, out dir, out errKey);
                if (validWatch && !Directory.Exists(dir)) {
                    validWatch = false;
                    errKey = "ErrWatchDirMissing";
                }
                if (!validWatch) {
                    InstallerSettings current = InstallerSettings.Load();
                    current.Language = InstallerText.CurrentLanguage;
                    if (selectedRoot != null) current.LastIstaPath = selectedRoot;
                    current.AutoExportToWatch = chkAutoExport.Checked;
                    current.TimeoutSeconds = timeoutVal;
                    InstallerSettings.SaveAll(current);
                    lastSettingsStatusKey = String.IsNullOrEmpty(errKey) ? "ErrWatchDirInvalid" : errKey;
                    lastSettingsError = true;
                    RenderSettingsFeedback();
                    RenderWorkbenchSummary();
                    return;
                }
            } else if (!String.IsNullOrEmpty(rawDir)) {
                if (!WorkbenchStorage.TryValidateWatchDirectory(rawDir, out dir, out errKey)) {
                    lastSettingsStatusKey = String.IsNullOrEmpty(errKey) ? "ErrWatchDirInvalid" : errKey;
                    lastSettingsError = true;
                    RenderSettingsFeedback();
                    return;
                }
            }
            watchDirBox.Text = dir;
            InstallerSettings next = new InstallerSettings {
                Language = InstallerText.CurrentLanguage,
                LastIstaPath = selectedRoot ?? InstallerSettings.Load().LastIstaPath,
                WatchEnabled = chkWatchEnabled.Checked,
                WatchDirectory = dir,
                AutoExportToWatch = chkAutoExport.Checked,
                TimeoutSeconds = timeoutVal
            };
            bool ok = InstallerSettings.SaveAll(next);
            lastSettingsStatusKey = ok ? "ToolSettingsSaved" : "ToolSettingsSaveFail";
            lastSettingsError = !ok;
            RenderSettingsFeedback();
            RenderWorkbenchSummary();
            UpdateActionButtonsEnabled();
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

        private static bool IsStandardVehicleOptGroup(OptimizationGroupId gid)
        {
            return gid == OptimizationGroupId.EnetProgramming ||
                   gid == OptimizationGroupId.OfflineQuickActions ||
                   gid == OptimizationGroupId.DiagnosticEnhancements ||
                   gid == OptimizationGroupId.OfflineHygiene;
        }

        private void SyncOptimizeCheckboxes(OptimizationGroupStatus[] statuses, BackupInspection backupInfo, bool defaultStandardWhenAllOff, bool resetOptInOnRestore)
        {
            bool anyEnabled = false;
            for (int i = 0; i < statuses.Length; i++) {
                if (statuses[i].State == OptimizationGroupState.Enabled) {
                    anyEnabled = true;
                    break;
                }
            }
            bool useOnboardingDefaults = defaultStandardWhenAllOff && !anyEnabled && backupInfo.Health == BackupHealth.None;
            for (int i = 0; i < statuses.Length; i++) {
                OptimizationGroupStatus s = statuses[i];
                CheckBox cb;
                if (!optChecks.TryGetValue(s.GroupId, out cb)) continue;
                if (resetOptInOnRestore && !IsStandardVehicleOptGroup(s.GroupId) && s.State != OptimizationGroupState.Enabled) {
                    cb.Checked = false;
                } else if (useOnboardingDefaults || (resetOptInOnRestore && IsStandardVehicleOptGroup(s.GroupId) && backupInfo.Health == BackupHealth.None && !anyEnabled)) {
                    cb.Checked = IsStandardVehicleOptGroup(s.GroupId);
                } else {
                    cb.Checked = s.State == OptimizationGroupState.Enabled;
                }
            }
            optChecksInitialized = true;
        }

        private void RefreshOptimizeStatus()
        {
            RefreshOptimizeStatus(false, false);
        }

        private void RefreshOptimizeStatus(bool syncCheckboxes, bool resetOptInOnRestore)
        {
            OptimizationGroupStatus[] statuses = optimizer.GetGroupStatuses();
            BackupInspection backupInfo = optimizer.InspectBackup();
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
            if (!optChecksInitialized || syncCheckboxes) {
                SyncOptimizeCheckboxes(statuses, backupInfo, !optChecksInitialized || resetOptInOnRestore, resetOptInOnRestore);
            }
            optRestore.Enabled = !Busy && backupInfo.Health != BackupHealth.None;
            UpdateDeployRestoreOptCheckbox();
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
            bool hasPending = false;
            try {
                hasPending = optimizer.HasPendingSyncChanges(selected);
            }
            catch (Exception) {
                hasPending = selected.Count > 0;
            }
            if (selected.Count == 0 && !hasPending) {
                lastOptStatusKey = "OptNoneSelected";
                lastOptError = true;
                RefreshOptimizeStatus(false, false);
                RenderOptimizeFeedback();
                return;
            }
            bool syncedOk = false;
            try {
                int changed = optimizer.SyncGroups(selected);
                lastOptStatusKey = selected.Count == 0 ? "OptRestored" : "OptApplied";
                lastOptCount = changed;
                lastOptError = false;
                syncedOk = true;
            }
            catch (Exception ex) {
                CaptureOptimizeError(ex);
            }
            RefreshOptimizeStatus(syncedOk, false);
            RenderOptimizeFeedback();
            RenderWorkbenchSummary();
            UpdateActionButtonsEnabled();
        }

        private bool ConfirmCorruptBackupReset()
        {
            if (AutoConfirmCorruptBackupResetForTest) return true;
            DialogResult dr = MessageBox.Show(
                this,
                InstallerText.Get("OptCorruptResetConfirm"),
                InstallerText.Get("Title"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            return dr == DialogResult.Yes;
        }

        private void ExecuteOptimizeRestore()
        {
            if (Busy) return;
            bool resetIfCorrupt = false;
            BackupInspection backupInfo = optimizer.InspectBackup();
            if (backupInfo.Health == BackupHealth.Corrupt) {
                if (!ConfirmCorruptBackupReset()) return;
                resetIfCorrupt = true;
            }
            bool restoredOk = false;
            try {
                int restored = optimizer.RestoreAll(resetIfCorrupt);
                lastOptStatusKey = "OptRestored";
                lastOptCount = restored;
                lastOptError = false;
                restoredOk = true;
            }
            catch (Exception ex) {
                CaptureOptimizeError(ex);
            }
            RefreshOptimizeStatus(restoredOk, restoredOk);
            RenderOptimizeFeedback();
            RenderWorkbenchSummary();
            UpdateActionButtonsEnabled();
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
                dlg.Multiselect = true;
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.FileNames != null && dlg.FileNames.Length > 0) {
                    InspectPackageFiles(dlg.FileNames);
                }
            }
        }

        private void PasteIntoVerify()
        {
            if (Busy) return;
            try {
                if (Clipboard.ContainsFileDropList()) {
                    StringCollection col = Clipboard.GetFileDropList();
                    if (col != null && col.Count > 0) {
                        string[] paths = new string[col.Count];
                        col.CopyTo(paths, 0);
                        InspectPackageFiles(paths);
                        return;
                    }
                }
                if (Clipboard.ContainsText()) {
                    string text = Clipboard.GetText();
                    if (!String.IsNullOrWhiteSpace(text)) {
                        suppressVerifyInputChange = true;
                        try { verifyInputBox.Text = text; }
                        finally { suppressVerifyInputChange = false; }
                        verifyShowingFileBanner = false;
                        lastInspectedFilePaths = null;
                        RunTextInspection();
                    }
                }
            }
            catch (Exception) { }
        }

        private void InspectPackageFiles(string[] filePaths)
        {
            if (filePaths == null || filePaths.Length == 0) return;
            string expectedVin = verifyVinBox.Text == null ? "" : verifyVinBox.Text.Trim();
            lastInspectedFilePaths = filePaths;
            long totalLen = 0;
            int displayLimit = Math.Min(filePaths.Length, 12);
            int statLimit = Math.Min(filePaths.Length, PackageInspector.MaxZipEntriesFsc);
            List<string> names = new List<string>(displayLimit);
            for (int i = 0; i < statLimit; i++) {
                try {
                    FileInfo fi = new FileInfo(filePaths[i]);
                    if (i < displayLimit) names.Add(fi.Name);
                    if (fi.Exists && (fi.Attributes & FileAttributes.ReparsePoint) == 0) totalLen += fi.Length;
                }
                catch (Exception) {
                    if (i < displayLimit) names.Add(Path.GetFileName(filePaths[i] ?? ""));
                }
            }
            string bannerNames = String.Join(", ", names.ToArray());
            if (filePaths.Length > displayLimit) {
                bannerNames += String.Format(CultureInfo.InvariantCulture, InstallerText.Get("PkgMoreCount"), filePaths.Length - displayLimit);
            }
            suppressVerifyInputChange = true;
            try {
                verifyInputBox.Text = InstallerText.Get("VerifyFileTag") + bannerNames + " (" + FormatBytes(totalLen) + ")";
                verifyShowingFileBanner = true;
            }
            finally {
                suppressVerifyInputChange = false;
            }

            try {
                if (filePaths.Length == 1) {
                    lastInspectReport = PackageInspector.InspectFile(filePaths[0], expectedVin);
                } else {
                    byte[] bundleZip;
                    InspectedNotice failNotice;
                    if (!TryPackFilesInMemoryZip(filePaths, out bundleZip, out failNotice)) {
                        InspectedPackageReport failReport = new InspectedPackageReport();
                        failReport.SourceName = "bundle.zip";
                        failReport.ErrorItems.Add(failNotice);
                        failReport.Errors.Add(failNotice.DefaultMessage);
                        lastInspectReport = failReport;
                    } else {
                        lastInspectReport = PackageInspector.InspectBytes(bundleZip, "bundle.zip", expectedVin);
                    }
                }
            }
            catch (Exception) {
                lastInspectedFilePaths = null;
                verifyShowingFileBanner = false;
                InspectedPackageReport err = new InspectedPackageReport();
                err.ErrorItems.Add(new InspectedNotice("ErrPkgReadFail", InstallerText.Get("ErrPkgReadFail")));
                err.Errors.Add(InstallerText.Get("ErrPkgReadFail"));
                lastInspectReport = err;
            }
            RenderInspectResult();
        }

        private static bool TryPackFilesInMemoryZip(string[] filePaths, out byte[] zipBytes, out InspectedNotice failureNotice)
        {
            zipBytes = null;
            failureNotice = null;
            if (filePaths.Length > PackageInspector.MaxZipEntriesFsc) {
                failureNotice = new InspectedNotice("ErrPkgZipTooMany", "ZIP archive exceeds maximum entry count.", PackageInspector.MaxZipEntriesFsc.ToString(CultureInfo.InvariantCulture));
                return false;
            }
            long cumulativeBytes = 0;
            byte[] buffer = new byte[65536];
            using (MemoryStream ms = new MemoryStream()) {
                using (ZipArchive za = new ZipArchive(ms, ZipArchiveMode.Create, true)) {
                    HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < filePaths.Length; i++) {
                        string rawPath = filePaths[i];
                        if (String.IsNullOrWhiteSpace(rawPath)) {
                            failureNotice = new InspectedNotice("ErrPkgPathEmpty", "File path is empty.");
                            return false;
                        }
                        string full;
                        try {
                            full = Path.GetFullPath(rawPath);
                        }
                        catch (Exception) {
                            failureNotice = new InspectedNotice("ErrPkgPathInvalid", "Invalid file path.");
                            return false;
                        }
                        try {
                            WorkbenchStorage.RejectReparseAncestors(full);
                        }
                        catch (InvalidDataException) {
                            failureNotice = new InspectedNotice("ErrPkgReparse", "Cannot inspect files through symbolic links or junctions.");
                            return false;
                        }
                        FileInfo fi = new FileInfo(full);
                        if (!fi.Exists) {
                            failureNotice = new InspectedNotice("ErrPkgNotFound", "File not found.", Path.GetFileName(full));
                            return false;
                        }
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) {
                            failureNotice = new InspectedNotice("ErrPkgReparse", "Cannot inspect files through symbolic links or junctions.");
                            return false;
                        }
                        long declaredLen = fi.Length;
                        if (declaredLen <= 0) {
                            failureNotice = new InspectedNotice("ErrPkgEmpty", "File is empty.");
                            return false;
                        }
                        if (declaredLen > PackageInspector.MaxPayloadBytes) {
                            failureNotice = new InspectedNotice("ErrPkgZipEntryTooLarge", "ZIP entry exceeds the 16 MB limit.", fi.Name);
                            return false;
                        }
                        if (cumulativeBytes + declaredLen > PackageInspector.MaxZipTotalNcdFscBytes) {
                            failureNotice = new InspectedNotice("ErrPkgZipTotalTooLarge", "ZIP uncompressed total size exceeds limit.", "32");
                            return false;
                        }
                        string name = fi.Name;
                        if (!used.Add(name)) {
                            name = i.ToString(CultureInfo.InvariantCulture) + "_" + name;
                            used.Add(name);
                        }
                        ZipArchiveEntry entry = za.CreateEntry(name);
                        long entryBytes = 0;
                        using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (Stream es = entry.Open()) {
                            int read;
                            while ((read = fs.Read(buffer, 0, buffer.Length)) > 0) {
                                entryBytes += read;
                                cumulativeBytes += read;
                                if (entryBytes > PackageInspector.MaxPayloadBytes) {
                                    failureNotice = new InspectedNotice("ErrPkgZipEntryTooLarge", "ZIP entry exceeds the 16 MB limit.", fi.Name);
                                    return false;
                                }
                                if (cumulativeBytes > PackageInspector.MaxZipTotalNcdFscBytes) {
                                    failureNotice = new InspectedNotice("ErrPkgZipTotalTooLarge", "ZIP uncompressed total size exceeds limit.", "32");
                                    return false;
                                }
                                es.Write(buffer, 0, read);
                                if (ms.Length > PackageInspector.MaxPayloadBytes) {
                                    failureNotice = new InspectedNotice("ErrPkgTooLarge", "Payload exceeds the 16 MB limit.");
                                    return false;
                                }
                            }
                        }
                    }
                }
                if (ms.Length > PackageInspector.MaxPayloadBytes) {
                    failureNotice = new InspectedNotice("ErrPkgTooLarge", "Payload exceeds the 16 MB limit.");
                    return false;
                }
                zipBytes = ms.ToArray();
                return true;
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024.0) return kb.ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (kb / 1024.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        }

        private void RunTextInspection()
        {
            if (verifyShowingFileBanner && lastInspectedFilePaths != null && lastInspectedFilePaths.Length > 0) {
                InspectPackageFiles(lastInspectedFilePaths);
                return;
            }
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
            verifySaveBagBtn.Enabled = !Busy && lastInspectReport != null && lastInspectReport.IsValid && lastInspectReport.Kind != InspectedPackageKind.IbacActivationCode;
            if (lastInspectReport == null) {
                verifyBadgeLabel.Text = "";
                verifyBadgeLabel.ForeColor = TextMuted;
                verifySumKindVal.Text = "—";
                verifySumKindVal.ForeColor = TextMuted;
                verifySumVinVal.Text = "—";
                verifySumVinVal.ForeColor = TextMuted;
                verifySumCertVal.Text = "—";
                verifySumCertVal.ForeColor = TextMuted;
                toolTip.SetToolTip(verifySumKindVal, String.Empty);
                toolTip.SetToolTip(verifySumVinVal, String.Empty);
                toolTip.SetToolTip(verifySumCertVal, String.Empty);
                verifyResultBox.Text = InstallerText.Get("VerifyEmpty");
                return;
            }
            verifyBadgeLabel.Text = InstallerText.Get(lastInspectReport.IsValid ? "VerifyPass" : "VerifyFail");
            verifyBadgeLabel.ForeColor = lastInspectReport.IsValid ? StatusGreen : StatusRed;

            verifySumKindVal.Text = InstallerText.Get("PkgKind_" + lastInspectReport.Kind.ToString(), lastInspectReport.Kind.ToString());
            verifySumKindVal.ForeColor = lastInspectReport.IsValid ? TextPrimary : StatusRed;

            if (!String.IsNullOrEmpty(lastInspectReport.Vin)) {
                string vinText = lastInspectReport.Vin;
                if (lastInspectReport.VinMatched.HasValue) {
                    vinText += " (" + InstallerText.Get(lastInspectReport.VinMatched.Value ? "PkgVinMatch" : "PkgVinMismatch") + ")";
                    verifySumVinVal.ForeColor = lastInspectReport.VinMatched.Value ? StatusGreen : StatusRed;
                } else {
                    verifySumVinVal.ForeColor = TextPrimary;
                }
                verifySumVinVal.Text = vinText;
            } else {
                verifySumVinVal.Text = "—";
                verifySumVinVal.ForeColor = TextMuted;
            }

            if (lastInspectReport.Certificates.Count > 0 || lastInspectReport.CertValidity != CertValidityState.NotApplicable) {
                verifySumCertVal.Text = InstallerText.Get("PkgCert_" + lastInspectReport.CertValidity.ToString(), lastInspectReport.CertValidity.ToString());
                verifySumCertVal.ForeColor = lastInspectReport.CertValidity == CertValidityState.Valid ? StatusGreen :
                    (lastInspectReport.CertValidity == CertValidityState.ExpiringSoon ? StatusAmber : StatusRed);
            } else {
                verifySumCertVal.Text = InstallerText.Get("PkgCert_NotApplicable");
                verifySumCertVal.ForeColor = TextMuted;
            }
            toolTip.SetToolTip(verifySumKindVal, verifySumKindVal.Text);
            toolTip.SetToolTip(verifySumVinVal, verifySumVinVal.Text);
            toolTip.SetToolTip(verifySumCertVal, verifySumCertVal.Text);

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lastInspectReport.ErrorItems.Count; i++) {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append("[!] ").Append(InstallerText.Get("PkgLabelErrors")).Append(": ").Append(FormatInspectedNotice(lastInspectReport.ErrorItems[i]));
            }
            for (int i = 0; i < lastInspectReport.WarningItems.Count; i++) {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append("[!] ").Append(InstallerText.Get("PkgLabelWarnings")).Append(": ").Append(FormatInspectedNotice(lastInspectReport.WarningItems[i]));
            }

            if (sb.Length > 0) sb.AppendLine();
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
                    sb.Append(FormatInspectTargetId(lastInspectReport.Kind, lastInspectReport.TargetIds[i]));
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
            verifyResultBox.Text = sb.ToString();
        }

        private static string FormatInspectTargetId(InspectedPackageKind kind, string rawTarget)
        {
            if (String.IsNullOrEmpty(rawTarget)) return "";
            if (kind == InspectedPackageKind.IbacActivationCode && rawTarget.StartsWith("Order ", StringComparison.Ordinal)) {
                int vIdx = rawTarget.IndexOf(" (v", StringComparison.Ordinal);
                if (vIdx > 6 && rawTarget.EndsWith(")", StringComparison.Ordinal)) {
                    string orderCode = rawTarget.Substring(6, vIdx - 6);
                    string keyVer = rawTarget.Substring(vIdx + 3, rawTarget.Length - (vIdx + 3) - 1);
                    return String.Format(CultureInfo.InvariantCulture, InstallerText.Get("PkgIbacTarget"), orderCode, keyVer);
                }
            }
            return rawTarget;
        }

        private static string FormatCertRole(string role)
        {
            if (String.IsNullOrEmpty(role)) return "";
            if (role == "leaf" || role == "pem" || role == "x509" || role == "fsc" || role == "ibac") {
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
                Font = MakeFont(Font, FontStyle.Bold),
                UseMnemonic = false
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
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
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
            headerMinimize.Enabled = enabled;
            headerClose.Enabled = enabled;
            browse.Enabled = enabled;
            for (int i = 0; i < 5; i++) tabButtons[i].Enabled = enabled;
            for (int i = 0; i < 4; i++) if (extSubButtons[i] != null) extSubButtons[i].Enabled = enabled;
            launchIstaBtn.Enabled = enabled;
            bagAddBtn.Enabled = enabled;
            bagPasteBtn.Enabled = enabled;
            bagOpenDirBtn.Enabled = enabled;
            optApply.Enabled = enabled;
            optRestore.Enabled = enabled && optimizer.InspectBackup().Health != BackupHealth.None;
            watchBrowseBtn.Enabled = enabled;
            watchOpenBtn.Enabled = enabled;
            preset5mBtn.Enabled = enabled;
            preset10mBtn.Enabled = enabled;
            preset30mBtn.Enabled = enabled;
            verifyOpenBtn.Enabled = enabled;
            verifyInspectBtn.Enabled = enabled;
            verifySaveBagBtn.Enabled = enabled && lastInspectReport != null && lastInspectReport.IsValid && lastInspectReport.Kind != InspectedPackageKind.IbacActivationCode;
            chkDeployIncludeOpt.Enabled = enabled;
            chkDeployCreateShortcut.Enabled = enabled;
            UpdateDeployRestoreOptCheckbox();
            UpdateBagActionButtons();
            UpdateToolsActionButtons();
            if (!enabled) {
                install.Enabled = false;
                restore.Enabled = false;
            } else {
                UpdateActionButtonsEnabled();
            }
        }

        internal void Start(string action)
        {
            if (Busy) return;
            if (action != "Revert" && engine == null) return;

            bool revertWantRestoreOpt = false;
            bool revertResetCorruptOpt = false;
            string revertTargetRoot = selectedRoot;

            if (action == "Revert") {
                bool wantRestoreOpt = chkDeployRestoreOpt != null && chkDeployRestoreOpt.Checked;
                bool resetCorruptOpt = false;
                if (wantRestoreOpt) {
                    BackupInspection preBk = optimizer.InspectBackup();
                    bool hasVciOrSdpBk = vciManager.InspectBackup().Health != BackupHealth.None || sdpManager.InspectBackup().Health != BackupHealth.None;
                    if (preBk.Health == BackupHealth.None && !hasVciOrSdpBk) {
                        wantRestoreOpt = false;
                    } else if (preBk.Health == BackupHealth.Corrupt) {
                        if (!ConfirmCorruptBackupReset()) {
                            CaptureOptimizeError(new OptimizationBackupCorruptException("Corrupt optimization backup."));
                            RefreshOptimizeStatus(false, false);
                            RenderOptimizeFeedback();
                            status.ForeColor = StatusRed;
                            status.Text = InstallerText.Get(lastOptStatusKey);
                            UpdateActionButtonsEnabled();
                            return;
                        }
                        resetCorruptOpt = true;
                    }
                }

                bool needDllRevert = engine != null && LastResult != null && LastResult.canRestore;
                bool canSkipDllRevert = engine == null || IsConfirmedUnpatchedState(LastResult);
                if (!needDllRevert && !canSkipDllRevert) {
                    return;
                }
                bool hasOwnedArtifacts = !String.IsNullOrEmpty(selectedRoot) && ShortcutCreator.HasOwnedArtifacts(selectedRoot);
                if (!needDllRevert && !wantRestoreOpt && !hasOwnedArtifacts) {
                    return;
                }

                if (!needDllRevert) {
                    if (wantRestoreOpt) {
                        if (!TryRestoreCompositeEnvConfigs(resetCorruptOpt)) {
                            status.ForeColor = StatusRed;
                            status.Text = InstallerText.Get(lastOptStatusKey);
                            UpdateActionButtonsEnabled();
                            return;
                        }
                    }

                    if (!String.IsNullOrEmpty(selectedRoot)) {
                        try { ShortcutCreator.CleanupOwnedArtifacts(selectedRoot); }
                        catch (Exception) { }
                    }

                    if (LastResult != null) {
                        LastResult = new OperationResult {
                            ok = true,
                            status = "Reverted",
                            canInstall = engine != null,
                            canRestore = false,
                            message = InstallerText.Get("StatusReverted"),
                            messageKey = "StatusReverted",
                            error = "",
                            istaVersion = LastResult.istaVersion,
                            modules = LastResult.modules
                        };
                    }
                    RenderResult(LastResult);
                    UpdateActionButtonsEnabled();
                    return;
                }

                revertWantRestoreOpt = wantRestoreOpt;
                revertResetCorruptOpt = resetCorruptOpt;
            }

            bool wasUnpatched = LastResult == null || LastResult.canInstall;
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
                if (e.Error == null) {
                    LastResult = (OperationResult)e.Result;
                } else {
                    LastResult = OperationResult.Failure(InstallerText.Get("ErrGeneric"), "ErrGeneric");
                    LastResult.error = e.Error.Message;
                }

                if (LastResult != null && LastResult.ok && (LastResult.status == "Applied" || LastResult.status == "AlreadyApplied" || LastResult.status == "UpgradeReady")) {
                    EnsureWorkbenchStorageIfNeeded(true);
                }

                bool optSyncFailed = false;
                if (action == "Apply" && LastResult != null && LastResult.ok) {
                    string exeSelf = ExecutablePathOverrideForTest ?? Assembly.GetExecutingAssembly().Location;
                    if (!String.IsNullOrEmpty(selectedRoot)) {
                        try { ShortcutCreator.DeployWorkbenchBinary(selectedRoot, exeSelf); }
                        catch (Exception) { }
                    }
                    if (chkDeployCreateShortcut.Checked) {
                        if (!String.IsNullOrEmpty(selectedRoot)) {
                            ShortcutCreator.TryCreateOwnedWorkbenchShortcut(selectedRoot, exeSelf, InstallerText.Get("Title"));
                        } else {
                            ShortcutCreator.TryCreateWorkbenchShortcut(exeSelf, InstallerText.Get("Title"));
                        }
                    }
                    if (chkDeployIncludeOpt.Checked) {
                        try {
                            int appliedCount = optimizer.ApplyGroups(IstaOptimizer.StandardVehicleGroups);
                            lastOptStatusKey = "OptApplied";
                            lastOptCount = appliedCount;
                            lastOptError = false;
                        }
                        catch (Exception ex) {
                            optSyncFailed = true;
                            CaptureOptimizeError(ex);
                        }
                        RefreshOptimizeStatus(!optSyncFailed, false);
                        RenderOptimizeFeedback();
                    }
                } else if (action == "Revert" && LastResult != null && LastResult.ok) {
                    if (!String.IsNullOrEmpty(revertTargetRoot)) {
                        try { ShortcutCreator.CleanupOwnedArtifacts(revertTargetRoot); }
                        catch (Exception) { }
                    }
                    if (revertWantRestoreOpt) {
                        if (!TryRestoreCompositeEnvConfigs(revertResetCorruptOpt)) {
                            optSyncFailed = true;
                        }
                    }
                }

                SetInteractiveButtonsEnabled(true);
                RenderResult(LastResult);
                if (optSyncFailed) {
                    status.ForeColor = StatusRed;
                    status.Text = InstallerText.Get(lastOptStatusKey);
                }
                UpdateActionButtonsEnabled();

                if (action == "Inspect" && !initialInspectDone) {
                    initialInspectDone = true;
                    if (!userSelectedTab && (LastResult == null || !LastResult.ok || LastResult.canInstall)) {
                        SelectTabInternal(2);
                    }
                } else if (action == "Apply" && LastResult != null && LastResult.ok && wasUnpatched && !optSyncFailed) {
                    SelectTabInternal(0);
                }

                worker.Dispose();
            };
            worker.RunWorkerAsync();
        }

        private void RenderResult(OperationResult res)
        {
            UpdatePatchPrimaryButtonText();
            UpdateDeployRestoreOptCheckbox();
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
            status.ForeColor = res.ok ? (res.status == "UpgradeReady" ? StatusAmber : StatusGreen) : StatusRed;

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
            UpdateActionButtonsEnabled();
        }

        private bool TryRestoreCompositeEnvConfigs(bool resetCorruptOpt)
        {
            bool allOk = true;
            if (optimizer.InspectBackup().Health != BackupHealth.None) {
                try {
                    int restoredCount = optimizer.RestoreAll(resetCorruptOpt);
                    lastOptStatusKey = "OptRestored";
                    lastOptCount = restoredCount;
                    lastOptError = false;
                }
                catch (Exception ex) {
                    allOk = false;
                    CaptureOptimizeError(ex);
                }
                RefreshOptimizeStatus(allOk, allOk);
                RenderOptimizeFeedback();
            }

            if (vciManager.InspectBackup().Health != BackupHealth.None) {
                try {
                    int vciRestored = vciManager.RestoreAll();
                    lastVciStatusKey = "VciRestored";
                    lastVciRestoreCount = vciRestored;
                    lastVciError = false;
                    InspectVciEnvironment(false);
                }
                catch (Exception ex) {
                    allOk = false;
                    CaptureVciError(ex);
                    lastOptStatusKey = lastVciStatusKey;
                    lastOptError = true;
                    RenderVciStatus();
                }
            }

            if (sdpManager.InspectBackup().Health != BackupHealth.None) {
                try {
                    sdpManager.RestoreMount();
                    lastSdpMountStatusKey = "SdpRestored";
                    lastSdpMountError = false;
                    ScanSdpDatabase(false);
                }
                catch (Exception ex) {
                    allOk = false;
                    CaptureSdpMountError(ex);
                    lastOptStatusKey = lastSdpMountStatusKey;
                    lastOptError = true;
                    RenderSdpMountStatus();
                }
            }

            UpdateDeployRestoreOptCheckbox();
            UpdateToolsActionButtons();
            return allOk;
        }

        private Panel BuildToolsTab()
        {
            Panel toolsRoot = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel extOuter = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = SPad(18, 10, 18, 10), Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
            extOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
            extOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, S(8)));
            extOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel subStripWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = Padding.Empty };
            TableLayoutPanel subStrip = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.White };
            subStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int c = 0; c < 4; c++) {
                subStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            }
            for (int t = 0; t < 4; t++) {
                int idx = t;
                Panel cell = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = Padding.Empty };
                Panel ind = new Panel { Dock = DockStyle.Bottom, Height = Math.Max(2, S(2)), BackColor = DividerGray, Margin = Padding.Empty };
                Button btn = new Button {
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.White,
                    ForeColor = TextMuted,
                    Font = MakeFont(Font, FontStyle.Bold),
                    Margin = Padding.Empty,
                    TabStop = true
                };
                btn.FlatAppearance.BorderSize = 0;
                btn.FlatAppearance.MouseOverBackColor = CanvasGray;
                btn.FlatAppearance.MouseDownBackColor = DividerGray;
                btn.Click += delegate { if (!Busy) SelectExtSubTab(idx); };
                cell.Controls.Add(btn);
                cell.Controls.Add(ind);
                extSubButtons[idx] = btn;
                extSubIndicators[idx] = ind;
                subStrip.Controls.Add(cell, idx, 0);
            }
            subStripWrap.Controls.Add(subStrip);
            extOuter.Controls.Add(subStripWrap, 0, 0);
            extOuter.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            Panel subHost = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty, Padding = Padding.Empty };
            extSubPanels[0] = BuildVciSubtab();
            extSubPanels[1] = BuildSdpSubtab();
            extSubPanels[2] = BuildVoSubtab();
            extSubPanels[3] = BuildRescueSubtab();
            for (int i = 0; i < 4; i++) {
                subHost.Controls.Add(extSubPanels[i]);
            }
            extOuter.Controls.Add(subHost, 0, 2);
            toolsRoot.Controls.Add(extOuter);
            return toolsRoot;
        }

        private Panel BuildVciSubtab()
        {
            Panel root = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty };
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(168)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(8)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));

            Panel envCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 10), Margin = Padding.Empty };
            TableLayoutPanel envGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            envGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            envGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TableLayoutPanel envHdr = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            envHdr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            envHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            envHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            vciEnvTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            vciActiveModeBadge = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = PrimaryBlue, TextAlign = ContentAlignment.MiddleRight };
            envHdr.Controls.Add(vciEnvTitleLabel, 0, 0);
            envHdr.Controls.Add(vciActiveModeBadge, 1, 0);
            envGrid.Controls.Add(envHdr, 0, 0);

            Panel envBoxWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 6, 0, 0), Padding = SPad(8, 6, 8, 6) };
            vciEnvSummaryBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            envBoxWrap.Controls.Add(vciEnvSummaryBox);
            envGrid.Controls.Add(envBoxWrap, 0, 1);
            envCard.Controls.Add(envGrid);
            layout.Controls.Add(envCard, 0, 0);
            layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            Panel cfgCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 8), Margin = Padding.Empty };
            TableLayoutPanel cfgGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            cfgGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));
            cfgGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            cfgGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(32)));
            cfgGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(32)));
            cfgGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            vciModeLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            cfgGrid.Controls.Add(vciModeLabel, 0, 0);

            TableLayoutPanel modeRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            modeRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int c = 0; c < 4; c++) modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            vciRadEnet = new RadioButton { Dock = DockStyle.Fill, Margin = Padding.Empty, Text = "ENET", Checked = true, ForeColor = TextPrimary, Font = MakeFont(Font, FontStyle.Bold) };
            vciRadIcom = new RadioButton { Dock = DockStyle.Fill, Margin = Padding.Empty, Text = "ICOM", ForeColor = TextPrimary, Font = MakeFont(Font, FontStyle.Bold) };
            vciRadDcan = new RadioButton { Dock = DockStyle.Fill, Margin = Padding.Empty, Text = "DCAN", ForeColor = TextPrimary, Font = MakeFont(Font, FontStyle.Bold) };
            vciRadJ2534 = new RadioButton { Dock = DockStyle.Fill, Margin = Padding.Empty, Text = "J2534", ForeColor = TextPrimary, Font = MakeFont(Font, FontStyle.Bold) };
            EventHandler modeChanged = delegate { UpdateVciInputStates(); };
            vciRadEnet.CheckedChanged += modeChanged;
            vciRadIcom.CheckedChanged += modeChanged;
            vciRadDcan.CheckedChanged += modeChanged;
            vciRadJ2534.CheckedChanged += modeChanged;
            modeRow.Controls.Add(vciRadEnet, 0, 0);
            modeRow.Controls.Add(vciRadIcom, 1, 0);
            modeRow.Controls.Add(vciRadDcan, 2, 0);
            modeRow.Controls.Add(vciRadJ2534, 3, 0);
            cfgGrid.Controls.Add(modeRow, 0, 1);

            TableLayoutPanel icomRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            icomRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            icomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(102)));
            icomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            icomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            icomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(86)));
            vciHostLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            Panel hostWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 3, 8, 3), Padding = SPad(6, 4, 6, 2) };
            vciIcomHostBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, Font = MakeFont("Consolas", 9f, FontStyle.Regular) };
            hostWrap.Controls.Add(vciIcomHostBox);
            vciPortLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            Panel portWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 3, 0, 3), Padding = SPad(6, 4, 6, 2) };
            vciIcomPortBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, MaxLength = 5, Font = MakeFont("Consolas", 9f, FontStyle.Regular) };
            vciIcomPortBox.KeyPress += delegate(object s, KeyPressEventArgs e) { if (!Char.IsControl(e.KeyChar) && !Char.IsDigit(e.KeyChar)) e.Handled = true; };
            portWrap.Controls.Add(vciIcomPortBox);
            icomRow.Controls.Add(vciHostLabel, 0, 0);
            icomRow.Controls.Add(hostWrap, 1, 0);
            icomRow.Controls.Add(vciPortLabel, 2, 0);
            icomRow.Controls.Add(portWrap, 3, 0);
            cfgGrid.Controls.Add(icomRow, 0, 2);

            TableLayoutPanel dcanRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            dcanRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dcanRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(102)));
            dcanRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(130)));
            dcanRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            vciComLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            vciDcanComBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, BackColor = CanvasGray, ForeColor = TextPrimary, Font = MakeFont("Consolas", 9f, FontStyle.Regular), Margin = SPad(0, 3, 0, 2) };
            dcanRow.Controls.Add(vciComLabel, 0, 0);
            dcanRow.Controls.Add(vciDcanComBox, 1, 0);
            dcanRow.Controls.Add(new Panel { Dock = DockStyle.Fill }, 2, 0);
            cfgGrid.Controls.Add(dcanRow, 0, 3);

            vciSuppressLossChk = new CheckBox { Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = TextPrimary };
            cfgGrid.Controls.Add(vciSuppressLossChk, 0, 4);
            cfgCard.Controls.Add(cfgGrid);
            layout.Controls.Add(cfgCard, 0, 2);

            vciStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            layout.Controls.Add(vciStatusLabel, 0, 3);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(92)));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(92)));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(98)));
            vciCheckBtn = FlatButton("", false);
            vciCheckBtn.Margin = SPad(0, 0, 6, 0);
            vciCheckBtn.Click += delegate { InspectVciEnvironment(true); };
            vciRestoreBtn = FlatButton("", false);
            vciRestoreBtn.Margin = SPad(0, 0, 6, 0);
            vciRestoreBtn.Click += delegate { RestoreVciConfig(); };
            vciApplyBtn = FlatButton("", true);
            vciApplyBtn.Click += delegate { ApplyVciConfig(); };
            footer.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0);
            footer.Controls.Add(vciCheckBtn, 1, 0);
            footer.Controls.Add(vciRestoreBtn, 2, 0);
            footer.Controls.Add(vciApplyBtn, 3, 0);
            layout.Controls.Add(footer, 0, 4);

            root.Controls.Add(layout);
            UpdateVciInputStates();
            return root;
        }

        private Panel BuildSdpSubtab()
        {
            Panel root = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(168)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(8)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel mountCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 8), Margin = Padding.Empty };
            TableLayoutPanel mountGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            mountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            mountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));
            mountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            mountGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
            mountGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TableLayoutPanel hdr = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            hdr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            hdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            hdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            sdpStatusTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            sdpMountBadge = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight };
            hdr.Controls.Add(sdpStatusTitleLabel, 0, 0);
            hdr.Controls.Add(sdpMountBadge, 1, 0);
            mountGrid.Controls.Add(hdr, 0, 0);

            sdpActivePathLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular), TextAlign = ContentAlignment.MiddleLeft };
            sdpActivePathLabel.SizeChanged += delegate {
                if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)delegate { if (!IsDisposed) RenderSdpReport(); });
            };
            mountGrid.Controls.Add(sdpActivePathLabel, 0, 1);

            sdpStatsLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextPrimary, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            mountGrid.Controls.Add(sdpStatsLabel, 0, 2);

            TableLayoutPanel extRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = SPad(0, 2, 0, 2) };
            extRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            extRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            extRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(74)));
            extRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(92)));
            extRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(76)));
            Panel extWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 1, 6, 1), Padding = SPad(6, 5, 6, 3) };
            sdpExtPathBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            extWrap.Controls.Add(sdpExtPathBox);
            sdpBrowseBtn = FlatButton("", false, true);
            sdpBrowseBtn.Margin = SPad(0, 1, 6, 1);
            sdpBrowseBtn.Click += delegate { BrowseSdpFolder(); };
            sdpMountBtn = FlatButton("", true);
            sdpMountBtn.Margin = SPad(0, 1, 6, 1);
            sdpMountBtn.Click += delegate { MountSdpExternal(); };
            sdpRestoreBtn = FlatButton("", false, true);
            sdpRestoreBtn.Margin = SPad(0, 1, 0, 1);
            sdpRestoreBtn.Click += delegate { RestoreSdpMount(); };
            extRow.Controls.Add(extWrap, 0, 0);
            extRow.Controls.Add(sdpBrowseBtn, 1, 0);
            extRow.Controls.Add(sdpMountBtn, 2, 0);
            extRow.Controls.Add(sdpRestoreBtn, 3, 0);
            mountGrid.Controls.Add(extRow, 0, 3);

            sdpMountStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            mountGrid.Controls.Add(sdpMountStatusLabel, 0, 4);
            mountCard.Controls.Add(mountGrid);
            layout.Controls.Add(mountCard, 0, 0);
            layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray }, 0, 1);

            Panel checkCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 10), Margin = Padding.Empty };
            TableLayoutPanel checkGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            checkGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(32)));
            checkGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            checkGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TableLayoutPanel checkHdr = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            checkHdr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            checkHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            checkHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(106)));
            checkHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(94)));
            sdpCheckTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            sdpSelectPlanBtn = FlatButton("", true);
            sdpSelectPlanBtn.Margin = SPad(0, 1, 6, 1);
            sdpSelectPlanBtn.Click += delegate { SelectSdpPlanFileDialog(); };
            sdpExportBtn = FlatButton("", false, true);
            sdpExportBtn.Margin = SPad(0, 1, 0, 1);
            sdpExportBtn.Enabled = false;
            sdpExportBtn.Click += delegate { ExportSdpMissingReportDialog(); };
            checkHdr.Controls.Add(sdpCheckTitleLabel, 0, 0);
            checkHdr.Controls.Add(sdpSelectPlanBtn, 1, 0);
            checkHdr.Controls.Add(sdpExportBtn, 2, 0);
            checkGrid.Controls.Add(checkHdr, 0, 0);

            sdpCheckSummaryLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            checkGrid.Controls.Add(sdpCheckSummaryLabel, 0, 1);

            Panel resWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 4, 0, 0), Padding = SPad(8, 6, 8, 6) };
            sdpCheckResultBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            resWrap.Controls.Add(sdpCheckResultBox);
            checkGrid.Controls.Add(resWrap, 0, 2);
            checkCard.Controls.Add(checkGrid);
            layout.Controls.Add(checkCard, 0, 2);

            root.Controls.Add(layout);
            return root;
        }

        private Panel BuildVoSubtab()
        {
            Panel root = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));

            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 8), Margin = Padding.Empty };
            TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Margin = Padding.Empty };
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(32)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(20)));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(20)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(64)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));

            TableLayoutPanel topBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            topBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(116)));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(90)));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            voLoadBtn = FlatButton("", false, true);
            voLoadBtn.Margin = SPad(0, 1, 6, 1);
            voLoadBtn.Click += delegate { LoadVoFileDialog(); };
            voPasteBtn = FlatButton("", false, true);
            voPasteBtn.Margin = SPad(0, 1, 6, 1);
            voPasteBtn.Click += delegate { PasteVoFromClipboard(); };
            voFormatBadge = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
            topBar.Controls.Add(voLoadBtn, 0, 0);
            topBar.Controls.Add(voPasteBtn, 1, 0);
            topBar.Controls.Add(voFormatBadge, 2, 0);
            grid.Controls.Add(topBar, 0, 0);

            TableLayoutPanel row1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = SPad(0, 2, 0, 0) };
            row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(40)));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(156)));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(62)));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(78)));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label voVinLbl = new Label { Dock = DockStyle.Fill, Text = "VIN", Margin = Padding.Empty, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            voSeriesLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            voTypeKeyLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            voVinBox = CreateCompactMonoBox(17, true);
            voSeriesBox = CreateCompactMonoBox(4, true);
            voTypeKeyBox = CreateCompactMonoBox(4, true);
            row1.Controls.Add(voVinLbl, 0, 0);
            row1.Controls.Add(WrapInput(voVinBox, SPad(0, 2, 6, 2)), 1, 0);
            row1.Controls.Add(voSeriesLbl, 2, 0);
            row1.Controls.Add(WrapInput(voSeriesBox, SPad(0, 2, 6, 2)), 3, 0);
            row1.Controls.Add(voTypeKeyLbl, 4, 0);
            row1.Controls.Add(WrapInput(voTypeKeyBox, SPad(0, 2, 0, 2)), 5, 0);
            grid.Controls.Add(row1, 0, 1);

            TableLayoutPanel row2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = SPad(0, 2, 0, 0) };
            row2.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(68)));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(86)));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(90)));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            voDateLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            voPaintLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            voUpholLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            voDateBox = CreateCompactMonoBox(4, true);
            voPaintBox = CreateCompactMonoBox(4, true);
            voUpholBox = CreateCompactMonoBox(4, true);
            row2.Controls.Add(voDateLbl, 0, 0);
            row2.Controls.Add(WrapInput(voDateBox, SPad(0, 2, 6, 2)), 1, 0);
            row2.Controls.Add(voPaintLbl, 2, 0);
            row2.Controls.Add(WrapInput(voPaintBox, SPad(0, 2, 6, 2)), 3, 0);
            row2.Controls.Add(voUpholLbl, 4, 0);
            row2.Controls.Add(WrapInput(voUpholBox, SPad(0, 2, 0, 2)), 5, 0);
            grid.Controls.Add(row2, 0, 2);

            voSaLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            grid.Controls.Add(voSaLbl, 0, 3);

            Panel saWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 2, 0, 2), Padding = SPad(6, 4, 6, 4) };
            voSaBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            saWrap.Controls.Add(voSaBox);
            grid.Controls.Add(saWrap, 0, 4);

            TableLayoutPanel ewLblRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            ewLblRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ewLblRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            ewLblRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(8)));
            ewLblRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            voEWordLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            voHoWordLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            ewLblRow.Controls.Add(voEWordLbl, 0, 0);
            ewLblRow.Controls.Add(voHoWordLbl, 2, 0);
            grid.Controls.Add(ewLblRow, 0, 5);

            TableLayoutPanel ewRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = SPad(0, 2, 0, 2) };
            ewRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            ewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(8)));
            ewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            Panel eWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty, Padding = SPad(6, 4, 6, 4) };
            voEWordBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            eWrap.Controls.Add(voEWordBox);
            Panel hoWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = Padding.Empty, Padding = SPad(6, 4, 6, 4) };
            voHoWordBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, CharacterCasing = CharacterCasing.Upper, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            hoWrap.Controls.Add(voHoWordBox);
            ewRow.Controls.Add(eWrap, 0, 0);
            ewRow.Controls.Add(hoWrap, 2, 0);
            grid.Controls.Add(ewRow, 0, 6);

            voDiffSummaryLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            grid.Controls.Add(voDiffSummaryLabel, 0, 7);

            EventHandler onVoEdited = delegate { if (!suppressVoEditEvents) UpdateVoDiffDisplay(); };
            voVinBox.TextChanged += onVoEdited;
            voSeriesBox.TextChanged += onVoEdited;
            voTypeKeyBox.TextChanged += onVoEdited;
            voDateBox.TextChanged += onVoEdited;
            voPaintBox.TextChanged += onVoEdited;
            voUpholBox.TextChanged += onVoEdited;
            voSaBox.TextChanged += onVoEdited;
            voEWordBox.TextChanged += onVoEdited;
            voHoWordBox.TextChanged += onVoEdited;

            card.Controls.Add(grid);
            layout.Controls.Add(card, 0, 0);

            voStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            layout.Controls.Add(voStatusLabel, 0, 1);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(104)));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(104)));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(108)));
            voSaveEsysBtn = FlatButton("", false);
            voSaveEsysBtn.Margin = SPad(0, 0, 6, 0);
            voSaveEsysBtn.Click += delegate { ExportVoXmlDialog(false); };
            voSaveIstaBtn = FlatButton("", false);
            voSaveIstaBtn.Margin = SPad(0, 0, 6, 0);
            voSaveIstaBtn.Click += delegate { ExportVoXmlDialog(true); };
            voSaveBagBtn = FlatButton("", true);
            voSaveBagBtn.Click += delegate { SaveVoToBag(); };
            footer.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0);
            footer.Controls.Add(voSaveEsysBtn, 1, 0);
            footer.Controls.Add(voSaveIstaBtn, 2, 0);
            footer.Controls.Add(voSaveBagBtn, 3, 0);
            layout.Controls.Add(footer, 0, 2);

            root.Controls.Add(layout);
            return root;
        }

        private Panel BuildRescueSubtab()
        {
            Panel root = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Visible = false, Margin = Padding.Empty };
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(24)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));

            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = SPad(14, 10, 14, 8), Margin = Padding.Empty };
            TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Margin = Padding.Empty };
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(22)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(20)));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            rescueTitleLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            grid.Controls.Add(rescueTitleLabel, 0, 0);

            TableLayoutPanel r1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = SPad(0, 2, 0, 0) };
            r1.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            r1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(40)));
            r1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(156)));
            r1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            r1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(62)));
            r1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(78)));
            r1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label rVinLbl = new Label { Dock = DockStyle.Fill, Text = "VIN", Margin = Padding.Empty, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            rescueSeriesLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            rescueTypeKeyLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            rescueVinBox = CreateCompactMonoBox(17, true);
            rescueSeriesBox = CreateCompactMonoBox(4, true);
            rescueTypeKeyBox = CreateCompactMonoBox(4, true);
            r1.Controls.Add(rVinLbl, 0, 0);
            r1.Controls.Add(WrapInput(rescueVinBox, SPad(0, 2, 6, 2)), 1, 0);
            r1.Controls.Add(rescueSeriesLbl, 2, 0);
            r1.Controls.Add(WrapInput(rescueSeriesBox, SPad(0, 2, 6, 2)), 3, 0);
            r1.Controls.Add(rescueTypeKeyLbl, 4, 0);
            r1.Controls.Add(WrapInput(rescueTypeKeyBox, SPad(0, 2, 0, 2)), 5, 0);
            grid.Controls.Add(r1, 0, 1);

            TableLayoutPanel r2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = SPad(0, 2, 0, 0) };
            r2.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            r2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(112)));
            r2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            r2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(116)));
            r2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            rescueBuildILvlLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft };
            rescueTargetILvlLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Margin = SPad(0, 0, 4, 0) };
            rescueBuildILevelBox = CreateCompactMonoBox(16, true);
            rescueTargetILevelBox = CreateCompactMonoBox(16, true);
            r2.Controls.Add(rescueBuildILvlLbl, 0, 0);
            r2.Controls.Add(WrapInput(rescueBuildILevelBox, SPad(0, 2, 6, 2)), 1, 0);
            r2.Controls.Add(rescueTargetILvlLbl, 2, 0);
            r2.Controls.Add(WrapInput(rescueTargetILevelBox, SPad(0, 2, 0, 2)), 3, 0);
            grid.Controls.Add(r2, 0, 2);

            rescueEcuLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Regular), TextAlign = ContentAlignment.BottomLeft };
            grid.Controls.Add(rescueEcuLbl, 0, 3);

            rescueEcuBox = CreateCompactMonoBox(512, true);
            grid.Controls.Add(WrapInput(rescueEcuBox, SPad(0, 2, 0, 2)), 0, 4);

            TableLayoutPanel attachRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = SPad(0, 4, 0, 2) };
            attachRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            attachRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(94)));
            attachRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(74)));
            attachRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rescueAttachBtn = FlatButton("", false, true);
            rescueAttachBtn.Margin = SPad(0, 1, 6, 1);
            rescueAttachBtn.Click += delegate { AttachRescueXmlDialog(); };
            rescueClearAttachBtn = FlatButton("", false, true);
            rescueClearAttachBtn.Margin = SPad(0, 1, 8, 1);
            rescueClearAttachBtn.Enabled = false;
            rescueClearAttachBtn.Click += delegate { ClearRescueAttachments(); };
            rescueAttachLabel = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            attachRow.Controls.Add(rescueAttachBtn, 0, 0);
            attachRow.Controls.Add(rescueClearAttachBtn, 1, 0);
            attachRow.Controls.Add(rescueAttachLabel, 2, 0);
            grid.Controls.Add(attachRow, 0, 5);

            rescuePreviewLbl = new Label { Dock = DockStyle.Fill, ForeColor = TextMuted, Font = MakeFont(Font.FontFamily, 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            grid.Controls.Add(rescuePreviewLbl, 0, 6);

            Panel prevWrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = SPad(0, 2, 0, 0), Padding = SPad(8, 5, 8, 5) };
            rescuePreviewBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, BackColor = CanvasGray, ForeColor = TextPrimary, ScrollBars = ScrollBars.Vertical, Font = MakeFont("Consolas", 8.5f, FontStyle.Regular) };
            prevWrap.Controls.Add(rescuePreviewBox);
            grid.Controls.Add(prevWrap, 0, 7);

            EventHandler onRescueChanged = delegate { UpdateRescuePreview(); };
            rescueVinBox.TextChanged += onRescueChanged;
            rescueSeriesBox.TextChanged += onRescueChanged;
            rescueTypeKeyBox.TextChanged += onRescueChanged;
            rescueBuildILevelBox.TextChanged += onRescueChanged;
            rescueTargetILevelBox.TextChanged += onRescueChanged;
            rescueEcuBox.TextChanged += onRescueChanged;

            card.Controls.Add(grid);
            layout.Controls.Add(card, 0, 0);

            rescueStatusLabel = new Label { Dock = DockStyle.Fill, Font = MakeFont(Font, FontStyle.Bold), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            layout.Controls.Add(rescueStatusLabel, 0, 1);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(104)));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(108)));
            rescueExportBtn = FlatButton("", false);
            rescueExportBtn.Margin = SPad(0, 0, 6, 0);
            rescueExportBtn.Click += delegate { ExportRescueJsonDialog(); };
            rescueSaveBagBtn = FlatButton("", true);
            rescueSaveBagBtn.Click += delegate { SaveRescueToBag(); };
            footer.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0);
            footer.Controls.Add(rescueExportBtn, 1, 0);
            footer.Controls.Add(rescueSaveBagBtn, 2, 0);
            layout.Controls.Add(footer, 0, 2);

            root.Controls.Add(layout);
            return root;
        }

        private TextBox CreateCompactMonoBox(int maxLength, bool upper)
        {
            return new TextBox {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = CanvasGray,
                ForeColor = TextPrimary,
                MaxLength = maxLength,
                CharacterCasing = upper ? CharacterCasing.Upper : CharacterCasing.Normal,
                Font = MakeFont("Consolas", 8.5f, FontStyle.Regular)
            };
        }

        private Panel WrapInput(TextBox inner, Padding margin)
        {
            Panel wrap = new Panel { Dock = DockStyle.Fill, BackColor = CanvasGray, Margin = margin, Padding = SPad(6, 5, 6, 3) };
            wrap.Controls.Add(inner);
            return wrap;
        }

        internal void SelectExtSubTab(int subIndex)
        {
            if (subIndex < 0 || subIndex > 3) return;
            activeExtSubIndex = subIndex;
            for (int i = 0; i < 4; i++) {
                bool active = (i == subIndex);
                if (extSubPanels[i] != null) extSubPanels[i].Visible = active;
                if (extSubButtons[i] != null) extSubButtons[i].ForeColor = active ? PrimaryBlue : TextMuted;
                if (extSubIndicators[i] != null) extSubIndicators[i].BackColor = active ? PrimaryBlue : DividerGray;
            }
            if (activeTabIndex == 4) {
                if (extSubPanels[subIndex] != null) extSubPanels[subIndex].PerformLayout();
                if (subIndex == 0 && lastVciReport == null) InspectVciEnvironment(false);
                else if (subIndex == 1) {
                    if (lastSdpReport == null) ScanSdpDatabase(false);
                    else RenderSdpReport();
                }
            }
            UpdateToolsActionButtons();
        }

        private void ApplyToolsLocalization()
        {
            if (extSubButtons[0] == null) return;
            extSubButtons[0].Text = InstallerText.Get("TabExtVci");
            extSubButtons[1].Text = InstallerText.Get("TabExtSdp");
            extSubButtons[2].Text = InstallerText.Get("TabExtVo");
            extSubButtons[3].Text = InstallerText.Get("TabExtRescue");

            vciEnvTitleLabel.Text = InstallerText.Get("VciEnvTitle");
            vciModeLabel.Text = InstallerText.Get("VciModeLabel");
            vciHostLabel.Text = InstallerText.Get("VciHostLabel");
            vciPortLabel.Text = InstallerText.Get("VciPortLabel");
            vciComLabel.Text = InstallerText.Get("VciComLabel");
            vciSuppressLossChk.Text = InstallerText.Get("VciSuppressLoss");
            vciCheckBtn.Text = InstallerText.Get("VciCheckBtn");
            vciApplyBtn.Text = InstallerText.Get("VciApplyBtn");
            vciRestoreBtn.Text = InstallerText.Get("VciRestoreBtn");
            RenderVciReport();
            RenderVciStatus();

            sdpStatusTitleLabel.Text = InstallerText.Get("SdpStatusTitle");
            sdpBrowseBtn.Text = InstallerText.Get("SdpBrowseBtn");
            sdpMountBtn.Text = InstallerText.Get("SdpMountBtn");
            sdpRestoreBtn.Text = InstallerText.Get("SdpRestoreBtn");
            sdpCheckTitleLabel.Text = InstallerText.Get("SdpCheckTitle");
            sdpSelectPlanBtn.Text = InstallerText.Get("SdpSelectPlanBtn");
            sdpExportBtn.Text = InstallerText.Get("SdpExportBtn");
            RenderSdpReport();
            RenderSdpMountStatus();
            RenderSdpMissingCheck();

            voLoadBtn.Text = InstallerText.Get("VoLoadBtn");
            voPasteBtn.Text = InstallerText.Get("VoPasteBtn");
            voSeriesLbl.Text = InstallerText.Get("VoSeriesLbl");
            voTypeKeyLbl.Text = InstallerText.Get("VoTypeKeyLbl");
            voDateLbl.Text = InstallerText.Get("VoDateLbl");
            voPaintLbl.Text = InstallerText.Get("VoPaintLbl");
            voUpholLbl.Text = InstallerText.Get("VoUpholLbl");
            voSaLbl.Text = InstallerText.Get("VoSaLbl");
            voEWordLbl.Text = InstallerText.Get("VoEWordLbl");
            voHoWordLbl.Text = InstallerText.Get("VoHoWordLbl");
            voSaveBagBtn.Text = InstallerText.Get("VoSaveBagBtn");
            voSaveIstaBtn.Text = InstallerText.Get("VoSaveIstaBtn");
            voSaveEsysBtn.Text = InstallerText.Get("VoSaveEsysBtn");
            voFormatBadge.Text = FormatVoSourceFormat(lastVoSourceFormat);
            UpdateVoDiffDisplay();
            RenderVoStatus();

            rescueTitleLabel.Text = InstallerText.Get("RescueTitle");
            rescueSeriesLbl.Text = InstallerText.Get("VoSeriesLbl");
            rescueTypeKeyLbl.Text = InstallerText.Get("VoTypeKeyLbl");
            rescueBuildILvlLbl.Text = InstallerText.Get("RescueBuildILvlLbl");
            rescueTargetILvlLbl.Text = InstallerText.Get("RescueTargetILvlLbl");
            rescueEcuLbl.Text = InstallerText.Get("RescueEcuLbl");
            rescueAttachBtn.Text = InstallerText.Get("RescueAttachBtn");
            rescueClearAttachBtn.Text = InstallerText.Get("RescueClearAttachBtn");
            rescuePreviewLbl.Text = InstallerText.Get("RescuePreviewLbl");
            rescueSaveBagBtn.Text = InstallerText.Get("RescueSaveBagBtn");
            rescueExportBtn.Text = InstallerText.Get("RescueExportBtn");
            RenderRescueAttachmentLabel();
            UpdateRescuePreview();
            RenderRescueStatus();
            UpdateToolsActionButtons();
        }

        private void UpdateToolsActionButtons()
        {
            if (vciCheckBtn == null) return;
            bool enabled = !Busy;
            vciCheckBtn.Enabled = enabled;
            vciApplyBtn.Enabled = enabled;
            vciRestoreBtn.Enabled = enabled && vciManager.InspectBackup().Health != BackupHealth.None;
            sdpBrowseBtn.Enabled = enabled;
            sdpMountBtn.Enabled = enabled;
            sdpRestoreBtn.Enabled = enabled && sdpManager.InspectBackup().Health != BackupHealth.None;
            sdpSelectPlanBtn.Enabled = enabled;
            sdpExportBtn.Enabled = enabled && lastMissingSweReport != null;
            voLoadBtn.Enabled = enabled;
            voPasteBtn.Enabled = enabled;
            voSaveBagBtn.Enabled = enabled;
            voSaveIstaBtn.Enabled = enabled;
            voSaveEsysBtn.Enabled = enabled;
            rescueAttachBtn.Enabled = enabled;
            rescueClearAttachBtn.Enabled = enabled && (!String.IsNullOrEmpty(rescueAttachedFaXml) || !String.IsNullOrEmpty(rescueAttachedSvtXml));
            rescueSaveBagBtn.Enabled = enabled;
            rescueExportBtn.Enabled = enabled;
        }

        private void UpdateVciInputStates()
        {
            if (vciIcomHostBox == null) return;
            bool isIcom = vciRadIcom.Checked;
            bool isDcan = vciRadDcan.Checked;
            vciIcomHostBox.Enabled = isIcom;
            vciIcomPortBox.Enabled = isIcom;
            vciDcanComBox.Enabled = isDcan;
        }

        private void InspectVciEnvironment(bool showCheckedFeedback)
        {
            try {
                lastVciReport = vciManager.InspectEnvironment(selectedRoot);
                if (lastVciReport.ActiveMode == VciConnectionMode.Icom) vciRadIcom.Checked = true;
                else if (lastVciReport.ActiveMode == VciConnectionMode.Dcan) vciRadDcan.Checked = true;
                else if (lastVciReport.ActiveMode == VciConnectionMode.J2534) vciRadJ2534.Checked = true;
                else vciRadEnet.Checked = true;

                vciIcomHostBox.Text = lastVciReport.TcpRemoteHost ?? String.Empty;
                vciIcomPortBox.Text = lastVciReport.TcpPort.HasValue ? lastVciReport.TcpPort.Value.ToString(CultureInfo.InvariantCulture) : String.Empty;
                vciSuppressLossChk.Checked = lastVciReport.SuppressConnectionLossPopup;

                vciDcanComBox.BeginUpdate();
                vciDcanComBox.Items.Clear();
                for (int i = 0; i < lastVciReport.AvailableComPorts.Count; i++) {
                    vciDcanComBox.Items.Add(lastVciReport.AvailableComPorts[i]);
                }
                if (vciDcanComBox.Items.Count == 0) {
                    vciDcanComBox.Items.Add("COM1");
                    vciDcanComBox.Items.Add("COM2");
                }
                vciDcanComBox.EndUpdate();
                if (!String.IsNullOrWhiteSpace(lastVciReport.ObdComPort)) {
                    vciDcanComBox.Text = lastVciReport.ObdComPort.Trim().ToUpperInvariant();
                } else if (vciDcanComBox.Items.Count > 0) {
                    vciDcanComBox.SelectedIndex = 0;
                }

                if (showCheckedFeedback) {
                    lastVciStatusKey = "VciChecked";
                    lastVciError = false;
                }
            }
            catch (Exception ex) {
                CaptureVciError(ex);
            }
            UpdateVciInputStates();
            RenderVciReport();
            RenderVciStatus();
            UpdateToolsActionButtons();
        }

        private void RenderVciReport()
        {
            if (vciEnvSummaryBox == null) return;
            if (lastVciReport == null) {
                vciActiveModeBadge.Text = InstallerText.Get("VciModeUnknown");
                vciActiveModeBadge.ForeColor = TextMuted;
                vciEnvSummaryBox.Text = String.Empty;
                return;
            }
            string modeName = lastVciReport.ActiveMode == VciConnectionMode.Unknown
                ? InstallerText.Get("VciModeUnknown")
                : lastVciReport.ActiveMode.ToString().ToUpperInvariant();
            vciActiveModeBadge.Text = modeName;
            vciActiveModeBadge.ForeColor = lastVciReport.ActiveMode == VciConnectionMode.Unknown ? StatusAmber : PrimaryBlue;

            StringBuilder sb = new StringBuilder();
            string ifName = String.IsNullOrWhiteSpace(lastVciReport.EdiabasInterface) ? "—" : lastVciReport.EdiabasInterface;
            string iniTag = InstallerText.Get(lastVciReport.EdiabasIniExists ? "VciReadyTag" : "VciMissingTag");
            sb.AppendLine(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("VciEnvModeLine"), modeName, ifName, iniTag));

            List<string> nicSummaries = new List<string>();
            for (int i = 0; i < lastVciReport.EthernetAdapters.Count; i++) {
                EthernetAdapterInfo nic = lastVciReport.EthernetAdapters[i];
                string ips = nic.IPv4Addresses.Length > 0 ? String.Join("/", nic.IPv4Addresses) : "—";
                string tag = nic.HasApipaAddress ? " [APIPA]" : (nic.IsEnetReady ? " [UP]" : "");
                nicSummaries.Add(nic.Name + " (" + ips + ")" + tag);
            }
            string nicText = nicSummaries.Count > 0 ? String.Join("; ", nicSummaries.ToArray()) : InstallerText.Get("VciNoneDetected");
            sb.AppendLine(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("VciEnvNicLine"), nicText));

            string comText = lastVciReport.AvailableComPorts.Count > 0
                ? String.Join(", ", ToStringArray(lastVciReport.AvailableComPorts))
                : InstallerText.Get("VciNoneDetected");
            sb.AppendLine(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("VciEnvComLine"), comText));

            List<string> ptNames = new List<string>();
            for (int i = 0; i < lastVciReport.PassThruDevices.Count; i++) {
                ptNames.Add(lastVciReport.PassThruDevices[i].Name);
            }
            string ptText = ptNames.Count > 0 ? String.Join(", ", ptNames.ToArray()) : InstallerText.Get("VciNoneDetected");
            sb.Append(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("VciEnvPtLine"), ptText));
            vciEnvSummaryBox.Text = sb.ToString();
        }

        private static string[] ToStringArray(IList<string> list)
        {
            string[] arr = new string[list.Count];
            for (int i = 0; i < list.Count; i++) arr[i] = list[i];
            return arr;
        }

        private void ApplyVciConfig()
        {
            if (Busy) return;
            VciSwitchOptions opts = new VciSwitchOptions();
            opts.SuppressConnectionLossPopup = vciSuppressLossChk.Checked;
            if (vciRadIcom.Checked) {
                opts.Mode = VciConnectionMode.Icom;
                opts.IcomRemoteHost = (vciIcomHostBox.Text ?? String.Empty).Trim();
                string portText = (vciIcomPortBox.Text ?? String.Empty).Trim();
                if (!String.IsNullOrEmpty(portText)) {
                    int p;
                    if (!Int32.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535) {
                        lastVciStatusKey = "ErrVciInvalidParam";
                        lastVciError = true;
                        RenderVciStatus();
                        return;
                    }
                    opts.IcomPort = p;
                }
            } else if (vciRadDcan.Checked) {
                opts.Mode = VciConnectionMode.Dcan;
                opts.DcanComPort = (vciDcanComBox.Text ?? String.Empty).Trim();
            } else if (vciRadJ2534.Checked) {
                opts.Mode = VciConnectionMode.J2534;
            } else {
                opts.Mode = VciConnectionMode.Enet;
            }

            if (opts.Mode != VciConnectionMode.J2534 && String.IsNullOrWhiteSpace(selectedRoot)) {
                lastVciStatusKey = "ErrVciNeedIsta";
                lastVciError = true;
                RenderVciStatus();
                return;
            }

            try {
                vciManager.ApplyMode(selectedRoot, opts);
                lastVciStatusKey = "VciApplied";
                lastVciError = false;
                InspectVciEnvironment(false);
                UpdateDeployRestoreOptCheckbox();
            }
            catch (Exception ex) {
                CaptureVciError(ex);
                RenderVciStatus();
                UpdateToolsActionButtons();
            }
        }

        private void RestoreVciConfig()
        {
            if (Busy) return;
            try {
                int count = vciManager.RestoreAll();
                lastVciStatusKey = "VciRestored";
                lastVciRestoreCount = count;
                lastVciError = false;
                InspectVciEnvironment(false);
                UpdateDeployRestoreOptCheckbox();
            }
            catch (Exception ex) {
                CaptureVciError(ex);
                RenderVciStatus();
                UpdateToolsActionButtons();
            }
        }

        private void CaptureVciError(Exception ex)
        {
            lastVciError = true;
            if (ex is InvalidOperationException && ex.Message == "ErrIstaRunning") {
                lastVciStatusKey = "ErrIstaRunning";
            } else if (ex is FileNotFoundException) {
                lastVciStatusKey = "ErrVciEdiabasMissing";
            } else if (ex is ArgumentException) {
                lastVciStatusKey = "ErrVciInvalidParam";
            } else if (ex is UnauthorizedAccessException || ex is Win32Exception || ex is System.Security.SecurityException) {
                lastVciStatusKey = "ErrAccessDenied";
            } else {
                lastVciStatusKey = "ErrVciFailed";
            }
        }

        private void RenderVciStatus()
        {
            if (vciStatusLabel == null) return;
            if (String.IsNullOrEmpty(lastVciStatusKey)) {
                vciStatusLabel.Text = String.Empty;
                return;
            }
            if (lastVciStatusKey == "VciRestored") {
                vciStatusLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("VciRestored"), lastVciRestoreCount);
            } else {
                vciStatusLabel.Text = InstallerText.Get(lastVciStatusKey);
            }
            vciStatusLabel.ForeColor = lastVciError ? StatusRed : StatusGreen;
            toolTip.SetToolTip(vciStatusLabel, vciStatusLabel.Text);
        }

        private void ScanSdpDatabase(bool clearMountStatus)
        {
            try {
                lastSdpReport = sdpManager.ScanDatabase(selectedRoot);
                if (clearMountStatus) {
                    lastSdpMountStatusKey = String.Empty;
                    lastSdpMountError = false;
                }
            }
            catch (Exception ex) {
                lastSdpReport = null;
                CaptureSdpMountError(ex);
            }
            RenderSdpReport();
            RenderSdpMountStatus();
            UpdateToolsActionButtons();
        }

        private void RenderSdpReport()
        {
            if (sdpActivePathLabel == null || sdpStatsLabel == null || sdpMountBadge == null) return;
            if (lastSdpReport == null || !lastSdpReport.Exists) {
                sdpMountBadge.Text = InstallerText.Get("SdpBadgeMissing");
                sdpMountBadge.ForeColor = StatusAmber;
                string fallbackPath = lastSdpReport != null && !String.IsNullOrEmpty(lastSdpReport.EffectivePsdzDataPath)
                    ? lastSdpReport.EffectivePsdzDataPath
                    : InstallerText.Get("NoDirSelected");
                sdpActivePathLabel.Text = FormatMiddlePath(fallbackPath, sdpActivePathLabel);
                toolTip.SetToolTip(sdpActivePathLabel, fallbackPath);
                sdpStatsLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("SdpStatsLine"), 0, "0 B", 0);
                return;
            }
            sdpMountBadge.Text = InstallerText.Get(lastSdpReport.IsMountedExternal ? "SdpBadgeExternal" : "SdpBadgeBuiltin");
            sdpMountBadge.ForeColor = lastSdpReport.IsMountedExternal ? PrimaryBlue : StatusGreen;
            string p = lastSdpReport.EffectivePsdzDataPath ?? String.Empty;
            sdpActivePathLabel.Text = FormatMiddlePath(p, sdpActivePathLabel);
            toolTip.SetToolTip(sdpActivePathLabel, p);
            string stats = String.Format(
                CultureInfo.InvariantCulture,
                InstallerText.Get("SdpStatsLine"),
                lastSdpReport.TotalSweFiles,
                FormatBytes(lastSdpReport.TotalSweBytes),
                lastSdpReport.MainSeries.Count);
            sdpStatsLabel.Text = stats;
            toolTip.SetToolTip(sdpStatsLabel, stats);
        }

        private void BrowseSdpFolder()
        {
            if (Busy) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog()) {
                dlg.Description = InstallerText.Get("SdpBrowseTitle");
                string cur = (sdpExtPathBox.Text ?? String.Empty).Trim();
                if (!String.IsNullOrEmpty(cur) && Directory.Exists(cur)) dlg.SelectedPath = cur;
                if (dlg.ShowDialog(this) == DialogResult.OK) {
                    sdpExtPathBox.Text = dlg.SelectedPath;
                }
            }
        }

        private void MountSdpExternal()
        {
            if (Busy) return;
            try {
                string mounted = sdpManager.MountExternalPsdzData((sdpExtPathBox.Text ?? String.Empty).Trim(), selectedRoot);
                sdpExtPathBox.Text = mounted;
                lastSdpMountStatusKey = "SdpMounted";
                lastSdpMountError = false;
                ScanSdpDatabase(false);
                UpdateDeployRestoreOptCheckbox();
            }
            catch (Exception ex) {
                CaptureSdpMountError(ex);
                RenderSdpMountStatus();
                UpdateToolsActionButtons();
            }
        }

        private void RestoreSdpMount()
        {
            if (Busy) return;
            try {
                sdpManager.RestoreMount();
                lastSdpMountStatusKey = "SdpRestored";
                lastSdpMountError = false;
                ScanSdpDatabase(false);
                UpdateDeployRestoreOptCheckbox();
            }
            catch (Exception ex) {
                CaptureSdpMountError(ex);
                RenderSdpMountStatus();
                UpdateToolsActionButtons();
            }
        }

        private void CaptureSdpMountError(Exception ex)
        {
            lastSdpMountError = true;
            string errKey = ex.Data != null ? (ex.Data["ErrorKey"] as string) : null;
            if (String.Equals(errKey, "ErrReparse", StringComparison.Ordinal)) {
                lastSdpMountStatusKey = "ErrSdpReparse";
            } else if (!String.IsNullOrEmpty(errKey)) {
                lastSdpMountStatusKey = errKey;
            } else if (ex is InvalidOperationException && ex.Message == "ErrIstaRunning") {
                lastSdpMountStatusKey = "ErrIstaRunning";
            } else if (ex is InvalidDataException && ex.Message != null && ex.Message.IndexOf("reparse", StringComparison.OrdinalIgnoreCase) >= 0) {
                lastSdpMountStatusKey = "ErrSdpReparse";
            } else if (ex is UnauthorizedAccessException || ex is Win32Exception || ex is System.Security.SecurityException) {
                lastSdpMountStatusKey = "ErrAccessDenied";
            } else {
                lastSdpMountStatusKey = "ErrSdpPathInvalid";
            }
        }

        private void RenderSdpMountStatus()
        {
            if (sdpMountStatusLabel == null) return;
            if (String.IsNullOrEmpty(lastSdpMountStatusKey)) {
                sdpMountStatusLabel.Text = String.Empty;
                return;
            }
            sdpMountStatusLabel.Text = InstallerText.Get(lastSdpMountStatusKey);
            sdpMountStatusLabel.ForeColor = lastSdpMountError ? StatusRed : StatusGreen;
            toolTip.SetToolTip(sdpMountStatusLabel, sdpMountStatusLabel.Text);
        }

        private void SelectSdpPlanFileDialog()
        {
            if (Busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog()) {
                dlg.Filter = InstallerText.Get("SdpPlanFilter");
                if (dlg.ShowDialog(this) == DialogResult.OK && !String.IsNullOrEmpty(dlg.FileName)) {
                    RunSdpMissingCheck(dlg.FileName);
                }
            }
        }

        private void RunSdpMissingCheck(string planFilePath)
        {
            if (lastSdpReport == null) {
                ScanSdpDatabase(false);
            }
            string psdzRoot = lastSdpReport != null
                ? (!String.IsNullOrEmpty(lastSdpReport.EffectivePsdzDataPath) ? lastSdpReport.EffectivePsdzDataPath : lastSdpReport.EffectiveMountRoot)
                : String.Empty;
            if (String.IsNullOrEmpty(psdzRoot) || !Directory.Exists(psdzRoot)) {
                lastMissingSweReport = null;
                lastSdpCheckErrorKey = "ErrSdpMissingMarkers";
                RenderSdpMissingCheck();
                UpdateToolsActionButtons();
                return;
            }
            try {
                lastMissingSweReport = sdpManager.CheckMissingSwes(psdzRoot, planFilePath);
                lastSdpCheckErrorKey = String.Empty;
            }
            catch (Exception) {
                lastMissingSweReport = null;
                lastSdpCheckErrorKey = "ErrSdpCheckFailed";
            }
            RenderSdpMissingCheck();
            UpdateToolsActionButtons();
        }

        private void RenderSdpMissingCheck()
        {
            if (sdpCheckResultBox == null) return;
            if (!String.IsNullOrEmpty(lastSdpCheckErrorKey)) {
                sdpCheckSummaryLabel.Text = InstallerText.Get(lastSdpCheckErrorKey);
                sdpCheckSummaryLabel.ForeColor = StatusRed;
                sdpCheckResultBox.Text = String.Empty;
                return;
            }
            if (lastMissingSweReport == null) {
                sdpCheckSummaryLabel.Text = String.Empty;
                sdpCheckSummaryLabel.ForeColor = TextMuted;
                sdpCheckResultBox.Text = InstallerText.Get("SdpCheckEmpty");
                return;
            }
            if (lastMissingSweReport.IsComplete) {
                sdpCheckSummaryLabel.Text = String.Format(
                    CultureInfo.InvariantCulture,
                    InstallerText.Get("SdpCheckComplete"),
                    lastMissingSweReport.PresentCount,
                    lastMissingSweReport.TotalRequired);
                sdpCheckSummaryLabel.ForeColor = StatusGreen;
            } else {
                sdpCheckSummaryLabel.Text = String.Format(
                    CultureInfo.InvariantCulture,
                    InstallerText.Get("SdpCheckMissing"),
                    lastMissingSweReport.MissingCount,
                    lastMissingSweReport.PresentCount,
                    lastMissingSweReport.TotalRequired);
                sdpCheckSummaryLabel.ForeColor = StatusAmber;
            }
            sdpCheckResultBox.Text = FormatLocalizedMissingReport(lastMissingSweReport);
        }

        private static string FormatLocalizedMissingReport(MissingSweReport report)
        {
            if (report == null) return String.Empty;
            StringBuilder sb = new StringBuilder();
            string fileName = String.IsNullOrEmpty(report.SourceFile) ? "—" : Path.GetFileName(report.SourceFile);
            sb.Append(InstallerText.Get("SdpRepFileLbl")).Append(": ").AppendLine(fileName);
            string kindKey = "SdpPlanKind_" + report.SourceKind.ToString();
            sb.Append(InstallerText.Get("SdpRepKindLbl")).Append(": ").AppendLine(InstallerText.Get(kindKey, InstallerText.Get("SdpPlanKind_Unknown")));
            if (!String.IsNullOrEmpty(report.ResolvedSweRoot)) {
                sb.Append(InstallerText.Get("SdpRepDirLbl")).Append(": ").AppendLine(report.ResolvedSweRoot);
            }
            if (report.IsComplete) {
                sb.Append(InstallerText.Get("SdpRepAllReady"));
            } else {
                sb.AppendLine(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("SdpRepMissingHdr"), report.MissingSwes.Count));
                for (int i = 0; i < report.MissingSwes.Count; i++) {
                    SgbmIdEntry entry = report.MissingSwes[i];
                    sb.Append("  - ").AppendLine(entry.DisplayId);
                }
            }
            return sb.ToString().TrimEnd();
        }

        private void ExportSdpMissingReportDialog()
        {
            if (Busy || lastMissingSweReport == null) return;
            using (SaveFileDialog dlg = new SaveFileDialog()) {
                dlg.Filter = InstallerText.Get("SdpExportFilter");
                dlg.FileName = "missing-swe-report.txt";
                if (dlg.ShowDialog(this) == DialogResult.OK && !String.IsNullOrEmpty(dlg.FileName)) {
                    ExportSdpMissingReportToFile(dlg.FileName);
                }
            }
        }

        private static bool TryValidateLocalSafeFilePath(string rawPath, out string fullPath, out string errKey)
        {
            fullPath = String.Empty;
            errKey = String.Empty;
            if (String.IsNullOrWhiteSpace(rawPath)) {
                errKey = "ErrPkgPathEmpty";
                return false;
            }
            string trimmed = rawPath.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal)) {
                errKey = "ErrNetworkDrive";
                return false;
            }
            try {
                fullPath = Path.GetFullPath(trimmed);
            }
            catch (Exception) {
                errKey = "ErrPkgPathInvalid";
                return false;
            }
            string pathRoot = Path.GetPathRoot(fullPath);
            if (String.IsNullOrEmpty(pathRoot) || fullPath.StartsWith(@"\\", StringComparison.Ordinal)) {
                errKey = "ErrNetworkDrive";
                return false;
            }
            try {
                if (new DriveInfo(pathRoot).DriveType == DriveType.Network) {
                    errKey = "ErrNetworkDrive";
                    return false;
                }
            }
            catch (Exception) {
                errKey = "ErrPkgPathInvalid";
                return false;
            }
            try {
                InstallerEngine.RejectLinks(fullPath);
                if (File.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0) {
                    errKey = "ErrPkgReparse";
                    return false;
                }
            }
            catch (Exception) {
                errKey = "ErrPkgReparse";
                return false;
            }
            return true;
        }

        private static bool TryWriteLocalUtf8File(string rawDestPath, string content, out string errKey)
        {
            string fullDest;
            if (!TryValidateLocalSafeFilePath(rawDestPath, out fullDest, out errKey)) {
                return false;
            }
            string parentDir = Path.GetDirectoryName(fullDest);
            if (String.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir)) {
                errKey = "ErrPkgPathInvalid";
                return false;
            }
            try {
                using (PathGuard pg = new PathGuard()) {
                    InstallerEngine.RejectLinks(parentDir);
                    pg.Pin(parentDir);
                    InstallerEngine.RejectLinks(fullDest);
                    if (File.Exists(fullDest) && (File.GetAttributes(fullDest) & FileAttributes.ReparsePoint) != 0) {
                        errKey = "ErrPkgReparse";
                        return false;
                    }
                    File.WriteAllText(fullDest, content ?? String.Empty, new UTF8Encoding(false));
                }
                errKey = String.Empty;
                return true;
            }
            catch (InvalidDataException) {
                errKey = "ErrPkgReparse";
                return false;
            }
            catch (IOException ex) {
                errKey = (ex.Message != null && ex.Message.IndexOf("reparse", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "ErrPkgReparse"
                    : "ErrAccessDenied";
                return false;
            }
            catch (Exception) {
                errKey = "ErrAccessDenied";
                return false;
            }
        }

        private bool ExportSdpMissingReportToFile(string destPath)
        {
            if (lastMissingSweReport == null || String.IsNullOrWhiteSpace(destPath)) return false;
            bool asJson = destPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            string content = SdpDataManager.FormatMissingReport(lastMissingSweReport, asJson);
            string errKey;
            if (TryWriteLocalUtf8File(destPath, content, out errKey)) {
                sdpCheckSummaryLabel.Text = InstallerText.Get("SdpExported");
                sdpCheckSummaryLabel.ForeColor = StatusGreen;
                return true;
            }
            sdpCheckSummaryLabel.Text = InstallerText.Get(String.IsNullOrEmpty(errKey) ? "ErrAccessDenied" : errKey);
            sdpCheckSummaryLabel.ForeColor = StatusRed;
            return false;
        }

        private void LoadVoFileDialog()
        {
            if (Busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog()) {
                dlg.Filter = InstallerText.Get("VoFileFilter");
                if (dlg.ShowDialog(this) == DialogResult.OK && !String.IsNullOrEmpty(dlg.FileName)) {
                    LoadVoFromFile(dlg.FileName);
                }
            }
        }

        private bool LoadVoFromFile(string filePath)
        {
            VehicleOrderParseResult res = VehicleOrderCodec.ParseFile(filePath);
            return ApplyVoParseResult(res);
        }

        private void PasteVoFromClipboard()
        {
            if (Busy) return;
            string text = String.Empty;
            try {
                if (Clipboard.ContainsText()) text = Clipboard.GetText();
            }
            catch (Exception) { }
            if (String.IsNullOrWhiteSpace(text)) {
                lastVoStatusKey = "ErrPasteEmpty";
                lastVoStatusArg = String.Empty;
                lastVoError = true;
                RenderVoStatus();
                return;
            }
            ApplyVoParseResult(VehicleOrderCodec.Parse(text));
        }

        private bool ApplyVoParseResult(VehicleOrderParseResult res)
        {
            if (res == null || !res.Ok || res.Data == null) {
                lastVoStatusKey = "ErrVoInvalid";
                lastVoStatusArg = String.Empty;
                lastVoError = true;
                RenderVoStatus();
                return false;
            }
            voBaseline = res.Data.Clone();
            suppressVoEditEvents = true;
            try {
                voVinBox.Text = res.Data.Vin17 ?? String.Empty;
                voSeriesBox.Text = res.Data.Series ?? String.Empty;
                voTypeKeyBox.Text = res.Data.TypeKey ?? String.Empty;
                voDateBox.Text = res.Data.Zeitkriterium ?? String.Empty;
                voPaintBox.Text = res.Data.PaintCode ?? String.Empty;
                voUpholBox.Text = res.Data.UpholsteryCode ?? String.Empty;
                voSaBox.Text = String.Join(" ", res.Data.SaCodes.ToArray());
                voEWordBox.Text = String.Join(" ", res.Data.EWords.ToArray());
                voHoWordBox.Text = String.Join(" ", res.Data.HoWords.ToArray());
            }
            finally {
                suppressVoEditEvents = false;
            }
            lastVoSourceFormat = res.Format;
            voFormatBadge.Text = FormatVoSourceFormat(lastVoSourceFormat);
            voFormatBadge.ForeColor = PrimaryBlue;
            lastVoStatusKey = "VoLoaded";
            lastVoStatusArg = String.Empty;
            lastVoError = false;
            UpdateVoDiffDisplay();
            RenderVoStatus();
            return true;
        }

        private static string FormatVoSourceFormat(VehicleOrderFormat fmt)
        {
            if (fmt == VehicleOrderFormat.EsysXml) return InstallerText.Get("VoFmtEsys");
            if (fmt == VehicleOrderFormat.IstaXml) return InstallerText.Get("VoFmtIsta");
            if (fmt == VehicleOrderFormat.CompactFaString) return InstallerText.Get("VoFmtCompact");
            return String.Empty;
        }

        private static string[] SplitOptionTokens(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return new string[0];
            string[] parts = raw.Split(new char[] { ' ', '\t', '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> list = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++) {
                string clean = VehicleOrderCodec.NormalizeCode(parts[i]);
                if (clean.Length > 0) list.Add(clean);
            }
            return list.ToArray();
        }

        private bool TryBuildVoFromUi(bool requireVin, out VehicleOrderData data, out string errKey, out string errArg)
        {
            data = voBaseline != null ? voBaseline.Clone() : new VehicleOrderData();
            errKey = String.Empty;
            errArg = String.Empty;

            data.Vin17 = VehicleOrderCodec.NormalizeCode(voVinBox.Text);
            data.Series = VehicleOrderCodec.NormalizeCode(voSeriesBox.Text);
            data.TypeKey = VehicleOrderCodec.NormalizeCode(voTypeKeyBox.Text);
            data.Zeitkriterium = VehicleOrderCodec.NormalizeCode(voDateBox.Text);
            data.PaintCode = VehicleOrderCodec.NormalizeCode(voPaintBox.Text);
            data.UpholsteryCode = VehicleOrderCodec.NormalizeCode(voUpholBox.Text);

            data.SaCodes.Clear();
            string[] saTokens = SplitOptionTokens(voSaBox.Text);
            for (int i = 0; i < saTokens.Length; i++) {
                if (!VehicleOrderCodec.IsValidOptionCode(saTokens[i])) {
                    errKey = "ErrVoOptionCode";
                    errArg = saTokens[i];
                    return false;
                }
                data.AddSaCode(saTokens[i]);
            }

            data.EWords.Clear();
            string[] eTokens = SplitOptionTokens(voEWordBox.Text);
            for (int i = 0; i < eTokens.Length; i++) {
                if (!VehicleOrderCodec.IsValidOptionCode(eTokens[i])) {
                    errKey = "ErrVoOptionCode";
                    errArg = eTokens[i];
                    return false;
                }
                data.AddEWord(eTokens[i]);
            }

            data.HoWords.Clear();
            string[] hoTokens = SplitOptionTokens(voHoWordBox.Text);
            for (int i = 0; i < hoTokens.Length; i++) {
                if (!VehicleOrderCodec.IsValidOptionCode(hoTokens[i])) {
                    errKey = "ErrVoOptionCode";
                    errArg = hoTokens[i];
                    return false;
                }
                data.AddHoWord(hoTokens[i]);
            }

            VehicleOrderValidationResult val = requireVin
                ? VehicleOrderCodec.ValidateForIstaXml(data)
                : VehicleOrderCodec.Validate(data);
            if (!val.IsValid) {
                errKey = requireVin && !VehicleOrderCodec.IsValidVin17(data.Vin17) ? "ErrVoVinInvalid" : "ErrVoInvalid";
                return false;
            }
            return true;
        }

        private void UpdateVoDiffDisplay()
        {
            if (voDiffSummaryLabel == null) return;
            if (voBaseline == null) {
                voDiffSummaryLabel.Text = InstallerText.Get("VoDiffNone");
                voDiffSummaryLabel.ForeColor = TextMuted;
                return;
            }
            VehicleOrderData current = voBaseline.Clone();
            current.Vin17 = VehicleOrderCodec.NormalizeCode(voVinBox.Text);
            current.Series = VehicleOrderCodec.NormalizeCode(voSeriesBox.Text);
            current.TypeKey = VehicleOrderCodec.NormalizeCode(voTypeKeyBox.Text);
            current.Zeitkriterium = VehicleOrderCodec.NormalizeCode(voDateBox.Text);
            current.PaintCode = VehicleOrderCodec.NormalizeCode(voPaintBox.Text);
            current.UpholsteryCode = VehicleOrderCodec.NormalizeCode(voUpholBox.Text);
            current.SaCodes.Clear();
            current.SaCodes.AddRange(SplitOptionTokens(voSaBox.Text));
            current.EWords.Clear();
            current.EWords.AddRange(SplitOptionTokens(voEWordBox.Text));
            current.HoWords.Clear();
            current.HoWords.AddRange(SplitOptionTokens(voHoWordBox.Text));

            VehicleOrderDiff diff = VehicleOrderCodec.ComputeDiff(voBaseline, current);
            if (!diff.HasChanges) {
                voDiffSummaryLabel.Text = InstallerText.Get("VoDiffNone");
                voDiffSummaryLabel.ForeColor = TextMuted;
                return;
            }
            int added = diff.AddedSa.Count + diff.AddedEWords.Count + diff.AddedHoWords.Count;
            int removed = diff.RemovedSa.Count + diff.RemovedEWords.Count + diff.RemovedHoWords.Count;
            int total = diff.HeaderChanges.Count + added + removed;
            voDiffSummaryLabel.Text = String.Format(
                CultureInfo.InvariantCulture,
                InstallerText.Get("VoDiffSummary"),
                total,
                diff.HeaderChanges.Count,
                added,
                removed);
            voDiffSummaryLabel.ForeColor = StatusAmber;
        }

        private VehicleBagImportResult SaveVoToBag()
        {
            if (Busy) return null;
            VehicleOrderData data;
            string errKey;
            string errArg;
            if (!TryBuildVoFromUi(true, out data, out errKey, out errArg)) {
                lastVoStatusKey = errKey;
                lastVoStatusArg = errArg;
                lastVoError = true;
                RenderVoStatus();
                return null;
            }
            string xml = VehicleOrderCodec.ToIstaXml(data);
            string tempFile = Path.Combine(Path.GetTempPath(), "VO_" + data.Vin17 + "_" + Guid.NewGuid().ToString("N") + ".xml");
            try {
                File.WriteAllText(tempFile, xml, new UTF8Encoding(false));
                VehicleBagImportResult res = VehicleBagStore.ImportFiles(new[] { tempFile }, data.Vin17);
                ApplyBagImportResult(res);
                if (res != null && res.Ok) {
                    lastVoStatusKey = "VoSavedBag";
                    lastVoStatusArg = String.Empty;
                    lastVoError = false;
                } else {
                    lastVoStatusKey = (res != null && !String.IsNullOrEmpty(res.ErrorCode)) ? res.ErrorCode : "ErrVoInvalid";
                    lastVoStatusArg = String.Empty;
                    lastVoError = true;
                }
                RenderVoStatus();
                return res;
            }
            catch (Exception) {
                lastVoStatusKey = "ErrVoInvalid";
                lastVoStatusArg = String.Empty;
                lastVoError = true;
                RenderVoStatus();
                return null;
            }
            finally {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); }
                catch (Exception) { }
            }
        }

        private void ExportVoXmlDialog(bool istaFormat)
        {
            if (Busy) return;
            VehicleOrderData data;
            string errKey;
            string errArg;
            if (!TryBuildVoFromUi(istaFormat, out data, out errKey, out errArg)) {
                lastVoStatusKey = errKey;
                lastVoStatusArg = errArg;
                lastVoError = true;
                RenderVoStatus();
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog()) {
                dlg.Filter = InstallerText.Get("VoXmlSaveFilter");
                string vinPart = String.IsNullOrEmpty(data.Vin17) ? "Vehicle" : data.Vin17;
                dlg.FileName = (istaFormat ? "ISTA_VO_" : "ESys_FA_") + vinPart + ".xml";
                if (dlg.ShowDialog(this) == DialogResult.OK && !String.IsNullOrEmpty(dlg.FileName)) {
                    ExportVoXmlToFile(istaFormat, dlg.FileName);
                }
            }
        }

        private bool ExportVoXmlToFile(bool istaFormat, string destPath)
        {
            VehicleOrderData data;
            string errKey;
            string errArg;
            if (!TryBuildVoFromUi(istaFormat, out data, out errKey, out errArg)) {
                lastVoStatusKey = errKey;
                lastVoStatusArg = errArg;
                lastVoError = true;
                RenderVoStatus();
                return false;
            }
            string xml = istaFormat ? VehicleOrderCodec.ToIstaXml(data) : VehicleOrderCodec.ToEsysXml(data);
            string writeErr;
            if (TryWriteLocalUtf8File(destPath, xml, out writeErr)) {
                lastVoStatusKey = "VoExported";
                lastVoStatusArg = String.Empty;
                lastVoError = false;
                RenderVoStatus();
                return true;
            }
            lastVoStatusKey = String.IsNullOrEmpty(writeErr) ? "ErrAccessDenied" : writeErr;
            lastVoStatusArg = String.Empty;
            lastVoError = true;
            RenderVoStatus();
            return false;
        }

        private void RenderVoStatus()
        {
            if (voStatusLabel == null) return;
            if (String.IsNullOrEmpty(lastVoStatusKey)) {
                voStatusLabel.Text = String.Empty;
                return;
            }
            string tpl = InstallerText.Get(lastVoStatusKey);
            voStatusLabel.Text = (!String.IsNullOrEmpty(lastVoStatusArg) && tpl.IndexOf("{0}", StringComparison.Ordinal) >= 0)
                ? String.Format(CultureInfo.InvariantCulture, tpl, lastVoStatusArg)
                : tpl;
            voStatusLabel.ForeColor = lastVoError ? StatusRed : StatusGreen;
            toolTip.SetToolTip(voStatusLabel, voStatusLabel.Text);
        }

        private void AttachRescueXmlDialog()
        {
            if (Busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog()) {
                dlg.Filter = InstallerText.Get("RescueAttachFilter");
                if (dlg.ShowDialog(this) == DialogResult.OK && !String.IsNullOrEmpty(dlg.FileName)) {
                    AttachRescueXmlFile(dlg.FileName);
                }
            }
        }

        private bool AttachRescueXmlFile(string filePath)
        {
            string fullPath;
            string pathErrKey;
            if (!TryValidateLocalSafeFilePath(filePath, out fullPath, out pathErrKey)) {
                lastRescueStatusKey = pathErrKey;
                lastRescueError = true;
                RenderRescueStatus();
                return false;
            }
            try {
                string parentDir = Path.GetDirectoryName(fullPath);
                byte[] rawBytes;
                using (PathGuard pg = new PathGuard()) {
                    if (!String.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir)) {
                        InstallerEngine.RejectLinks(parentDir);
                        pg.Pin(parentDir);
                    }
                    InstallerEngine.RejectLinks(fullPath);
                    FileInfo fi = new FileInfo(fullPath);
                    if (!fi.Exists) {
                        lastRescueStatusKey = "ErrPkgNotFound";
                        lastRescueError = true;
                        RenderRescueStatus();
                        return false;
                    }
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) {
                        lastRescueStatusKey = "ErrPkgReparse";
                        lastRescueError = true;
                        RenderRescueStatus();
                        return false;
                    }
                    if (fi.Length <= 0) {
                        lastRescueStatusKey = "ErrPkgEmpty";
                        lastRescueError = true;
                        RenderRescueStatus();
                        return false;
                    }
                    if (fi.Length > BlankRescueProfile.MaxProfileBytes) {
                        lastRescueStatusKey = "ErrRescueTooLarge";
                        lastRescueError = true;
                        RenderRescueStatus();
                        return false;
                    }
                    rawBytes = File.ReadAllBytes(fullPath);
                }
                if (rawBytes.Length == 0) {
                    lastRescueStatusKey = "ErrPkgEmpty";
                    lastRescueError = true;
                    RenderRescueStatus();
                    return false;
                }
                if (rawBytes.Length > BlankRescueProfile.MaxProfileBytes) {
                    lastRescueStatusKey = "ErrRescueTooLarge";
                    lastRescueError = true;
                    RenderRescueStatus();
                    return false;
                }
                string xmlText;
                if (!OfflineVehicleOrderParser.TryDecodeXmlBytes(rawBytes, out xmlText) || String.IsNullOrWhiteSpace(xmlText)) {
                    lastRescueStatusKey = "ErrRescueAttachUnknown";
                    lastRescueError = true;
                    RenderRescueStatus();
                    return false;
                }
                OfflineVehicleOrderData voData;
                string voErrCode;
                string voErrMsg;
                if (OfflineVehicleOrderParser.TryParseXml(xmlText, out voData, out voErrCode, out voErrMsg)) {
                    rescueAttachedFaXml = xmlText;
                    if (String.IsNullOrWhiteSpace(rescueVinBox.Text) && !String.IsNullOrEmpty(voData.Vin17)) {
                        rescueVinBox.Text = voData.Vin17;
                    }
                    if (String.IsNullOrWhiteSpace(rescueSeriesBox.Text) && !String.IsNullOrEmpty(voData.Series)) {
                        rescueSeriesBox.Text = voData.Series;
                    }
                    if (String.IsNullOrWhiteSpace(rescueTypeKeyBox.Text) && !String.IsNullOrEmpty(voData.TypeKey)) {
                        rescueTypeKeyBox.Text = voData.TypeKey;
                    }
                    lastRescueStatusKey = "RescueAttachedOk";
                    lastRescueError = false;
                    RenderRescueAttachmentLabel();
                    UpdateRescuePreview();
                    RenderRescueStatus();
                    UpdateToolsActionButtons();
                    return true;
                }
                IDictionary<int, IList<string>> svtSvk;
                IDictionary<int, string> svtVariants;
                string svtErr;
                if (OfflineSvtXmlParser.TryParse(xmlText, out svtSvk, out svtVariants, out svtErr)) {
                    rescueAttachedSvtXml = xmlText;
                    lastRescueStatusKey = "RescueAttachedOk";
                    lastRescueError = false;
                    RenderRescueAttachmentLabel();
                    UpdateRescuePreview();
                    RenderRescueStatus();
                    UpdateToolsActionButtons();
                    return true;
                }
                lastRescueStatusKey = "ErrRescueAttachUnknown";
                lastRescueError = true;
                RenderRescueStatus();
                return false;
            }
            catch (InvalidDataException) {
                lastRescueStatusKey = "ErrPkgReparse";
                lastRescueError = true;
                RenderRescueStatus();
                return false;
            }
            catch (Exception) {
                lastRescueStatusKey = "ErrPkgReadFail";
                lastRescueError = true;
                RenderRescueStatus();
                return false;
            }
        }

        private void ClearRescueAttachments()
        {
            rescueAttachedFaXml = String.Empty;
            rescueAttachedSvtXml = String.Empty;
            RenderRescueAttachmentLabel();
            UpdateRescuePreview();
            UpdateToolsActionButtons();
        }

        private void RenderRescueAttachmentLabel()
        {
            if (rescueAttachLabel == null) return;
            List<string> parts = new List<string>();
            if (!String.IsNullOrEmpty(rescueAttachedFaXml)) parts.Add("VO/FA XML");
            if (!String.IsNullOrEmpty(rescueAttachedSvtXml)) parts.Add("SVT XML");
            if (parts.Count == 0) {
                rescueAttachLabel.Text = InstallerText.Get("RescueAttachNone");
                rescueAttachLabel.ForeColor = TextMuted;
            } else {
                rescueAttachLabel.Text = String.Format(CultureInfo.InvariantCulture, InstallerText.Get("RescueAttachStatus"), String.Join(" + ", parts.ToArray()));
                rescueAttachLabel.ForeColor = StatusGreen;
            }
        }

        private bool TryBuildRescueProfileFromUi(out BlankRescueProfile profile, out string errKey)
        {
            profile = null;
            errKey = String.Empty;

            string vin = (rescueVinBox.Text ?? String.Empty).Trim().ToUpperInvariant();
            if (!BlankRescueProfile.IsValidVin17(vin)) { errKey = "ErrRescueVinInvalid"; return false; }

            string series = (rescueSeriesBox.Text ?? String.Empty).Trim().ToUpperInvariant();
            if (!BlankRescueProfile.IsValidSeries(series)) { errKey = "ErrRescueSeriesInvalid"; return false; }

            string typeKey = (rescueTypeKeyBox.Text ?? String.Empty).Trim().ToUpperInvariant();
            if (!BlankRescueProfile.IsValidTypeKey(typeKey)) { errKey = "ErrRescueTypeKeyInvalid"; return false; }

            string buildLvl = (rescueBuildILevelBox.Text ?? String.Empty).Trim().ToUpperInvariant();
            if (!BlankRescueProfile.IsValidILevel(buildLvl)) { errKey = "ErrRescueILevelInvalid"; return false; }

            string targetLvl = (rescueTargetILevelBox.Text ?? String.Empty).Trim().ToUpperInvariant();
            if (!String.IsNullOrEmpty(targetLvl) && !BlankRescueProfile.IsValidILevel(targetLvl)) {
                errKey = "ErrRescueTargetILevelInvalid";
                return false;
            }

            BlankRescueProfile built = new BlankRescueProfile {
                Vin17 = vin,
                Series = series,
                TypeKey = typeKey,
                BuildILevel = buildLvl,
                TargetILevel = targetLvl,
                FaXml = rescueAttachedFaXml ?? String.Empty,
                SvtXml = rescueAttachedSvtXml ?? String.Empty
            };

            string rawEcus = (rescueEcuBox.Text ?? String.Empty).Trim();
            if (!String.IsNullOrEmpty(rawEcus)) {
                string[] tokens = rawEcus.Split(new char[] { ' ', '\t', '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                HashSet<int> seen = new HashSet<int>();
                for (int i = 0; i < tokens.Length; i++) {
                    int addr;
                    if (!BlankRescueProfile.TryParseDiagAddress(tokens[i], out addr)) {
                        errKey = "ErrRescueEcuListInvalid";
                        return false;
                    }
                    if (seen.Add(addr)) {
                        built.EcuAddresses.Add(addr);
                        if (built.EcuAddresses.Count > BlankRescueProfile.MaxEcuAddresses) {
                            errKey = "ErrRescueEcuListInvalid";
                            return false;
                        }
                    }
                }
            }

            if (!String.IsNullOrWhiteSpace(built.FaXml)) {
                OfflineVehicleOrderData voData;
                string voErrCode;
                string voErrMsg;
                if (!OfflineVehicleOrderParser.TryParseXml(built.FaXml, out voData, out voErrCode, out voErrMsg)) {
                    errKey = "ErrRescueFaXmlInvalid";
                    return false;
                }
                if (!String.IsNullOrEmpty(voData.Vin17) && !String.Equals(voData.Vin17, vin, StringComparison.OrdinalIgnoreCase)) {
                    errKey = "ErrRescueFaVinMismatch";
                    return false;
                }
            }

            if (!String.IsNullOrWhiteSpace(built.SvtXml)) {
                IDictionary<int, IList<string>> svtSvk;
                IDictionary<int, string> svtVariants;
                string svtErr;
                if (!OfflineSvtXmlParser.TryParse(built.SvtXml, out svtSvk, out svtVariants, out svtErr)) {
                    errKey = "ErrRescueSvtXmlInvalid";
                    return false;
                }
            }

            try {
                built.Validate();
            }
            catch (Exception) {
                errKey = "ErrRescueJsonInvalid";
                return false;
            }
            profile = built;
            return true;
        }

        private void UpdateRescuePreview()
        {
            if (rescuePreviewBox == null) return;
            BlankRescueProfile profile;
            string errKey;
            if (!TryBuildRescueProfileFromUi(out profile, out errKey)) {
                rescuePreviewBox.Text = InstallerText.Get(errKey);
                return;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append(InstallerText.Get("RescuePrevVin")).Append(": ").AppendLine(profile.Vin17);
            sb.Append(InstallerText.Get("RescuePrevModel")).Append(": ").Append(profile.Series).Append(" / ").AppendLine(profile.TypeKey);
            sb.Append(InstallerText.Get("RescuePrevBuild")).Append(": ").AppendLine(profile.BuildILevel);
            if (!String.IsNullOrWhiteSpace(profile.TargetILevel)) {
                sb.Append(InstallerText.Get("RescuePrevTarget")).Append(": ").AppendLine(profile.TargetILevel);
            }
            IList<int> ecus = profile.ResolveEffectiveEcuAddresses();
            if (ecus.Count > 0) {
                List<string> hexList = new List<string>(ecus.Count);
                for (int i = 0; i < ecus.Count; i++) {
                    hexList.Add(BlankRescueProfile.FormatDiagAddressHex(ecus[i]));
                }
                sb.Append(String.Format(CultureInfo.InvariantCulture, InstallerText.Get("RescuePrevEcus"), ecus.Count))
                  .Append(": ").AppendLine(String.Join(", ", hexList.ToArray()));
            }
            List<string> attaches = new List<string>();
            if (!String.IsNullOrWhiteSpace(profile.FaXml)) attaches.Add("VO/FA XML");
            if (!String.IsNullOrWhiteSpace(profile.SvtXml)) attaches.Add("SVT XML");
            sb.Append(InstallerText.Get("RescuePrevAttach")).Append(": ")
              .AppendLine(attaches.Count > 0 ? String.Join(" + ", attaches.ToArray()) : InstallerText.Get("VciNoneDetected"));
            sb.Append(InstallerText.Get("RescuePrevReady"));
            rescuePreviewBox.Text = sb.ToString();
        }

        private VehicleBagImportResult SaveRescueToBag()
        {
            if (Busy) return null;
            BlankRescueProfile profile;
            string errKey;
            if (!TryBuildRescueProfileFromUi(out profile, out errKey)) {
                lastRescueStatusKey = errKey;
                lastRescueError = true;
                RenderRescueStatus();
                return null;
            }
            string json = profile.ToJson();
            string tempFile = Path.Combine(Path.GetTempPath(), "Rescue_" + profile.Vin17 + "_" + Guid.NewGuid().ToString("N") + ".json");
            try {
                File.WriteAllText(tempFile, json, new UTF8Encoding(false));
                VehicleBagImportResult res = VehicleBagStore.ImportFiles(new[] { tempFile }, profile.Vin17);
                ApplyBagImportResult(res);
                if (res != null && res.Ok) {
                    lastRescueStatusKey = "RescueSavedBag";
                    lastRescueError = false;
                } else {
                    lastRescueStatusKey = (res != null && !String.IsNullOrEmpty(res.ErrorCode)) ? res.ErrorCode : "ErrRescueJsonInvalid";
                    lastRescueError = true;
                }
                RenderRescueStatus();
                return res;
            }
            catch (Exception) {
                lastRescueStatusKey = "ErrRescueJsonInvalid";
                lastRescueError = true;
                RenderRescueStatus();
                return null;
            }
            finally {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); }
                catch (Exception) { }
            }
        }

        private void ExportRescueJsonDialog()
        {
            if (Busy) return;
            BlankRescueProfile profile;
            string errKey;
            if (!TryBuildRescueProfileFromUi(out profile, out errKey)) {
                lastRescueStatusKey = errKey;
                lastRescueError = true;
                RenderRescueStatus();
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog()) {
                dlg.Filter = InstallerText.Get("RescueExportFilter");
                dlg.FileName = "Rescue_" + profile.Vin17 + ".json";
                if (dlg.ShowDialog(this) == DialogResult.OK && !String.IsNullOrEmpty(dlg.FileName)) {
                    ExportRescueJsonToFile(dlg.FileName);
                }
            }
        }

        private bool ExportRescueJsonToFile(string destPath)
        {
            BlankRescueProfile profile;
            string errKey;
            if (!TryBuildRescueProfileFromUi(out profile, out errKey)) {
                lastRescueStatusKey = errKey;
                lastRescueError = true;
                RenderRescueStatus();
                return false;
            }
            string writeErr;
            if (TryWriteLocalUtf8File(destPath, profile.ToJson(), out writeErr)) {
                lastRescueStatusKey = "RescueExported";
                lastRescueError = false;
                RenderRescueStatus();
                return true;
            }
            lastRescueStatusKey = String.IsNullOrEmpty(writeErr) ? "ErrAccessDenied" : writeErr;
            lastRescueError = true;
            RenderRescueStatus();
            return false;
        }

        private void RenderRescueStatus()
        {
            if (rescueStatusLabel == null) return;
            if (String.IsNullOrEmpty(lastRescueStatusKey)) {
                rescueStatusLabel.Text = String.Empty;
                return;
            }
            rescueStatusLabel.Text = InstallerText.Get(lastRescueStatusKey);
            rescueStatusLabel.ForeColor = lastRescueError ? StatusRed : StatusGreen;
            toolTip.SetToolTip(rescueStatusLabel, rescueStatusLabel.Text);
        }

        internal void TriggerVciInspectForTest()
        {
            InspectVciEnvironment(true);
        }

        internal void TriggerVciApplyForTest(VciConnectionMode mode, string icomHost, string icomPort, string dcanCom, bool suppressLoss)
        {
            if (mode == VciConnectionMode.Icom) vciRadIcom.Checked = true;
            else if (mode == VciConnectionMode.Dcan) vciRadDcan.Checked = true;
            else if (mode == VciConnectionMode.J2534) vciRadJ2534.Checked = true;
            else vciRadEnet.Checked = true;
            vciIcomHostBox.Text = icomHost ?? String.Empty;
            vciIcomPortBox.Text = icomPort ?? String.Empty;
            vciDcanComBox.Text = dcanCom ?? String.Empty;
            vciSuppressLossChk.Checked = suppressLoss;
            ApplyVciConfig();
        }

        internal void TriggerVciRestoreForTest()
        {
            RestoreVciConfig();
        }

        internal void TriggerSdpScanForTest()
        {
            ScanSdpDatabase(false);
        }

        internal void TriggerSdpMountForTest(string externalPath)
        {
            sdpExtPathBox.Text = externalPath ?? String.Empty;
            MountSdpExternal();
        }

        internal void TriggerSdpRestoreForTest()
        {
            RestoreSdpMount();
        }

        internal MissingSweReport TriggerSdpCheckPlanForTest(string planFilePath)
        {
            RunSdpMissingCheck(planFilePath);
            return lastMissingSweReport;
        }

        internal bool TriggerSdpExportReportForTest(string destPath)
        {
            return ExportSdpMissingReportToFile(destPath);
        }

        internal bool TriggerVoParseTextForTest(string rawText)
        {
            return ApplyVoParseResult(VehicleOrderCodec.Parse(rawText));
        }

        internal bool TriggerVoLoadFileForTest(string filePath)
        {
            return LoadVoFromFile(filePath);
        }

        internal void SetVoFieldsForTest(string vin, string series, string typeKey, string buildDate, string paint, string uphol, string saCodes, string eWords, string hoWords)
        {
            if (vin != null) voVinBox.Text = vin;
            if (series != null) voSeriesBox.Text = series;
            if (typeKey != null) voTypeKeyBox.Text = typeKey;
            if (buildDate != null) voDateBox.Text = buildDate;
            if (paint != null) voPaintBox.Text = paint;
            if (uphol != null) voUpholBox.Text = uphol;
            if (saCodes != null) voSaBox.Text = saCodes;
            if (eWords != null) voEWordBox.Text = eWords;
            if (hoWords != null) voHoWordBox.Text = hoWords;
        }

        internal VehicleBagImportResult TriggerVoSaveBagForTest()
        {
            return SaveVoToBag();
        }

        internal bool TriggerVoExportXmlForTest(bool istaFormat, string destPath)
        {
            return ExportVoXmlToFile(istaFormat, destPath);
        }

        internal void SetRescueFieldsForTest(string vin, string series, string typeKey, string buildILevel, string targetILevel, string ecuHexList)
        {
            rescueVinBox.Text = vin ?? String.Empty;
            rescueSeriesBox.Text = series ?? String.Empty;
            rescueTypeKeyBox.Text = typeKey ?? String.Empty;
            rescueBuildILevelBox.Text = buildILevel ?? String.Empty;
            rescueTargetILevelBox.Text = targetILevel ?? String.Empty;
            rescueEcuBox.Text = ecuHexList ?? String.Empty;
        }

        internal bool TriggerRescueAttachFileForTest(string filePath)
        {
            return AttachRescueXmlFile(filePath);
        }

        internal VehicleBagImportResult TriggerRescueSaveBagForTest()
        {
            return SaveRescueToBag();
        }

        internal bool TriggerRescueExportJsonForTest(string destPath)
        {
            return ExportRescueJsonToFile(destPath);
        }

        private void ShowNotices()
        {
            using (Font titleFont = new Font(Font.FontFamily, 10.5f, FontStyle.Bold))
            using (Font closeFont = new Font(Font.FontFamily, 11.5f, FontStyle.Bold))
            using (Font boxFont = new Font("Consolas", 9.5f))
            using (Form noticeForm = new Form {
                FormBorderStyle = FormBorderStyle.None,
                AutoScaleMode = AutoScaleMode.None,
                Text = InstallerText.Get("Notices"),
                StartPosition = FormStartPosition.CenterParent,
                Size = DpiHelper.ScaleSize(640, 440, dpiScale),
                BackColor = OuterBorderGray,
                ForeColor = TextPrimary,
                Font = Font,
                Padding = new Padding(1),
                KeyPreview = true
            }) {
                noticeForm.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) noticeForm.Close(); };
                TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = CanvasGray };
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(42)));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                TableLayoutPanel bar = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = NavyHeader, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(42)));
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
                DisableMnemonics(noticeForm);
                noticeForm.ShowDialog(this);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            SingleInstanceCoordinator singleInstance = null;
            object wakeGate = new object();
            InstallerWindow activeWindow = null;
            bool pendingWake = false;
            try {
                if (!InstallerWindow.DisableSingleInstanceForTest) {
                    singleInstance = SingleInstanceCoordinator.AcquireOrSignalExisting(
                        InstallerWindow.SingleInstanceMutexName,
                        InstallerWindow.SingleInstanceWakeEventName,
                        delegate {
                            InstallerWindow target;
                            lock (wakeGate) {
                                target = activeWindow;
                                if (target == null || !target.IsHandleCreated) {
                                    pendingWake = true;
                                    return;
                                }
                            }
                            try {
                                target.BeginInvoke((Action)delegate {
                                    if (!target.IsDisposed) {
                                        target.RestoreAndActivateFromExternalSignal();
                                    }
                                });
                            }
                            catch (Exception) { }
                        });
                    if (!singleInstance.IsPrimaryInstance) {
                        return;
                    }
                }
                using (InstallerWindow window = new InstallerWindow(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location))) {
                    window.Shown += delegate {
                        bool wakeNow = false;
                        lock (wakeGate) {
                            activeWindow = window;
                            if (pendingWake) {
                                pendingWake = false;
                                wakeNow = true;
                            }
                        }
                        if (wakeNow && !window.IsDisposed) {
                            window.RestoreAndActivateFromExternalSignal();
                        }
                    };
                    window.FormClosed += delegate {
                        lock (wakeGate) {
                            if (activeWindow == window) activeWindow = null;
                        }
                    };
                    Application.Run(window);
                }
            }
            catch (Exception error) {
                string message;
                if (error is InvalidDataException) message = InstallerText.Get("ErrNotIstaDir");
                else if (error is IOException) message = InstallerText.Get("ErrNotIstaDir");
                else if (error is UnauthorizedAccessException || error is Win32Exception) message = InstallerText.Get("ErrAccessDenied");
                else message = InstallerText.Get("ErrGeneric");
                MessageBox.Show(message, InstallerText.Get("Title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally {
                if (singleInstance != null) singleInstance.Dispose();
            }
        }
    }
}
