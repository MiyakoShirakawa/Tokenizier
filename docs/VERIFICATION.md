# 验证范围

日期：2026-11-28。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **IL 构建与补丁校验**（`.\build.ps1` + `.\installer\build.ps1`）：11 个模块共 **41** 个受检方法（`RheingoldVehicleCommunication.dll=5`、`RheingoldProgramming.dll=35`、`RheingoldSessionController.dll=1`）全部通过；安装器成品为 `release\ISTA离线工作台.exe`。
- **核心与离线执行测试**（`.\tests\run.ps1 -Ui`）：Core **105**、PackageInspector **158**、Adapter **541**、Static **167**、Rollback **13**、OfflineNative **89**（含 13 个密钥版本原生 `IBacVrf1` 对齐、单模块专家开关与桌面低电压零门槛验证）、UI 冒烟测试全部通过；代码门禁 `tests\ui_code_gate.py` 0 违规。
- **安装器与多版本兼容性测试**（`.\installer\tests\run.ps1`、`.\installer\tests\StartupTests.ps1`）：OptimizerTests **72**（6 组 52 项实效键按组同步与逐组还原、单模块双向切换及 4 组 41 项常规预设可逆备份还原）、MultiVersion **56**、Installer **19232**、Startup **6** 全部通过。
