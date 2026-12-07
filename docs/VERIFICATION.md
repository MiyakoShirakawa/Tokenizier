# 验证范围

日期：2026-12-07。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **IL 构建与补丁校验**（`.\build.ps1` + `.\installer\build.ps1`）：14 个模块共 **49** 个受检方法（`RheingoldVehicleCommunication.dll=5`、`RheingoldProgramming.dll=40`、`RheingoldSessionController.dll=1`、`RheingoldFASTA.dll=3`）全部通过；安装器成品为 `release\ISTA离线工作台.exe`（`v2.2.1.0`）。
- **核心与离线执行测试**（`.\tests\run.ps1 -Ui`）：Core **116**、PackageInspector **181**、VehicleOrderCodec **130**、Adapter **541**、Static **177**、Rollback **14**、OfflineNative **108**（含 13 个密钥版本原生 `IBacVrf1` 对齐、单模块专家开关、桌面低电压零门槛、离线配置单、空白/占位 VIN 网关急救及 `Fasta2ServiceNop` 离线零异常执行验证）、UI 冒烟测试全部通过；代码门禁 `tests\ui_code_gate.py` 0 违规。
- **安装器与多版本兼容性测试**（`.\installer\tests\run.ps1`、`.\installer\tests\StartupTests.ps1`）：OptimizerTests **79**（6 组 52 项实效键按组同步与逐组还原）、EnvToolsTests **84**（VCI 连接配置与 SDP 挂载/缺包预检及 Junction 边界可逆性）、MultiVersion **70**（含 14 模块 V1–V20 跨版本矩阵）、Installer **30146**（含 5 标签页、补丁页 14 模块与扩展 4 子视图三语全控件零截断、`UseMnemonic=false` 及 VCI/SDP 恢复闭环）、Startup **6** 全部通过。
