# 验证范围

日期：2026-11-27。源码构建基线：ISTA 4.60.30.33676，Windows x64、.NET Framework 4.x。

## 本地验证结果

- **辅助程序集依赖隔离与 CLR/JIT**：`Bridge.IstaManualAuth.dll` 仅保留唯一外部非框架引用 `QRCoder.dll`（零 ISTA / WebView2 / BouncyCastle / Newtonsoft.Json 引用），强名称验签有效，全部 41 个原生接入方法（11 大模块：`RheingoldVehicleCommunication.dll` 5、`RheingoldProgramming.dll` 35、`RheingoldSessionController.dll` 1）通过隔离 CLR 加载与 JIT 编译准备。
- **主测试套件（`.\tests\run.ps1 -Ui`）**：全部通过，包括：
  - 49 项核心存储、DPAPI 加密绑定、监视目录并发释放无死锁、`KdsOffline` 自吐请求过滤、无效 `.json` 同批并发隔离防投毒、按解析后数值 `KdsId` 跨文件名去重及重解析点导出拦截检查通过；
  - 530 项适配器检查通过（涵盖 PR #3 / PR #4 既有适配器与二进制 FSC 双 `0x00` 有效期 / 扩展块自包含指针、`FilterMatchingFscItems` 证书强制与优先有证书去重、7 位短 VIN 兼容匹配 `<VIN17>/...` FSC `.zip`、模块 9/10/11 扩展、`KdsOffline` 嵌套 ZIP 重打包与 `kdsjson`/`kdsfiles` 多 ECU 顺序分阶段收集、`RequireKdsVin17` 严格不修剪空白匹配、数值 `KdsId` 跨文件名查重与十六进制格式约束、`>16 MB` `__bridgeBundle` 与严格 JSON/VIN/ZipSlip 拒绝）；
  - 167 项静态 IL 路由与结果观察门禁检查通过（覆盖模块 1–11 共 41 个修补方法、EH 边界、`IBAC` 保留与 `ImportSecureTokenForSec4CnSp21`）；
  - 10 组目录句柄锁定、联接防护与安装回滚测试通过；
  - **63 项离线原生执行测试（`OfflineNativeExecutionTests.cs`）通过**：直接加载构建后的 `RheingoldVehicleCommunication.dll`、`RheingoldProgramming.dll`、`RheingoldSessionController.dll` 与 `Bridge.IstaManualAuth.dll`，离线跑通：
    1. PR #3 / PR #4 全部 15 项既有原生流程（Sec4Diag、SFA、Protection、`SecureCoding`、`EcuValidation`、`FscImport`、`Sec4CN SP21`）及原生 `Fsc.Parse` 布局反射等价校验；
    2. 模块 9 扩展：`GetFscCodeByAppNoFromAll`、`RefreshRefurbishFscCodesInCache`（`REF`/`ALL`）、`ActivateHeadUnitManager` 取消抑制、`RetrieveActualSwtEnablingCodesState.Handle`；
    3. 模块 10 `KdsOffline`：`ComponentTheftProtectionInteraction.ShowWindowAndRunKdsOffline` 与 `ShowWindowAndRunNewAndImprovedKdsOffline`（忽略预先残留文件、通过 `AuthWindow` 离线交付，取消抛 `UserCanceledException`，`ReleaseOwnedKdsReplyFile` 清理全部临时目录）；
    4. 模块 11 `HddNavFsc`：`HddFscHandler.DownloadFsc`（Stage 1 监听目录与 Stage 2 `AuthWindow`）、`GetNavigationMapsForExistingFSCs` 与 `GetNavigationFCSs`（7 位 `svin` 兼容 `<VIN17>/...` `.zip`、跳过无证书 XML、优先选择带证书副本）。
  - UI 冒烟检查通过：含 `AuthWindow` 连续投递 `KdsId_0x12_response.json` 与 `KdsId_0x40_response.json` 条件等待分阶段暂存（提示 `StatusWatchStaged` 不误报提交中）及手动点击提交交付双 ECU 压缩包的专项校验。
- **安装器与跨版本兼容套件（`.\installer\tests\run.ps1` + `StartupTests.ps1`）**：
  - 256 项安装器测试通过（含 11 行模块状态列表、ZH/EN/JA 运行期切换、旧版 `.Bridge-SfaSettings-*` 拦截与权限/联接安全防护）；
  - 56 项 `MultiVersionPatchTests`（V1–V14 及 `V10b`/`V10c` `ActivateHeadUnitManager` 签名偏移矩阵）通过（含 11/11 `Applied` 41 方法、`V11` 可选/缺失跳过 33 方法、以及 `V5`–`V14` 负向 fail-closed 零写入校验）；
  - 5 项 `StartupTests` 通过。
- `release\SFA安全认证补丁.exe` SHA-256：`11aea2b30d41eab2cce1a0660719ec45a373fc8d502690ec1356824662f5d5da`。
