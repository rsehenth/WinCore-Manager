English | [Português (Brasil)](docs/README.pt-BR.md)

<h1 align="center">
  <img src="docs/assets/readme-banner.webp" alt="WinCore Manager" width="100%">
</h1>

<p align="center">
  <strong>Open-source maintenance, diagnostics and game performance for Windows 10 and Windows 11.</strong><br>
  Hardware monitoring, process inspection, supervised repair, app updates, advanced uninstallation and a complete module for games, in one place.
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><img src="https://img.shields.io/github/v/release/rsehenth/WinCore-Manager?label=release&color=0A72E0" alt="WinCore Manager latest release"></a>
  <a href="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml?query=branch%3Amain"><img src="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml/badge.svg?branch=main" alt="WinCore Manager CI status on main"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-blue" alt="GNU GPL-3.0 license"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0078D6" alt="Windows 10 and Windows 11 x64">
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

<p align="center">
  <a href="docs/assets/screenshots/en/dashboard.webp"><img src="docs/assets/screenshots/en/dashboard.webp" alt="WinCore Manager Dashboard in the Dark theme: quick actions, four gauges for CPU, RAM, GPU and system drive, Windows activation, drive health and recent activity" width="100%"></a>
</p>

**Contents:** [Overview](#overview) · [Gaming Boost](#gaming-boost) · [Screenshots](#screenshots) · [Features](#features) · [Download & Install](#download-and-install) · [Security & Transparency](#security-and-transparency) · [Requirements](#system-requirements-and-compatibility) · [Documentation & Build](#documentation-and-build-from-source) · [Community](#community-and-support) · [Contributing](#contributing) · [License](#license)

## Overview

**WinCore Manager** is a free utility written in C# with WPF on .NET 10. It coordinates the tools Windows already has (`WinGet`, Windows Update, `SFC`, `DISM`, `CHKDSK`) and adds hardware monitoring, process inspection, uninstallation with leftover review, cleanup, reversible settings, benchmarks and a module for games.

- **Reads first, changes only after confirmation.** It shows what was detected, what could not be read and what will change.
- **Recovery where Windows allows it.** Quarantine, verified Registry backups and a local operation history.
- **No account and no telemetry.** Installer or self-contained portable ZIP.
- **Honest scope.** WinCore Manager is not an antivirus and does not replace Microsoft Defender or endpoint security software. It does not promise frame rate gains.

The only checks it runs on its own are looking for its own updates at startup (which you can [turn off](#updating-wincore-manager)) and verifying, at most once every 24 hours, whether the WinGet App Installer is below the supported minimum version. Opening Updates or App Center also prepares WinGet, at most once a day while it works, as described in [Configure and protect](#configure-and-protect).

## Gaming Boost

Gaming Boost keeps the games on your PC in one place. It has a library, a profile for each game and sessions: a session applies the profile while you play and restores your settings when the game closes. It can also measure the frames a game presents, compare two captures and point out what may have limited them.

| Area | What it does |
| --- | --- |
| **Game library** | Lists games from the local records of Steam, GOG and Epic Games, and games you add by hand. Removing an entry never uninstalls the game or deletes its files. |
| **Profiles** | Each game has its own profiles, with a power plan, a process priority and programs to close. Export a profile to a JSON file and import it on another PC; the content is shown before anything is saved. |
| **Sessions** | Applies the profile when the game starts and undoes each change when the session ends. After a crash or restart, the next start offers to restore the settings. Ending a session never closes the game. |
| **Performance** | Live FPS and frame time, with 1% and 0.1% lows, percentiles, stutters and frame gaps, from the frame events Windows publishes. |
| **Comparisons** | Compares captures marked *before* and *after* a change, with a confidence interval. It states whether a difference is confirmed, only observed or inconclusive, and lists the recorded conditions that differ. |
| **Bottleneck diagnosis** | Combines graphics card, processor, memory, temperature, disk and frame-rate signals. It reports *consistent evidence* or *indications*, never a percentage of certainty. |
| **Overlay** | Shows FPS and sensors over the game, with ten templates, your own saved templates, six anchor positions and a global shortcut (`Ctrl+Shift+O` by default). |

<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/overview.webp"><img src="docs/assets/screenshots/en/gaming-boost/overview.webp" alt="Gaming Boost overview with a running session, the profile in use and the restore notes"></a><br><b>Overview</b><br><sub>The session in progress, the profile applied and what it changed</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/library.webp"><img src="docs/assets/screenshots/en/gaming-boost/library.webp" alt="Game library listing games from Steam with search and a side panel to play with a profile"></a><br><b>Game library</b><br><sub>Games found in local records, with the profile for each one</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/profiles.webp"><img src="docs/assets/screenshots/en/gaming-boost/profiles.webp" alt="Profiles page with the Default, Performance and a custom profile for one game, and what changes in a session"></a><br><b>Profiles</b><br><sub>Default, Performance and your own profile for each game</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/overlay.webp"><img src="docs/assets/screenshots/en/gaming-boost/overlay.webp" alt="Overlay editor with a live preview over a neutral background, appearance controls and presets"></a><br><b>Overlay editor</b><br><sub>Live preview with illustrative data, colours, layout and position</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/performance.webp"><img src="docs/assets/screenshots/en/gaming-boost/performance.webp" alt="Performance tab with live monitoring, the capture controls and the FPS and frame time cards"></a><br><b>Performance</b><br><sub>Live FPS, frame time and sensors, and capture controls</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/comparison.webp"><img src="docs/assets/screenshots/en/gaming-boost/comparison.webp" alt="Comparison of two captures showing confirmed gains and the changed conditions"></a><br><b>Comparisons</b><br><sub>Before and after captures, with confidence intervals</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/diagnosis.webp"><img src="docs/assets/screenshots/en/gaming-boost/diagnosis.webp" alt="Bottleneck diagnosis with the evidence for a limit by the graphics card and the reason it was reached"></a><br><b>Bottleneck diagnosis</b><br><sub>Possible limit, the evidence and what you can test</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/history.webp"><img src="docs/assets/screenshots/en/gaming-boost/history.webp" alt="Gaming Boost history listing sessions, captures and restored settings"></a><br><b>History</b><br><sub>Sessions, captures and restored settings</sub></td>
  </tr>
</table>

<details>
<summary><b>Overlay templates and profile import</b></summary>
<br>
<p align="center">
  Ten templates ship with WinCore Manager. Each one is drawn by the overlay renderer with illustrative data.
</p>
<table>
  <tr>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/performance.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/performance.webp" alt="WinCore Performance overlay template" width="200"></a><br><sub>WinCore Performance</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/minimal.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/minimal.webp" alt="Minimal overlay template" width="200"></a><br><sub>Minimal</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/neon.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/neon.webp" alt="Neon overlay template" width="200"></a><br><sub>Neon</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/competitive.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/competitive.webp" alt="Competitive overlay template" width="200"></a><br><sub>Competitive</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/hardware.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/hardware.webp" alt="Hardware overlay template" width="200"></a><br><sub>Hardware</sub></td>
  </tr>
  <tr>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/strip.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/strip.webp" alt="Performance Strip overlay template" width="200"></a><br><sub>Performance Strip</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/glass.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/glass.webp" alt="Glass HUD overlay template" width="200"></a><br><sub>Glass HUD</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/precision.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/precision.webp" alt="Precision overlay template" width="200"></a><br><sub>Precision</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/modular.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/modular.webp" alt="Modular Grid overlay template" width="200"></a><br><sub>Modular Grid</sub></td>
    <td width="20%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/presets/compact.webp"><img src="docs/assets/screenshots/en/gaming-boost/presets/compact.webp" alt="Compact Corner overlay template" width="200"></a><br><sub>Compact Corner</sub></td>
  </tr>
</table>
<br>
<table>
  <tr>
    <td width="100%" valign="top" align="center"><a href="docs/assets/screenshots/en/gaming-boost/import.webp"><img src="docs/assets/screenshots/en/gaming-boost/import.webp" alt="Profile import showing the content of a shared profile file before it is saved to a game"></a><br><sub>Importing a profile: the file content is shown before it is saved</sub></td>
  </tr>
</table>
</details>

<sub>**Demonstration data.** The games in these screenshots are fictional and the frame rates, comparisons and diagnoses are illustrative examples, not measured results. Overlay previews are labelled as illustrative data.</sub>

### Before you rely on the numbers

- **Availability depends on the hardware and on Windows.** Frame metrics exist only when Windows publishes the frame events of a game. A game that presents frames in a way Windows does not report shows *Unavailable* with the reason; no value is ever estimated from the load of the card or the processor.
- **Not every display mode is covered.** The overlay does not appear over games in **exclusive full screen**; use borderless windowed mode in the game. Protected games and anti-cheat software were not tested, and no compatibility with them is claimed.
- **Frame generation.** Some frame generation technologies report generated frames as presented, so results with and without them are not directly comparable.
- **No frame rate gain is promised.** A profile may change the power plan and the priority of the game process. The effect depends on the game and the PC, and may be none.
- **Windows may ask for approval.** Windows lets only administrators and members of *Performance Log Users* read frame events, so a capture or live monitoring may ask for approval when it starts.

Frame measurement uses [PresentMon](https://github.com/GameTechDev/PresentMon) 2.6.1 by Intel (MIT license), shipped unmodified under its own name, as described in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The full module description is in [docs/GAMING-BOOST.md](docs/GAMING-BOOST.md).

## Screenshots

<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/sensors.webp"><img src="docs/assets/screenshots/en/sensors.webp" alt="Sensors page with 3D processor, memory, graphics card and drive models and segmented meters"></a><br><b>Sensors</b><br><sub>Instrument tiles for processor, memory, GPU and drives</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-overview.webp"><img src="docs/assets/screenshots/en/process-overview.webp" alt="Process Monitor overview with CPU, RAM, GPU, disk and network cards and process highlights"></a><br><b>Process Monitor</b><br><sub>Live charts and the processes that stand out</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/uninstaller.webp"><img src="docs/assets/screenshots/en/uninstaller.webp" alt="Advanced Uninstaller listing installed apps with publisher, version and installation date"></a><br><b>Advanced Uninstaller</b><br><sub>Apps kept apart from technical components</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/residue-review.webp"><img src="docs/assets/screenshots/en/residue-review.webp" alt="Leftover review listing folders and shortcuts with eligibility, confidence, location and reason"></a><br><b>Leftover review</b><br><sub>Every item shows where it is and why; nothing is preselected</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/benchmark.webp"><img src="docs/assets/screenshots/en/benchmark.webp" alt="Benchmark overview with the WinCore Score gauge and processor, graphics, memory and disk results"></a><br><b>Benchmark</b><br><sub>WCS-1 score and results per component</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/app-center.webp"><img src="docs/assets/screenshots/en/app-center.webp" alt="App Center Utilities category showing RustyFiles and Frame Rust"></a><br><b>App Center</b><br><sub>93 curated apps by category, including RustyFiles and Frame Rust</sub></td>
  </tr>
</table>

<details>
<summary><b>More screens</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/updates.webp"><img src="docs/assets/screenshots/en/updates.webp" alt="Updates page with six selected application updates and the operation log"></a><br><sub>Updates</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/my-computer.webp"><img src="docs/assets/screenshots/en/my-computer.webp" alt="My Computer overview with operating system, motherboard, processor, memory, graphics and storage"></a><br><sub>My Computer</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/network-scanner.webp"><img src="docs/assets/screenshots/en/network-scanner.webp" alt="Network Scanner results listing devices on a demonstration local network"></a><br><sub>Network &amp; Internet: scanner</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/network-dns.webp"><img src="docs/assets/screenshots/en/network-dns.webp" alt="DNS Benchmark with the current DNS servers, the recommended servers and the latency of each one"></a><br><sub>Network &amp; Internet: DNS benchmark</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/network-diagnostics.webp"><img src="docs/assets/screenshots/en/network-diagnostics.webp" alt="Network Diagnostics with the checks for adapter, IP configuration, gateway, IPv4, DNS and HTTPS"></a><br><sub>Network &amp; Internet: diagnostics</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/maintenance.webp"><img src="docs/assets/screenshots/en/maintenance.webp" alt="Maintenance page with the Full Repair card and the integrity checks"></a><br><sub>Maintenance</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/maintenance-result.webp"><img src="docs/assets/screenshots/en/maintenance-result.webp" alt="Full Repair result card with each phase, its outcome and the suggested next step"></a><br><sub>Maintenance: repair result</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/cleanup.webp"><img src="docs/assets/screenshots/en/cleanup.webp" alt="Cleanup page with analyzed categories and the estimated size of the selection"></a><br><sub>Cleanup</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/startup.webp"><img src="docs/assets/screenshots/en/startup.webp" alt="Startup page listing startup entries with their impact and a switch for each one"></a><br><sub>Startup</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/privacy.webp"><img src="docs/assets/screenshots/en/privacy.webp" alt="Privacy and Security page with privacy policy controls and Windows security status"></a><br><sub>Privacy &amp; Security</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/tweaks.webp"><img src="docs/assets/screenshots/en/tweaks.webp" alt="Tweaks page with power settings and Windows visual performance"></a><br><sub>Tweaks</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-list.webp"><img src="docs/assets/screenshots/en/process-list.webp" alt="Process Monitor process list with CPU, memory, GPU, I/O, state and protection columns"></a><br><sub>Process Monitor: processes</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/dashboard-light.webp"><img src="docs/assets/screenshots/en/dashboard-light.webp" alt="WinCore Manager Dashboard in the Light theme"></a><br><sub>Dashboard in the Light theme</sub></td>
    <td width="50%"></td>
  </tr>
</table>
</details>

<sub>Captured in English (United States) from version 1.1.8, in standard user mode. Hardware, apps, processes, network addresses (documentation ranges) and disk figures are synthetic demonstration data, and Windows title bars are omitted. Select an image to see it at full size.</sub>

## Features

### Monitor and diagnose

| Module | What it does |
| --- | --- |
| **Dashboard** | Quick actions, real-time CPU, memory, GPU and system-drive gauges, Windows edition and activation status, hardware summary, drive health, recent activity and Windows events. |
| **Sensors** | Instrument tiles with 3D hardware models and segmented meters for processor, memory, GPU and drives. Intel CPU temperature needs administrator mode and [PawnIO](https://pawnio.eu/) 2.2+. |
| **Process Monitor & Widget** | Overview with enlargeable live charts, process list by app or tree, recommendations and history. Closing an app or ending a process or tree is verified first. Tray mode and the floating **WinCore Monitor** widget. |
| **My Computer** | Hardware and Windows inventory with TXT export, plus read-only driver information with filters for problem devices and missing drivers. |
| **Network & Internet** | Three tools on one page: a local network scanner, a DNS benchmark with informational recommendations, and connection diagnostics with stability monitoring and traceroute. |
| **Benchmark** | CPU, GPU, memory and disk tests with the `WCS-1` score ([method](docs/BENCHMARK.md)), and CPU/GPU stress tests with thermal protection. |

### Maintain, install and remove

| Module | What it does |
| --- | --- |
| **Updates** | Application updates through WinGet with a review of the queue, progress and hidden updates. After a batch with failures, a review opens with the reason and a recommendation (can be turned off). Interrupted updates are flagged for verification. |
| **Maintenance** | `SFC`, `DISM`, `CHKDSK /scan`, Full Repair, DNS flush, WMI Integrity Check (verification only), disk health, Windows events, Reliability Monitor, advanced startup and other built-in Windows tools. A Full Repair result shows each phase, its outcome and the suggested next step. |
| **Advanced Uninstaller** | Uninstalls apps, then investigates leftover files and Registry keys for your review, with eligibility, confidence and reason per item. Quarantine and verified Registry backups allow recovery; access-denied and in-use items are reported as such. |
| **Startup** | Registry Run keys, Startup folders, scheduled tasks and Store startup tasks, with their impact and staged apply or discard. |
| **Cleanup & Space Analysis** | Category-based cleanup with preview and Recycle Bin handling; Advanced Space Analysis with a folder treemap and SHA-256 duplicate confirmation. |
| **App Center** | 93 recommended apps installed through `winget`, `msstore` or the publisher's page (RustyFiles and Frame Rust among them), installed-status checks, saved kits and the `.NET Framework 3.5` toggle. |

### Configure and protect

| Module | What it does |
| --- | --- |
| **Tweaks** | Reversible Windows and Edge settings (power plan, timeouts, Explorer, notifications, hibernation, menu delay and more) showing the current value. |
| **Privacy & Security** | Privacy policy controls, read-only Defender, SmartScreen, Firewall and UAC status, and a 15-service inspector that explains the impact of each one. |
| **Settings & History** | Searchable local operation history; English, Português (Brasil) and Español; Light, Dark, Full Black, Full White and High Contrast themes; notification center, optional Windows notifications and sound effects. |

<details>
<summary>Scope notes</summary>

- **Updates and App Installer:** A failed update does not stop the remaining valid items when there is no conflict. At most once every 24 hours, at startup, WinCore checks the WinGet App Installer and updates it through the Microsoft Store only when it is older than `1.12.470`, as the current non-elevated user. Opening Updates or App Center installs, repairs or updates it automatically, with the progress on the page and a Cancel button; a working WinGet is checked at most once every 24 hours, and a failed update of WinGet itself does not stop you from using it. If WinGet is missing or does not work, opening either page tries again after 5 minutes, and **Try again** does it at once. App updates still wait for your selection and confirmation. If Windows has no App Installer to register, it downloads the package that Microsoft publishes on GitHub (about 300 MB), checks its SHA-256 and Microsoft signature, and installs it for the current user only. This needs 64-bit Windows and permission to install apps; otherwise WinCore explains the reason and offers the official page.
- **Uninstaller without KTM:** When Windows Kernel Transaction Manager is unavailable, Registry keys stay in place and eligible entries get verifiable backups.
- **Process Monitor:** Network usage per process is **not** available (physical adapter totals only). Memory Compression is excluded from process lists and recommendations while global RAM figures remain accurate.
- **Network & Internet:** Device identification depends on what Windows can see (ARP, mDNS/DNS, registry and OUI lookup), so some devices have no name, vendor or MAC address. The tools run only when you start them and change no network settings.
- **Advanced Sensors:** Administrative install and repair require an Authenticode-signed homologated build and the .NET Runtime x64 10.0.16+; unsigned builds keep this path unavailable.
- **Benchmark:** Stress tests are available for CPU and GPU only.
- **Windows notifications:** Turn them off in **Settings → Notifications**; the notification center stays available. Focus Assist and Windows settings can hide them.

</details>

## Download and install

The latest official release is on the [GitHub Releases page](https://github.com/rsehenth/WinCore-Manager/releases/latest), in two x64 distributions built from the same commit:

| Distribution | File | Use it when |
| --- | --- | --- |
| **Installer** | `WinCoreManager-<version>-win-x64-setup.exe` | You want a system-wide install with Start menu entry and Windows repair/uninstall. Each Windows user keeps separate settings and data. |
| **Portable ZIP** | `WinCoreManager-<version>-win-x64-portable.zip` | You want a self-contained folder with no installation. |

> **Before installing**
> - **Unsigned Windows binaries:** Published executables are **not Authenticode-signed**, so Microsoft Defender SmartScreen may warn about an unknown publisher. The distribution ECDSA P-256 signatures are separate from Authenticode. See [docs/SIGNING.md](docs/SIGNING.md).
> - **WinGet catalog:** A submission as `br.WinCoreManager` is planned in [ROADMAP.md](ROADMAP.md), but **WinCore Manager is not yet available in the official WinGet catalog**.

**Portable:** extract the ZIP into a **new writable folder** (for example `D:\Apps\WinCoreManager`, not `%ProgramFiles%` and not over an older copy) and run `WinCoreManager\WinCoreManager.exe`. A new copy opens the [language selector](#first-start-and-language).

**Installer:** run `WinCoreManager-*-win-x64-setup.exe` and follow the Windows setup steps. The app starts in standard user mode unless you choose administrator mode.

### Verify download integrity (SHA-256)

Download your package and `SHA256SUMS.txt` from the [latest release](https://github.com/rsehenth/WinCore-Manager/releases/latest), then compare the hash in PowerShell:

```powershell
Get-FileHash .\WinCoreManager-*-win-x64-setup.exe -Algorithm SHA256
# Or for the portable archive:
Get-FileHash .\WinCoreManager-*-win-x64-portable.zip -Algorithm SHA256
```

<details>
<summary>First start, administrator mode, and migrating from an older copy</summary>

#### First start and language

On the first start of a fresh copy, a trilingual selector asks for **English**, **Español** or **Português** (preselecting the Windows display language when supported) and saves the choice in `settings.json`. Closing the selector or pressing `Esc` exits without saving. You can switch languages at any time in **Settings**.

#### Administrator mode

WinCore Manager starts with standard permissions and requests UAC elevation only when an operation requires it. In **Settings**, **Always run as administrator** (off by default) asks for elevation on manual launches. When elevated, WinGet still runs under your standard desktop account when Windows makes that session available.

#### Moving from an older portable copy or `0.2.0-rc.5`

- **Built-in updater:** **Settings → WinCore Manager updates → Check for updates** (or the automatic startup check).
- **Manual portable migration:** Close the old copy, extract the new ZIP into a new folder, and copy `settings.json` plus the entire `Data\` directory into the new `WinCoreManager\` folder without overwriting the new binaries or `WinCoreManager.package.sha256*` files.
- **From `0.2.0-rc.5`:** Copy `%LOCALAPPDATA%\WinCoreManager\settings.json` next to `WinCoreManager.exe` with `"PortableMode": true`, copy `history.db` (`-wal`/`-shm` if present), `Quarantine\`, `AppKits\` and `AppIconCache\` into `Data\`, then uninstall the old entry (choose **No** if asked to delete `%LOCALAPPDATA%\WinCoreManager`).

</details>

### Updating WinCore Manager

**Automatically update on startup** is enabled by default and checks the official GitHub Releases on launch. Portable editions verify size, SHA-256, ECDSA P-256 signature, version and channel before applying an update, and keep automatic rollback plus a [recovery guide](tasks/RECUPERACAO-RECOVERY.md) if a startup fails. When an update is available at startup, the installed edition asks for consent before downloading it, and the verified Setup installer requires Windows administrator approval. Portable users on 1.0.1 or earlier should extract the verified ZIP into a new folder and follow `MIGRACAO-PORTATIL.md` in the ZIP to preserve `Data` and `settings.json` and receive the updated recovery helper. You can turn off automatic checks in **Settings**.

## Security and transparency

- **Data recovery first:** System changes require confirmation. Removed files go to quarantine before permanent deletion, Registry backups are verified before removal, and recovery never overwrites existing data.
- **Game profiles change only what they list:** Gaming Boost applies the power plan and priority of a profile during a session and restores them afterwards. It installs no driver or service and never changes game files.
- **ECDSA P-256 update verification (not Authenticode):** Update packages and distribution manifests carry SHA-256 hashes and ECDSA P-256 signatures verified by the built-in updater. **ECDSA P-256 is not Windows Authenticode**; published binaries do not yet carry an Authenticode signature.
- **Optional SensorHost disabled in unsigned builds:** The optional `SensorHost` service cannot be installed from unsigned releases because its setup enforces production Authenticode verification.
- **Zero telemetry:** Network requests happen only for update checks and downloads, WinGet and Microsoft Store, Windows Update driver queries, app icons, Network & Internet tools that run only when you start them, and links you open.
- **Verification:** Releases are preceded by automated tests, regression runs, technical reviews and CI checks in this repository (`.github/workflows/ci.yml`). The maintainer also reports informal testing by external users and on other personal machines; those reports have no published logs, so the public evidence is the CI suite, the release gates and the repository audit records.
- **Private vulnerability disclosure:** Report security issues privately as described in [SECURITY.md](SECURITY.md); never open public issues for vulnerabilities.

<details>
<summary>Local data locations and known limitations</summary>

| Data | Location |
| --- | --- |
| Preferences (`settings.json`) | Beside `WinCoreManager.exe` in portable mode (ZIP default), otherwise `%LOCALAPPDATA%\WinCoreManager` |
| History, quarantine, kits, icon cache | `Data\` beside the executable, or `%LOCALAPPDATA%\WinCoreManager` |
| Gaming Boost library, profiles and captures | `gaming-boost.json` and `gaming-captures\` in the same data folder; a session in progress keeps `gaming-session.json` until it is restored |
| Leftover folders staged for Recycle Bin | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevated) or `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Update staging and recovery | `.wincore-update\` and `Recovery\` in the application folder |
| Interrupted queues and backups | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups`, and `%ProgramFiles%` (machine-wide changes) |

#### Known limitations

- **No Authenticode signature:** Windows SmartScreen may show an unknown publisher warning ([docs/SIGNING.md](docs/SIGNING.md)).
- **Hardware and OS variance:** Available tweaks, sensors and actions depend on the Windows version and edition, policies, hardware and drivers. WinGet `1.12.470` is the minimum for supervised App Center installs and Updates operations.
- **Elevation boundaries:** Restoring an existing window across elevation levels is restricted by Windows integrity rules.
- **Monitoring and benchmarks:** No per-process network usage; per-process GPU depends on Windows performance counters; Intel CPU temperatures require administrator mode and PawnIO 2.2+; motherboard temperatures are not shown; no RAM or disk stress tests.
- **Gaming Boost:** Frame metrics depend on what Windows publishes for each game; the overlay does not cover exclusive full-screen games; protected games and anti-cheat software were not tested. See [Gaming Boost](#gaming-boost).
- **Recycle Bin staging:** Leftover folders enter the Recycle Bin from a protected staging folder, so Explorer **Restore** returns them to staging rather than their original path.
- **Legacy `0.2.0-rc.5`:** Upgrading from `0.2.0-rc.5` is manual.
- **Windows notifications:** Their visibility depends on Windows notification settings and Focus Assist, and they have not yet been validated on every supported Windows build.

</details>

## System requirements and compatibility

- **OS:** Windows 10 or Windows 11, 64-bit (`x64`).
- **Runtime:** Included (self-contained .NET 10 Windows desktop build).
- **Package management:** [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (App Installer) `1.12.470` or later for Updates and App Center installs.
- **Graphics benchmark:** Microsoft Edge WebView2 Runtime.
- **Gaming Boost frame measurement:** Windows frame events, which may require administrator rights or membership of *Performance Log Users*, or Windows approval when a measurement starts.
- **Permissions:** Standard user for inspection and per-user actions; administrator (UAC) for maintenance repairs, policies, services and machine-wide changes.

## Documentation and build from source

The full index is in [docs/README.md](docs/README.md), with the [changelog](CHANGELOG.md), [recovery guide](tasks/RECUPERACAO-RECOVERY.md), [Gaming Boost](docs/GAMING-BOOST.md), [signing](docs/SIGNING.md), [updater](docs/UPDATER-P256.md), [licensing](docs/LICENSING.md) and [benchmark method](docs/BENCHMARK.md).

### Build and test locally

Requirements: Windows, the .NET SDK pinned in [global.json](global.json), and the Visual C++ build tools (for the native AOT update helper used in release packaging).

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
| `src/` | WPF desktop application, SensorHost contracts and service, and update/recovery helper |
| `tests/`, `tools/` | Automated test suites, packaging scripts, release verifiers and `VisualHarness` (documentation screenshots with synthetic data) |
| `distribution/licenses/` | Third-party license and notice files bundled in distributions |
| `docs/` | Documentation index, Portuguese README, release notes, design notes and screenshots |

## Community and support

- **Get help:** Read [SUPPORT.md](SUPPORT.md) and search the existing [issues](https://github.com/rsehenth/WinCore-Manager/issues).
- **Report a bug:** Use the [bug report form](https://github.com/rsehenth/WinCore-Manager/issues/new?template=bug_report.yml) (remove personal data, tokens and sensitive paths).
- **Suggest an improvement:** Use the [feature request form](https://github.com/rsehenth/WinCore-Manager/issues/new?template=feature_request.yml).
- **Follow plans:** See [ROADMAP.md](ROADMAP.md).
- **Code of Conduct:** Review [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## Contributing

Contributions in English or Portuguese are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) and use the [pull request template](.github/PULL_REQUEST_TEMPLATE.md). Tests must rely on fixtures and fakes only, and UI changes must keep `Strings.resx`, `Strings.en-US.resx` and `Strings.es.resx` synchronized.

## License

The combined WinCore Manager application is distributed under the [GNU General Public License v3.0](LICENSE). Every release includes the matching source archive alongside the installer and portable ZIP. Third-party components keep their own licenses and notices in [`distribution/licenses/`](distribution/licenses/), [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), [docs/LICENSING.md](docs/LICENSING.md) and the [original MIT notice](distribution/licenses/LICENSE-WinCore-Original-MIT.txt).

### Third-party trademarks and software

WinCore Manager is a free, independent, non-commercial project. Third-party names, trademarks, logos and software belong to their respective owners and are shown only for identification and reference, without any claim of ownership, sponsorship or official affiliation.

**Author:** [Lucas Sehnem](https://github.com/rsehenth)
