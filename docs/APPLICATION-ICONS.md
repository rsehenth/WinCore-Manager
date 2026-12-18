# Icon resolution for installed applications

WinCore Manager resolves the real icons of applications on the **Startup** and **Uninstaller** tabs with a generic resolver
driven by data from Windows itself — no list of specific applications is embedded. The chain, in order:

1. `DisplayIcon` from the Registry (uninstall keys).
2. `ProductIcon` of the MSI product (Windows Installer).
3. The program's own executable in the installation folder (top level, then one level of subfolders — Squirrel/Electron
   layout, where `Update.exe` is at the root and the application is in `app-<version>\`).
4. The executable of the uninstall command (last: it is the uninstaller's icon, not the app's).
5. AppX/MSIX package manifest (`Square44x44Logo` → `Square150x150Logo` → package logo), selecting the application by its
   `Application Id` when the manifest has several, and choosing the best physical variant among `scale-*`, `targetsize-*` and
   `altform-*`.
6. Correlation of the startup entry: executable named in the arguments (`--processStart Discord.exe`), the launcher's own
   name and the entry's title, searched near the launcher, and finally a unique match with the installed programs inventory.
7. Initials (monogram) when nothing above resolves — never a made-up generic icon for startup entries, and never the icon of
   PowerShell/CMD/installers/updaters.

The whole chain is read-only: no program is executed, no Registry command is interpreted, no third-party DLL is loaded as
code, and no ACL is changed (the `WindowsApps` folder is read with normal user permissions).

## Audit on the current machine

```powershell
tools\VisualHarness\bin\Debug\net10.0-windows\VisualHarness.exe --icon-audit 1 --out <folder>
```

Runs against the real rows of the ViewModels — the same inventory and the same chain that the interface presents: Uninstaller
(complete technical inventory, with technical-component marking), Startup (Run 32/64, folders, scheduled tasks and Store tasks —
the same entries counted by the tab) and all AppX packages registered for the user (all package classes, a fixed comparison
base independent of the optional apps catalog). It generates, read-only:

| File | Content |
| --- | --- |
| `audit-summary.tsv` | totals per list, including the visible (non-technical) subset of the Uninstaller |
| `audit-programs.tsv` | programs with the source used, monogram reason and technical-component flag |
| `audit-startup.tsv` | startup entries with source (`AlvoDireto`/`Pacote`/`Correlacao`, the literal values written to the file) |
| `audit-packages.tsv` | AppX packages with a detailed reason per stage |

## Legitimate fallbacks (why some monograms remain)

The audit classifies each monogram; the categories observed are all cases where Windows itself does not present a real icon:

1. **Hidden technical components** (`SystemComponent`/dependencies, marked `tecnico=sim` in the TSV — the literal value
   written to the file): the interface only shows them in the advanced filter, for diagnostics.
2. **MSI without `ProductIcon` in the Windows Installer database** (VC++, .NET, SDKs, Node.js, VirtualBox, GitHub CLI...): verified
   with `MsiGetProductProperty` — the property is empty in the database; the Windows Control Panel also shows a generic icon for
   these entries.
3. **Staged AppX bundles** (`_neutral_~_`, without an application manifest): they are not installed applications; the interface
   does not list them as apps.
4. **Inbox/system apps and some hosts whose manifest declares logos that do not physically exist in the package** (for example
   `Microsoft.Windows.BioEnrollment`, `MicrosoftOfficeHub` — host of the Copilot Store task): verified by direct access to the
   declared files; Windows renders these icons from internal system resources.
5. **Store game packages with an installation folder marked as a reparse point**: refused by the deliberate protection against
   reparse points (Security section below).
6. **Executables with no icon resource at all** (driver services, console tools — `SHDefExtractIcon` also extracts nothing from
   them).

## Security

Read-only: no program is executed, no Registry command is interpreted, no third-party DLL is loaded as code, and no ACL is
changed. Protections kept:

- Local paths on a fixed drive (`TryLocalPath` rejects UNC/remote paths and path characters).
- Reparse points: rejected during folder/file validation (walking up the parents) **and** when opening
  (`OpenVerifiedFileForRead` opens with `FILE_FLAG_OPEN_REPARSE_POINT` and checks the final type).
- Path containment: the manifest logo resolves only inside the package folder.
- Untrusted content: PNG validated by header, dimensions and size before decoding.
- Anti-TOCTOU pin: for icon reads, the pin is best-effort **only** when it fails due to access denial (the `WindowsApps` root,
  TrustedInstaller ACL — a case where no user process can swap the folder). Any other pin failure — detected reparse point,
  invalid path — still rejects the read, preserving the original protection. The Startup move/backup routines keep using the
  strict pin.

## Automated verification on any machine

```powershell
$env:WINCORE_PROBE_FUNCTIONAL_READS = "1"
dotnet test tests\WinCoreManager.Tests --filter "FullyQualifiedName~RealIconCoverageTests"
```

Runs the same measurement against the local inventory and fails when the generic chain stops resolving cases that Windows
resolves: ≥85% of non-MSI programs with an icon, ≥80% of the catalog's optional Appx packages with a manifest logo, ≥70% of Run
entries whose command points to a real executable (driver services and console tools may have no icon at all — the same limit
as the shell). The TSVs are stored in `%TEMP%\wincore-icon-coverage-*.tsv` for diagnostics.

Unit tests (`IconResolutionTests`) cover the resolver with synthetic fixtures — a manifest with several applications, resource
variants, Squirrel layouts, unquoted commands — without depending on the applications installed on the test machine.

## Related documentation

The App Center icon sources and the Central's icon chain are in [APP-CENTER-EXPANSION.md](APP-CENTER-EXPANSION.md). Logo provenance,
transformations and licensing restrictions are in [APP-CENTER-LOCAL-ICONS.md](APP-CENTER-LOCAL-ICONS.md). This document covers
only the icons of installed applications on the Startup and Uninstaller tabs.
