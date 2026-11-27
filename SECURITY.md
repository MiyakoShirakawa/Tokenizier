# 安全策略 / Security Policy

## 支持基线 / Supported Baseline

当前仅针对 `main` 分支（基于 ISTA `4.60.30.33676` 跨版本结构化能力匹配基线构建）提供维护与安全修复。

Security fixes are maintained exclusively on the `main` branch.

## 安全与信任边界 / Security & Trust Boundaries

- **零内置第三方资产与凭证**：本仓库仅含源码与公开工具元数据，不分发任何官方程序集、授权文件、密钥或车架号数据。
- **原生校验不变**：所有请求签名、VIN、会话、公钥及有效期检验均交由目标宿主原生流程执行；预校验与加密暂存通过不代表认证授权通过。
- **故障关闭与路径隔离**：
  - `PathGuard` 与 `WorkbenchStorage` 在读取/写入前拒绝符号链接、目录联接与挂载点，防止路径穿越和 TOCTOU 劫持。
  - 手工/自动交付的明文租约文件采用受限 ACL 目录与 DPAPI 加密暂存，使用后自动销毁；`StrictJson` 拒绝重复键与尾随内容；ZIP 解析严格限制条目数与解压总大小（KDS 16 MB / NCD & FSC 32 MB）。
  - `IstaOptimizer` 通过 `AllowedKeySet` 白名单约束可写注册表键，并在首次修改前原子落盘原始快照备份。

## 报告安全漏洞 / Reporting a Vulnerability

如发现路径权限绕过、ZIP 解析异常、提权脚本缺陷或凭证泄露风险：

- 请勿在公开 Issue 中粘贴真实车辆 VIN、有效证书、授权令牌或原始私有程序集。
- 请优先使用 GitHub 仓库页的 **Security -> Advisories -> Report a vulnerability** 提交私密漏洞报告，或私下联系仓库维护者。

Please do **not** open public issues containing real VINs, live tokens/certificates, or proprietary binaries. Use GitHub Private Vulnerability Reporting under the repository's **Security** tab or contact the maintainer privately.
