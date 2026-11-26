# セキュアコーディング 2.0・ECU 証明書検証・FSC 取込のオフライン統合計画

## 1. 背景と目的

現行の 6 モジュール構成（`SecureTokenAuto`・`SecureTokenManual`・`SfaPackage`・`ProgrammingProtection`・`Sec4DiagDiagnostic`・`Sec4DiagPsdzAos`）では、SFA・KDS・プログラミング保護・Sec4Diag 診断証明書の完全オフライン連携と、ボーダーレスフラット `AuthWindow`＋ローカル監視フォルダ（`.json` / `.zip` 自動エクスポート＆自動取込）を確立した。

本計画では、ISTA 4.60.30.33676 の `RheingoldProgramming.dll` および `RheingoldSessionController.dll` の静的 CIL 解析に基づき、オフライン環境でコーディング・部品交換・機能有効化を阻害する残り 3 つの対話型オンライン機能について、同一のゼロ外部依存・構造適応型パッチ基盤へ統合する仕様と受入基準を定める。

## 2. 対象スコープと既存カバー範囲の整理

既存の 6 モジュールを温存したまま、独立した 3 つの構造適応モジュール（計 9 モジュール体制）を追加し、非搭載バージョンでは `NotPresent` としてスキップ、搭載バージョンでアンカー不一致があれば `Unsupported` として書き込みを拒否（Fail-Closed）する。

| モジュール ID | 対象機能 | 対象アセンブリ | 既存動作との役割 |
| --- | --- | --- | --- |
| `SecureCoding` | セキュアコーディング 2.0（NCD 2.0 計算・署名） | `RheingoldProgramming.dll` | オンライン要求を `AuthWindow`＋監視フォルダで仲介（SCB `ResponseJson` および `.ncd` `.zip` の両対応） |
| `EcuValidation` | ECU 証明書検証・IPB 証明書／バインディング更新 | `RheingoldProgramming.dll` | サーバー到達チェックのオフライン通過＋証明書要求／取得のオフライン仲介＋車両接続時 IPB 事前検証の解放 |
| `FscImport` | SWT / FSC 有効化コード・ナビ地図 FSC 取込 | `RheingoldProgramming.dll` | 監視フォルダ自動一致取込および `AuthWindow` による `.xml` / `.fsc`+証明書 / `.zip` 一括取込（15 桁 IBAC 手入力画面は維持） |

### 既存カバー範囲の確認：中国仕様ゲートウェイトークン（Sec4CN SP21）

`RheingoldSessionController.SpecialSecurityCaseManager::HandleSecureTokenImportForSec4CnSp21` および `RheingoldProgramming.ProgrammingService::ImportSecureTokenForSec4CnSp21` を CIL レベルで検証した結果、既定設定（`BMW.Rheingold.Programming.Sec4Cn.AutomaticActionForTokenImportEnabled` の既定値 `true`）では `SecureEcuModeService::WriteSfaNewFeatureForVehicleAutomatic("0x10", 0x00DA21, ...)` が呼び出される。この経路は既に `SecureTokenAuto`（`SfaNewFeature`）で完全捕捉済みであるため、重複フックは追加せず、実 DLL を使ったエンドツーエンドのオフライン実行テストを回帰スイートへ追加して動作保証する。

---

## 3. 詳細設計

### 3.1 モジュール 7：`SecureCoding`（セキュアコーディング 2.0）

#### 対象クラスとメソッド
- `BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic`
  - `CalculateAndSignNcd(String requestJsonfilePath)` -> `BoolResultObject<ResponseJson>`
  - `RequestOnlineNcdCalculationViaIsta()` -> `IBoolResultObject`（結果取り込み・コンテキスト反映の確認対象）
- `BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingManager`
  - `RequestOfflineNcdCalculation()`（ネイティブ手動フォールバック経路の整合確認・二重保存抑制）

