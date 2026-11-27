# ISTA オフラインワークベンチ（検証済み最適化プリセット・認証設定・事前パッケージ検証）実装計画

## 1. 背景と目的

本プロジェクトは、AOS アカウントを一切使用せず（かつ今後も保有しない前提で）、外部計算または事前取得した認証・計算済みデータ（SFA / KDS / セキュアコーディング 2.0 / ECU 証明書検証 / FSC・SWT / Sec4Diag / 保護トークン）を完全オフライン環境下で ISTA へ安全に仲介・注入するためのゼロ外部依存パッチ基盤である。

フェーズ 1（9 モジュール：`d80a898`）および並行進行中のフェーズ 2（`feat/offline-kds-hdd-fsc`：11 モジュール構成、`KdsOffline` + `HddNavFsc` 追加）により、オンラインブロックの CIL 介入基盤はほぼ網羅された。一方、実運用では以下の課題が残っている：

1. ISTA 4.60.30.33676 では `ISTAGUI.exe.config` および未設定レジストリの既定値により、**ENET ケーブル経由のプログラミング制限**、**非表示の安全／FSC 即時操作メニュー（Sofortaktionen）**、**未知故障コードの非表示**、**FASTA / TRIC Central / OBFCM / Speedlink / NTP 等の無効なオンライン待機処理**が残存している。
2. 監視フォルダパスやタイムアウト設定（`settings.json`）は、車両接続後に `AuthWindow` が開くまで GUI から確認・変更できない。
3. 上流から受領した `.json` / `.zip` / `.fsc` / `.xml` 応答パッケージを車両接続・プログラミング実行前に単体検証する手段がなく、VIN 不一致・CAFD/BTLD 欠落・証明書期限切れを現場で初めて検知するリスクがある。

本計画では、`PatchTool.cs` の CIL 構造パッチには一切手を加えず、従来のインストーラーを 3 タブ構成のボーダーレスフラット UI **「ISTA オフラインワークベンチ」**（`工作台` / `验包` / `部署`、導入配下に `补丁` / `优化` サブタブ）へ統合した現行仕様と受入基準を定める。

### 設計上の基本原則

- **完全オフライン・ゼロ AOS 前提**：ISTA 側・インストーラー側・ヘルパー DLL 側のいずれにも外部 HTTP/HTTPS 通信や AOS ログイン依存を追加しない。
- **コンパイラと依存境界の厳守**：.NET Framework 4.x `csc.exe`（C# 5.0）および `/warnaserror+` を厳守する（`?.`・`$""`・`nameof`・`out var`・`=>` 式本体メンバー禁止）。`Bridge.IstaManualAuth.dll` の外部非フレームワーク参照は引き続き `QRCoder.dll` のみとする。
- **リベース独立性**：フェーズ 3 は新規クラス・インストーラー拡張・共通検証ライブラリを中心に構成し、`PatchTool.cs` に対して新規メソッド書き換えを加えない。フェーズ 2 マージ後そのまま綺麗にリベースできる構成とする。

---

## 2. 柱 A：ISTA 4.60 検証済みオフライン最適化プリセット（4 グループ・41 実効キー）

### 2.1 `ConfigSettings` 優先順位の実測根拠（無改変・無ファイル汚染原則）

`E:\ISTA\TesterGUI\bin\Release\RheingoldCoreFramework.dll`（`4.60.30.33676`）内の `BMW.Rheingold.CoreFramework.ConfigSettings::GetConfigStringInternal` を CIL 解析した結果、ISTA の設定読み込み優先順位は以下の通りであることを確認した：

1. **`HKEY_LOCAL_MACHINE\SOFTWARE\BMWGroup\ISPI\Rheingold`**（`Registry64` 優先、必要に応じて 32-bit ビュー参照）— **最優先**
2. `HKEY_CURRENT_USER\SOFTWARE\BMWGroup\ISPI\Rheingold`
3. `ISTAGUI.exe.config`（`ConfigurationManager.AppSettings`）
4. コード内ハードコード既定値

したがって、最適化プリセットの書き込み先は **`HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold`（64-bit レジストリビュー）のみ**に限定する（インストーラーの既存 `platform:x64`＋`requireAdministrator` マニフェスト権限をそのまま活用）。`ISTAGUI.exe.config` や ISTA 本体バイナリの書き換えは一切行わないため、アップデート整合性やファイルハッシュ監視に影響を与えない。

