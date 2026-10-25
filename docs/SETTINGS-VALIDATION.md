# Native settings validation

The application enables ISTA's two native SFA display settings. It restores verified modifications from preceding four-file and five-file packages before applying settings. It never adds a DLL patch. Unknown reader contracts, missing backups, and conflicting changes stop writes.

The reader is identified from the current GUI, Core and Programming images. Assembly versions, obfuscated names, metadata tokens and encrypted resource names are not admission keys. The protected resource evaluator interprets bounded CIL against metadata models; vendor code is never loaded into the CLR. Protection startup, license checks and token validation remain native.

Offline acceptance on 2026-10-25 passed 2,036 checks:

| Scope | Checks |
| --- | ---: |
| Settings semantics and write failures | 312 |
| Ordinary raw reader and PE mutations | 44 |
| Protected raw reader, resources and PE mutations | 56 |
| Synthetic CIL / CLR arithmetic comparisons | 1,300 |
| Configuration file storage, both sample families | 30 |
| Previous package restoration | 88 |
| Installation update transactions | 87 |
| Physical update combinations, both sample families | 60 |
| Linked parser, sidecar isolation and packaged inspection | 54 |
| Startup | 5 |

The protected 4.55 sample proves registry precedence WOW HKLM -> native HKLM -> native HKCU -> appSettings. The ordinary 4.60 sample proves native HKLM -> native HKCU -> appSettings. Both skip empty scalar or concatenated multi-string values and use a case-insensitive Boolean comparison without trimming. IGNORE initialization, caching, registry bypass and current-operation settings are included in complete reader contracts.

Update planning first verifies the predecessor package, payload, originals, target hashes and settings backup. It then proves the clean reader and simulates the complete settings transition before creating a write transaction. File and settings transactions retain update-entry snapshots, persist intent before writes, and verify readback. Recovery checks their session association and the full restored file state before reporting completion. External changes are preserved and prevent completion. A failed update restores the entry state; after a successful update, settings restoration returns to the clean installation settings.

File recovery includes bytes, existence, DACL, attributes, creation time and last-write time. It does not claim forensic preservation of owner, SACL or alternate data streams. Original backups and update snapshots remain available.

Local CI runs 1,787 checks using synthetic inputs and isolated temporary directories, without proprietary ISTA images. Run installer/tests/LocalCi.ps1; its report and step logs are written under installer/obj/local-ci/. Build dependencies are restored from pinned packages committed to the repository. The full raw-image and combination suites require separately supplied offline originals through SFA_TEST_GUI, SFA_TEST_CORE, SFA_TEST_PROGRAMMING and SFA_TEST_PROTECTED_ROOT.

The parser is linked into the application during the build. The distribution has no external dnlib assembly reference or runtime assembly resolver. Fresh-process tests with absent, valid and modified sidecars verify that external parser assemblies are never loaded. Encrypted appSettings, including a native DPAPI fixture, are refused before writes; restoring a recorded encrypted original remains supported.

Physical tests use temporary directories and simulated registry stores. Packaged inspection reads only the three Boolean settings at their known locations. No vehicle connection, real token import, real installation update, or actual power-loss test was performed. Native UI availability and legitimate token acceptance require field acceptance.
