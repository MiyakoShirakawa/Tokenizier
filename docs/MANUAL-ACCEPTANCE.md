# SFA 人工接入验收

## 已验证范围（2026-11-26）

- **离线端到端原生调用链**：在无网络环境下，通过真实 `AuthWindow` + 本地监听文件夹（含 `.json` 与 `.zip`）配合真实修补后的 ISTA 程序集，完成诊断 S29/CA-SubCA（`HandleS29Authentication` / `RequestCertificate`）、PSdZ 证书注册（`RegisterCallbackAndPassCertificatesToPsdz`）、ECU 自动/手动 SFA 令牌（`GetSecureTokensForEcu` / `RetrieveSfaResponseFromServer` / `StartFullManualProcedure` / `ImportTokenResponseJson`）、普通编程 SFA 包（`SfaService`）与编程保护令牌（`SecureEcuModeService`）共 9 条路径的离线实测与 14 项断言验证。
- **跨版本与安装验证**：通过 V1–V6 构造版本变异兼容矩阵与任意目录启动测试，并在本机 `E:\ISTA`（4.60.30.33676）完成旧补丁还原 → 新补丁安装 → 21/21 CLR/JIT 探针 → `ISTAGUI.exe` 离线主程序启动无崩溃验证。

## 实车验收步骤

1. 关闭 ISTA，在任意位置双击运行 `SFA安全认证补丁.exe`（可自动检测本机 ISTA 目录，或点击「选择目录…」指定 ISTA 根目录），确认模块兼容状态后点击「安装补丁」并保留 `_manual-auth-backup`。
2. 启动 ISTA 并进入需要诊断 S29 证书或编程 SFA / 编程保护令牌的工序，记录操作名称、车型与开始时间。
3. 弹出离线认证窗口后（默认 600 秒倒计时），可扫描原生二维码、点击复制/导出请求，或启用底部「自动监听文件夹 + 自动导出请求」将请求交由外部签名/制包端处理。
4. 将生成的完整回复（原文粘贴、导入 `.json`/`.zip` 文件、拖拽至输入框，或自动写入监听目录）提交，等待窗口校验并交付给 ISTA 原生流程。切勿仅截取 `TokenRaw` 或 `SigningCert` 片段。
5. 诊断手动或编程保护手动流程继续按 ISTA 原生指引执行，导入步骤会自动带入已绑定的同会话安全租约并在解析完成后自动销毁明文副本。
6. 记录原生执行结果与 ECU/Feature 回读状态，确认目标功能生效；如需卸载，关闭 ISTA 后再次运行 `SFA安全认证补丁.exe` 点击「恢复原版」。

## 待实车验证项

- 真实车型连接与实际车载 ECU 通信状态下，真实签名服务器签发的配对回复文件能否顺利完成写入与功能激活。
- 目标车型或老旧 ISTA 版本若出现未覆盖的专属前置校验或私有接入方法，应依据安装器模块状态提示与日志进一步补充结构化锚点。