### 2.2 全 41 実効キー一覧（ISTA 4.60.30.33676 全アセンブリ CIL 監査済み）

レガシー資料に散見される未参照キー（例：`enableENETprogramming`、`DatabaseProvider.EnableDatabaseCache`、`LoadCacheInBackground` 等、4.60 の CIL 上に参照が存在しないデッドキー）を除外し、`ISTAGUI.exe`・`RheingoldCoreFramework.dll`・`RheingoldProgramming.dll`・`RheingoldSessionController.dll`・`RheingoldDiagnostics.dll` 等 9 アセンブリ上で実際に読み取られることが確認された **41 キーのみ**を 4 グループへ収録する。

#### グループ 1：`EnetProgramming`（ENET ケーブルプログラミング有効化・2 キー）

本機 `HKLM` に残存していた旧キー `BMW.Rheingold.ISTAGUI.enableENETprogramming = True` は 4.60 の対策計画状態機械から参照されず、`TherapyPlanCalculated::ProgrammingViaEnetEnabled` は `CircumventProgramingProhibitionPlus`（既定 `false`）を参照している。これを補完して ENET ケーブルでのプログラミング実行を解放する。

| レジストリキー名（`HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold`） | 目標値 | ISTA 4.60 実測参照元・役割 |
| --- | --- | --- |
| `BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibitionPlus` | `"True"` | `RheingoldProgramming::TherapyPlanCalculated::ProgrammingViaEnetEnabled`（ENET 経由対策計画実行の許可） |
| `BMW.Rheingold.RheingoldSessionController.CircumventProgramingProhibition` | `"True"` | `RheingoldProgramming::ProgrammingUtils::ProhibitionIsCircumvented`（プログラミング制限解除） |

#### グループ 2：`OfflineQuickActions`（非表示のオフライン安全・FSC 即時操作メニュー解放・15 キー）

ISTA 4.60 既定では `TherapyPlanModel::InitSwiActionsImmediate` / `InitAdditionalSwiActions` 等がこれらをすべて `false`（非表示）としている。有効化することで、全車対策計画の完了を待たずとも車両管理・特殊操作メニューから対象機能を直接呼び出せる（各オンライン通信は既存のオフラインパッチ群が捕捉する）。

| レジストリキー名（`HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold`） | 目標値 | ISTA 4.60 実測参照元・役割 |
| --- | --- | --- |
| `BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktion` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate` / `SFAApiManager`（SFA 即時メニュー表示） |
| `BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionManualActivation` | `"True"` | `SFAApiManager::StartSecureFeatureActivationManagement`（SFA 手動取込サブメニュー） |
| `BMW.Rheingold.Programming.Security.SFA.DisplaySofortaktionAutomaticActivation` | `"True"` | `SFAApiManager::StartSecureFeatureActivationManagement`（SFA 自動パス経由起動） |
| `BMW.Rheingold.Programming.Security.SC.DisplaySofortaktion` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate`（セキュアコーディング 2.0 即時メニュー表示） |
| `BMW.Rheingold.Programming.Security.SC.DisplaySofortaktionManualCalculation` | `"True"` | `SecureCodingInteractionManager::Init`（SC 手動計算・応答取込パス表示） |
| `BMW.Rheingold.Programming.Security.SC.DisplaySofortaktionAutomaticCalculation` | `"True"` | `SecureCodingInteractionManager::Init`（SC 自動パス起動＝現行パッチで仲介） |
| `BMW.Rheingold.Programming.Security.SEM.DisplaySofortaktion` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate` / `SecureECUModeManagerFactory`（プログラミング保護 SEM メニュー表示） |
| `BMW.Rheingold.Programming.Security.Management.DisplaySofortaktion` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate`（セキュリティ管理全般メニュー表示） |
| `BMW.Rheingold.Programming.CertificateManagement.Enabled` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate`（ECU 証明書検証・更新メニュー有効化） |
| `BMW.Rheingold.Programming.CertificateManagement.DisplayCheckAndRenewECUValidationAutomatically` | `"True"` | `ECUValidationManager::StartCertificateManagement`（証明書検証・自動更新項目表示） |
| `BMW.Rheingold.Programming.CertificateManagement.DisplayFachfunktionen` | `"True"` | `ECUValidationManager::StartCertificateManagement`（証明書個別機能メニュー表示） |
| `BMW.Rheingold.Programming.KDS.OfflineActivation.Enabled` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate`（KDS 部品盗難防止オフライン有効化表示） |
| `BMW.Rheingold.Programming.Security.Allow.Lcs.Kds.TestWithoutServicePrograms.Enabled` | `"True"` | `TherapyPlanModel::InitSwiActionsImmediate`（サービスプログラム無し LCS/KDS テスト実行解放） |
| `BMW.Rheingold.Programming.HDDUpdate.LocalFSCLoad.Enabled` | `"True"` | `HddManager::ShowFscDialog` / `UpdateFscDialogSelectedItem`（HDD ローカル FSC 読込選択肢表示） |
| `BMW.Rheingold.Programming.NavFscManagement.Enabled` | `"True"` | `TherapyPlanModel::InitAdditionalSwiActions`（ナビゲーション FSC 管理メニュー表示） |

