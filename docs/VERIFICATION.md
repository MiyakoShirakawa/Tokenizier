# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **IL 构建与补丁校验**（`.\build.ps1` + `.\installer\build.ps1`）：11 个模块共 **41** 个受检方法（`RheingoldVehicleCommunication.dll=5`、`RheingoldProgramming.dll=35`、`RheingoldSessionController.dll=1`）全部通过；安装器成品 `release\SFA安全认证补丁.exe` SHA-256 `e4e3d1c818da8e2f27254d11463da423d4e91a7f37cc443611147da054ad9529`。
- **核心与离线执行测试**（`.\tests\run.ps1 -Ui`）：Core **65**、PackageInspector **104**、Adapter **530**、Static **167**、Rollback **10**、OfflineNative **64**、UI 冒烟测试全部通过；代码门禁 `tests\ui_code_gate.py` 0 违规。
- **安装器与多版本兼容性测试**（`.\installer\tests\run.ps1`、`.\installer\tests\StartupTests.ps1`）：OptimizerTests **34**、MultiVersion **56**、Installer **14146**、Startup **5** 全部通过。