#### 処理フローとデータ契約
1. **要求の捕捉**：`SecureCodingManager::RequestOnlineNcdCalculation()` が `RequestOnlineNcdCalculationViaIsta()` 経由で `GenerateRequestFileForNcdCalculation("")` を実行し、PSdZ から算出された要求ファイル（`requestJsonfilePath`：`VIN17`・`fa`・`vpc`・`calcEcuData`〔対象 `btld`/`cafd` 一覧〕を含む JSON）を生成した直後、`CalculateAndSignNcd(requestJsonfilePath)` の冒頭でサーバー送信（`RequestNcdCalculationFromSCBService`）の前に介入する。
2. **要求識別子**：`AuthRequest` 種別を `SecureCoding` とし、要求ファイル内の `VIN17`（未記載時はコンテキスト側車両 VIN）と `cafd` 対象リストをメタ情報として `AuthWindow` ヘッダー（車両 VIN＋`SecureCoding` バッジ＋対象概要）へ表示する。
3. **二重形式の応答受付（`ReplyAdapter`）**：
   - **形式 A（SCB ネイティブ `ResponseJson`：`.json` または単一 JSON を含む `.zip`）**：`status`・`vin17`・`signedNcd[]`（`cafd`・`btld`・Base64 `ncd`）・`fp`・`vpcRequest` / `vpcResponse` を検証し、`StrictJson` で欠落や不正ステータスコード・VIN 不一致を拒否した上でネイティブ `ResponseJson` インスタンスへハイドレートし、`CalculateAndSignNcd` の `BoolResultObject<ResponseJson>` 成功結果として返却する（後続の `SetFpAndVpcFromBackendToPsdzContext` と `SaveCalculatedNCDs` は ISTA 標準コードがそのまま処理する）。
   - **形式 B（オフライン事前計算済み `.ncd` アーカイブ：`.ncd` ファイル群を含む `.zip`）**：`.zip` 内に 1 件以上の `.ncd` ファイルが存在し、かつ請求 `calcEcuData` に含まれる各 CAFD 識別子とファイル名／サイズ妥当性（パストラバーサル禁止・サイズ上限検査）を満たす場合、対象の VIN 専用 NCD 保存ディレクトリ（`SecureCodingConfig.NcdRootDirectory` 配下）へ安全に展開し、必要な場合は同梱の `fp.xml` 等をコンテキストへ反映した上で、二重書き込みを防ぐ整合済み `ResponseJson` / 成功結果を返却する。
4. **キャンセル・タイムアウト伝播**：ユーザーが明示キャンセルまたは 600 秒タイムアウトした場合、`OperationCanceledException` / `TimeoutException` 相当の明確な失敗 `BoolResultObject<ResponseJson>` を返し、呼び出し元のオンライン失敗リカバリで冗長な重複ダイアログが開き続けないようキャンセル状態を記録・伝播する。

### 3.2 モジュール 8：`EcuValidation`（ECU 証明書検証・IPB 証明書更新）

#### 対象クラスとメソッド
- `BMW.Rheingold.Programming.Common.ECUValidationService`
  - `CheckECUValidationServer()` -> `Void`（`IsValidationServerOnline` にオフライン通過結果を格納）
  - `RetrieveCertificatesFromServer(String requestJsonData)` -> `BoolResultObject<String>`
- `BMW.Rheingold.Programming.Controller.ECUValidation.ECUValidationInteraction`
  - `ShowManualRequestValidation(...)` / `ShowManualRenewValidation(...)`（自動経路キャンセル時の抑止・フォールバック整合）