#### グループ 3：`DiagnosticEnhancements`（診断・故障コード表示強化・4 キー）

| レジストリキー名（`HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold`） | 目標値 | ISTA 4.60 実測参照元・役割 |
| --- | --- | --- |
| `BMW.Rheingold.ISTAGUI.ShowHiddenDiagnosticObjects` | `"True"` | `DiagnosisObjectViewModel::IsNodeRelevant` 等 5 箇所（非表示診断オブジェクトの `* ` 付き表示） |
| `TesterGUI.HideUnknownFaults` | `"False"` | `FaultMemoryViewModelServiceBase::Initialize` 等 8 箇所（`ISTAGUI.exe.config` の `true` を上書きし未知故障コードを表示） |
| `BMW.Rheingold.Diagnostics.TestPlan.ShowFullDiagnosticPath` | `"True"` | `TestPlanType::BuildDiagnosticAncestorStructure`（テスト計画に診断ツリー完全パスを表示） |
| `BMW.Rheingold.NewFaultMemory.ExpertMode.Enabled` | `"True"` | `VehicleIdent::CheckForNewFaultMemory`（新故障メモリUI のエキスパート詳細ビュー有効化） |

#### グループ 4：`OfflineHygiene`（完全オフライン軽量化・不要送信／タイムアウト抑止・20 キー）

`ISTAGUI.exe.config` では現在も `FASTAEnabled = true`、`TransferECUKomViaFASTA = true`、`UseTricZenctralFor* = true` が指定されており、未接続環境でのタイムアウト待ちや `FASTAOut` ディスク肥大の原因となっている。AOS 無しの完全オフライン前提に合わせ、無効な遠隔送信・時刻同期・バックエンド参照を一括抑止しつつ、ローカルログの自動整理（HouseKeeping）を有効化する。

