# 贡献指南 / Contributing

感谢关注 **Tokenizier**。提交代码或文档变更前，请确认符合以下构建规范、编码门禁与验证要求。

## 开发环境 / Development Setup

1. Windows x64 + Windows PowerShell 5.1 + .NET Framework 4.x（使用框架自带 C# 5.0 `csc.exe` 编译，开启 `/warnaserror+`）。
2. Python 3（运行注释与文案门禁）。
3. 在工作区本地放置合法持有的构建输入文件（`.gitignore` 默认忽略，**严禁提交入库**）：
   - `inputs\originals\RheingoldVehicleCommunication.dll`
   - `inputs\originals\RheingoldProgramming.dll`
   - `inputs\originals\RheingoldFASTA.dll`
   - `inputs\RheingoldSessionController.dll`

## 编码与质量门禁 / Code & Copy Gates

- **C# 5.0 兼容**：禁止使用 `$""` 字符串插值、`?.` 空传播、`nameof`、`out var` 及表达式体成员，确保 `.NET Framework 4.0` 编译零警告通过。
- **零注释与客户文案门禁**：仓库启用 `tests\ui_code_gate.py`，所有 `.cs` / `.ps1` / `.py` 等源码文件禁止留存行内或块级注释，客户可见字符串禁止包含开发过程术语或冗余引导语：
  ```powershell
  python tests\ui_code_gate.py --check-comments . --check-cs-ui src\Localization.cs installer\src\InstallerWindow.cs
  ```
- **文件编码与换行符规范（对齐 `.gitattributes`）**：
  - 换行符：`*.ps1` 与 `*.cs` 按 `.gitattributes` 在工作区保持 **CRLF**（Git 索引自动存为 LF），`*.md` 及纯文本模板文件使用 **LF**；
  - BOM 约定：所有含非 ASCII 字符的 `.ps1` 脚本须保留 **UTF-8 with BOM**（适配 Windows PowerShell 5.1），其余新建 `.cs`、`.md`、`.yml` 文件默认使用 **UTF-8 无 BOM**。
- **严禁入库内容**：禁止提交任何 `.dll`、`.exe`、`.snk`、`.pfx`、证书私钥、真实车辆 VIN 或个人环境路径硬编码。

## 提交 PR 前的必跑验证 / Required Checks Before PR

每次功能或代码修改提交前，需在独立 worktree 中依次运行并确保全部通过：

```powershell
.\build.ps1
.\tests\run.ps1 -Ui
.\installer\build.ps1
.\installer\tests\run.ps1
.\installer\tests\StartupTests.ps1
```

涉及界面或排版变更时，请在 PR 正文中附上实机/测试渲染的 **修改前后对比截图** 与文本验证摘要，便于对照审阅。

## 开源协议声明 / License Agreement

向本仓库提交的所有贡献默认按项目协议 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 授权发布。
