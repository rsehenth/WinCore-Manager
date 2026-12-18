# NOTICE — Components derived from Bulk Crap Uninstaller

WinCore Manager includes code adapted from **Bulk Crap Uninstaller (BCUninstaller)** by Marcin Szeniak (Klocman), distributed under the **Apache License, Version 2.0**.

- [Upstream project](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller)
- Revision consulted for rc.2: `30da609384c98ba6e35c6530129541ea4ff3970a`. The reference tag 6.3 points to `2e53fc13be5481029c9f7b7c2597becd1f3394fa`.
- Reference version: **6.3.0**. The `UninstallTools.dll` 6.3.0.0 assembly was inspected statically. Its SHA-256 is `3c82ca47f91d92eeadc34620a35d4e26d7acaa91338314bb2bba00eef4a0cf79`.
- Full license: [LICENSE-BCUninstaller.txt](LICENSE-BCUninstaller.txt).
- The original upstream notice follows the description of changes.

## Derived files

| WinCore Manager file | BCUninstaller source | Main changes |
| --- | --- | --- |
| `src/WinCoreManager/Services/Uninstaller/UninstallCommandSplitter.cs` | `source/KlocTools/Tools/ProcessTools.cs` (`SeparateArgsFromCommand`) | Dedicated class, pt-BR messages and a `TrySeparate` method. |
| `src/WinCoreManager/Services/Uninstaller/RegistryProgramInventory.cs` | `source/UninstallTools/Factory/RegistryFactory.cs` | `IUninstallRegistryView` test abstraction, explicit 64-bit and 32-bit `RegistryView` reads in place of `Wow6432Node`, deduplication and pt-BR names. |
| `src/WinCoreManager/Services/Uninstaller/UninstallPlanner.cs` | `source/UninstallTools/Uninstaller/UninstallManager.cs` | Separate planning and execution. Removed the shell fallback to fail closed. Rejects `cmd/cscript/wscript/mshta`. MSI uses `REBOOT=ReallySuppress /norestart`. |
| `src/WinCoreManager/Services/Uninstaller/UninstallExecution.cs` | `source/UninstallTools/Uninstaller/UninstallManager.cs` + `BulkUninstallTask` | Direct execution with a validated target. WinCore requests UAC for machine installations in standard mode and uses the same account's standard token for per-user installations. It revalidates source and context. Consent binds the executable by SHA-256 and file identity. Machine executables and their installation folders require trusted ACLs on eligible local drives. The service tracks the process handle and uses sequential batches, cooperative cancellation, receipts and WinCore History. |
| `src/WinCoreManager/Services/Uninstaller/WindowsMsiInventory.cs` and `UninstallPlanner.cs` | `Factory/InfoAdders/MsiInfoAdder.cs` and `MsiUninstallStringGenerator.cs` | Supplements registry inventory with Windows Installer and builds the uninstall operation from the verified ProductCode and context. |
| `src/WinCoreManager/Services/Uninstaller/ResidueAnalysis.cs` | Conceitos de `source/UninstallTools/Junk` | WinCore Manager structure and read-only analysis (preview). |
| `src/WinCoreManager/Services/Uninstaller/ResidueDetection.cs` | Conceitos de `UninstallTools/Junk` (`JunkManager`, `ConfidenceGenerators`, `SoftwareRegKeyScanner`, `UninstallerKeySearcher`, `ProgramFilesOrphans`) | Deterministic classification in four classes with stricter safeguards than BCU. High confidence requires a registered location, matching name, verified contents and an uninstalled program. Detection is read-only. |
| `src/WinCoreManager/Services/Uninstaller/ResidueSimilarity.cs` | `Klocman/Tools/Sift4.cs`, `Klocman/Tools/StringTools.cs` and `UninstallTools/Junk/Confidence/ConfidenceGenerators.cs` (Sift4 algorithm by Siderite) | Ports only `SimplestDistance`, with pt-BR names and documentation. |
| `src/WinCoreManager/Services/Uninstaller/ResidueRegistry.cs` | Conceitos de `Junk/Containers/RegistryKeyJunk.cs` and `Junk/Finders/Registry/SoftwareRegKeyScanner.cs`; `MsiGuidPacker` portado de Klocman `MsiTools` | Separate reads and writes, strict backup reads, registry link detection and deletion limited to one key without subkeys. |
| `src/WinCoreManager/Services/Uninstaller/ResidueQuarantine.cs` | Conceito de backup de `Junk/Containers/RegistryKeyJunk.Backup` | Moves files and folders into a controlled area without cross-volume copies. Persists the manifest, exports `.reg` without `reg.exe`, captures a JSON snapshot and supervises recovery without overwriting. |
| `src/WinCoreManager/Services/Uninstaller/ResidueCleanup.cs` | Conceitos de `JunkManager`/`CleanUpResults` and `RegistryKeyJunk.Backup`/`Delete` | Revalidates the plan through fresh detection and fingerprinting. Requires backup and executes sequentially. Cancellation keeps completed items. The service does not use a shell or take ownership of files. |
| `src/WinCoreManager/Services/Uninstaller/InstallerMetadataEnricher.cs` | Conceitos de `Factory/InfoAdders/InstallLocationGenerator.cs` and `AppExecutablesSearcher.cs` | Progressive enrichment by installation technology (MSI, NSIS, Inno Setup, Squirrel, Electron, InstallShield, WiX, MSIX). Isolates shared bootstrapper caches and limits Electron reads to `package.json` manifests in `app.asar`. |
| `src/WinCoreManager/Models/UninstallerModels.cs` | Taxonomia `UninstallerType` | Renames and simplifies the enumeration as `ProgramKind`. |