| レジストリキー名（`HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold`） | 目標値 | ISTA 4.60 実測参照元・役割 |
| --- | --- | --- |
| `FASTAEnabled` | `"False"` | `ProgrammingUtils::get_IsFastaEnabled` / `Logic::PrepareVehicleIdentification` |
| `BMW.Rheingold.Programming.FASTAEnabled` | `"False"` | `ProgrammingUtils::get_IsFastaEnabled`（プログラミング系 FASTA 収集無効化） |
| `BMW.Rheingold.FastaData.Background.Enabled` | `"False"` | `Logic::FastaDataShouldBeReadInBackground`（車両テスト中のバックグラウンド FASTA 読取停止） |
| `BMW.Rheingold.RheingoldSessionController.Logic.TransferECUKomViaFASTA` | `"False"` | `Logic::DisconnectEcuKom`（ECUKom 結果の FASTA 転送停止） |
| `BMW.Rheingold.Diagnostics.VehicleIdent.ReadFASTAData` | `"False"` | `ConfigSettings::IsVehicleIdentReadFastaDataActive`（識別時 FASTA 読込停止） |
| `BMW.Rheingold.OnlineMode` | `"False"` | `Bootstrapper::Initialize` 等 30 箇所（純オフラインモード明示固定） |
| `BMW.Rheingold.CoreFramework.TRICZentralActive` | `"False"` | `ConfigIAPHelper::IsTricZenctralActive`（TRIC Central 無効化） |
| `BMW.Rheingold.CoreFramework.PUKActive` | `"False"` | `ConfigIAPHelper::IsPUKActive`（PUK 個人データダウンロード抑止） |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForAllServices` | `"False"` | `TRICZentralUtility` 全 7 サービスフォールバック抑止 |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForFBM` | `"False"` | `TRICZentralUtility::get_UseTricZenctralForFBM`（`ISTAGUI.exe.config` の `true` 上書き） |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForNOP` | `"False"` | `TRICZentralUtility::get_UseTricZenctralForNOP` |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForSWT` | `"False"` | `TRICZentralUtility::get_UseTricZenctralForSWT` |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForSWTV3` | `"False"` | `TRICZentralUtility::get_UseTricZenctralForSWTV3` |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForServiceHistory` | `"False"` | `TRICZentralUtility::get_UseTricZentralForServiceHistory` |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForTechnicalCampaigns` | `"False"` | `TRICZentralUtility::get_UseTricZenctralForTechnicalCampaigns` |
| `BMW.Rheingold.CoreFramework.UseTricZenctralForVPS` | `"False"` | `TRICZentralUtility::get_UseTricZenctralForVPS` |
| `BMW.Rheingold.ISTAGUI.OBFCMFEATURESWITCHER` | `"False"` | `Logic::FilterToyotaObfcmIdentificator` 等 3 箇所（OBFCM 集計・送信停止） |
| `BMW.Rheingold.RheingoldSessionController.Logic.EnableSendingSpeedlinkData` | `"False"` | `Logic::DoVehicleTest` / `DoZgwRepair`（Speedlink 遠隔送信抑止） |
| `BMW.Rheingold.NtpTimeServer.Enabled` | `"False"` | `DateTimeProvider::get_IsUseNtpTimeServerEnabled`（起動／検証時 NTP サーバ待機抑止） |
| `BMW.Rheingold.Logging.HouseKeeping.Enabled` | `"True"` | `ISTAGUI::App::Init`（ログ肥大化の自動クリーンアップ維持） |

### 2.3 元値スナップショット保護と可逆復元仕様（`IstaOptimizer`）

- **バックアップ保存先**：`%ProgramData%\BridgeMobility\IstaManualAuth\registry-optimization-backup.json`
  - インストーラー既存の `PathGuard.CreatePrivateTree`＋`PathGuard.VerifyPrivateTree`（およびリパースポイント拒否）で保護し、ISTA 配下の `_manual-auth-backup`（DLL パッチ復元専用）とは完全に分離する。
- **初回値の無損記録**：各キーを最初に変更する直前に `{ keyName, existed, valueKind, value }` を記録する。複数回「適用」を押しても、既にバックアップへ記録済みのキーは初期スナップショットを上書きしない（冪等性）。
- **可逆復元（Restore）**：一括復元（`RestoreAll`）を実行した場合、バックアップに `existed = true` とあるキーはその元の `valueKind`（`String` / `DWord` 等）および値へ正確に書き戻し、`existed = false` のキーは `DeleteValue(..., throwOnMissingValue: false)` により削除して適用前と完全同一のレジストリ状態へ戻す。
- **実行中ガード**：`ISTAGUI` または `IstaOperation` プロセスが起動中の場合は書き込みを拒否し、設定不整合を防止する。
- **状態判定**：グループ内の全キーが目標値（大文字・小文字不問の文字列一致）なら `Enabled`、すべて目標値でなければ `Disabled`、一部のみ一致なら `Partial` として一覧表示する。

---

## 3. 柱 B：認証設定パネル（`settings.json` 事前管理）

現行の `UserSettings.cs`（`%ProgramData%\BridgeMobility\IstaWorkbench\settings.json`）は、`AuthWindow` が車両セッション中に開いたタイミングでしか編集できない。本パネルにより、車載接続前のオフライン準備段階で以下を直接設定・保存できるようにする：

- **監視フォルダ自動化（`watchEnabled`）**：オン／オフ切替チェックボックス。
- **監視フォルダパス（`watchDirectory`）**：テキスト表示（読み取り専用または検証付き）＋「参照」フォルダ選択＋「開く」エクスプローラー起動ボタン。ネットワーク UNC／ネットワークドライブ・リパースポイント（ジャンクション／シンボリックリンク）・`Windows` / `Program Files` 等のシステムディレクトリへの指定を保存前に拒否する。
- **要求ファイル自動エクスポート（`autoExportToWatch`）**：`AuthWindow` 起動前／監視時に要求 JSON を監視フォルダへ自動書き出しするかどうかの切替。
- **待機タイムアウト（`timeoutSeconds`）**：数値入力またはプリセット（60〜3600 秒範囲クランプ、既定 600 秒）。
- **言語設定連携（`language`）**：`zh-CN` / `en-US` / `ja-JP` を `settings.json` に保存し、ウィンドウタイトルバー右上の `文/A` 言語切替ボタンと双方向同期させる。
- **既存フィールド温存**：`settings.json` 読み込み・書き戻し時には未知フィールド（および `lastIstaPath`）を破壊せず保持する。

---

## 4. 柱 C：オフライン応答パッケージ事前検証ツール（`PackageInspector`）

車両へ接続して措置計画や認証手順に入る前に、外部から受け取った応答ファイル群の書式・対象 VIN・内部証明書の有効期限をワンストップで事前点検する機能を追加する。

### 4.1 共有検査エンジン `src/PackageInspector.cs`

`Bridge.IstaManualAuth.dll` とインストーラー（`SFA安全认证补丁.exe`）の両方からソース共有コンパイルできる純粋オフライン検査クラス `PackageInspector` を新設する（外部依存ゼロ、`StrictJson.cs`・`System.IO.Compression`・`System.Security.Cryptography.X509Certificates.X509Certificate2`・`System.Xml.XmlReader`〔`DtdProcessing = Prohibit`, `XmlResolver = null`〕のみ使用）。

### 4.2 入力方式と自動種別判定・抽出項目

- **入力方式**：ファイル選択（「选择文件」：`.json;*.zip;*.xml;*.fsc;*.der;*.cer;*.crt`）、またはクリップボード等からのテキスト／JSON 直接貼り付け（＋任意の期待 VIN 照合欄）。管理者権限ウィンドウのため UIPI 回避としてドラッグ＆ドロップは無効化する。入力ファイルは 100% 読み取り専用で扱い、一時ファイルや設定を改変しない。
- **種別ごとの検査項目と抽出サマリー**：
  1. **SFA / KDS / 保護トークン（`.json` / `.zip`）**：`MessageFormatVersion`、`VIN17`（SFA/保護は厳密キー全一致、KDS は大文字・小文字不問 `VIN17` 17 桁全一致）、応答ステータス（`Overall` / `Detailed`）、トークン件数、各 ECU 診断アドレス（`0x..`）＋ `Feature` ID 一覧、重複キー／欠落フィールドの有無（v1 トークンの任意 `DiagnosisAddress` は実行時同様無視）。KDS オフライン応答 ZIP の場合は全 `.json` エントリの VIN 一貫性を検査する。
  2. **Sec4Diag CA・SubCA / S29 証明書（`.json`）**：厳密キー `vin17` 17 桁全一致、Base64 妥当性、`certificate` および `certificateChain` 各要素をローカル `X509Certificate2` としてパースし、Subject、有効開始日／期限日、および期限ステータスバッジ（`有效` / `即将过期` / `已过期`）を判定する。
  3. **セキュアコーディング 2.0（`.json` 応答、または `.ncd` / 応答 `.json` を含む `.zip`）**：`vin17`/`vin`/`vehicleVin`/`vehicleId`（前後空白除去・全一致）、`status`、`signedNcd[]` 内の `BTLD-SGBM-NO` / `CAFD-SGBM-ID` 一覧、または事前計算済み `.ncd` ファイル一覧（件数・CAFD 名・非空サイズ・`fp.xml` 同梱有無）を表示する。
  4. **ECU 証明書検証応答（`.json` / `.zip`）**：再帰 VIN 全一致、全体ステータス、および返却 ECU 証明書／バインディング項目数を表示する。
  5. **SWT / FSC 有効化コード（`.xml` / `.fsc` / `.der` / `.cer` / `.crt` / `.zip`）**：XML 内の `vinShort` / `vin`（FSC 種別のみ 7 桁末尾一致を許容）、`ApplicationNo`＋`UpgradeIndex` 組、証明書同梱有無、およびバイナリ FSC（ヘッダ版数・`AppNo/UI`・`VIN7`・末尾 128 バイト RSA-MD5 署名構造）の整合性を検査し、必須要素欠落を報告する。

### 4.3 セキュリティ・境界防御（既存基準と完全統一）

- ZIP 展開はすべてメモリ上（`ZipArchive`）での読み取り専用検査に留め、ディスク展開を行わない。
- ZIP 内エントリ上限は種別ごとの実行時基準に完全一致させ（NCD アーカイブ **512 エントリ**・FSC アーカイブ **256 エントリ**・KDS アーカイブ **64 エントリ**）、単体最大 **16 MB**・総非圧縮サイズ上限は **NCD / FSC アーカイブ 32 MB・KDS 等 16 MB**（テキスト／XML も `16 MB` 上限）、`..` 部分文字列を含むパスやドライブ／ルート付きパス・不正制御文字の即時拒否、ならびに NCD アーカイブ内の未対応ファイル・重複 `.ncd` の拒否を実施する。
- JSON は常に `StrictJson.ParseObject` により重複キーと構文エラーを拒否する。XML は必ず XXE 無効化（`DtdProcessing.Prohibit` + `XmlResolver = null`）で読み取る。

---

## 5. UI・レイアウト設計（3 タブ・ボーダーレスフラット統一）

### 5.1 ウィンドウ骨格（Dell 風純色フラットデザインの継承）

既存の `InstallerWindow.cs` のビジュアル規範を厳格に維持する：
- カラーパレット固定：ヘッダー `#142B45`（ホバー `#1E3B5C`）、プライマリボタン `#1C69D4`（ホバー `#1555AC`、押下 `#10458B`）、キャンバス `#F3F5F7`、カードパネル `#FFFFFF`、無効化ボタン `#E2E7ED` / `#8A99AA`（`EnabledChanged` イベントで必ず色同期）、閉じる押下 `#921B12`。
- コーナー丸めなし、グラデーションなし、不要な装飾罫線・長文説明なし。
- タイトルバー右上の言語切替は単一の **`文/A`** トグルボタンのまま維持し、3 言語（`zh-CN` → `en-US` → `ja-JP`）の循環切替＋ `settings.json` 永続化を全タブへ即時反映する。

