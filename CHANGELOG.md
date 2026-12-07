# 更新日志 / Changelog

本文件记录 `Tokenizier` 主干分支的主要功能演进与结构变更（基于 Keep a Changelog 规范）。

## [2.2.1.0] - 2026-12-07

### 新增 / Added
- **第 14 个结构化能力模块 `FastaOfflineGuard`（`RheingoldFASTA.dll`，3 个方法）**：针对离线关闭 FASTA（`FASTAEnabled=False`）或无后台 FASTA 服务时 ISTA 回落至 `BMW.Rheingold.FASTA.Fasta2ServiceNop` 触发 `NotImplementedException` 的缺陷，结构化替换 `get_MacAddressForRequests()`（返回与原生无外网卡回退一致的 `"000000000000"`）、`UpdateProtocolTypeItemToPerformed(ITherapyPlanEntry)` 与 `ProtocolOnlinePatch(...)` 为安全空操作，消除车辆识别第一步崩溃及治疗计划服务功能回报时的潜在崩溃；若新版 ISTA 已修复占位类，自动降级为 `NotPresent`。

### 变更 / Changed
- **补丁引擎与校验链路扩展至 14 模块 / 49 方法（4 个原生程序集）**：`PatchTool`、`build.ps1`、`manage.ps1`、`Runner.ps1`、CLR/JIT 验签探针、静态路由测试、事务回滚测试及跨版本变异矩阵（V1–V20）同步支持 `RheingoldFASTA.dll`；工作台「补丁」页 7×2 模块矩阵填满第 14 项 `离线会话防护 / Offline FASTA / オフライン FASTA`。

## [2.2.0.0] - 2026-11-29

### 新增 / Added
- **13 模块 / 46 方法结构化 CIL 适配扩展**：在原有 11 模块基础上新增 `VehicleOrderOffline`（离线车辆配置单 FA/VO 导入）与 `ZgwOfflineRescue`（空白网关离线急救与 SVT/I-Level/模块列表注入），全部通过跨版本结构匹配与隔离 CLR/JIT 验签。
- **FA / VO 车辆配置单编解码引擎（`VehicleOrderCodec`）**：支持 E-Sys XML、ISTA XML 与紧凑 FA 字符串双向解析、字段与选装码校验、改动实时差异统计（Diff），以及符合 ISTA Schema 的 XML / E-Sys XML 导出与存入车辆资料袋。
- **空白网关离线急救引擎（`BlankGatewayRescue`）**：定义 `ista-blank-rescue/1` 严格 JSON 档案格式，支持 17 位车架号、车系、车型码、出厂/目标 I 级、ECU 十六进制地址及附加 VO / SVT XML 校验与打包，并接入 `PackageInspector`、`VehicleBagStore`、`VehicleBagFeeder`、`WatchFolderMonitor` 与 `AuthWindow`。
- **VCI 连接环境与 SDP 数据包管理器（`VciConfigManager` / `SdpDataManager`）**：支持本机以太网卡（含 APIPA / ENET 就绪探测）、COM 串口、J2534 PassThru 驱动自检，以及 ENET / ICOM / DCAN / J2534 切换与掉线弹窗抑止；支持外部 `psdzdata` 挂载扫描（SWE 数量、体积与车系目录）及基于 TAL / SVT XML / 安全设码请求的缺包预检与清单导出，均具备首次触达原子备份与无损还原。
- **5 标签页工作台「扩展（Tools）」与全量恢复闭环**：主窗体升级为 `工作台 / 验包 / 补丁 / 优化 / 扩展` 五标签扁平布局（保持 `620×580`），在「扩展」页内置 `连接 / 数据包 / 改配 / 急救` 四个子视图，三语（中/英/日）零截断；「补丁」页展示全部 13 模块矩阵，并在恢复时一并还原注册表优化、VCI 连接配置与外部 SDP 挂载。

## [2.1.0.0] - 2026-11-28

