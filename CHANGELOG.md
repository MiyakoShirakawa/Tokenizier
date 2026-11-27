# 更新日志 / Changelog

本文件记录 `Tokenizier` 主干分支的主要功能演进与结构变更（基于 Keep a Changelog 规范）。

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

## [2.0.0.0] - 2026-11-27

### 新增 / Added
- **11 模块 / 41 方法跨版本结构化 IL 适配**：在原有 6 模块基础上补齐 `SecureCoding`、`EcuValidation`、`FscImport`、`KdsOffline`、`HddNavFsc` 全链路离线适配与版本自适应降级（`NotPresent` / `Unsupported` Fail-Closed）。
- **车辆资料袋、状态胶囊与可逆优化器**：新增 `VehicleBagStore` 多车包管理与 `CapsuleWindow` 状态胶囊、`PackageInspector` 全品类离线预校验、`IstaOptimizer` 4 组 41 项常规注册表优化，以及 `tests/ui_code_gate.py` 零注释与客户文案门禁。