### 5.2 3 タブ構成とウィンドウサイズ管理

ヘッダー直下にフラットな 3 タブバー（非選択背景 `#FFFFFF` / 選択文字色 `#1C69D4`＋下部 `2px` `#1C69D4` アンダーラインインジケータ、枠線なし。白地カード上の副ボタンは `#F3F5F7`／ホバー `#E6EBF0`／押下 `#D5DEE8` で視認性を確保）を配置する：

1. **タブ 1：ワークベンチ（`工作台` / `Workbench` / `ワークベンチ`）**
   - 現行 ISTA 準備状態サマリー＋「ISTA を起動」（起動後はカプセル小窓へ折り畳み）、および車両別オフラインデータバッグ（`VehicleBags`、`%ProgramData%\BridgeMobility\IstaWorkbench` 管理、ファイル選択追加・クリア・フォルダを開く。管理者権限ウィンドウのためファイルドラッグ＆ドロップは無効）。
2. **タブ 2：検証（`验包` / `Verify` / `検証`）**
   - **上段カード（認証設定）**：監視フォルダ有効チェックボックス・監視フォルダパス表示＆「選択」「開く」ボタン・自動エクスポートチェックボックス・タイムアウト秒数入力・保存ボタン（`%ProgramData%\BridgeMobility\IstaWorkbench\settings.json`）。
   - **下段カード（応答パッケージ検証）**：期待 VIN 入力（任意）＋「ファイル選択」・テキスト貼り付け欄・構造化結果表示エリア＋ヘッダーステータス表示（合否バッジ＋バッグ保存ボタン、クライアント表示文言から内部技術語を排除）。