### 新增 / Added
- **开源仓库标准配套**：新增 [GPL-3.0 协议](LICENSE)、英文版 [README.en.md](README.en.md)、[CONTRIBUTING.md](CONTRIBUTING.md)、[SECURITY.md](SECURITY.md) 与 `.github/` Issue / PR 模板。
- **桌面低电压限制解除（`BenchLowVoltage`）**：在 `IstaOptimizer` 新增 10 项注册表优化，放宽 Pb / PbNew / Lfp / LfpNcar 四类电池 Clamp 30 错误与警告最低电压阈值、Clamp 15 最低门槛及端子电压检查，支持首触达原子备份与无损还原。
- **单模块编程与设码切换（`SingleModuleProgramming`）**：启用 `BMW.Rheingold.Programming.ExpertMode`，在编程计划中支持单个控制单元刷写与设码动作的独立勾选。
- **15 位 IBAC 激活码离线预校验（`IbacVerifier`）**：对齐 ISTA `Base32` 与 `IBacVrf1` 全部 13 个密钥版本，接入 `PackageInspector` 与「验包」页，支持 `0084:CODE`、`IBAC:...`、17 位或后 7 位车架号匹配及到期提醒；禁止 IBAC 激活码保存进车辆资料袋。
- **4 标签页工作台与首次部署引导**：重构为 `工作台 / 验包 / 补丁 / 优化` 四页签扁平界面（`620×580`），安装器产物更名为 `ISTA离线工作台.exe`；首次未安装启动自动进入「补丁」页一键部署（补丁 + 4 组常规优化 + 桌面快捷方式），旧版补丁自动识别为 `UpgradeReady` 原地更新；新增「最近请求」历史弹窗与 `AuthWindow` 手工提交回复自动存入车辆资料袋。

### 修复 / Fixed
- 修复以 ASCII `'0'`（`0x30`）开头的无 BOM 订单前缀 IBAC 文件在二进制嗅探阶段早于文本解码命中 X.509 分支的问题。
- 在 `VehicleBagStore` 文件与嵌套 ZIP 导入路径中拦截 `IbacActivationCode`，与「验包」页保存禁用状态保持一致；按内容短 SHA-256 区分同 VIN 同类型不同目标响应文件，防止覆盖。
- 优化「验包」多文件内存封包边界与流式校验（单条目与归档上限 16 MB，多文件/NCD 解压累计上限 32 MB）、损坏优化备份还原二次确认及三语界面零截断对齐。
- 修复多显示器与高缩放比例下窗口超出可视区域或启动被遮挡的问题，支持单实例唤醒自动展开胶囊置顶、窗口最小化以及已部署环境一键补建桌面快捷方式。
- 完善补丁与优化的完整可逆体验：「优化」页支持按组取消勾选单独还原以及单模块编程/整车计划双向切换，「补丁」页恢复时自动清理受管桌面快捷方式与已部署的工作台程序，更新失败自动还原原补丁版本。
- 修复标准用户权限下认证窗口保存监听目录与超时设置、同车多次重试跳过已用响应、Sec4Diag 与模块证书有效期核验、安全设码目标核对及 IBAC 到期当日可用性。

## [2.0.0.0] - 2026-11-27

### 新增 / Added
- **11 模块 / 41 方法跨版本结构化 IL 适配**：在原有 6 模块基础上补齐 `SecureCoding`、`EcuValidation`、`FscImport`、`KdsOffline`、`HddNavFsc` 全链路离线适配与版本自适应降级（`NotPresent` / `Unsupported` Fail-Closed）。
- **车辆资料袋、状态胶囊与可逆优化器**：新增 `VehicleBagStore` 多车包管理与 `CapsuleWindow` 状态胶囊、`PackageInspector` 全品类离线预校验、`IstaOptimizer` 4 组 41 项常规注册表优化，以及 `tests/ui_code_gate.py` 零注释与客户文案门禁。