The author describes the original Sift algorithm as freely usable in comments on the [Sift4 publication](https://siderite.dev/blog/super-fast-and-accurate-string-distance.html/). The adapted function retains the Siderite attribution.

## Supervised handoff

The handoff service is disconnected from the advanced cleanup UI. When integrated into a confirmation flow, it opens the BCU UI without arguments. Detection uses the default Program Files and Program Files (x86) directories defined by [BcuSetup.iss](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/blob/v6.3/installer/BcuSetup.iss).

The executable, main assembly and two .NET manifests were hashed from `BCUninstaller_6.3.0_net8.0-windows10.0.18362.0.zip` in the [official 6.3 release](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/releases/tag/v6.3). The ZIP SHA-256 is `4bfa602517b0cd4e81519ae12f4fdb087625aa93f2fed5c99f5c049117ce5c17`. Verification also requires a local directory without redirection and administrator-controlled installation permissions. Other versions and installation locations can be opened manually.

## Scope of reuse

The port excludes the BCU UI (Windows Forms/ObjectListView), `UninstallerAutomatizer` UI automation, external Steam/StoreApp/Oculus/WinUpdate helpers, NBug and third-party components of the original bundle. The `UninstallerType` taxonomy was reproduced in simplified form.

## Statement of changes

The derived files identify their origin, copyright, license and changes in their headers under Apache License 2.0, section 4(b). Adapted BCU code retains its Apache-2.0 attribution in the combined GPLv3 product.

---

## Original Bulk Crap Uninstaller NOTICE

Bulk Crap Uninstaller is a free open-source project hosted on GitHub. Marcin Szeniak is the project manager and lead developer.
The official project is hosted at https://github.com/Klocman/Bulk-Crap-Uninstaller

In case of issues, please update to the latest official release. Non-official releases are not supported.
If the issue presists, please post a bug report to https://github.com/Klocman/Bulk-Crap-Uninstaller/issues

If you wish to contribute, donate or otherwise help the project, please read the CONTRIBUTING file.
https://github.com/Klocman/Bulk-Crap-Uninstaller/blob/master/CONTRIBUTING.md
