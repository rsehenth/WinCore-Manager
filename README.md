English | [Português (Brasil)](docs/README.pt-BR.md)

<p align="center">
  <img src="src/WinCoreManager/Assets/Nebula/banner.png" alt="WinCore Manager visual banner" width="100%">
</p>

<p align="center">
  <img src="src/WinCoreManager/Assets/logo.png" alt="WinCore Manager logo" width="120">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">
  <strong>Open-source Windows maintenance tool for supervised system diagnostics, hardware monitoring, application updates, and advanced uninstallation on Windows 10 and Windows 11.</strong>
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><img src="https://img.shields.io/github/v/release/rsehenth/WinCore-Manager?label=release&color=0A72E0" alt="WinCore Manager latest release"></a>
  <a href="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml?query=branch%3Amain"><img src="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml/badge.svg?branch=main" alt="WinCore Manager CI status on main"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-blue" alt="GNU GPL-3.0 license"></a>
  <a href="global.json"><img src="https://img.shields.io/badge/.NET-10-512BD4" alt="Built on .NET 10"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0078D6" alt="Windows 10 and Windows 11 x64">
  <img src="https://img.shields.io/badge/app%20UI-EN%20%7C%20PT--BR%20%7C%20ES-2E8B57" alt="Application UI languages: English, Portuguese (Brazil), Spanish">
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><strong>Download</strong></a> ·
  <a href="https://wincoremanager.pages.dev/">Website</a> ·
  <a href="docs/README.md">Documentation</a> ·
  <a href="SECURITY.md">Security</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="ROADMAP.md">Public Roadmap</a> ·
  <a href="https://github.com/rsehenth/WinCore-Manager/issues/new/choose">Report an Issue</a> ·
  <a href="CONTRIBUTING.md">Contribute</a>
</p>

---

