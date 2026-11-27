# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **IL 构建与补丁校验**（`.\build.ps1` + `.\installer\build.ps1`）：11 个模块共 **41** 个受检方法（`RheingoldVehicleCommunication.dll=5`、`RheingoldProgramming.dll=35`、`RheingoldSessionController.dll=1`）全部通过；安装器成品 `release\SFA安全认证补丁.exe` SHA-256 `7435e5e48620ccbb629fc74904469be3fa4eb8b3e74469a165783991f2ca76db`。
- **核心与离线执行测试**（`.\tests\run.ps1 -Ui`）：Core **49**、PackageInspector **69**、Adapter **530**、Static **167**、Rollback **10**、OfflineNative **63**、UI 冒烟测试全部通过。
- **安装器与多版本兼容性测试**（`.\installer\tests\run.ps1`、`.\installer\tests\StartupTests.ps1`）：OptimizerTests **30**、MultiVersion **56**、Installer **6540**、Startup **5** 全部通过。
- **实机 `E:\ISTA` 与 `HKLM` 注册表往返验证**：使用最终构建 `release\SFA安全认证补丁.exe` 通过 `IstaOptimizer` 向 `HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold` 写入并备份全部 **41/41** 项；启动 `E:\ISTA\TesterGUI\bin\Release\ISTAGUI.exe`（`PID=34036`）确认主窗口正常显示、Application 事件日志 **0** 崩溃；执行 `RestoreAll()` 无损还原 **41/41** 项并与事前快照完全一致、备份文件已自动清理。
