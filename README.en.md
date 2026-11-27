# Tokenizier — Offline ISTA Workbench & Structural IL Adapter

[简体中文](README.md) | English

[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%20x64-0078D6.svg)](#prerequisites)
[![Runtime: .NET Framework 4.x](https://img.shields.io/badge/.NET%20Framework-4.x%20(C%23%205.0)-512BD4.svg)](#prerequisites)
[![Modules: 11 Modules / 41 Methods](https://img.shields.io/badge/IL%20Adaptation-11%20Modules%20%2F%2041%20Methods-107C41.svg)](#11-structural-capability-modules-41-native-methods)
[![UI Languages: ZH / EN / JA](https://img.shields.io/badge/UI%20Languages-ZH%20%7C%20EN%20%7C%20JA-4B5563.svg)](#4-tab-offline-workbench-ista离线工作台exe)

**Tokenizier** provides cross-version structural CIL adaptation source code and a **4-tab offline workbench** (`release\ISTA离线工作台.exe` when compiled) for ISTA diagnostic, security-token, coding, certificate, FSC/SWT, KDS, and bench workflows—combining automated watch-folder / vehicle-bag delivery, a WPF manual handoff UI, pre-connection package & 15-digit IBAC verification, and reversible registry optimization.

> [!NOTE]
> **Technical Boundary**: This repository contains source code and build/verification scripts only; no third-party proprietary assemblies, signing keys, or credentials are included. Builders supply their own legitimate local ISTA binaries as build inputs. All request integrity, VIN, session, public-key, signature, and expiry checks continue to be enforced by native ISTA flows; pre-verification or encrypted staging does not replace native terminal validation.

---

## Key Capabilities

### 11 Structural Capability Modules (41 Native Methods)

Instead of fragile SHA-256 method-body pinning, [PatchTool.cs](src/PatchTool.cs) and [InstallerPatcher.cs](installer/src/InstallerPatcher.cs) locate call anchors and stack-balanced instruction boundaries across 11 capability modules:

| Module ID | Scope | Methods | Target Assembly |
|---|---|---:|---|
| `SecureTokenAuto` | Automated ECU token requests, empty-list null guard, cancellation & file lease | 3 | `RheingoldProgramming.dll` |
| `SecureTokenManual` | Manual file-dialog handoff, streamlined procedure, native result presentation | 5 | `RheingoldProgramming.dll` |
| `SfaPackage` | Vehicle/feature SFA offline delivery, planning guard & offline server state | 3 | `RheingoldProgramming.dll` |
| `ProgrammingProtection` | Vehicle-level SEM programming protection scope isolation & reply delivery | 3 | `RheingoldProgramming.dll` |
| `Sec4DiagDiagnostic` | `HandleS29Authentication` offline redirect fix & login-free cert delivery | 6 | `RheingoldVehicleCommunication.dll` / `RheingoldSessionController.dll` |
| `Sec4DiagPsdzAos` | `ConnectionManager.RegisterCallbackAndPassCertificatesToPsdz` offline AOS chain | 1 | `RheingoldProgramming.dll` |
| `SecureCoding` | Secure Coding 2.0 (SCB JSON & precomputed `.ncd` `.zip`) offline delivery | 3 | `RheingoldProgramming.dll` |
| `EcuValidation` | ECU certificate validation & IPB renewal offline flow | 3 | `RheingoldProgramming.dll` |
| `FscImport` | SWT / FSC import, watch/bag lookup & single-shot cancellation guard | 9 | `RheingoldProgramming.dll` |
| `KdsOffline` | KDS anti-theft offline ZIP delivery & session lease directory cleanup | 2 | `RheingoldProgramming.dll` |
| `HddNavFsc` | Head-unit navigation FSC loading across watch folder and vehicle bags | 3 | `RheingoldProgramming.dll` |

- **Zero compile-time coupling to ISTA assemblies**: `Bridge.IstaManualAuth.dll` removes compile-time references to ISTA assemblies, `Newtonsoft.Json`, `BouncyCastle`, and `WebView2`. `Mono.Cecil` asserts the sole non-framework reference is `QRCoder.dll`, paired with a built-in strict JSON parser ([StrictJson.cs](src/StrictJson.cs)) and native WPF QR UI ([AuthWindow.cs](src/AuthWindow.cs)).
- **Version-Adaptive Degradation & Fail-Closed**: Missing modules on older builds degrade cleanly as `NotPresent`; any unrecognized structure in a present module marks `Unsupported` and aborts before touching disk files.

### 4-Tab Offline Workbench (`ISTA离线工作台.exe`)

A `620×580` borderless WinForms utility (with high-DPI scaling, multi-monitor working-area clamping, header minimize control, and single-instance foreground wakeup) featuring live **Chinese / English / Japanese** switching:

1. **Workbench**:
   - Manages per-VIN bags under `%ProgramData%\BridgeMobility\IstaWorkbench\VehicleBags\<VIN17>` (file add, clipboard paste/`Ctrl+V`, double-click detail view, single-VIN ZIP export, expired/expiring cert banners).
   - **Launch ISTA** starts `ISTAGUI.exe` under the interactive desktop user token (preserving drag-and-drop into `AuthWindow`), folds the workbench into a compact top-right status capsule ([CapsuleWindow.cs](installer/src/CapsuleWindow.cs)), automatically feeds matching bags and watch-folder replies, saves manually accepted `AuthWindow` replies back into the vehicle bag, and retains **Requests** history for re-export or copy.
2. **Verify**:
   - Top card auto-saves watch-folder settings (rejecting network paths, drive roots, system dirs, and reparse points), auto-export toggle, and `60–3600s` timeout presets (`5m / 10m / 30m`).
   - Bottom card performs offline pre-inspection ([PackageInspector.cs](src/PackageInspector.cs)) for multi-file bundles, text, `.txt` files, and **15-digit IBAC activation codes** ([IbacVerifier.cs](src/IbacVerifier.cs)) matching ISTA's native `Base32` + `IBacVrf1` algorithm across all 13 key versions (including order-prefixed `0084:CODE`, `IBAC:...`, 17-char or 7-char VINs, expiry alerts, and preventing IBAC codes from entering vehicle bags).
3. **Patch**:
   - Auto-detects the ISTA root, displays all 11 module statuses, auto-routes on unpatched startup for one-click **Deploy All** (patch + deployed workbench executable + 4 standard optimization groups + desktop shortcut, plus one-click **Shortcut** creation when already patched), supports `UpgradeReady` in-place **Update** (automatically restoring the prior applied patch if an upgrade fails), and performs transactional **Restore** (reverting DLLs, backed-up registry keys, and owned workbench shortcut/binary while preserving `_manual-auth-backup`).
4. **Optimize**:
   - Manages 6 reversible `HKLM\SOFTWARE\BMWGroup\ISPI\Rheingold` groups (**52 keys** total) backed by first-touch atomic JSON snapshots (`%ProgramData%\BridgeMobility\IstaManualAuth\registry-optimization-backup.json`), supporting per-group enablement and selective uncheck restoration:
     - **4 Standard Vehicle Groups (41 keys, enabled by default one-click deploy)**: `EnetProgramming` (2), `OfflineQuickActions` (15), `DiagnosticEnhancements` (4), `OfflineHygiene` (20).
     - **2 Optional Bench/Expert Groups (11 keys, unchecked by default)**: `SingleModuleProgramming` (1 key with bidirectional single-ECU / vehicle-plan switching and original-value restore) and `BenchLowVoltage` (10 keys lowering Clamp 30 Pb/PbNew/Lfp/LfpNcar error/warning limits, Clamp 15 minimum voltage, and terminal check, co-enabling programming-prohibition bypass when used standalone).

---

## Architecture Overview

```mermaid
flowchart LR
    WB["4-Tab Workbench (Workbench / Verify / Patch / Optimize)"] -->|"VehicleBags + WatchFolder + Settings"| HOOK["11-Module Structural IL Hooks (41 Native Methods)"]
    PRE["PackageInspector + IbacVerifier Pre-Check"] -->|"Validated Responses Saved to VIN Bag"| WB
    HOOK -->|"Silent Auto-Feed"| NATIVE["Native ISTA Validation Chain (Signature / VIN / Session / PubKey / Expiry)"]
    HOOK -->|"Manual Handoff on Miss"| AUTH["AuthWindow UI (WPF QR / Paste / Import / Watch)"]
    AUTH -->|"DPAPI Stage & Auto-Save Reply"| NATIVE
```

### Repository Layout

| Path | Purpose |
|---|---|
| `src/` | Runtime helper (`AuthWindow`, `PackageInspector`, `IbacVerifier`, `VehicleBagStore`, `WatchFolderMonitor`, `StrictJson`, `PatchTool`) |
| `installer/src/` | Workbench & transactional installer (`InstallerWindow`, `CapsuleWindow`, `InstallerEngine`, `InstallerPatcher`, `IstaOptimizer`, `PathGuard`, `Runner.ps1`) |
| `installer/` | Single-executable compiler script (`build.ps1`) and test suite (`installer/tests/`) |
| `tests/` | Core unit tests, package inspector, adapter, static route audit, multi-version matrix, live-assembly native execution, CLR/JIT, rollback, and code/copy gates |
| `tools/` | Offline SHA-256-pinned build dependencies (`Mono.Cecil`, `QRCoder`) and upstream license texts |
| `docs/` | [Manual Acceptance Guide](docs/MANUAL-ACCEPTANCE.md), [Verification Scope](docs/VERIFICATION.md), and architecture plans |

---

## Building & Verifying from Source

### Prerequisites

- Windows x64, Windows PowerShell 5.1
- .NET Framework 4.x (`csc.exe`, C# 5.0 with `/warnaserror+`)
- Python 3 (for comment and UI copy gate `tests\ui_code_gate.py`)
- Locally supplied original ISTA input assemblies (not tracked in Git):
  - `inputs\originals\RheingoldVehicleCommunication.dll`
  - `inputs\originals\RheingoldProgramming.dll`
  - `inputs\RheingoldSessionController.dll`
- Offline pinned packages in `tools\` (SHA-256 verified at build time, zero network downloads).

### Build & Full Test Sequence

```powershell
.\build.ps1 -OriginalBin 'inputs\originals' -DependencyBin 'E:\ISTA\TesterGUI\bin\Release' -SessionSource 'inputs\RheingoldSessionController.dll'
python tests\ui_code_gate.py --check-comments . --check-cs-ui src\Localization.cs src\AuthWindow.cs src\NativeResultPresenter.cs installer\src\InstallerWindow.cs installer\src\CapsuleWindow.cs installer\src\InstallerEngine.cs
.\tests\run.ps1 -Ui
.\installer\build.ps1
.\installer\tests\run.ps1
.\installer\tests\StartupTests.ps1
```

Compiling `.\installer\build.ps1` writes the standalone installer `release\ISTA离线工作台.exe` and `release\installer-package.json` locally (gitignored).

### Verified Baseline (2026-11-28)

- **IL Build & CLR/JIT**: All **41** native integration methods across 11 modules pass strong-name verification and isolated CLR JIT preparation.
- **Core & Native Suite** (`.\tests\run.ps1 -Ui`): Core **106** · PackageInspector **158** · Adapter **541** · Static **167** · Rollback **13** · OfflineNative **89** · UI smoke passed; `ui_code_gate.py` **0** violations.
- **Installer & Matrix** (`.\installer\tests\run.ps1` + `StartupTests.ps1`): OptimizerTests **79** · MultiVersion **56** · Installer **19240** · Startup **6** passed.
- **Live Installation Check**: Verified in-place upgrade (`UpgradeReady` -> `Applied`), 41/41 CLR/JIT checks, and clean cold start of `ISTAGUI.exe` on local `E:\ISTA` (`4.60.30.33676`). See [VERIFICATION.md](docs/VERIFICATION.md) and [MANUAL-ACCEPTANCE.md](docs/MANUAL-ACCEPTANCE.md).

---

## Documentation, Contributing & Security

- Changelog: [CHANGELOG.md](CHANGELOG.md)
- Verification & Acceptance: [VERIFICATION.md](docs/VERIFICATION.md) · [MANUAL-ACCEPTANCE.md](docs/MANUAL-ACCEPTANCE.md)
- Contributing & Code Gates: [CONTRIBUTING.md](CONTRIBUTING.md)
- Security Policy: [SECURITY.md](SECURITY.md)

## License

- All original source code in this repository is licensed under the **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** (`Copyright (c) Bridge Partners`).
- Third-party libraries bundled for offline building and QR rendering remain under their permissive MIT licenses:
  - `Mono.Cecil 0.11.6`: [Mono.Cecil.LICENSE.txt](tools/Mono.Cecil.LICENSE.txt)
  - `QRCoder 1.4.3`: [QRCoder.LICENSE.txt](tools/QRCoder.LICENSE.txt)