**Contents:** [Overview](#overview) · [Download & Install](#download-and-install) · [Features](#features) · [Screenshots](#screenshots) · [Security & Transparency](#security-and-transparency) · [Requirements](#system-requirements-and-compatibility) · [Documentation & Build](#documentation-and-build-from-source) · [Community](#community-and-support) · [Contributing](#contributing) · [License](#license)

## Overview

**WinCore Manager** is a free, open-source Windows utility written in C# with WPF on .NET 10. It brings Windows application updates (via WinGet), driver updates, supervised system repair (SFC, DISM, CHKDSK), advanced uninstallation with leftover cleanup, startup management, disk cleanup and space analysis, reversible Windows tweaks, hardware diagnostics, real-time process monitoring, and benchmarks into a single interface.

### Core principles

- **Reads first, changes only after confirmation:** Shows what was detected, what could not be read, and what will change before modifying the system.
- **Native Windows tooling:** Coordinates Windows' own components (`WinGet`, Windows Update, `SFC`, `DISM`, `CHKDSK`) instead of replacing them.
- **Recovery and reversibility:** Keeps changes reversible where Windows allows, uses quarantine and verified Registry backups before cleanup, and records a local operation history.
- **No account and no telemetry:** Runs offline/locally with zero user accounts or tracking, available as both an installer (`setup.exe`) and a self-contained portable ZIP.
- **Honest scope:** WinCore Manager is not an antivirus and does not replace Microsoft Defender or dedicated endpoint security software.

The only autonomous checks the application performs are checking for its own updates on startup (which you can [disable](#updating-wincore-manager)) and checking once every 24 hours whether the WinGet App Installer is below the supported minimum version.

### Development & verification transparency

Public releases are preceded by automated tests, regression runs, technical reviews, and CI checks in this repository (`.github/workflows/ci.yml`). The maintainer also reports exploratory testing by external users and additional personal test machines during development; those informal reports do not have published external logs, so verifiable public evidence is the automated CI suite, release gate checks, and repository audit records.

## Download and install

The latest official release (**WinCore Manager 1.1.0**) is available on the [GitHub Releases page](https://github.com/rsehenth/WinCore-Manager/releases/latest) in two x64 distributions built from the same commit:

- **Installer (`WinCoreManager-<version>-win-x64-setup.exe`):** Installs for all users with administrator consent, adds Start menu integration, and supports Windows repair/uninstall. Each Windows user keeps separate settings and data.
- **Portable ZIP (`WinCoreManager-<version>-win-x64-portable.zip`):** Self-contained folder edition with no installation required.

> **Important notes before installing:**
> - **Unsigned Windows binaries:** Published executables are **not Authenticode-signed**, so Microsoft Defender SmartScreen may warn about an unknown publisher. The distribution ECDSA P-256 signatures are separate from Authenticode. See [docs/SIGNING.md](docs/SIGNING.md).
> - **WinGet catalog status:** A future submission under `br.WinCoreManager` is planned in [ROADMAP.md](ROADMAP.md), but **WinCore Manager is not yet available in the official WinGet catalog**.
> - **Network Diagnostics:** External speed-test links open in the default browser only on explicit user action. The shared trigger for the existing speed-test engine remains disabled pending authorization and its status is recorded in Benchmark → Network. DNS recommendations are informational only, and no Windows network settings are changed automatically.
> - **Advanced Sensors:** Administrative installation and repair require an Authenticode-signed homologated build and Microsoft .NET Runtime x64 10.0.16 or a later 10.0 patch. Unsigned builds keep this path safely unavailable.
> - **Release notes:** See [WinCore Manager v1.1.0 Release Notes](docs/releases/v1.1.0.md) and [CHANGELOG.md](CHANGELOG.md).

### Verify download integrity (SHA-256)

1. Download your chosen package and `SHA256SUMS.txt` from the [latest release](https://github.com/rsehenth/WinCore-Manager/releases/latest).
2. Compare the SHA-256 hash in PowerShell:

```powershell
Get-FileHash .\WinCoreManager-*-win-x64-setup.exe -Algorithm SHA256
# Or for the portable archive:
Get-FileHash .\WinCoreManager-*-win-x64-portable.zip -Algorithm SHA256
```

### Portable setup

1. Extract the ZIP into a **new writable folder** (for example, `D:\Apps\WinCoreManager`). Do not extract into `%ProgramFiles%` or over an older copy.
2. Run `WinCoreManager\WinCoreManager.exe`. A new copy opens the [first-start language selector](#first-start-and-language).

### Installer setup

Run `WinCoreManager-*-win-x64-setup.exe` and follow the Windows setup steps. After installation, WinCore Manager starts in standard user mode unless you choose administrator mode.

<details>
<summary>First start, administrator mode, and migrating from an older copy</summary>

#### First start and language

On the first start of a fresh copy, a trilingual selector asks for **English**, **Español**, or **Português** (preselecting the Windows display language when supported) and saves the choice in `settings.json`. Closing the selector or pressing `Esc` exits without saving. You can switch languages anytime in **Settings**.

#### Administrator mode

WinCore Manager starts with standard permissions and requests UAC elevation only when an operation requires it. In **Settings**, **Always run as administrator** (off by default) asks for elevation on manual launches. When elevated, WinGet still runs under your standard desktop account when Windows makes that session available.

#### Moving from an older portable copy or `0.2.0-rc.5`

- **Built-in updater:** **Settings → WinCore Manager updates → Check for updates** (or automatic startup check).
- **Manual portable migration:** Close the old copy, extract the new ZIP into a new folder, and copy `settings.json` plus the entire `Data\` directory into the new `WinCoreManager\` folder without overwriting the new binaries or `WinCoreManager.package.sha256*` files.
- **From `0.2.0-rc.5`:** Copy `%LOCALAPPDATA%\WinCoreManager\settings.json` next to `WinCoreManager.exe` with `"PortableMode": true`, copy `history.db` (`-wal`/`-shm` if present), `Quarantine\`, `AppKits\`, and `AppIconCache\` into `Data\`, then uninstall the old entry (choose **No** if prompted to delete `%LOCALAPPDATA%\WinCoreManager`).

</details>

### Updating WinCore Manager

**Automatically update on startup** is enabled by default and checks official GitHub Releases on launch. Portable editions verify size, SHA-256, ECDSA P-256 signature, version, and channel before applying an update and keep automatic rollback + [Recovery guide](tasks/RECUPERACAO-RECOVERY.md) if a startup fails. Installed editions prompt before running the verified Setup installer. Portable users on 1.0.1 or earlier should extract the verified ZIP into a new folder and follow `MIGRACAO-PORTATIL.md` in the ZIP to preserve `Data` and `settings.json` and receive the updated recovery helper. You can turn off automatic checks in **Settings**.

## Features

| Module | Summary of capabilities |
| --- | --- |
| **Dashboard** | Live CPU, memory, GPU, and system-drive gauges, Windows edition/activation status, hardware summary, drive health, recent alerts, activity feed, and performance summary. |
| **Updates** | Supervised Windows application updates via WinGet with queue review, live download/install progress, failure isolation, interrupted-queue recovery, and update hiding. |
| **Driver Information** | Read-only inventory of local devices and drivers in My Computer. |
| **Network & Internet** | Local network scanner, DNS benchmarks with informational recommendations, and connection diagnostics with stability monitoring and traceroute. |
| **Maintenance** | Supervised `SFC`, `DISM`, `CHKDSK /scan`, Full Repair (`DISM` + `SFC`), DNS flush, Disk Health (ATA/NVMe condition and SMART attributes), and read-only Windows Events viewer. |
| **Advanced Uninstaller** | Separates main programs from technical components, optionally investigates leftover files and Registry keys with batch review, quarantines files, and creates verifiable Registry backups. |
| **Startup** | Manages Registry Run keys, Startup folder shortcuts, scheduled tasks, and Store startup tasks with staged apply/discard and local icon resolution. |
| **Cleanup & Space Analysis** | Category-based temporary/cache cleanup with preview, Recycle Bin handling, and **Advanced Space Analysis** with folder treemap and SHA-256 duplicate confirmation. |
| **Tweaks** | Single-page reversible Windows/Edge settings (power plan, timeouts, Explorer, Notifications, hibernation, menu opening delay, etc.) with current-state readout and history. |
| **Privacy & Security** | Categorized privacy policy controls, read-only Defender/SmartScreen/Firewall/UAC status, and a 15-service Windows Services inspector with impact explanations. |
| **My Computer & Sensors** | Full hardware and OS inventory (TXT export) plus CPU/memory/drive/NVIDIA telemetry (Intel CPU temp requires admin + [PawnIO](https://pawnio.eu/) 2.2+). |
| **Process Monitor & Widget** | Overview, app-grouped/tree process list, recommendations, verified app close/termination actions, tray mode, single-instance focus, and floating **WinCore Monitor** widget. |
| **Benchmark** | CPU, GPU, memory, disk, and network benchmarks (`WCS-1` score in [docs/BENCHMARK.md](docs/BENCHMARK.md)) plus thermal-protected CPU/GPU stress tests. |
| **App Center** | 77 curated recommended apps across categories via `winget`, `msstore`, or publisher links, installed-status checks, saved kits, and `.NET Framework 3.5` toggle. |
| **Settings & Localization** | Searchable local SQLite operation history, **English (US)**, **Português (Brasil)**, and **Español** UI, Light/Dark/High Contrast themes, and optional sound effects. |

<details>
<summary>Detailed module notes</summary>

- **Updates & App Installer check:** Individual update failures do not stop valid remaining items when no conflict exists. At most once every 24 hours on startup, WinCore checks WinGet App Installer and updates it via the Microsoft Store only when older than the minimum supported version (`1.12.470`), running as the current non-elevated user.
- **Uninstaller KTM fallback:** When Windows Kernel Transaction Manager (KTM) is unavailable, WinCore leaves Registry keys intact and creates verifiable backups for eligible entries.
- **Process Monitor scope:** Per-process network usage is **not** available (only physical adapter totals). Memory Compression is excluded from process lists and recommendations while global RAM figures remain accurate.
- **Network & Internet scope:** Local device identification depends on the data and permissions available to Windows (ARP, mDNS/DNS, registry and OUI lookup); some devices may appear without a name, manufacturer or MAC address. Scanner, DNS benchmark and diagnostics run only on explicit user action and do not change Windows network settings automatically. DNS recommendations are informational. Network Diagnostics does not display an integrated speed-test panel; the shared trigger remains disabled pending authorization and its status is recorded in Benchmark → Network.
- **Advanced Sensors:** Administrative install/repair requires an Authenticode-signed homologated build and the shared .NET Runtime x64 10.0.16+; unsigned builds keep this path unavailable. Read-only sensor views remain subject to the available runtime and hardware.
- **Benchmark scope:** There is **no** memory or disk stress test; the internet speed test runs only on explicit request and transfers up to 200 MB in each direction.

</details>

## Screenshots

The screenshots below show **WinCore Manager 1.0.0** (and the updated Advanced Space Analysis capture) in **English (United States)** using **synthetic demonstration data**. Hardware, apps, processes, and disk figures are invented; native Windows title bars are omitted. Select any thumbnail to view full size.

![WinCore Manager Dashboard with CPU, memory, GPU and disk gauges, Windows status, drive health and recent activity](docs/assets/screenshots/en/dashboard.webp)

<details>
<summary><b>Themes, first start, and startup screen</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/dashboard-light.webp"><img src="docs/assets/screenshots/en/dashboard-light.webp" alt="WinCore Manager Dashboard in light theme"></a><br><sub>Dashboard (light theme)</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/app-center-light.webp"><img src="docs/assets/screenshots/en/app-center-light.webp" alt="WinCore Manager App Center in light theme"></a><br><sub>App Center (light theme)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/first-run-language.webp"><img src="docs/assets/screenshots/en/first-run-language.webp" alt="WinCore Manager language choice on first start" width="300"></a><br><sub>Language choice on first start</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/splash.webp"><img src="docs/assets/screenshots/en/splash.webp" alt="WinCore Manager startup screen"></a><br><sub>Startup screen</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Sidebar, preferences, and sounds</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/sidebar-collapsed.webp"><img src="docs/assets/screenshots/en/sidebar-collapsed.webp" alt="WinCore Manager collapsed sidebar"></a><br><sub>Collapsed sidebar</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/settings-preferences.webp"><img src="docs/assets/screenshots/en/settings-preferences.webp" alt="WinCore Manager Settings administrator preference"></a><br><sub>Settings (administrator preference)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/settings-sounds.webp"><img src="docs/assets/screenshots/en/settings-sounds.webp" alt="WinCore Manager Settings sounds and language"></a><br><sub>Settings (sounds and language)</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/settings.webp"><img src="docs/assets/screenshots/en/settings.webp" alt="WinCore Manager Settings"></a><br><sub>Settings</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Updates and drivers</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/updates.webp"><img src="docs/assets/screenshots/en/updates.webp" alt="WinCore Manager Updates"></a><br><sub>Updates</sub></td>
  </tr>
  <tr>
    <td colspan="2" align="center" valign="top"><a href="docs/assets/screenshots/en/updates-progress.webp"><img src="docs/assets/screenshots/en/updates-progress.webp" alt="WinCore Manager update download progress"></a><br><sub>Update download progress</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Maintenance, uninstalling, and startup</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/maintenance.webp"><img src="docs/assets/screenshots/en/maintenance.webp" alt="WinCore Manager Maintenance"></a><br><sub>Maintenance</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/disk-health.webp"><img src="docs/assets/screenshots/en/disk-health.webp" alt="WinCore Manager Drive health"></a><br><sub>Drive health</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/uninstaller.webp"><img src="docs/assets/screenshots/en/uninstaller.webp" alt="WinCore Manager Advanced Uninstaller"></a><br><sub>Advanced Uninstaller</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/startup.webp"><img src="docs/assets/screenshots/en/startup.webp" alt="WinCore Manager Startup"></a><br><sub>Startup</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Cleanup and Advanced Space Analysis</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/cleanup.webp"><img src="docs/assets/screenshots/en/cleanup.webp" alt="WinCore Manager Cleanup"></a><br><sub>Cleanup</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/space-analysis.webp"><img src="docs/assets/screenshots/en/space-analysis.webp" alt="WinCore Manager Advanced Space Analysis (synthetic data)"></a><br><sub>Advanced Space Analysis (synthetic data)</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Tweaks, privacy, and services</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/tweaks.webp"><img src="docs/assets/screenshots/en/tweaks.webp" alt="WinCore Manager Tweaks"></a><br><sub>Tweaks</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/tweaks-settings.webp"><img src="docs/assets/screenshots/en/tweaks-settings.webp" alt="WinCore Manager Tweaks other Windows settings"></a><br><sub>Tweaks (other Windows settings)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/menu-delay.webp"><img src="docs/assets/screenshots/en/menu-delay.webp" alt="WinCore Manager Speed up menu opening"></a><br><sub>Speed up menu opening</sub></td>
    <td width="50%"></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/privacy.webp"><img src="docs/assets/screenshots/en/privacy.webp" alt="WinCore Manager Privacy &amp; Security"></a><br><sub>Privacy &amp; Security</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/services.webp"><img src="docs/assets/screenshots/en/services.webp" alt="WinCore Manager Windows service explanation"></a><br><sub>Service explanation</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Hardware and monitoring</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/my-computer.webp"><img src="docs/assets/screenshots/en/my-computer.webp" alt="WinCore Manager My Computer"></a><br><sub>My Computer</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/sensors.webp"><img src="docs/assets/screenshots/en/sensors.webp" alt="WinCore Manager Sensors"></a><br><sub>Sensors</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-overview.webp"><img src="docs/assets/screenshots/en/process-overview.webp" alt="WinCore Manager Process Monitor overview"></a><br><sub>Process Monitor (overview)</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-list.webp"><img src="docs/assets/screenshots/en/process-list.webp" alt="WinCore Manager Process Monitor processes"></a><br><sub>Process Monitor (processes)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-recommendations.webp"><img src="docs/assets/screenshots/en/process-recommendations.webp" alt="WinCore Manager Process Monitor recommendations"></a><br><sub>Process Monitor (recommendations)</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/widget.webp"><img src="docs/assets/screenshots/en/widget.webp" alt="WinCore Monitor floating widget" width="300"></a><br><sub>WinCore Monitor widget</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Benchmark, App Center, and About</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/benchmark.webp"><img src="docs/assets/screenshots/en/benchmark.webp" alt="WinCore Manager Benchmark"></a><br><sub>Benchmark</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/app-center.webp"><img src="docs/assets/screenshots/en/app-center.webp" alt="WinCore Manager App Center"></a><br><sub>App Center</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/about.webp"><img src="docs/assets/screenshots/en/about.webp" alt="WinCore Manager About"></a><br><sub>About</sub></td>
    <td width="50%"></td>
  </tr>
</table>
</details>

## Security and transparency

- **Data recovery first:** System changes require confirmation. Removed files go to quarantine before permanent deletion, Registry backups are verified before removal, and recovery never overwrites existing data.
- **ECDSA P-256 update verification (not Authenticode):** Update packages and distribution manifests carry SHA-256 hashes and ECDSA P-256 signatures verified by the built-in updater. **ECDSA P-256 is not Windows Authenticode** — published binaries do not yet carry an Authenticode signature.
- **Optional SensorHost disabled in unsigned builds:** The optional `SensorHost` service cannot be installed in unsigned releases because its setup enforces production Authenticode verification.
- **Zero telemetry:** Network requests occur only for update checks/downloads, WinGet/Microsoft Store, Windows Update driver queries, app icons, user-initiated internet speed tests, and user-opened external links.
- **Private vulnerability disclosure:** Report security issues privately per [SECURITY.md](SECURITY.md) — never open public issues for vulnerabilities.

<details>
<summary>Local data locations and known limitations</summary>

| Data | Location |
| --- | --- |
| Preferences (`settings.json`) | Beside `WinCoreManager.exe` in portable mode (ZIP default), otherwise `%LOCALAPPDATA%\WinCoreManager` |
| History, quarantine, kits, icon cache | `Data\` beside the executable, or `%LOCALAPPDATA%\WinCoreManager` |
| Leftover folders staged for Recycle Bin | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevated) or `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Update staging and recovery | `.wincore-update\` and `Recovery\` in the application folder |
| Interrupted queues and backups | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups`, and `%ProgramFiles%` (machine-wide changes) |

#### Known limitations

- **No Authenticode signature:** Windows SmartScreen may show an unknown publisher warning ([docs/SIGNING.md](docs/SIGNING.md)).
- **Hardware and OS variance:** Available tweaks, sensors, and actions depend on Windows version/edition, policies, hardware, and drivers. Minimum WinGet compatibility (`1.12.470`) was verified in source code.
- **Elevation boundaries:** Restoring an existing window across elevation levels is restricted by Windows integrity rules.
- **Monitoring and benchmarks:** No per-process network usage; per-process GPU depends on Windows performance counters; Intel CPU temperatures require admin + PawnIO 2.2+; motherboard temperatures are not shown; no RAM/disk stress tests.
- **Recycle Bin staging:** Leftover folders enter the Recycle Bin from a protected staging folder, so Explorer **Restore** returns them to staging rather than their original path.
- **Legacy `0.2.0-rc.5`:** Upgrading from `0.2.0-rc.5` is manual.

</details>

## System requirements and compatibility

- **OS:** Windows 10 or Windows 11, 64-bit (`x64`).
- **Runtime:** Included (self-contained .NET 10 Windows desktop build).
- **Package management:** [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (App Installer) `1.12.470` or later for Updates and App Center installs.
- **Graphics benchmark:** Microsoft Edge WebView2 Runtime.
- **Permissions:** Standard user for read-only inspection and per-user actions; Administrator (UAC) for maintenance repairs, policies, services, driver backups/installs, and machine-wide changes.

## Documentation and build from source

Browse the full documentation directory in [docs/README.md](docs/README.md) (including [CHANGELOG.md](CHANGELOG.md), [tasks/RECUPERACAO-RECOVERY.md](tasks/RECUPERACAO-RECOVERY.md), [docs/SIGNING.md](docs/SIGNING.md), [docs/UPDATER-P256.md](docs/UPDATER-P256.md), [docs/LICENSING.md](docs/LICENSING.md), and [docs/BENCHMARK.md](docs/BENCHMARK.md)).

### Build and test locally

Requirements: Windows, the .NET SDK pinned in [global.json](global.json), and Visual C++ build tools (for the native AOT update helper in release packaging).

```powershell
dotnet restore WinCoreManager.sln
dotnet build WinCoreManager.sln -c Release --no-restore
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

- Run test collections serially (`xUnit.ParallelizeTestCollections=false`) because WPF and localization tests share process state.
- Cross-volume quarantine tests require `WINCORE_QUARANTINE_SECOND_VOLUME` pointing to a second local NTFS volume.
- Release packaging (`setup.exe`, portable ZIP, source ZIP, manifest, `SHA256SUMS.txt`) uses Inno Setup 7.1.1 x64 (`WINCORE_INNO_COMPILER`) and `.\tools\New-PortableRelease.ps1`. See [docs/UPDATER-P256.md](docs/UPDATER-P256.md) for external P-256 signing.

| Path | Purpose |
| --- | --- |
| `src/` | WPF desktop application, SensorHost contracts/service, and update/recovery helper |
| `tests/`, `tools/` | Automated test suites, packaging scripts, release verifiers, and `VisualHarness` |
| `distribution/Licencas/` | Full third-party license and notice files bundled in distributions |
| `docs/` | Documentation index, Portuguese README, release notes, design specs, and screenshots |

## Community and support

- **Get help:** Read [SUPPORT.md](SUPPORT.md) and search existing [Issues](https://github.com/rsehenth/WinCore-Manager/issues).
- **Report a bug:** Use the [Bug report form](https://github.com/rsehenth/WinCore-Manager/issues/new?template=bug_report.yml) (remove personal data, tokens, and sensitive paths).
- **Suggest an improvement:** Use the [Feature request form](https://github.com/rsehenth/WinCore-Manager/issues/new?template=feature_request.yml).
- **Follow plans:** See [ROADMAP.md](ROADMAP.md) for current release scope, upcoming maintenance improvements, and future goals.
- **Code of Conduct:** Review [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## Contributing

Contributions in English or Portuguese are welcome! Please read [CONTRIBUTING.md](CONTRIBUTING.md) and use [the Pull Request template](.github/PULL_REQUEST_TEMPLATE.md). All tests must rely on fixtures and fakes only, and UI changes must keep `Strings.resx`, `Strings.en-US.resx`, and `Strings.es.resx` synchronized.

## License

The combined WinCore Manager application is distributed under the [GNU General Public License v3.0](LICENSE). Every release includes the matching source archive alongside the installer and portable ZIP. Third-party components retain their respective licenses and notices in [`distribution/Licencas/`](distribution/Licencas/), [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), [docs/LICENSING.md](docs/LICENSING.md), and the [original MIT notice](distribution/Licencas/LICENSE-WinCore-Original-MIT.txt).

### Third-party trademarks and software

WinCore Manager is a free, independent, non-commercial project. Third-party names, trademarks, logos, and software belong to their respective owners and are shown solely for identification and reference without claiming ownership, sponsorship, or official affiliation.

**Author:** [Lucas Sehnem](https://github.com/rsehenth)
