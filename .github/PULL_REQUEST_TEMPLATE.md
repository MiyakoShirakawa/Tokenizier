## 概要 / Summary

<!-- 说明本次变更解决的问题或新增能力 -->

Closes #

## 検証結果

- [ ] `python tests\ui_code_gate.py --check-comments . --check-cs-ui src\Localization.cs installer\src\InstallerWindow.cs`（0 违规）
- [ ] `.\build.ps1` 与 `.\tests\run.ps1 -Ui`
- [ ] `.\installer\build.ps1`、`.\installer\tests\run.ps1` 与 `.\installer\tests\StartupTests.ps1`
- [ ] 若涉及界面或布局调整，已生成并检查修改前后对比截图
- [ ] 提交内不含第三方程序集、密钥、真实 VIN 及未授权注释