#### 処理フローとデータ契約
1. **サーバー到達確認の解放**：`CheckECUValidationServer()` を構造パッチして `IsValidationServerOnline` を `BoolResultObject.SuccessResult` に設定する。これにより診断接続初期の `SpecialSecurityCaseManager::HandleIpbValidation()` およびプログラミング準備の `ECUValidationCheckAndRenewAutomaticallyTransitionTable` が `CheckServerAvailability` で遮断されず、`AutomaticRenewValidation()` へ直進する。
2. **要求の捕捉**：`AutomaticRenewValidation()` が車体・ECU から証明書状態を読み出して `RequestValidationData`（JSON）を生成し、`RetrieveCertificatesFromServer(requestJsonData)` を呼び出したタイミングで介入する。
3. **応答検証と返却**：`AuthRequest` 種別を `EcuValidation` とし、`AuthWindow`＋監視フォルダ経由で `.json` または `.zip`（中の JSON 抽出）を受け取る。`StrictJson` による構造検証・VIN17 一致チェック・暗号化セッション管理を経て応答 JSON 文字列を `BoolResultObject<String>` 成功結果として返却する。以降の `SaveValidationJson` および `RenewECUCertificatesFromECUValidationService` は ISTA ネイティブ実装により PSdZ へ証明書・バインディング・キーパックを書き込む。
4. **キャンセル伝播**：`RetrieveCertificatesFromServer` がユーザーキャンセルされた場合は、直後のエラー記録で意図通り終了させ、不要な再試行や手動ファイル選択画面へのループを防ぐ。

### 3.3 モジュール 9：`FscImport`（SWT / FSC 有効化コード取込）

#### 対象クラスとメソッド
- `BMW.Rheingold.Programming.Common.FscImportService`
  - `DownloadRepFsc()` -> `Void`
  - `DownloadNewFsc()` -> `Void`
- `BMW.Rheingold.Programming.Controller.FscImportManager`
  - `CheckFscImportState()` / `ShowImportManualPage()`（監視フォルダ・`AuthWindow` で充足済み／キャンセル時の不要ウィザード抑制）

#### 二段階オフライン解決フロー（15 桁 IBAC 画面は非改変）
1. **介入トリガー**：`FscImportManager::Start` または更新画面で `DownloadRepFsc()` / `DownloadNewFsc()` が呼ばれた際、ネイティブ処理前に不足している FSC リスト（`VIN17`・各対象の `ApplicationNumber` と `UpgradeIndex`）を取得する。不足が 0 件なら何もしない。
2. **第 1 段階：監視フォルダからの無操作自動取込**：ユーザー設定でローカル監視フォルダが有効な場合、`AuthWindow` を開く前に同フォルダ内の `.xml` / `.fsc`+証明書 / `.zip` ファイルを走査し、対象 `VIN17` および必要 `AppNo/UpgradeIndex` と一致するファイルが揃っていれば一時作業ディレクトリ（`OwnedFiles` 管理下）へ展開し、`ISWTProcessorInternal.DeserializeSWTCodesFromFiles` ＋ `EvaluateFscs` ＋ `WriteSWTCache` を実行して画面を出さずに完了させる。
3. **第 2 段階：`AuthWindow` によるオフライン連携**：監視フォルダ未設定または一致ファイル不足時は、対象 `VIN17` と不足 `AppNo/UpgradeIndex` 一覧を JSON／QR コードとして表示する `AuthWindow`（`FscActivate` 種別）を 1 回表示する。ドラッグ＆ドロップ、ファイル取込、貼り付け、または監視フォルダへの新規配置で `.xml` / `.fsc`+証明書 / `.zip` を受け取り、展開・解析・不足チェックを通過したものを取り込んでネイティブの複数ステップフォルダ選択ウィザード（`ShowImportManualPage` 等）をスキップする。
4. **IBAC 手入力の保護**：純粋な 15 桁英数字コード手入力（`CheckIbac` / `ShowIbacInputPage`）はファイル／サーバー通信を行わないローカル業務入力であるため変更せず、既存のネイティブ UI を維持する。

### 3.4 UI・多言語・インストーラー拡張方針

- **ウィンドウデザイン**：既存の Dell 風ボーダーレスフラット・純色配色（`#142B45`・`#1C69D4`・`#F3F5F7`・`#FFFFFF`）およびタイトルバー単一 `文/A` 言語切替ボタンを変更せず踏襲し、説明文や装飾枠は追加しない。
- **`src/Localization.cs`**：トップバッジ表示およびエラー文言用に `SecureCoding` / `EcuValidation` / `FscActivate` の簡潔な 3 言語（`zh-CN`・`en-US`・`ja-JP`）ラベルを追加する。
- **`installer/src/InstallerWindow.cs`**：モジュールステータス一覧を 6 行から 9 行（`SecureTokenAuto`, `SecureTokenManual`, `SfaPackage`, `ProgrammingProtection`, `Sec4DiagDiagnostic`, `Sec4DiagPsdzAos`, `SecureCoding`, `EcuValidation`, `FscImport`）へ拡張し、ウィンドウ縦サイズを 9 行が過不足なく収まる高さへ最小限調整する。