3. **タブ 3：導入（`部署` / `Deploy` / `導入`）**
   - **サブタブ 1：パッチ（`补丁` / `Patch` / `パッチ`）**：ISTA パス選択、11 モジュール対応一覧＋ライセンスリンク＋「インストール」「復元」ボタン。
   - **サブタブ 2：最適化（`优化` / `Optimize` / `最適化`）**：4 グループ 41 キーのチェックボックス＋状態バッジ＋件数表示＋「適用」「復元」（0 件選択時は警告表示、バックアップ JSON 破損時は「復元」有効化＋確認ダイアログ経由の初期化救済）。

ウィンドウサイズは文字切れ・ボタン圧迫・見切れをゼロにするため **`600 x 560` 固定サイズ**（DPI スケーリングは既存の `AutoScaleMode.Dpi` 準拠、`MinimumSize = MaximumSize = ClientSize`）とし、全 `TableLayoutPanel` に明示的な絶対値 `RowStyles` を設定してボタン伸縮によるテキスト上下切れを防止する。

### 5.3 多言語ラベル対照表（ZH / EN / JA）

| キー | 簡体中文 (`zh-CN`) | English (`en-US`) | 日本語 (`ja-JP`) |
| --- | --- | --- | --- |
| `TabWorkbench` | `工作台` | `Workbench` | `ワークベンチ` |
| `TabVerify` | `验包` | `Verify` | `検証` |
| `TabDeploy` | `部署` | `Deploy` | `導入` |
| `TabPatch` | `补丁` | `Patch` | `パッチ` |
| `TabOptimize` | `优化` | `Optimize` | `最適化` |
| `OptEnetTitle` | `ENET 网线编程解锁` | `Enable ENET Programming` | `ENET ケーブルプログラミング有効化` |
| `OptQuickTitle` | `显示隐藏安全与 FSC 入口` | `Show Hidden Security & FSC Actions` | `非表示の安全・FSC メニュー表示` |
| `OptDiagTitle` | `显示隐藏诊断与未知故障码` | `Show Hidden Diag & Unknown DTCs` | `隠し診断項目・未知故障コード表示` |
| `OptHygieneTitle` | `纯离线提速与关闭诊断上报` | `Offline Speedup, Mute Reports` | `オフライン高速化・送信抑止` |
| `OptStateOn` | `✓ 已启用` | `✓ Active` | `✓ 有効` |
| `OptStateOff` | `— 未启用` | `— Inactive` | `— 未適用` |
| `OptStatePartial` | `! 部分启用` | `! Partial` | `! 一部適用` |
| `OptApply` | `应用` | `Apply` | `適用` |
| `OptRestore` | `还原` | `Restore` | `復元` |
| `ToolWatchEnable` | `启用监听目录` | `Enable Watch Folder` | `監視フォルダを有効化` |
| `ToolAutoExport` | `自动导出请求` | `Auto-Export Requests` | `要求を自動出力` |
| `ToolTimeout` | `等待超时（秒）` | `Wait Timeout (sec)` | `待機タイムアウト（秒）` |
| `ToolSaveSettings` | `保存` | `Save` | `保存` |
| `ToolVerifyTitle` | `离线包校验` | `Package Verify` | `パッケージ検証` |
| `ToolOpenFile` | `选择文件` | `Open File` | `ファイル選択` |
| `ToolInspectPaste` | `校验文本` | `Verify Text` | `テキスト検証` |

