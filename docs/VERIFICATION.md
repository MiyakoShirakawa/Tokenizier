# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **辅助程序集依赖隔离与 CLR/JIT**：`Bridge.IstaManualAuth.dll` 仅保留唯一外部非框架引用 `QRCoder.dll`（零 ISTA / WebView2 / BouncyCastle / Newtonsoft.Json 引用），强名称验签有效，全部 21 个原生接入方法（6 大模块）通过隔离 CLR 加载与 JIT 编译准备。
- **主测试套件（`.\tests\run.ps1 -Ui`）**：总共 704 项独立检查通过，包括：
  - 44 项核心存储、DPAPI 加密绑定、监视目录并发释放无死锁、空 `.json` 跳过及重解析点导出拦截检查通过；
  - 393 项适配器检查通过（涵盖 Sec4Diag S29 / CA-SubCA、`SecureToken` v1/v2 与空地址 `vin` 范围、`SfaNewFeature`、`KdsToken`、`SfaPackage`、`ProgrammingProtection`、>1 MB 大载荷、严格 JSON 重复键拒绝、ZH/EN/JA 运行期词条、`RealProxy` 透明代理 VIN 读取）；
  - 145 项静态 IL 路由与结果观察门禁检查通过；
  - 10 组目录句柄锁定、联接防护与安装回滚测试通过；
  - **14 项离线原生执行测试（`OfflineNativeExecutionTests.cs`）通过**：直接加载构建后的 `RheingoldVehicleCommunication.dll`、`RheingoldProgramming.dll` 与 `Bridge.IstaManualAuth.dll`，以真实 BouncyCastle 密钥对及轻量化接口代理配合真实 `AuthWindow` + 监听文件夹自动应答（含 `.zip` 自动解包），离线跑通：
    1. `ECUKom.HandleS29Authentication`（离线旁路 `SEC4DIAG_Error_004` 且无 `IstaLoginServiceClient`）；
    2. `ECUKom.RequestCertificate`（无 `IstaLoginServiceClient` 构建 AOS S29 证书）；
    3. `ConnectionManager.RegisterCallbackAndPassCertificatesToPsdz`；
    4. `SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer`（`SfaTokenDirect` `.zip`、`SfaNewFeatureForVehicle`、`KdsToken` 错误码映射、`CancellationToken` 取消）；
    5. `SecureECUModeTokenGenerator.GetSecureTokensForEcu`（自动成功验证空 `IList<string>` 防空修复，取消传播跳过 `StartFullManualProcedure`）；
    6. `SfaService.IsSecureFeatureActivationServerOnline`；
    7. `SfaService.TryRetrieveSecureTokensFromServer`；
    8. `SecureEcuModeService.PostEcuProgrammingProtectionTokenRequest`；
    9. `SecureECUModeManualManager.StartFullManualProcedure`（跳过二次询问弹窗、`ImportTokenResponseJson` 导入并回收明文租约）。
  - UI 冒烟检查通过：无边框扁平弹窗样式（`WindowStyle.None`）、原生 WPF 二维码渲染（无 WebView2）、Win32 `ClipboardHelper` 复制、标题栏单按钮 `文/A` 循环切换 ZH/EN/JA 并自动保存、监听文件夹 `.zip` 自动导入、600 秒倒计时超时与取消不落盘、原生结果弹窗呈现。
- **安装器与跨版本兼容套件（`.\installer\tests\run.ps1` + `StartupTests.ps1`）**：
  - 225 项安装器测试通过（含权限/联接安全测试、旧版 `.Bridge-SfaSettings-*` 拦截测试、`ErrReparse`/`ErrNetworkDrive` 错误分类测试、`9.8.7.6` 依赖版本解耦测试、`RequestCertificate` IL 移位容忍测试、无边框窗口与 `文/A` 单按钮循环切换及持久化验证）；
  - 26 项 `MultiVersionPatchTests`（V1–V6 + V5b/V5c/V6b Mono.Cecil 变异矩阵）通过：
    - `V1`（4.60 基线）：6/6 模块 `Applied`，21 方法 JIT 通过；
    - `V2`（模拟未来 4.6x+，插入额外 `Nop`/局部变量及升级依赖版本号）：6/6 模块 `Applied`，21 方法 JIT 通过；
    - `V3`（模拟 4.5x，移除保护/AOS 方法及 WebView2 DLL）：2 个模块 `NotPresent` 跳过，4 个模块 17 方法 JIT 通过；
    - `V4`（模拟 4.4x，移除 Sec4Diag/保护/AOS/在线检查及 BouncyCastle/WebView2 DLL）：3 个模块 `NotPresent`，仅修补 `RheingoldProgramming.dll`（10 方法 JIT 通过）；
    - `V5`/`V5b`/`V5c`/`V6`/`V6b`（破坏 `SendDataToBackend`、残缺 `CheckAuthentificationState` 或缺失 `RheingoldVehicleCommunication.dll` 时 `Logic::HandleVCIDevice->InitVCI` 存在、破坏 `PostJsonRequestToServer` 或 `BuildRequestModelForPSdZInAos` 锚点）：判定对应模块 `Unsupported`，非零退出且不写入任何修补后的原生 DLL；
  - 5 项 `StartupTests` 通过（非 ISTA 目录任意启动不报错退出并可正常关闭、路径检测合法与非法目录区分、`E:\ISTA` 正常初始化）。

## 本机 `E:\ISTA` 实装与启动验证

1. 确认无活跃 ISTA 进程与残留临时工作目录（`SFA-Patch-*` 计数为 0）。
2. 通过 `manage.ps1 -Action Revert -IstaPath 'E:\ISTA'` 卸载旧补丁并还原原版，`RheingoldVehicleCommunication.dll`、`RheingoldProgramming.dll` 与 `RheingoldSessionController.dll` SHA-256 与基线原件完全一致。
3. 使用新打包的 `release\SFA安全认证补丁.exe` 执行 `Inspect`（`Ready`，版本 `4.60.30.33676`，6 个模块全部 `Applied`）与 `Apply`（`Applied`）。
4. 对 `E:\ISTA\TesterGUI\bin\Release` 执行独立 `Test-ClrLoad.ps1`：辅助程序集强名称验签有效，21/21 方法 `jitPrepared=True`。
5. 当前 `release\SFA安全认证补丁.exe` SHA-256：`209ba7239a8b6636fcc9130ee4ba98016d20cb4b6263ba9949c5ab8ab4b90c97`。
6. 离线启动 `E:\ISTA\TesterGUI\bin\Release\ISTAGUI.exe` 冒烟 15 秒：`ISTAGUI` 进程存活、响应正常、成功创建 `'ISTA'` 主窗口，应用程序事件日志无 `.NET Runtime` 或 `Application Error` 崩溃记录，随后正常关闭。

## 仍需实车环境最终验收的边界

- 真实车辆 VCI 连接下的 EDIABAS / PSdZ 端到端硬件通信及真实后台签发 S29/SFA/KDS 配对回复包写入结果。
- 生产级跨版本大包中实际旧版（如真实 4.4x / 4.5x）完整原件的安装实测（本轮已通过 4.4x/4.5x/4.6x+ 构造变异矩阵验证）。
