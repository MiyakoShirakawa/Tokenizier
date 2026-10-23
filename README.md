# Tokenizier

SFA安全认证补丁的源代码。为 ISTA 提供完整认证请求展示、复制和导出、人工回复录入，以及向原生证书和安全令牌处理链交付完整 JSON 的适配。

认证有效性由 ISTA 原生流程判断。请求、VIN、会话、公钥及有效期检查继续生效；格式检查和保存成功不代表认证通过。回复交回对应的 ISTA 原生流程继续处理，补丁不单独启动 ABL 或车辆写入。

## 构建环境

- Windows x64、Windows PowerShell 5.1、.NET Framework 4.x 及其 C# 编译器。
- 自行提供合法持有的 ISTA 原始程序集和安装依赖。源代码构建基线为 `4.60.30.33676`。
- 两个固定版本的公开构建依赖包及许可证位于 `tools`；构建时核对 SHA-256 并解压所需文件，不联网下载依赖。

将原始 `RheingoldVehicleCommunication.dll` 和 `RheingoldProgramming.dll` 放入 `inputs/originals`，将原始 `RheingoldSessionController.dll` 放入 `inputs`。这些文件不进入 Git。

```powershell
.\build.ps1 -DependencyBin 'E:\ISTA\TesterGUI\bin\Release'
.\tests\run.ps1 -Ui
.\installer\build.ps1
.\installer\tests\run.ps1
```

也可显式传入 `-OriginalBin` 和 `-SessionSource`。构建产物写入源码目录中的 `dist` 和 `release`，禁止将输出指向安装输入目录。完整测试通过后生成的验收清单用于安装器构建；源码或产物改变后必须重新验证。

辅助程序集使用独立强名称身份。构建密钥在本机生成，不打包、不提交；目标依赖版本不同时，安装器在本机生成有效签名的适配程序集，并按其实际身份生成原生引用。该过程不修改系统信任设置或认证判断。

## 安装和恢复

构建后的文件为 `release/SFA安全认证补丁.exe`。关闭 ISTA，将 EXE 放入包含 `TesterGUI` 的 ISTA 根目录，运行后选择「安装补丁」。恢复时关闭 ISTA，再次运行同一 EXE 并选择「恢复原版」。保留 `_manual-auth-backup`。

安装器不设版本号白名单，按已确认的 16 个方法签名、方法结构及依赖接口检查目标。未知结构在写入前停止；这不代表所有 ISTA 版本均已验收。

## 验证状态

632 项适配器相关离线检查及 10 组回滚检查已通过，另包含辅助程序集强名称验签和 16 个接入方法的 CLR/JIT 检查。回复窗口最多等待 300 秒，过期回复不进入导入链。真实回复、原生认证接受或拒绝、车辆会话及车辆端操作仍需实际验收。当前本机安装及启动验证状态见 [验证记录](docs/VERIFICATION.md)，人工接入的实测步骤见 [人工验收](docs/MANUAL-ACCEPTANCE.md)。

人工接入分别覆盖诊断 ECU 令牌、普通编程 SFA 包和编程保护车级令牌。编程保护按明确的原生入口识别，使用原生允许 ECU 集合及黑名单，完整回复交给对应消费者。诊断回复须覆盖全部请求目标；失败与重试清理所属会话数据。具体车型、关键部件工序与真实令牌仍需实测。

仓库仅包含自有源码、测试和公开构建依赖。ISTA 程序集、配置、许可证、真实请求或回复、日志、密钥、安装产物和安装备份均不提交。
