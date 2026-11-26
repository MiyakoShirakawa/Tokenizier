# 验证范围

日期：2026-11-26。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **辅助程序集依赖隔离与 CLR/JIT**：`Bridge.IstaManualAuth.dll` 仅保留唯一外部非框架引用 `QRCoder.dll`（零 ISTA / WebView2 / BouncyCastle / Newtonsoft.Json 引用），强名称验签有效，全部 **38** 个原生接入方法（11 大模块）通过隔离 CLR 加载与 JIT 编译准备。
- **主测试套件（`.\tests\run.ps1 -Ui`）**：总共 **854** 项独立检查通过，包括：
  - 36 项核心存储与 DPAPI 加密绑定检查通过；
  - 21 项纯离线响应包事前校验引擎（`PackageInspectorTests`）检查通过（SFA / KDS `.zip` 多文件 VIN 一致性、请求包误投拦截、Sec4Diag X.509 有效/7 日臨期/NotBefore/NotAfter 过期、安全设码 2.0 `.json` 与预计算 `.ncd` `.zip`、ECU 证书校验、二进制 `.fsc` 与多条目 XML FSC、严格 JSON 重复键、XXE `DOCTYPE` 禁止、ZipSlip `..` 与 64 项上限拒绝）；
  - 472 项适配器检查通过（涵盖 Sec4Diag S29 / CA-SubCA、`SecureToken` v1/v2 与空地址 `vin` 范围、`SfaNewFeature`、`KdsToken`、`SfaPackage`、`ProgrammingProtection`、安全设码 2.0 `SignedNcd` / `.ncd` `.zip`、ECU 证书校验、FSC / SWT `.xml` / `.fsc` + 证书、KDS 离线 `.zip`/多 JSON 打包与 `ActivateHeadUnit` `UI >= requested` 匹配、>1 MB 大载荷、严格 JSON 重复键拒绝、ZH/EN/JA 运行期词条、`RealProxy` 透明代理 VIN 读取）；
  - 166 项静态 IL 路由与结果观察门禁检查通过；
  - 10 组目录句柄锁定、联接防护与安装回滚测试通过；
  - **47 项离线原生执行测试（`OfflineNativeExecutionTests.cs`，19 组场景）通过**：直接加载构建后的 `RheingoldVehicleCommunication.dll`、`RheingoldProgramming.dll`、`RheingoldSessionController.dll` 与 `Bridge.IstaManualAuth.dll`，以真实密钥对、BouncyCastle / X.509 与轻量化接口代理配合真实 `AuthWindow` + 监听文件夹自动应答（含 `.zip` 自动解包），离线跑通全部 11 大模块及 `Sec4CN SP21`、`KdsOffline`（含 `ReleaseOwnedKdsReplyFile` 文件锁重试释放）、`HddNavFsc`（`DownloadFsc` / `GetNavigationFCSs` / `GetNavigationMapsForExistingFSCs`）与 `FscImport` 边缘钩子（`GetFscCodeByAppNoFromAll` / `RefreshRefurbishFscCodesInCache` / `RetrieveActualSwtEnablingCodesState.Handle`）；
  - UI 冒烟检查通过：无边框扁平弹窗样式（`WindowStyle.None`）、原生 WPF 二维码渲染（无 WebView2）、Win32 `ClipboardHelper` 复制、标题栏单按钮 `文/A` 循环切换 ZH/EN/JA 并自动保存、监听文件夹 `.zip` 自动导入、600 秒倒计时超时与取消不落盘、原生结果弹窗呈现，以及 `SecureCoding` / `EcuValidation` / `FscActivate` / `KdsOffline` 徽章窗口 VIN 显示。
- **安装器与跨版本兼容套件（`.\installer\tests\run.ps1` + `StartupTests.ps1`）**：
  - **272** 项安装器测试通过，包括：
    - 26 项 `OptimizerTests`（精确 41 个 ISTA 4.60 实效键、首次写入无损快照、幂等重放不覆盖初始基准、部分/全量无损还原多种注册表值类型、`ISTAGUI`/`IstaOperation` 进程守卫、`PathGuard` 联接点拦截）；
    - 40 项 `MultiVersionPatchTests`（V1–V14 Mono.Cecil 变异矩阵，覆盖 4.60 基线 11 模块 38 方法、4.6x+ 移位与依赖版本解耦、4.5x/4.4x `NotPresent` 降级、Phase 1/2 方法缺失优雅跳过、所有新增模块/扩展锚点损坏时 Fail-Closed 拒写）；
    - 3 标签页无边框工作台 UI 自动化验证（`600x560` 固定尺寸、补丁/优化/工具标签切换、`文/A` 全标签 ZH/EN/JA 实时切换持久化、模拟存储 41 键应用/还原、粘贴 SFA 文本事前校验、`installer-tab-patch.png` / `installer-tab-optimize.png` / `installer-tab-tools.png` 截图生成并目视确认无文字截断或按钮重叠）；
  - **5** 项 `StartupTests` 通过（非 ISTA 目录任意启动不报错退出并可正常关闭、路径检测合法与非法目录区分、`E:\ISTA` 正常初始化）。

## 本机 `E:\ISTA` 实装与启动验证

1. 确认无活跃 ISTA 进程与残留临时工作目录（`SFA-Patch-*` 计数为 0），测试前后 `%LocalAppData%\BridgeMobility\IstaManualAuth\settings.json` 与 `HKCU:\SOFTWARE\BMWGroup\ISPI\Rheingold` 无残留写入。
2. 通过新版 `SFA安全认证补丁.exe`（`InstallerEngine`）对 `E:\ISTA` 执行旧 9 模块补丁还原 → 只读审查（`Ready`，版本 `4.60.30.33676`，11/11 模块全部 `Applied`）→ 新版 11 模块安装（`Applied`）。
3. 对 `E:\ISTA\TesterGUI\bin\Release` 执行独立 `Test-ClrLoad.ps1`：辅助程序集强名称验签有效，**38/38** 方法 `jitPrepared=True`。
4. 使用实机 `IstaOptimizer` 向 `HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold`（64 位视图）写入全部 4 组 **41** 项优化设置，核验 `%ProgramData%\BridgeMobility\IstaManualAuth\registry-optimization-backup.json` 生成及 4 组状态均为 `Enabled`。
5. 离线启动 `E:\ISTA\TesterGUI\bin\Release\ISTAGUI.exe` 冒烟 12 秒：`ISTAGUI` 进程存活、响应正常、无 CLR 或补丁异常日志，随后正常关闭。
6. 执行 `IstaOptimizer.RestoreAll()`：还原全部 41 项设置并自动清理备份文件；对比恢复后的实机 `HKLM` 与 `HKCU` 快照，与测试前状态 **100% 完全一致**。
7. 将同一构建（SHA-256 `c1d114e50216f70b6dd08c38c05e371a180aa7c61d5b4aa33e7dbabb9daf99c2`）同步部署至 `E:\ISTA\SFA安全认证补丁.exe` 与桌面副本 `C:\Users\Administrator\Desktop\SFA安全认证补丁.exe`。

## 仍需实车环境最终验收的边界

- 真实车辆 VCI 连接下的 EDIABAS / PSdZ 端到端硬件通信及真实后台签发 S29 / SFA / KDS / NCD 2.0 / ECU 证书 / FSC-SWT / HDD 配对回复包写入结果。
- 生产级跨版本大包中实际旧版（如真实 4.4x / 4.5x）完整原件的安装实测（本轮已通过 V1–V14 构造变异矩阵验证）。
