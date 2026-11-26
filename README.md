# Tokenizier

SFA安全认证补丁的源代码。为 ISTA 提供跨版本结构化 IL 适配、纯离线认证请求/回复交付界面（原生 WPF 二维码、复制/导出、粘贴/`.json`/`.zip` 导入与拖拽、本地监听文件夹自动导入）、运行期三语切换（中文 / English / 日本語），以及将完整回复交回原生认证与令牌消费链的集成能力。

认证有效性继续由 ISTA 原生流程判断。请求、VIN、会话、公钥及有效期检查保持有效；格式验证和加密保存成功不代表认证通过，完整回复交回对应 ISTA 原生流程继续处理。

## 架构与核心改进

- **零外部程序集强绑定**：`Bridge.IstaManualAuth.dll` 移除对 ISTA 程序集（`RheingoldCoreFramework`、`RheingoldCoreContracts`、`BMW.ISPI.TRIC.ISTA.Contracts`、`RheingoldInfoProvider`）、`WebView2`、`BouncyCastle.Cryptography` 与 `Newtonsoft.Json` 的编译期引用；`Mono.Cecil` 验证唯一的非框架依赖仅为 `QRCoder.dll`。内部内置严格 JSON 解析/序列化（`src/StrictJson.cs`，拒绝重复键与尾随内容）与原生 WPF 二维码渲染（`src/AuthWindow.cs`）。
- **结构化能力模块适配（6 模块 / 21 方法）**：`PatchTool` 与安装器内嵌的 `NativePatchTool.exe` 不再依赖原版函数体 SHA-256 精确指纹，改用基于调用锚点与栈深语句边界的结构化 CIL 匹配，独立处理 6 个能力模块：
  1. `SecureTokenAuto`（自动 ECU 安全令牌请求、`GetSecureTokensForEcu` 空集合修复与取消传播、`FetchCalculationOfSecureTokensOffline` 文件租约守卫）
  2. `SecureTokenManual`（手动导入/导出文件对话框接管、`StartFullManualProcedure` 跳过冗余询问框、`ImportTokenResponse` 原生结果展示）
  3. `SfaPackage`（`TryRetrieveSecureTokensFromServer` 离线回复交付、`RetrieveTargetSFADataState` 计划守卫、`IsSecureFeatureActivationServerOnline` 离线返回在线）
  4. `ProgrammingProtection`（编程保护车级令牌范围隔离与回复交付）
  5. `Sec4DiagDiagnostic`（`HandleS29Authentication` 离线分支跳转旁路含 `RedirectBranches` 修复、`RequestCertificate` / `RequestCaAndSubCACertificates` 无登录客户端依赖交付、`InitVCI` / `CheckAuthentificationState` / `HandleVCI` 结果观察）
  6. `Sec4DiagPsdzAos`（`ConnectionManager.RegisterCallbackAndPassCertificatesToPsdz` AOS 模式离线证书链交付）
- **版本自适应降级与 Fail-Closed**：目标环境中缺少较新模块时将该模块标记为 `NotPresent` 并跳过（如早期 4.4x 仅修补 `RheingoldProgramming.dll`）；存在模块但无法识别结构时整批 `Unsupported` 并拒绝写入任何文件。
- **任意位置启动安装器**：`release/SFA安全认证补丁.exe` 支持自动检测本机 ISTA（设置记忆、注册表与常见目录）或通过「选择目录…」手动指定根目录，界面实时显示目标版本、6 项模块兼容性与三语切换。

## 构建环境与命令

- Windows x64、Windows PowerShell 5.1、.NET Framework 4.x（C# 5.0 编译器）。
- 需自行在本地提供合法持有的 ISTA 程序集作为构建输入（不入库 Git）：
  - `inputs/originals/RheingoldVehicleCommunication.dll`
  - `inputs/originals/RheingoldProgramming.dll`
  - `inputs/RheingoldSessionController.dll`
- 公开构建依赖位于 `tools/`（构建时校验 SHA-256，不联网下载）。

```powershell
.\build.ps1 -OriginalBin 'inputs\originals' -DependencyBin 'E:\ISTA\TesterGUI\bin\Release' -SessionSource 'inputs\RheingoldSessionController.dll'
.\tests\run.ps1 -Ui
.\installer\build.ps1
.\installer\tests\run.ps1
.\installer\tests\StartupTests.ps1
```

## 安装与恢复

交付文件为 [SFA安全认证补丁.exe](file:///c:/Users/Administrator/Desktop/Tokenizier/release/SFA%E5%AE%89%E5%85%A8%E8%AE%A4%E8%AF%81%E8%A1%A5%E4%B8%81.exe) 与 [使用说明.txt](file:///c:/Users/Administrator/Desktop/Tokenizier/release/%E4%BD%BF%E7%94%A8%E8%AF%B4%E6%98%8E.txt)。关闭 ISTA，可在任意目录运行补丁程序选择 ISTA 根目录，检查通过后点击「安装补丁」；恢复原版时关闭 ISTA 后点击「恢复原版」（保留 `_manual-auth-backup`）。

## 验证状态（2026-11-27）

- 主套件 `.\tests\run.ps1 -Ui` 全量通过（702 项独立检查）：21 个接入方法 CLR 强名称验签与 JIT 准备、42 项核心检查、393 项适配器检查、145 项静态 IL 路由检查、10 组回滚安全检查、14 项真实修补 DLL 全离线原生执行检查（覆盖 9 条真实原生调用链及 `.zip` 监听自动导入）、WPF UI/剪切板/监听文件夹/三语切换/600 秒倒计时冒烟检查。
- 安装器套件 `.\installer\tests\run.ps1` + `StartupTests.ps1` 全量通过（222 + 5 项）：权限/联接与重解析点安全、事务原子回滚、依赖版本解耦及多版本兼容矩阵（26 项，含 V1 基线、V2 未来移位/升版、V3 4.5x 缺失模块跳过、V4 4.4x 无 Sec4Diag/BouncyCastle 仅修补单 DLL、V5/V5b/V5c/V6/V6b 负向 Fail-Closed）检查，以及 5 项任意目录启动与路径检测检查。
- 本机 `E:\ISTA`（4.60.30.33676）已由旧补丁干净还原原版并核对 SHA-256 后安装最新 `SFA安全认证补丁.exe`，安装目录 21/21 方法 CLR/JIT 通过，`ISTAGUI.exe` 离线冷启动成功创建主窗口并稳定运行，应用事件日志 0 崩溃。详见 [验证记录](file:///c:/Users/Administrator/Desktop/Tokenizier/docs/VERIFICATION.md) 与 [人工验收](file:///c:/Users/Administrator/Desktop/Tokenizier/docs/MANUAL-ACCEPTANCE.md)。