---

## 6. 変更対象ファイルと実装フェーズ分割

### 6.1 変更・新規ファイル一覧

| ファイルパス | 種別 | 役割 |
| --- | --- | --- |
| `src/PackageInspector.cs` | 新規 | 純オフライン応答パッケージ検査エンジン（SFA/KDS/SEM・Sec4Diag X.509 期限・SC 2.0・ECU 検証・FSC/SWT） |
| `installer/src/IstaOptimizer.cs` | 新規 | 4 グループ 41 キー定義、`IRegistryStore` 抽象化（実機 `Registry64`／テストモック）、初回バックアップ・可逆復元エンジン |
| `installer/src/InstallerWindow.cs` | 改修 | 3 タブ統合 UI（パッチ／最適化／ツール）、`IstaOptimizer`・`UserSettings`・`PackageInspector` 接続、`文/A` 全タブ同期 |
| `installer/src/InstallerEngine.cs` | 軽微改修 | `settings.json` の全フィールド統合読み書き補助（既存フィールド非破壊マージ＋ウォッチ設定検証） |
| `installer/build.ps1` | 改修 | 新規 `.cs`（`IstaOptimizer.cs`・`PackageInspector.cs`・`StrictJson.cs` 等最小共有セット）をビルド対象へ組込（UTF-8 BOM 維持） |
| `tests/PackageInspectorTests.cs` | 新規 | `PackageInspector` 全種別正常系・期限切れ X.509・VIN 不一致・ZipSlip・重複 JSON キー・XXE XML 拒否テスト |
| `installer/tests/OptimizerTests.cs` | 新規 | インメモリ `IRegistryStore` による初回バックアップ・冪等再適用・完全可逆復元・部分適用状態判定・ISTA 稼働中ブロック検査 |
| `installer/tests/InstallerTests.cs` | 改修 | 3 タブ UI 検証、`600x560` 全行サイズ確認、最適化／ツール設定表示、全 3 タブスクリーンショット取得対応 |
| `installer/tests/StartupTests.ps1` | 改修 | 3 タブ化後も起動時 UAC／単一タイトル検知・`文/A` 切替・既存テスト閾値が正常に通ることを確認（UTF-8 BOM 維持） |

