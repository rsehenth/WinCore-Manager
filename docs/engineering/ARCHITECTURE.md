# Architecture and technical contracts

This document consolidates the durable view of the architecture and the paths that act as operational contracts. The canonical
reference for each subject remains in the specialized documents listed at the end.

## Application and distribution

- WPF application on .NET 10, pinned by `global.json`, for Windows 10 and 11 x64, with PT-BR, EN-US and ES-ES interfaces.
- The portable edition is self-contained and does not require a .NET installation. `SensorHost` is a framework-dependent bundle;
  `SensorSetup` is a Native AOT binary; `WinCoreManager.Update` and the portable recoverer are self-contained bundles in the ZIP.
- WebView2 Runtime, the PawnIO driver, Windows NVML and WinGet are provided by Windows or obtained on demand; they are not part of the
  package as redistributed binaries.
- The dual distribution uses the same main payload: the `setup.exe` installer (pinned Inno Setup 7.1.1 x64, offline installation,
  default `%ProgramFiles%\WinCore Manager`, UAC elevation, destination validation, refusal of redirections, devices and third-party
  folders, downgrade blocking) and the portable ZIP extracted to a folder writable by the user.
- The installer registers the product in Installed Apps and uses deployment markers (`WinCoreManager.installed` and
  `WinCoreManager.installing`) for repair, update, uninstall and recovery of an interrupted removal. Data linked to the profile of the
  installed edition is kept in `%LOCALAPPDATA%\WinCoreManager\Installed`; the portable edition keeps `settings.json` and `Data\` next to
  the executable.
- The installed update elevates directly the authenticated EXE, pinned by ECDSA P-256, digest and manifest, with
  `/WINCOREUPDATE /NORESTART /LANG=...`, and the final page of Setup offers to reopen the app, selected by default. It also offers, unselected, to always start as administrator: `--setup-administrator` saves the same per-account preference as Settings before the app opens. Setup stays elevated, so `--setup-finish`
  starts the app with the standard desktop token and ends; when that token is not available it asks the user to open the app from Start. A UAC refusal keeps the app and the
  data. The portable edition verifies size, SHA-256, the ECDSA P-256 signature, the manifest, version and channel before applying an
  update, with backup, rollback and the recoverer in `Recovery\`.
- Portable copies from 1.0.1 or earlier must migrate by extraction into a new folder and follow `MIGRACAO-PORTATIL.md` included in the
  ZIP, to preserve `Data` and `settings.json` and to replace the old recoverer.
- Each official release keeps the eight-artifact contract: EXE installer, portable ZIP, matching source ZIP, distribution manifest,
  `SHA256SUMS.txt` and three ECDSA P-256 signatures. The SBOM is not a ninth asset without the owner's decision.

## Data, security and recovery

- Settings, SQLite history, backups and quarantine are kept in the data folder of the edition. The History records operations,
  receipts, states and recovery results.
- Privacy and services policies use a backup before writing, re-reading, conditional restoration and history, as described in
  [Privacy and services](../security/PRIVACY-SERVICES.md).
- The Advanced Uninstaller uses quarantine and recoverable receipts; machine-level operations require an elevated instance, a
  protected attestation and machine storage. KTM, ProgramData ACLs, registry limits, cross-volume recovery and native open items are
  described in [Residues, quarantine and recovery](RESIDUE-RECOVERY.md).
- The P-256 updater, the custody of the key and the publication model are described in [Updater P-256](../UPDATER-P256.md),
  [Verify a Release](../../CODE_SIGNING.md), [Code signing and SmartScreen](../SIGNING.md) and [Release Menu](../RELEASE-MENU.md).

## Subsystems and contracts

- **Benchmark:** WCS-1 is the active methodology; WCS-2 remains experimental, with 19 `Preliminary` slots and a single-machine
  candidate. The history is filtered by methodology and hardware. See [BENCHMARK.md](../BENCHMARK.md),
  [BENCHMARK-CALIBRATION.md](../BENCHMARK-CALIBRATION.md) and the [hardware index](../BENCHMARK-ESTIMATION.md).
- **Hardware diagnosis:** a local, read-only rule engine without a screen yet. It starts only on request, reuses the open sensor session
  and keeps recommendations tied to evidence. See [HARDWARE-DIAGNOSIS.md](../HARDWARE-DIAGNOSIS.md).
- **FixMyPC:** the assistant engine over the existing services, without a screen yet. It analyzes on request and runs only the steps of a
  confirmed plan, from a closed list of actions. See [FIXMYPC-ENGINE.md](../FIXMYPC-ENGINE.md).
- **Network and Internet:** Scanner, DNS Benchmark, Network Diagnostics and Driver Information share mutual exclusion through
  `NetworkOperationGate`, with no automatic operation, own telemetry, packet capture, or changes to DNS/DHCP/adapters/routes/firewall.
  See [Network and Internet](NETWORK-DIAGNOSTICS.md).
- **App Center and WinGet:** a curated catalog with WinGet/Store/official-page sources, local kits, queue and history; publication to the
  WinGet catalog keeps its own manifest and does not change the app's P-256 updater. See [WinGet and publication](../security/WINGET-PUBLICATION.md).
- **Interface contracts:** [Functional UI Contracts](../integration/FUNCTIONAL-UI-CONTRACTS.md)
  and [Nebula Design System](../design/NEBULA-DESIGN-SYSTEM.md).
- **Licensing and provenance:** the GPL-3.0 license of the combined application, notices in `distribution/licenses/`,
  [LICENSING.md](../LICENSING.md), [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md),
  [APP-CENTER-LOCAL-ICONS.md](../APP-CENTER-LOCAL-ICONS.md) and [NOTICE-IEEE-OUI.md](../../distribution/licenses/NOTICE-IEEE-OUI.md).

## Paths that are operational contracts

The paths below are consumed by scripts, packaging, the application, tests, historical notes or the website, and must remain stable
until a validated migration exists:

- `docs/releases/v<version>.md` — official notes read by the Release Menu, `Get-ReleaseNotes.ps1`, `Test-ReleaseNotes.ps1` and
  `Test-ReleaseMenu.ps1`.
- `docs/README.pt-BR.md`, `docs/LICENSING.md`, `docs/UPDATER-P256.md`, `docs/PORTABLE-MIGRATION.md`, `tasks/RECUPERACAO-RECOVERY.md` and
  `docs/assets/` — included in the portable package by `New-PortableRelease.ps1`; `docs/LICENSING.md` is also copied by the `.csproj`
  and used by `New-PortableCandidate.ps1`.
- `docs/BENCHMARK.md`, `docs/BENCHMARK-CALIBRATION.md` and `docs/BENCHMARK-ESTIMATION.md` — referenced by the application, tests,
  scripts, notices and code comments.
- `docs/design/`, `docs/integration/` and `docs/RELEASE-MENU.md` — referenced by XAML, the harness, contract tests and release scripts.
- `docs/SIGNING.md`, `docs/LICENSING.md`, `docs/UPDATER-P256.md`, `docs/README.pt-BR.md` and `docs/assets/screenshots/en/` — consumed by the
  official website and by historical release notes.
