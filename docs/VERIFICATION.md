# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **辅助程序集依赖隔离与 CLR/JIT**：`Bridge.IstaManualAuth.dll` 仅保留唯一外部非框架引用 `QRCoder.dll`（零 ISTA / WebView2 / BouncyCastle / Newtonsoft.Json 引用），强名称验签有效，全部 **41** 个原生接入方法（11 大模块）通过隔离 CLR 加载与 JIT 编译准备。
- **主测试套件（`.\tests\run.ps1 -Ui`）**：总共 **919** 项独立检查通过，包括：
  - **44** 项核心存储、DPAPI 加密绑定、监视目录并发释放无死锁及重解析点导出拦截检查通过；
  - **42** 项纯离线响应包事前校验引擎（`PackageInspectorTests`）检查通过（SFA / KDS `.zip` 多文件 VIN 一致性、请求包误投拦截、Sec4Diag X.509 有效/7 日臨期/NotBefore/NotAfter 过期、安全设码 2.0 `.json` 与预计算 `.ncd` `.zip`、ECU 证书校验、`keypacks` 与数字/布尔状态、二进制 `.fsc` 与多条目 XML FSC 交叉核验、严格 JSON 重复键、XXE `DOCTYPE` 禁止、ZipSlip `..` 与 64 项上限拒绝）；
  - **502** 项适配器检查通过（涵盖 Sec4Diag S29 / CA-SubCA、`SecureToken` v1/v2 与空地址 `vin` 范围、`SfaNewFeature`、`KdsToken`、`SfaPackage`、`ProgrammingProtection`、安全设码 2.0 `SignedNcd` / `.ncd` `.zip`、ECU 证书校验、FSC / SWT `.xml` / `.fsc` + 证书、KDS 离线 `.zip`/多 JSON 打包与 `ActivateHeadUnit` `UI >= requested` 匹配、>1 MB 大载荷、严格 JSON 重复键拒绝、ZH/EN/JA 运行期词条、`RealProxy` 透明代理 VIN 读取）；
  - **166** 项静态 IL 路由与结果观察门禁检查通过；
  - 10 组目录句柄锁定、联接防护与安装回滚测试通过；
  - **53** 项离线原生执行测试（`OfflineNativeExecutionTests.cs`，19 组场景）通过：直接加载构建后的 `RheingoldVehicleCommunication.dll`、`RheingoldProgramming.dll`、`RheingoldSessionController.dll` 与 `Bridge.IstaManualAuth.dll`，以真实密钥对、BouncyCastle / X.509 与轻量化接口代理配合真实 `AuthWindow` + 监听文件夹自动应答（含 `.zip` 自动解包），离线跑通全部 11 大模块及 `Sec4CN SP21`、`KdsOffline`（含 `ReleaseOwnedKdsReplyFile` 文件锁重试释放）、`HddNavFsc`（`DownloadFsc` / `GetNavigationFCSs` / `GetNavigationMapsForExistingFSCs`）与 `FscImport` 边缘钩子（`GetFscCodeByAppNoFromAll` / `RefreshRefurbishFscCodesInCache` / `ActivateHeadUnitManager` / `RetrieveActualSwtEnablingCodesState.Handle`）；
  - UI 冒烟检查通过：无边框扁平弹窗样式（`WindowStyle.None`）、原生 WPF 二维码渲染（无 WebView2）、Win32 `ClipboardHelper` 复制、标题栏单按钮 `文/A` 循环切换 ZH/EN/JA 并自动保存、监听文件夹 `.zip` 自动导入、600 秒倒计时超时与取消不落盘、原生结果弹窗呈现，以及 `SecureCoding` / `EcuValidation` / `FscActivate` / `KdsOffline` 徽章窗口 VIN 显示。
- **安装器与跨版本兼容套件（`.\installer\tests\run.ps1` + `StartupTests.ps1`）**：
  - **297** 项安装器测试通过，包括：
    - 26 项 `OptimizerTests`（精确 41 个 ISTA 4.60 实效键、首次写入无损快照、幂等重放不覆盖初始基准、部分/全量无损还原多种注册表值类型、`ISTAGUI`/`IstaOperation` 进程守卫、`PathGuard` 单事务联接点拦截）；
    - **52** 项 `MultiVersionPatchTests`（V1–V14 Mono.Cecil 变异矩阵，覆盖 4.60 基线 11 模块 41 方法、4.6x+ 移位与依赖版本解耦、4.5x/4.4x `NotPresent` 降级、Phase 1/2 方法缺失优雅跳过、所有新增模块/扩展锚点损坏时 Fail-Closed 拒写）；
    - 3 标签页无边框工作台 UI 自动化验证（`600x560` 固定尺寸、补丁/优化/工具标签切换、`文/A` 全标签 ZH/EN/JA 实时切换持久化、模拟存储 41 键应用/还原、粘贴 SFA 文本事前校验、`installer-tab-tools-zh/en/ja.png` ZH/EN/JA 按钮无裁切核验、`installer-tab-patch.png` / `installer-tab-optimize.png` / `installer-tab-tools.png` 截图生成并目视确认无文字截断或按钮重叠）；
  - **5** 项 `StartupTests` 通过（非 ISTA 目录任意启动不报错退出并可正常关闭、路径检测合法与非法目录区分、`E:\ISTA` 正常初始化）。

## 本机 `E:\ISTA` 实装与启动验证

- 本轮 PR #5 合并完成后将在 `E:\ISTA` 执行最终合入后实装复验，验证全部 **41** 个方法 CLR/JIT、`IstaOptimizer` 实机 `HKLM` 写入/还原及 `ISTAGUI.exe` 离线启动冒烟；当前 `release\SFA安全认证补丁.exe` SHA-256：`f512ba6a2421aa7f175e8c31dbca68c940fc35ff93b0196dcbefacd38b291ce3`。

## 仍需实车环境最终验收的边界

- 真实车辆 VCI 连接下的 EDIABAS / PSdZ 端到端硬件通信及真实后台签发 S29 / SFA / KDS / NCD 2.0 / ECU 证书 / FSC-SWT / HDD 配对回复包写入结果。
- 生产级跨版本大包中实际旧版（如真实 4.4x / 4.5x）完整原件的安装实测（本轮已通过 V1–V14 构造变异矩阵验证）。
