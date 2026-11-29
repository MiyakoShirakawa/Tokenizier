# Tokenizier — ISTA 离线工作台与结构化 IL 适配

简体中文 | [English](README.en.md)

[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%20x64-0078D6.svg)](#环境要求)
[![Runtime: .NET Framework 4.x](https://img.shields.io/badge/.NET%20Framework-4.x%20(C%23%205.0)-512BD4.svg)](#环境要求)
[![Modules: 13 Modules / 46 Methods](https://img.shields.io/badge/IL%20Adaptation-13%20Modules%20%2F%2046%20Methods-107C41.svg)](#13-个结构化能力模块46-个原生方法)
[![UI Languages: ZH / EN / JA](https://img.shields.io/badge/UI%20Languages-ZH%20%7C%20EN%20%7C%20JA-4B5563.svg)](#5-标签页离线工作台ista离线工作台exe)

**Tokenizier** 是一套面向 ISTA 的跨版本结构化 CIL 适配工具与 **5 标签页离线工作台**（安装器编译产物为 `release\ISTA离线工作台.exe`），用于在无联网账号依赖的本地或台架环境中，完成诊断认证、安全令牌、安全设码、模块证书、FSC/SWT、KDS 防盗、车辆配置单（FA/VO）与空白网关离线急救等请求导出与回复交付，并提供安装前预校验、VCI/SDP 环境工具与可逆系统配置管理。

> [!NOTE]
> **技术边界说明**：本仓库仅包含工具源码与公开的构建/校验脚本，不含任何第三方专有程序集、签名私钥或凭证。构建与运行时所需的官方原始程序集需由用户在本地合法提供；所有请求签名、车架号（VIN）核对、会话绑定、公钥验证及证书有效期校验均继续由 ISTA 原生流程判断，格式预校验或加密落盘通过不代表终端认证授权完成。

---

## 核心特性

### 13 个结构化能力模块（46 个原生方法）

放弃脆弱的原版 IL 字节指纹校验，改用基于调用锚点与栈深语句边界的 **结构化 CIL 匹配引擎**（[PatchTool.cs](src/PatchTool.cs) 与 [InstallerPatcher.cs](installer/src/InstallerPatcher.cs)）：

| 模块 ID | 覆盖能力 | 方法数 | 适配所在程序集 |
|---|---|---:|---|
| `SecureTokenAuto` | ECU 自动令牌请求、空集合保护、取消传播与文件租约守卫 | 3 | `RheingoldProgramming.dll` |
| `SecureTokenManual` | 手动对话框接管、`StartFullManualProcedure` 简捷流转、结果展示 | 5 | `RheingoldProgramming.dll` |
| `SfaPackage` | 整车/功能 SFA 离线包交付、目标状态守卫与离线在线态返回 | 3 | `RheingoldProgramming.dll` |
| `ProgrammingProtection` | 编程保护（SEM）车级令牌范围隔离与离线回复交付 | 3 | `RheingoldProgramming.dll` |
| `Sec4DiagDiagnostic` | `HandleS29Authentication` 分支旁路、无登录客户端请求与状态反馈 | 6 | `RheingoldVehicleCommunication.dll` / `RheingoldSessionController.dll` |
| `Sec4DiagPsdzAos` | `ConnectionManager.RegisterCallbackAndPassCertificatesToPsdz` AOS 证书链交付 | 1 | `RheingoldProgramming.dll` |
| `SecureCoding` | 安全设码 2.0（SCB JSON 与离线 `.ncd` `.zip`）交付与取消保护 | 3 | `RheingoldProgramming.dll` |
| `EcuValidation` | ECU 模块证书校验与 IPB 自动续期离线流转 | 3 | `RheingoldProgramming.dll` |
| `FscImport` | SWT / FSC 响应导入、缓存回溯与单次取消状态守卫 | 9 | `RheingoldProgramming.dll` |
| `KdsOffline` | KDS 部件防盗保护多文件 ZIP 离线导入与临时目录释放清理 | 2 | `RheingoldProgramming.dll` |
| `HddNavFsc` | 主机导航本地 FSC 加载、监听目录与车辆资料袋联合匹配 | 3 | `RheingoldProgramming.dll` |
| `VehicleOrderOffline` | 离线车辆配置单（FA / VO）XML 解析与交付 | 1 | `RheingoldProgramming.dll` |
| `ZgwOfflineRescue` | 空白网关离线急救档案识别与 SVT / I-Level / 模块清单注入 | 4 | `RheingoldProgramming.dll` |

- **零外部程序集强耦合**：运行期助手 `Bridge.IstaManualAuth.dll` 不引用任何 ISTA 程序集、`Newtonsoft.Json`、`BouncyCastle` 或 `WebView2`，仅保留一个通过 `Mono.Cecil` 校验的非框架依赖 `QRCoder.dll`；内部自建严格 JSON 解析（[StrictJson.cs](src/StrictJson.cs)，拒绝重复键与尾随噪声）与原生 WPF 二维码交互界面（[AuthWindow.cs](src/AuthWindow.cs)）。
- **自适应降级与 Fail-Closed**：当早期版本 ISTA 缺少较新模块时标记 `NotPresent` 并跳过；若目标模块存在但结构无法识别，则整批置为 `Unsupported`，在修改任何磁盘文件前中止并保持原状。

### 5 标签页离线工作台（`ISTA离线工作台.exe`）

采用 `620×580` 无边框扁平窗口（支持高 DPI 缩放、多显示器可见区域定位、最小化按钮与重复打开自动唤醒置顶），支持 **中文 / English / 日本語** 实时热切换：

1. **工作台（Workbench）**：
   - 集中管理 `%ProgramData%\BridgeMobility\IstaWorkbench\VehicleBags\<VIN17>` 车辆资料袋（支持添加文件、粘贴导入、`Ctrl+V`、双击查看明细、单车 ZIP 归档导出、VO 配置单与网关急救标签展示，以及证书到期/临期警示）。
   - 点击「启动 ISTA」后以标准桌面用户权限启动 ISTA（保留认证窗口文件拖放能力），主窗体收起为右上角状态胶囊（[CapsuleWindow.cs](installer/src/CapsuleWindow.cs)），按车架号自动无感喂入资料袋与监听目录响应；手工在 `AuthWindow` 提交通过的回复自动沉淀至对应车辆资料袋；底部「最近请求」支持回溯导出或复制。
2. **验包（Verify）**：
   - 上区实时自动保存监听目录（拒绝网络路径、盘符根目录、系统目录与符号链接/联接）、自动导出开关与 `60–3600` 秒超时预设（5 / 10 / 30 分钟快捷档）。
   - 下区支持多文件、粘贴或 `.txt` 离线预校验（[PackageInspector.cs](src/PackageInspector.cs)），覆盖 SFA、KDS、SEM、Sec4Diag、安全设码 JSON / `.ncd` `.zip`、ECU 证书、FSC XML / `.fsc` + `.der`/`.cer`/`.crt`、X.509 证书、车辆配置单 XML、网关离线急救档案及 **15 位 IBAC 激活码**（[IbacVerifier.cs](src/IbacVerifier.cs)，全面对齐 ISTA `Base32` 与 `IBacVrf1` 全 13 个密钥版本，校验工单号与有效期，并禁止 IBAC 误入车辆资料袋）。
3. **补丁（Patch）**：
   - 自动探测本机 ISTA 目录，展示全部 13 项模块兼容性矩阵；未打补丁环境自动引导至本页，默认勾选 **4 组常规离线优化（41 项）** 与 **桌面快捷方式** 一键部署（自动将工作台部署至 ISTA 根目录并可随时补建快捷方式）。
   - 自动识别旧版补丁为 `UpgradeReady` 并无缝「更新」（更新失败自动回退原补丁版本）；「恢复」支持事务原子回滚原版（保留 `_manual-auth-backup`）、同步还原已备份的注册表优化、VCI 连接配置与外部 SDP 挂载，并自动移除受管快捷方式与部署的工作台程序。
4. **优化（Optimize）**：
   - 通过首次触达原子 JSON 快照（`%ProgramData%\BridgeMobility\IstaManualAuth\registry-optimization-backup.json`）管理 6 组共 **52 项** 可逆 `HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold` 注册表优化，支持按组独立勾选应用或取消勾选逐组还原：
     - **4 组实车常规预设（共 41 项，一键部署默认启用）**：`EnetProgramming`（2 项）、`OfflineQuickActions`（15 项）、`DiagnosticEnhancements`（4 项）、`OfflineHygiene`（20 项）。
     - **2 组台架/单模块预设（共 11 项，默认不勾选，按需启用）**：`SingleModuleProgramming`（1 项，支持单模块编程/设码与整车计划双向切换及原值还原）与 `BenchLowVoltage`（10 项，放宽 Pb/PbNew/Lfp/LfpNcar 四类电池 Clamp 30 错误与警告阈值、Clamp 15 门槛及端子电压检查，单独开启时联动放行编程禁止检查）。
5. **扩展（Tools）**：
   - **连接（VCI）**：实时自检当前连接模式、以太网卡（IPv4/APIPA 就绪态）、可用 COM 串口与 J2534 PassThru 驱动，一键切换 `ENET / ICOM / DCAN / J2534`、配置 ICOM 主机端口 / DCAN 串口与抑止掉线弹窗，支持原子备份与还原（[VciConfigManager.cs](installer/src/VciConfigManager.cs)）。
   - **数据包（SDP）**：扫描当前 `psdzdata` 路径、SWE 数量与体积及车系目录，支持安全挂载外部数据包目录与一键还原，并支持导入 TAL / SVT XML 或设码请求执行缺包预检与清单导出（[SdpDataManager.cs](installer/src/SdpDataManager.cs)）。
   - **改配（FA / VO）**：读取或粘贴解析 E-Sys XML / ISTA XML / 紧凑 FA 字符串，可视化编辑基础信息与 SA / E-Word / HO-Word 并实时显示差异数，支持存入车辆资料袋及导出 ISTA / E-Sys XML（[VehicleOrderCodec.cs](src/VehicleOrderCodec.cs)）。
   - **急救（Rescue）**：录入 17 位车架号、车系、车型码、出厂/目标 I 级及可选模块十六进制地址，支持附加 VO / SVT XML，实时预览并一键存入车辆资料袋或导出急救档案（[BlankGatewayRescue.cs](src/BlankGatewayRescue.cs)）。

---

## 架构概览

```mermaid
flowchart LR
    WB["5 标签页离线工作台 (工作台 / 验包 / 补丁 / 优化 / 扩展)"] -->|"VehicleBags + WatchFolder + VCI/SDP"| HOOK["13 模块结构化 IL 适配层 (46 个原生方法)"]
    PRE["PackageInspector + IbacVerifier 离线预校验"] -->|"校验通过存入车辆资料袋"| WB
    HOOK -->|"命中资料袋或监听目录自动喂入"| NATIVE["ISTA 原生校验链 (签名 / VIN / 会话 / 公钥 / 有效期)"]
    HOOK -->|"未命中时弹出人工交互"| AUTH["AuthWindow 交付窗口 (WPF QR / 粘贴 / 导入 / 监听)"]
    AUTH -->|"DPAPI 加密暂存与手写回流"| NATIVE
```

### 目录结构

| 路径 | 说明 |
|---|---|
| `src/` | 运行期助手（`AuthWindow`、`PackageInspector`、`IbacVerifier`、`VehicleBagStore`、`WatchFolderMonitor`、`StrictJson`、`PatchTool` 等） |
| `installer/src/` | 工作台与可回滚安装器源码（`InstallerWindow`、`CapsuleWindow`、`InstallerEngine`、`InstallerPatcher`、`IstaOptimizer`、`PathGuard`、`Runner.ps1`） |
| `installer/` | 安装器构建脚本（`build.ps1`）与验证套件（`installer/tests/`） |
| `tests/` | 核心单测、包校验、适配器回归、跨版本矩阵、原生 ISTA 离线执行、CLR/JIT、回滚及 UI/代码门禁 |
| `tools/` | 离线 pinned 构建工具包（`Mono.Cecil`、`QRCoder`）及其原始开源许可文件 |
| `docs/` | [人工验收流程](docs/MANUAL-ACCEPTANCE.md)、[验证范围记录](docs/VERIFICATION.md) 与设计方案归档 |

---

## 从源码构建与验证

### 环境要求

- Windows x64、Windows PowerShell 5.1
- .NET Framework 4.x（内置 `csc.exe`，C# 5.0 语法与 `/warnaserror+` 零警告编译）
- Python 3（用于运行代码注释与客户文案门禁 `tests\ui_code_gate.py`）
- 本地准备原始输入程序集（未随仓库分发，默认位置如下）：
  - `inputs\originals\RheingoldVehicleCommunication.dll`
  - `inputs\originals\RheingoldProgramming.dll`
  - `inputs\RheingoldSessionController.dll`
- 离线构建依赖包位于 `tools\`（构建时校验 SHA-256，不联网下载）。

### 构建与全量测试命令

```powershell
.\build.ps1 -OriginalBin 'inputs\originals' -DependencyBin 'E:\ISTA\TesterGUI\bin\Release' -SessionSource 'inputs\RheingoldSessionController.dll'
python tests\ui_code_gate.py --check-comments . --check-cs-ui src\Localization.cs src\AuthWindow.cs src\NativeResultPresenter.cs installer\src\InstallerWindow.cs installer\src\CapsuleWindow.cs installer\src\InstallerEngine.cs
.\tests\run.ps1 -Ui
.\installer\build.ps1
.\installer\tests\run.ps1
.\installer\tests\StartupTests.ps1
```

构建成功后将在本地生成未入库的单文件安装包 `release\ISTA离线工作台.exe` 及对应的 `release\installer-package.json`。

### 当前验证基线（2026-11-29）

- **IL 构建与 CLR/JIT**：13 模块共 **46** 个原生接入方法全部通过隔离 CLR 强名称验签与 JIT 准备。
- **主测试套件**（`.\tests\run.ps1 -Ui`）：Core **116** · PackageInspector **181**（含 13 密钥版本 IBAC、VO XML 与急救档案） · VehicleOrderCodec **130** · Adapter **541** · Static **172** · Rollback **13** · OfflineNative **104**（含实库 `IBacVrf1`、`ProgrammingUtils.IsExpertModeEnabled`、4 类电池 `VoltageThreshold` 与离线 VO/空白网关急救验证） · UI 冒烟全部通过；代码门禁 **0** 违规。
- **安装器与兼容性矩阵**（`.\installer\tests\run.ps1` + `StartupTests.ps1`）：OptimizerTests **79** · EnvToolsTests **80** · MultiVersion **64** · Installer **30025** · Startup **6** 全部通过。
- **本机实机基线**：源码构建与原生程序集测试基线为 `E:\ISTA`（`4.60.30.33676`）（详见 [VERIFICATION.md](docs/VERIFICATION.md) 与 [MANUAL-ACCEPTANCE.md](docs/MANUAL-ACCEPTANCE.md)）。

---

## 日常使用与恢复

1. **首次部署**：完全关闭 ISTA，可在任意目录运行构建生成的 `release\ISTA离线工作台.exe`（自动或手动指定包含 `TesterGUI` 的 ISTA 根目录）；在「补丁」页保持默认勾选 4 组常规优化与桌面快捷方式，点击 **「一键部署」**。
2. **台架或实车作业前**：在「验包」页提前检验响应文件或 15 位 IBAC 激活码，或将响应导入「工作台」资料袋；如需桌面单模块编程或低电压环境运行，在「优化」页按需勾选对应条目后点击 **「应用」**。
3. **卸载与恢复**：完全关闭 ISTA，打开工作台切至「补丁」页确认勾选同步还原优化，点击 **「恢复」** 即可无损退回原版文件与注册表设置（请勿手动删除 `_manual-auth-backup` 文件夹）。

---

## 文档、贡献与安全

- 变更记录：[CHANGELOG.md](CHANGELOG.md)
- 验证与人工验收：[VERIFICATION.md](docs/VERIFICATION.md) · [MANUAL-ACCEPTANCE.md](docs/MANUAL-ACCEPTANCE.md)
- 参与贡献与编码规范：[CONTRIBUTING.md](CONTRIBUTING.md)
- 安全策略与漏洞反馈：[SECURITY.md](SECURITY.md)

## 开源协议

- 本项目自有源代码以 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 协议开源发布（`Copyright (c) Bridge Partners`）。
- 仓库内复用的构建与运行期依赖按其原始宽松协议（MIT）保留版权与许可文件：
  - `Mono.Cecil 0.11.6`（仅构建与安装器分析使用）：[Mono.Cecil.LICENSE.txt](tools/Mono.Cecil.LICENSE.txt)
  - `QRCoder 1.4.3`（原生二维码生成）：[QRCoder.LICENSE.txt](tools/QRCoder.LICENSE.txt)
