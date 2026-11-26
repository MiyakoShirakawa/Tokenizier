# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **辅助程序集依赖隔离与 CLR/JIT**：`Bridge.IstaManualAuth.dll` 仅保留唯一外部非框架引用 `QRCoder.dll`（零 ISTA / WebView2 / BouncyCastle / Newtonsoft.Json 引用），强名称验签有效，全部 **41** 个原生接入方法（11 大模块：`RheingoldVehicleCommunication.dll` 5、`RheingoldProgramming.dll` 35、`RheingoldSessionController.dll` 1）通过隔离 CLR 加载与 JIT 编译准备。
- **主测试套件（`.\tests\run.ps1 -Ui`）**：全部通过，包括：
  - **46** 项核心存储、DPAPI 加密绑定、监视目录并发释放无死锁、`KdsOffline` 自吐请求过滤与无效 `.json` 隔离防投毒、以及重解析点导出拦截检查通过；
  - **63** 项纯离线响应包事前校验引擎（`PackageInspectorTests`）检查通过（SFA / KDS `.zip` 及路径 VIN 一致性、传入文件名 `SourceName` 上下文传递、KDS 请求误投先于 schema 拒绝与响应字段强制校验、整型 `MessageFormatVersion` 与 `Status.Overall` 严格校验及非零告警、Sec4Diag X.509 有效/7 日臨期 3 参数/过期校验、安全设码 2.0 `.json` 与 `.ncd` `.zip`、ECU 证书与 `keypacks`、独立 `.fsc` 缺证拒收、`.fsc`+证书 `.zip` 及 XML `<fsc>`+`<certificate>` 双 `0x00` 有效期/自包含扩展块与 RSA-MD5 验签、严格 JSON 重复键、XXE `DOCTYPE` 禁止、ZipSlip `..` 与 64 项上限及多条目解压总大小 >16 MB 返回 `ErrPkgZipTotalTooLarge`）；
  - **518** 项适配器检查通过（涵盖全部 11 大模块、二进制 FSC 原生双 `0x00` / 扩展块指针与 `FilterMatchingFscItems` 候选项回退、`KdsOffline` 嵌套 ZIP 与多 ECU 顺序分阶段收集、`>16 MB` 负载及严格 JSON/VIN/ZipSlip 拒绝）；
  - **167** 项静态 IL 路由与结果观察门禁检查通过（覆盖模块 1–11 共 41 个修补方法、EH 边界、`IBAC` 保留与 `ImportSecureTokenForSec4CnSp21`）；
  - **10** 组目录句柄锁定、联接防护与安装回滚测试通过；
  - **60** 项离线原生执行测试（`OfflineNativeExecutionTests.cs`）通过（含原生 `BMW.Rheingold.Programming.Common.Fsc.Parse` 反射字节级布局等价校验、以及真实密钥对 + `AuthWindow` + 监听文件夹离线跑通全部 11 大模块与 `Sec4CN SP21`、`KdsOffline`、`HddNavFsc`、`FscImport` 边缘钩子）；
  - UI 冒烟检查通过（无边框扁平弹窗、原生 WPF 二维码、`文/A` 循环切换、600 秒超时与取消、`AuthWindow` 多 ECU `KdsOffline` 暂存提示 `StatusWatchStaged` 及全部徽章呈现）。
- **安装器与跨版本兼容套件（`.\installer\tests\run.ps1` + `StartupTests.ps1`）**：
  - **30** 项 `OptimizerTests` 通过（精确 41 个 ISTA 4.60 实效键、无损快照、幂等重放、部分/全量还原、`ISTAGUI`/`IstaOperation` 进程守卫、`PathGuard` 联接防护）；
  - **52** 项 `MultiVersionPatchTests` 通过（V1–V14 构造变异矩阵，41 方法全部 `Applied`、`V11` 可选/缺失跳过 33 方法、以及 `V5`–`V14` 负向 Fail-Closed 零写入校验）；
  - **6533** 项安装器综合检查通过（含全 11 模块 + 57 项 `ErrPkg*`/`WarnPkg*` 全量 ZH/EN/JA 文案与禁止词门禁、`WarnPkgCertSoon`/`ErrPkgVinConflict` 三语动态参数占位符无残留实时渲染、`verifyInputBox` 全量粘贴、ZH/EN/JA 复选框及按钮尺寸无裁切自动校验、`OptReadyStatus` 与 `PackageInspector` 全枚举本地化检查、模拟存储 41 键应用/还原、`installer-tab-*.png` 截图生成与目视核对）；
  - **5** 项 `StartupTests` 通过（任意目录启动与 `E:\ISTA` 初始化）。

## 本机 `E:\ISTA` 与实机 `HKLM` 注册表往返验证

- 直接加载最终产物 `release\SFA安全认证补丁.exe`（SHA-256：`aebf789316e20f644cbe424b1621b9fc4a15decb042cb8b8b60bdc4a29d55354`）内置的 `HklmRheingoldRegistryStore` 与 `IstaOptimizer`：
  - `ApplyGroups` 写入 `HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold` 全部 **41/41** 项优化键并生成原始值备份 JSON；
  - 启动 `E:\ISTA\TesterGUI\bin\Release\ISTAGUI.exe` 冒烟存活且主窗口正常显示（`ISTAGUI_PID=71564`, `ALIVE=True`, `MAIN_HWND_SEEN=True`, Windows Application 事件日志 `ISTAGUI.exe` 崩溃事件 **0** 项）；
  - 退出 `ISTAGUI` 后调用 `RestoreAll()` 无损还原 **41/41** 项原始值并自动清理备份 JSON，还原前后 `HKLM` 快照对比 **41/41** 完全一致（零残留差异）。

## 仍需实车环境最终验收的边界

- 真实车辆 VCI 连接下的 EDIABAS / PSdZ 端到端硬件通信及真实后台签发 S29 / SFA / KDS / NCD 2.0 / ECU 证书 / FSC-SWT / HDD 配对回复包写入结果。
- 生产级跨版本大包中实际旧版（如真实 4.4x / 4.5x）完整原件的安装实测（本轮已通过 V1–V14 构造变异矩阵验证）。