---

## 4. セキュリティおよび安全性不変条件

- **完全オフライン**：`Bridge.IstaManualAuth.dll` およびインストーラー内に外部 HTTP/HTTPS 通信コードを一切持たない。
- **ゼロ ISTA 結合維持**：`Bridge.IstaManualAuth.dll` の外部非フレームワーク参照は引き続き `QRCoder.dll` のみとし、Mono.Cecil 静的検査でゲートする。
- **ZIP・アーカイブ防御**：`.ncd` `.zip` および FSC `.zip` 展開時はすべて `..` パストラバーサル拒否、シンボリックリンク／リパースポイント拒否、`MaxPayloadBytes`（16 MB / 展開総量 32 MB）上限を強制する。
- **DPAPI 保護とクリーンアップ**：一時保存セッションは `DPAPI.CurrentUser` で暗号化し、キャンセル・タイムアウト・取込完了後に即座に破棄・零クリアする。
- **Fail-Closed パッチ適用**：`PatchTool` および `NativePatchTool.exe` は各モジュールの呼び出しアンカーと例外領域不変条件を検証し、1 モジュールでも `Unsupported` となれば変更を一切書き込まない。

---

## 5. 受入基準・検証マトリクス（実装フェーズ完了条件）

1. **CLR / 署名 / 依存隔離検査**：`Bridge.IstaManualAuth.dll` の強名称署名・`QRCoder.dll` 単独参照維持・全 9 モジュール対象介入メソッドの CLR ロードおよび `RuntimeHelpers.PrepareMethod` JIT 準備 100% 通過。
2. **単体・アダプタ回帰テスト（`CoreTests` + `adapter.ps1` + `static.ps1`）**：
   - `SecureCoding`：ネイティブ `ResponseJson` 解析（`.json`/`.zip`）、`.ncd` ZIP アーカイブ展開・CAFD 照合・zip-slip 拒否・VIN17 不一致拒否。
   - `EcuValidation`：有効／エラー応答 JSON 検証、VIN17 照合、空データ・重複キー拒否。
   - `FscImport`：`.xml` / `.fsc`+証明書 / `.zip` 抽出、監視フォルダ無操作事前一致、AppNo/UpgradeIndex 照合、キャンセル時ウィザード抑止。
   - ZH / EN / JA 全新規文言キーの完全性検証。
3. **実 DLL オフラインネイティブ実行テスト（`OfflineNativeExecutionTests.cs`）**：
   - パッチ済み `RheingoldProgramming.dll` を直接ロードし、`SecureCodingLogic::RequestOnlineNcdCalculationViaIsta`、`ECUValidationService::CheckECUValidationServer` + `AutomaticRenewValidation`、`FscImportManager::Start`、および `ProgrammingService::ImportSecureTokenForSec4CnSp21` の 4 系統をオフラインで完走検証。
4. **マルチバージョン構造マトリクス（`MultiVersionPatchTests.cs` + `installer\tests\run.ps1`）**：
   - 4.60 基準（9/9 `Applied`）、将来版シフト模擬（9/9 `Applied`）、4.5x / 4.4x 相当の部分欠落模擬（該当外 `NotPresent`・残余 `Applied`）、および新規 3 モジュールのアンカー破壊に対する `Unsupported` Fail-Closed 拒否。
5. **UI スモーク・前後比較・実機検証**：
   - `tests\run.ps1 -Ui`、9 行化された `InstallerWindow` と新規 3 種別バッジを表示した `AuthWindow` の左右並列比較スクリーンショット目視確認。
   - 実機 `E:\ISTA`（4.60.30.33676）での復元 -> 検査 -> 適用 -> CLR/JIT 確認 -> `ISTAGUI.exe` 起動スモークテスト。