### 6.2 段階的実装順序

1. **Step 1**：`src/PackageInspector.cs` の実装と単体テスト（`tests/PackageInspectorTests.cs`）の作成・通過確認（`Bridge.IstaManualAuth.dll` への不要参照増がないことを Mono.Cecil 検査で確認）。
2. **Step 2**：`installer/src/IstaOptimizer.cs` の実装とモックレジストリ単体テスト（`installer/tests/OptimizerTests.cs`）の作成・通過確認（実機レジストリへのテスト汚染ゼロを保証）。
3. **Step 3**：`installer/src/InstallerWindow.cs`・`InstallerEngine.cs`・`installer/build.ps1` の統合（3 タブ実装＋全 3 言語キー＋`EnabledChanged` 色同期）。
4. **Step 4**：全テストチェーン実行（`build.ps1` → `tests\run.ps1 -Ui` → `installer\build.ps1` → `installer\tests\run.ps1` → `installer\tests\StartupTests.ps1`）＋3 タブ全画面の左右比較スクリーンショット生成・目視検証。
5. **Step 5**：実機 `E:\ISTA`（4.60.30.33676）での検証（パッチャー整合・`IstaOptimizer` 適用・`ISTAGUI.exe` 起動スモーク・全最適化の可逆復元後に元レジストリと完全一致することを検証）。

---

## 7. セキュリティ・非改変制約・受入検証マトリクス

### 7.1 絶対不変条件

- `Bridge.IstaManualAuth.dll` の外部参照は引き続き **`QRCoder.dll` のみ**（ISTA・WebView2・Newtonsoft.Json・HTTP クライアント参照禁止）。
- `PatchTool.cs`・`NativePatchTool.exe` の既存ターゲットアセンブリおよび既存 9 モジュール（フェーズ 2 合流後は 11 モジュール）の構造検証ロジックは非改変。
- `ISTAGUI.exe.config` や `<IstaRoot>\TesterGUI\bin\Release` 配下の未指定ファイルは一切改変しない。
- 全 `.cs` は C# 5.0 構文（`/warnaserror+` 準拠）、非 ASCII `.ps1` は UTF-8 BOM、新規テキストは UTF-8 LF とする。
- テスト実行前後に `%ProgramData%\BridgeMobility\IstaWorkbench\settings.json` およびテストで使用する一時レジストリ・一時ディレクトリを確実にバックアップ／復元・削除する。

### 7.2 完了時受入検証マトリクス

| 検証項目 | コマンド / 手順 | 合格基準 |
| --- | --- | --- |
| ヘルパー＆DLL パッチ全試験 | `tests\run.ps1 -Ui` | 全単体テスト＋`PackageInspectorTests`＋構造／署名／CLR JIT 検証＋UI スモーク 100% 通過 |
| インストーラー＆最適化試験 | `installer\build.ps1` → `installer\tests\run.ps1` | `OptimizerTests` 全通過、マルチバージョン検査全通過、3 タブ UI 描画異常なし |
| 起動統合試験 | `installer\tests\StartupTests.ps1` | 全フォーカス起動試験（タイトル検出・言語切替含む）通過 |
| UI 前後比較目視確認 | パッチ／最適化／ツール各タブ PNG 生成後 `read_file` 目視 | 文字切れ・ボタン潰れ・要素重なりゼロ |
| 実機適用＆無損復元検査 | `E:\ISTA` でプリセット適用 → `ISTAGUI.exe` 起動確認 → 復元 | エラーログ無し起動完了、復元後の `HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold` が適用前スナップショットと完全一致 |
