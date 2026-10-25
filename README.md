# Tokenizier

ISTA 原生人工导入设置工具。检测并启用 SFA 管理界面和人工导入选项，自动处理配置文件与注册表优先级，提供备份和恢复。

## 使用

关闭 ISTA，将 `SFA安全认证补丁.exe` 放在包含 `TesterGUI` 文件夹的 ISTA 根目录，运行后点击「启用人工导入」。完成后重启 ISTA，并建立新的车辆作业。需要撤销时点击「恢复设置」。

软件启用两个原生显示选项，由 ISTA 校验令牌和执行 ECU 操作。显示选项不保证对应车辆的作业数据库包含该功能。

备份保存在配置文件旁的 `.Bridge-SfaSettings-*` 目录。重复操作不会覆盖首次备份。若配置或相关注册表值发生其他变化，恢复会停止并保留备份。请保留该目录，不要手动编辑。

已有本工具修改记录的安装，会先校验并恢复备份中的原始文件和设置，再启用人工导入。原有备份及更新前快照都会保留；备份不完整或文件存在其他修改时停止操作。更新失败会恢复到更新前的状态；启用成功后点击「恢复设置」，返回原始安装的设置。

支持常规 `ISTAGUI.exe.config` 的 appSettings。使用外部 file/configSource 的安装会显示明确提示并停止。无需修改全局 IGNORE.REGKEYS 设置。

启用前自动检测安装中的原生设置规则，无需按版本号登记。规则检测覆盖已验证的普通及受保护程序集结构，检测未通过时停止写入，已有备份仍可恢复。

## 构建与定向验证

使用 Windows x64、Windows PowerShell 和 .NET Framework C# 编译器构建。构建从仓库内固定哈希的 NuGet 包恢复 `tools/dnlib.dll`，解析器和许可证文本随构建嵌入程序，运行时使用单个 EXE。

```powershell
.\installer\tests\LocalCi.ps1
.\installer\build.ps1
.\installer\tests\NativeSettingsRulesTests.ps1
.\installer\tests\ProtectedSettingsRulesTests.ps1
.\installer\tests\ProtectedCilEvaluatorTests.ps1
.\installer\tests\PreviousInstallationRecoveryTests.ps1
.\installer\tests\InstallationUpdateTests.ps1
.\installer\tests\InstallationUpdateCombinationTests.ps1
.\installer\tests\SettingsFileStoreTests.ps1
.\installer\tests\PackagedSettingsTests.ps1
.\installer\tests\StartupTests.ps1
```

构建脚本先运行设置逻辑定向测试，然后生成 `release/SFA安全认证补丁.exe`。文件存储测试使用独立临时目录，注册表操作使用模拟存储。规则识别测试需要离线原始样本，可通过 `SFA_TEST_GUI`、`SFA_TEST_CORE`、`SFA_TEST_PROGRAMMING` 指定三个输入文件；测试不会执行输入程序集。

`LocalCi.ps1` 统一执行构建、设置、旧包恢复、更新事务和 CIL 对照测试，不需要 ISTA 样本。结果与日志保存在 `installer/obj/local-ci/`。

真实车辆会话、作业入口显示、合法令牌导入和 ECU 最终结果仍需现场验收。配置文件和真实请求、回复、许可证、密钥及安装备份不得提交到仓库。
