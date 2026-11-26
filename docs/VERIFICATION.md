# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **辅助程序集依赖隔离与 CLR/JIT**：`Bridge.IstaManualAuth.dll` 仅保留唯一外部非框架引用 `QRCoder.dll`（零 ISTA / WebView2 / BouncyCastle / Newtonsoft.Json 引用），强名称验签有效，全部 31 个原生接入方法（9 大模块：`RheingoldVehicleCommunication.dll` 5、`RheingoldProgramming.dll` 25、`RheingoldSessionController.dll` 1）通过隔离 CLR 加载与 JIT 编译准备。
- **主测试套件（`.\tests\run.ps1 -Ui`）**：全部通过，包括：
  - 44 项核心存储、DPAPI 加密绑定、监视目录并发释放无死锁、空 `.json` 跳过及重解析点导出拦截检查通过；
  - 484 项适配器检查通过（在 PR #3 基础上新增 `SecureCoding` Form A/B `.ncd .zip` 与 0 字节 `ErrReplyIncomplete`、`EcuValidation` 严格 JSON、>16 MB `__bridgeBundle` 与 `CaptureStore`、`FscActivate` XML / XXE / `.fsc+.der` RSA-MD5 / 双 `0x00` 有效期与扩展块自包含指针 / 坏证书多选跳过与损坏主文件监听隔离 / 0 字节 ZIP 隔离、以及 ZH/EN/JA 运行期词条检查）；
  - 157 项静态 IL 路由与结果观察门禁检查通过（含 `CalculateNCDState.Handle`、`ExecuteIPBEcuValidation`、`FscImportService`、`CheckFscImportState` 及 `ImportSecureTokenForSec4CnSp21`）；
  - 10 组目录句柄锁定、联接防护与安装回滚测试通过；
  - **42 项离线原生执行测试（`OfflineNativeExecutionTests.cs`）通过**：直接加载构建后的 `RheingoldVehicleCommunication.dll`、`RheingoldProgramming.dll`、`RheingoldSessionController.dll` 与 `Bridge.IstaManualAuth.dll`，以真实 BouncyCastle / RSA 密钥对及轻量化接口代理配合真实 `AuthWindow` + 监听目录，离线跑通：
    1. PR #3 既有 Sec4Diag S29 / AOS / Token / Protection / ManualManager 全流程；
    2. `SecureCodingLogic.CalculateAndSignNcd` + `SaveCalculatedNCDs`（Form A `ResponseJson` 与 Form B `.ncd .zip` + `fp.xml` + `vpc.txt` 回填）；
    3. `SecureCoding` 取消（`ERR-00004`、`RequestOnlineNcdCalculationAction` 与 `CalculateNCDState.Handle` 跳过弹窗直接退出）；
    4. `ECUValidationService.CheckECUValidationServer` 离线放行、`RetrieveCertificatesFromServer` 交付与取消、`ConsumeEcuValidationAborted` 单次标志与 `SpecialSecurityCaseManager.HandleIpbValidation` 接线；
    5. `FscImportManager.Start` Stage 1 监听目录 XML 自动导入、Stage 2 `AuthWindow` `.fsc+.der` `.zip` 导入并跳过原生手动向导、15 位 `IBAC` 手工输入页完整保留、取消返回 `State=Invalid`，并反射对比原生 `BMW.Rheingold.Programming.Common.Fsc.Parse` 对真实有效/无效二进制 FSC 布局的一致性；
    6. `Sec4CN SP21`（`WriteSfaNewFeatureForVehicleAutomatic` + `ImportSecureTokenForSec4CnSp21` IL 路由覆盖）。
  - UI 冒烟检查通过：无边框扁平弹窗样式（`WindowStyle.None`）、原生 WPF 二维码渲染、`文/A` 单按钮循环切换 ZH/EN/JA、`SecureCoding` / `EcuValidation` / `FscActivate` 弹窗徽章与 VIN 展示、600 秒倒计时与监听目录自动提交。
- **安装器与跨版本兼容套件（`.\installer\tests\run.ps1` + `StartupTests.ps1`）**：
  - 242 项安装器测试通过（含 9 行模块状态列表、ZH/EN/JA 运行期切换、旧版 `.Bridge-SfaSettings-*` 拦截与权限/联接安全防护）；
  - 42 项 `MultiVersionPatchTests`（V1–V10 Mono.Cecil 变异矩阵）通过：
    - `V1` / `V2`：9/9 模块 `Applied`，31 方法 JIT 通过；
    - `V3` / `V4`：旧版跳过对应不存在模块（`NotPresent`），剩余方法 JIT 通过；
    - `V7`（移除 Phase 1 三模块）：3 个模块 `NotPresent`，保持原 21 方法 JIT 通过；
    - `V5`/`V5b`/`V5c`/`V6`/`V6b`/`V8`/`V8b`/`V9`/`V9b`/`V9c`/`V10`：负向 fail-closed 验证判定对应模块 `Unsupported` 且不写入任何修补 DLL；
  - 5 项 `StartupTests` 通过。
- `release\SFA安全认证补丁.exe` SHA-256：`dbba47ddab7d9d75d16719c8ea4316f1410eee1a3a2190420b64989419f27aa7`。
