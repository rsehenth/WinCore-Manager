English | [Português (Brasil)](docs/README.pt-BR.md)

<p align="center">
  <img src="src/WinCoreManager/Assets/Nebula/banner.png" alt="" width="100%">
</p>

<p align="center">
  <img src="src/WinCoreManager/Assets/logo.png" alt="WinCore Manager logo" width="120">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">Supervised maintenance, diagnostics and monitoring for Windows 10 and 11.</p>

<p align="center"><b>Official site:</b> <a href="https://wincoremanager.pages.dev">wincoremanager.pages.dev</a></p>

WinCore Manager brings application and driver updates, system repair, uninstalling, startup, cleanup, Windows settings, hardware information, process monitoring and benchmarks into one window. It reads first, shows what it found and asks before it changes your system. The changes it makes on its own are updating itself, which you can [turn off](#updating-wincore-manager), and keeping the WinGet App Installer current at startup, at most once a day. It is written in C# with WPF on .NET 10.

**WinCore Manager 1.0.0 is the first Stable version.** Check the official releases page for availability and review the known limitations before use. [Releases](https://github.com/rsehenth/WinCore-Manager/releases) · [Known limitations](#known-limitations)

**Contents:** [Goals](#goals), [What is new](#what-is-new-in-100), [Screenshots](#screenshots), [Features](#features), [Requirements](#system-requirements-and-compatibility), [Download and install](#download-and-install), [Updates](#updating-wincore-manager), [Security and privacy](#security-and-privacy), [Limitations](#known-limitations), [Technology](#technology), [Build](#build-from-source), [Links](#official-links), [License](#license)

## Goals

- Put common Windows upkeep in one place, using Windows' own tools (WinGet, Windows Update, SFC, DISM, CHKDSK) instead of replacing them.
- Show what was read, what could not be read and what would change, before changing it.
- Keep changes reversible where Windows allows it, with a local history of what was done.
- Work with no account and no telemetry, as an installed app or as a portable copy.

WinCore Manager is not an antivirus and does not replace Microsoft Defender or other security tools.

WinCore Manager is actively developed, with work and improvements taking place daily. The maintainer focuses on security, stability, performance and user experience, along with protecting user data, improving the architecture and code quality, preventing regressions and refining existing features. Releases follow automated tests, regression checks, independent technical audits, code reviews and manual validation.

More than 10 external users have tested WinCore Manager. The maintainer also tested it on three additional computers, including an older laptop. The results were satisfactory in the scenarios evaluated. This testing spans the project’s development, and coverage varies by version, hardware and Windows configuration.

## What is new in 1.0.0

- **First Stable release.** Version 1.0.0 closes the release-candidate cycle that ended with 1.0.0-rc.27.
- **Two ways to get it:** an installer (`setup.exe`) and a portable ZIP, both built from the same source commit. See [Download and install](#download-and-install).
- **Three languages:** English (United States), Português (Brasil) and Español. A window on the first start lets you choose one, and you can switch at any time in Settings.
- **App Center with 75 recommended apps,** and a localized notice next to the Fix Explorer and MarkText entries.
- **Sensors:** a Disk Health window with the condition of each drive.
- **Collapsible sidebar** in every module, so more space goes to the content.
- **Permanent administrator preference:** in Settings, **Always run as administrator** asks for elevation whenever you open WinCore Manager yourself. It is off by default.
- **Configurable sound effects:** a startup sound and a task-completion sound, on by default and each one can be turned off in Settings.
- **Updated official screenshots** for 1.0.0, in English (United States), in light and dark themes.
- **Signed update packages:** update packages are verified with an ECDSA P-256 signature, in addition to SHA-256 and the manifest.

Also included from the previous cycle (1.0.0-rc.27):

- **Advanced Uninstaller:** improved leftover identification, selective cleanup, verifiable backups, quarantine, recovery and operation history.
- **Maintenance:** shortcuts to Device Manager and Disk Management and a confirmed restart of Windows Explorer.
- **Startup and Tweaks:** progress based on completed stages of startup investigation and a shortcut to Windows Notifications.
- **My Computer:** the My Computer Overview tab brings hardware and Windows information together.

See the [changelog](CHANGELOG.md) for details and limitations.

## Screenshots

The images show WinCore Manager 1.0.0 in **English (United States)**, in dark theme unless noted. They are rendered by the repository's visual harness from the real application pages with **demonstration data**: the hardware, apps, processes and readings are invented. The native title bar is not included. Select an image to see it at full size.

The first-start window lists the three languages on purpose. The Advanced Space Analysis image still shows an earlier build and will be replaced.

![Dashboard with CPU, memory, GPU and disk gauges, Windows status, drive health and recent activity](docs/assets/screenshots/en/dashboard.webp)

<details>
<summary><b>Themes, first start and startup screen</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/dashboard-light.webp"><img src="docs/assets/screenshots/en/dashboard-light.webp" alt="Dashboard, light theme"></a><br><sub>Dashboard, light theme</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/app-center-light.webp"><img src="docs/assets/screenshots/en/app-center-light.webp" alt="App Center, light theme"></a><br><sub>App Center, light theme</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/first-run-language.webp"><img src="docs/assets/screenshots/en/first-run-language.webp" alt="Language choice on first start" width="300"></a><br><sub>Language choice on first start</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/splash.webp"><img src="docs/assets/screenshots/en/splash.webp" alt="Startup screen"></a><br><sub>Startup screen</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Sidebar, preferences and sounds</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/sidebar-collapsed.webp"><img src="docs/assets/screenshots/en/sidebar-collapsed.webp" alt="Collapsed sidebar"></a><br><sub>Collapsed sidebar</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/settings-preferences.webp"><img src="docs/assets/screenshots/en/settings-preferences.webp" alt="Settings, administrator preference"></a><br><sub>Settings, administrator preference</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/settings-sounds.webp"><img src="docs/assets/screenshots/en/settings-sounds.webp" alt="Settings, sounds and language"></a><br><sub>Settings, sounds and language</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/settings.webp"><img src="docs/assets/screenshots/en/settings.webp" alt="Settings"></a><br><sub>Settings</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Updates and drivers</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/updates.webp"><img src="docs/assets/screenshots/en/updates.webp" alt="Updates"></a><br><sub>Updates</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/drivers.webp"><img src="docs/assets/screenshots/en/drivers.webp" alt="Driver Updater"></a><br><sub>Driver Updater</sub></td>
  </tr>
  <tr>
    <td colspan="2" align="center" valign="top"><a href="docs/assets/screenshots/en/updates-progress.webp"><img src="docs/assets/screenshots/en/updates-progress.webp" alt="Update download progress"></a><br><sub>Update download progress</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Maintenance, uninstalling and startup</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/maintenance.webp"><img src="docs/assets/screenshots/en/maintenance.webp" alt="Maintenance"></a><br><sub>Maintenance</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/disk-health.webp"><img src="docs/assets/screenshots/en/disk-health.webp" alt="Drive health"></a><br><sub>Drive health</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/uninstaller.webp"><img src="docs/assets/screenshots/en/uninstaller.webp" alt="Advanced Uninstaller"></a><br><sub>Advanced Uninstaller</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/startup.webp"><img src="docs/assets/screenshots/en/startup.webp" alt="Startup"></a><br><sub>Startup</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Cleanup and space analysis</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/cleanup.webp"><img src="docs/assets/screenshots/en/cleanup.webp" alt="Cleanup"></a><br><sub>Cleanup</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/space-analysis.webp"><img src="docs/assets/screenshots/en/space-analysis.webp" alt="Advanced Space Analysis"></a><br><sub>Advanced Space Analysis (earlier build)</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Tweaks, privacy and services</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/tweaks.webp"><img src="docs/assets/screenshots/en/tweaks.webp" alt="Tweaks"></a><br><sub>Tweaks</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/tweaks-settings.webp"><img src="docs/assets/screenshots/en/tweaks-settings.webp" alt="Tweaks, other Windows settings"></a><br><sub>Tweaks, other Windows settings</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/menu-delay.webp"><img src="docs/assets/screenshots/en/menu-delay.webp" alt="Speed up menu opening"></a><br><sub>Speed up menu opening</sub></td>
    <td width="50%"></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/privacy.webp"><img src="docs/assets/screenshots/en/privacy.webp" alt="Privacy &amp; Security"></a><br><sub>Privacy &amp; Security</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/services.webp"><img src="docs/assets/screenshots/en/services.webp" alt="Service explanation"></a><br><sub>Service explanation</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Hardware and monitoring</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/my-computer.webp"><img src="docs/assets/screenshots/en/my-computer.webp" alt="My Computer"></a><br><sub>My Computer</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/sensors.webp"><img src="docs/assets/screenshots/en/sensors.webp" alt="Sensors"></a><br><sub>Sensors</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-overview.webp"><img src="docs/assets/screenshots/en/process-overview.webp" alt="Process Monitor, overview"></a><br><sub>Process Monitor, overview</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-list.webp"><img src="docs/assets/screenshots/en/process-list.webp" alt="Process Monitor, processes"></a><br><sub>Process Monitor, processes</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/process-recommendations.webp"><img src="docs/assets/screenshots/en/process-recommendations.webp" alt="Process Monitor, recommendations"></a><br><sub>Process Monitor, recommendations</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/widget.webp"><img src="docs/assets/screenshots/en/widget.webp" alt="WinCore Monitor widget" width="300"></a><br><sub>WinCore Monitor widget</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Benchmark, App Center and About</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/benchmark.webp"><img src="docs/assets/screenshots/en/benchmark.webp" alt="Benchmark"></a><br><sub>Benchmark</sub></td>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/app-center.webp"><img src="docs/assets/screenshots/en/app-center.webp" alt="App Center"></a><br><sub>App Center</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="docs/assets/screenshots/en/about.webp"><img src="docs/assets/screenshots/en/about.webp" alt="About"></a><br><sub>About</sub></td>
  </tr>
</table>
</details>

## Features

### Dashboard

Live gauges for CPU, memory, GPU and system drive, Windows edition and activation, a hardware summary, drive health, recent Windows alerts, recent activity and shortcuts. The performance card can also show the offline hardware estimate or your last compatible benchmark; viewing it never starts a test.

### Updates

- Finds application updates through WinGet, with summary cards, filter and log.
- You review the queue before it starts. Progress is shown for the check, for the queue and for each package phase.
- An individual failure does not stop the valid remaining queue when there is no real conflict. Apps with more than one installed version can be confirmed, the inventory is compared before and after, rechecks are bounded, and a consolidated report shows the result. Delegated installers stay supervised.
- While an app downloads, the row shows the downloaded size, percentage, speed and an estimated time remaining when WinGet reports them; otherwise the bar stays indeterminate. Installation shows a real percentage when the installer reports one, and the overall queue progress has its own place.
- At startup, no more than once every 24 hours, WinCore checks the WinGet App Installer and updates it from the Microsoft Store when the installed WinGet is older than the supported version. It uses one fixed Microsoft product and the current user, does not run elevated, and is not a general app updater.
- Updates can be hidden, and interrupted operations have supervised recovery.
- Uninstalling does not run alongside an update queue. You can schedule it to start after the queue.

### Driver Updater

- Lists installed drivers and connected devices.
- Queries Windows Update only when you ask. Windows Update is the only source; WinCore keeps no driver catalog.
- Separates offers from installable updates and says why an offer cannot be selected.
- Exports third-party (OEM) driver packages as a backup.
- Installs the selected updates after confirmation, as administrator: it exports the applicable OEM packages, requests a restore point when Windows allows it and checks the installed version.

### Maintenance

- SFC VerifyOnly and Scannow, DISM CheckHealth, ScanHealth and RestoreHealth, CHKDSK `/scan` and DNS cache flush, each after confirmation and with administrator rights. **Full Repair** runs DISM RestoreHealth and then SFC Scannow.
- The state and progress bar appear immediately. SFC and DISM report real progress through ConPTY, percentages and CHKDSK progress are interpreted from the tool output, and Full Repair shows progress by stage. The log is updated promptly and sensitive operations stay supervised.
- Cancellation is reported at once. A step that cannot be interrupted safely finishes, and no further step starts. SFC and DISM are protected from involuntary termination, and an authorized cancellation is preserved.
- Opens the Windows Malicious Software Removal Tool, Windows Memory Diagnostic, Device Manager and Disk Management. Restarting Windows Explorer affects the current session and requires confirmation.

**Drive health.** Condition, temperature, remaining life, wear, power-on hours and reallocated or pending sectors, where the drive and Windows expose them. Reading only; no destructive test. The same information is available in a Disk Health window from **Sensors**.

**Windows events.** Read-only list of relevant events with filters, grouped occurrences, the original messages, a plain explanation and export to a TXT file.

### Uninstaller

The page is titled **Advanced Uninstaller**; the sidebar keeps the short name.

- Lists installed programs, with technical components apart, and runs their own uninstallers one at a time.
- Uses original icons already available locally first, including MSI resources without an extension, AppX/MSIX packages, shortcut icons and Shell resources. Identity association is improved, the cache is bounded and duplicate queries are deduplicated.
- Checks the Registry and Windows Installer context. Entries that fail the checks stay blocked.
- Captures available program metadata before uninstalling. An optional investigation uses that evidence to identify related files, folders and Registry entries. Large result lists are loaded in batches to keep the review responsive.
- Lets you review findings and select eligible items individually before confirming cleanup. Personal or shared data and items with insufficient evidence are protected. Administrative operations require the appropriate permissions and recheck targets before changing them.
- Moves eligible files and folders to quarantine and verifies backups before removing eligible Registry entries. The operation history and Backups view show outcomes and support recovery where available, including after interruptions. Recovery protects existing data from being overwritten. The separate supervised Recycle Bin option retains the limitation described below.
- When Windows Kernel Transaction Manager (KTM) is unavailable, WinCore leaves Registry keys in place and creates verifiable backups for eligible keys. Leftover detection and cleanup depend on the evidence and permissions available.
- Has a separate view to remove eligible optional Windows apps.

### Startup

Registry Run entries, Startup folder shortcuts, scheduled tasks and Store app startup tasks. Eligible entries can be turned off and on again; others are read only or open in Windows. Changes can be staged and applied or discarded together; eligible operations request elevation when necessary. Entries for all users need administrator rights. Original local icons are resolved from the entry target, shortcut and available Shell resources, with bounded cache and deduplicated queries.

During investigation, a progress bar reflects which stages have finished.

### Cleanup

Measures temporary files and caches by category, shows a preview and removes only what you select and confirm. The analysis bar appears as soon as you analyze: horizontal and indeterminate until the first category finishes, then it tracks completed categories. Also handles the Recycle Bin and opens Windows Disk Cleanup; the Disk Cleanup categories list is no longer shown.

**Advanced Space Analysis** scans a drive or folder, maps and ranks space use and can confirm duplicate files by SHA-256 for you to review. It never deletes anything on its own.

### Tweaks

One page, with each adjustment in its own card: power plan, display and sleep timeouts, File Explorer options, Windows Notifications, System Restore information, Windows performance options, game background capture, search indexing, Widgets, Edge background and startup boost, Delivery Optimization, suggestions, sync, appearance and hibernation, with the current state where it can be read. Most open the matching Windows or Edge settings page; hibernation can be changed and restored from WinCore. Apply, undo and history work as before. The Basic/Advanced choice and the Background apps section are no longer part of the page. **Speed up menu opening** changes the menu delay from 400 ms to 50 ms, keeps the exact original value for your account and can be reverted from WinCore.

### Privacy & Security

- One catalog by category: diagnostics, advertising and personalization, search, app permissions, clipboard, Windows features and more. Each item says whether WinCore changes it directly or Windows does.
- Direct policy changes need administrator rights and can be undone.
- Reads Microsoft Defender, SmartScreen, firewall and UAC status without changing them.
- **Services:** lists 15 Windows services, each with what it does, what you lose by disabling it and what to consider. Where eligible, you can change the startup type or start, stop or restart it, with administrator rights. Windows Biometric Service is protected and cannot be changed.

### My Computer and Sensors

- **My Computer:** inventory of Windows, processor, graphics, memory, storage, motherboard, firmware, network and displays, by category or as a full list, with export to TXT. The first tab, **My Computer Overview**, summarizes Windows and hardware from the inventory.
- **Sensors:** processor use and clock, memory, drive temperatures and health, and NVIDIA temperature, clocks, power, video memory and fans where the driver reports them. CPU temperature on supported Intel processors needs WinCore running as administrator and the [PawnIO](https://pawnio.eu/) 2.2 or later driver already installed. Missing readings are shown as unavailable. The page keeps the summary cards and the Disk Health window; the sensor sources and thermal protection are unchanged.

### Process Monitor

- **Overview:** CPU, memory, GPU, busiest disk and global network traffic, plus the processes that stand out.
- **Processes:** list, app groups or tree, with search, filters and details: CPU, working set, private memory, I/O, and GPU use and GPU memory where Windows reports them.
- **Recommendations:** based on what was observed, with possible consequences.
- **Actions:** close an app normally, end a process or end a process tree, only for eligible apps whose identity can be verified. Forced actions need confirmation. System, protected, unknown and other users' processes stay blocked. Eligibility covers more common apps, including packaged, portable and per-user ones, with the same identity, rights, file and protection checks. Memory Compression is hidden from the list, highlights and recommendations; the global RAM figures are unchanged. Requested actions are recorded in the history.

Network use per process is **not** available; only the total for the physical adapters.

### Background, tray and widget

- Closing the window asks whether to exit or keep running in the system tray. **Always close WinCore Manager** stops the question; Settings brings it back. Minimizing works as usual.
- Running `WinCoreManager.exe` again restores the window that is already running, including when it is in the tray, with the current page, widget and operations. It does not start a second copy. This works within the same Windows account, session and installation folder.
- **Start WinCore Manager with Windows** is in Settings, off by default. It uses your per-user Windows startup entry, never enables itself, and reports an entry disabled by Windows, an obsolete path or another copy instead of taking it over.
- The tray menu opens the app, shows or hides the widget and exits.
- **WinCore Monitor widget:** CPU, GPU, memory and Windows volume with recent graphs and temperatures where available. Drag it anywhere, set opacity, keep it on top and switch its theme.
- If something is running when you exit, a single confirmation lists the operations and offers only safe options.

### Benchmark

Processor, graphics, memory, disk and network tests with a local history and the WinCore Score ([WCS-1 method](docs/BENCHMARK.md), in Portuguese). Benchmarks measure speed. The separate **stress test** loads the processor, graphics or both, with thermal protection; there is **no** memory or disk stress test. The internet test runs only when you ask and moves up to 200 MB in each direction.

### App Center

75 recommended apps with a category sidebar. Many install through WinGet or the Microsoft Store; others link to the publisher or need a manual download. A localized notice sits beside the Fix Explorer and MarkText entries. You can search the `winget` and `msstore` sources, check what is installed, save kits and review the install queue before it starts. The Viber icon uses its official account-domain source, and translation corrections were applied. .NET Framework 3.5 can be enabled on supported Windows builds.

### Settings, sounds and languages

- A searchable local history of operations and results, with configurable retention.
- **Settings:** administrator mode (including **Always run as administrator**, off by default), theme, widget, closing behavior, start with Windows, language, sounds, updates and storage.
- **Sound effects:** a startup sound when WinCore Manager opens, and a task-completion sound when an operation finishes successfully. Both are on by default and can be turned off separately.
- English (United States), Português (Brasil) and Español, chosen on [first start](#first-start-and-language) and switched immediately in Settings. Light (default) and Dark themes, and Windows high contrast.

## System requirements and compatibility

- Windows 10 or 11, 64-bit (x64).
- No .NET installation: the runtime is included.
- [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (App Installer) 1.12.470 or later for Updates and App Center installations.
- Microsoft Edge WebView2 Runtime for the graphics benchmark.
- Administrator rights for maintenance, device policies, services, driver backup and installation, and entries that affect all users.
- Which settings, readings and actions appear depends on the Windows version and edition, policy, hardware and drivers. For example, Widgets settings are Windows 11 only and Recall depends on supported hardware.

## Download and install

WinCore Manager 1.0.0 is distributed in two forms, produced together from the same commit:

- **Installer (`WinCoreManager-<version>-win-x64-setup.exe`):** installs the app for all users with administrator consent and provides a Start menu entry, repair and uninstall through Windows. Each account keeps its own settings and data.
- **Portable ZIP (`WinCoreManager-<version>-win-x64-portable.zip`):** self-contained, with no installation. Good for a USB drive or a folder you control.

The release includes `SHA256SUMS.txt`, a source ZIP and a distribution manifest that links both packages to the same source commit. The updater verifies the ECDSA P-256 signatures of the selected package and the manifest. [Release notes](docs/releases/v1.0.0.md)

### Verify the download

1. From the [releases page](https://github.com/rsehenth/WinCore-Manager/releases), download the file you want and `SHA256SUMS.txt`.
2. Compare the hash with the line for that file in `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\WinCoreManager-*-win-x64-setup.exe -Algorithm SHA256
   ```

   For the portable ZIP, use the same command with `.\WinCoreManager-*-win-x64-portable.zip`.

### Portable use

3. Extract into a **new folder you can write to**, for example `D:\Apps\WinCoreManager`. Do not use `%ProgramFiles%` and do not extract over an older copy.
4. Open `WinCoreManager\WinCoreManager.exe`. A new copy asks for the [language](#first-start-and-language) first.

### Installer

Run the `setup.exe` and follow the Windows dialogs. The app itself starts in standard mode unless you ask for administrator mode.

The binaries are **not Authenticode-signed**, so SmartScreen may warn about an unknown publisher. See [docs/SIGNING.md](docs/SIGNING.md) (in Portuguese).

### First start and language

On the first start of a new copy, a trilingual window appears before the startup screen and asks for **English**, **Español** or **Português**. The Windows display language preselects the matching option when it is supported.

- The choice is saved in `settings.json`. The startup screen and the main window use it, and you are not asked again. You can change it later in Settings.
- Closing the window or pressing Esc ends the startup without saving a choice.
- Automatic updating starts only after you confirm. The single-instance and interrupted-update recovery checks still run before the window.
- If you already use WinCore, your preferences are kept and you are not asked. Older settings without a language keep the previous default, Portuguese (Brazil).

### Administrator mode

WinCore starts with your normal permissions. When something needs more, it says so and Windows asks through UAC. The Dashboard and Settings can restart it as administrator; the sidebar shows the current mode. In Settings, **Always run as administrator** (off by default) makes WinCore request elevation each time you open it yourself. In an administrator session, WinGet runs under your standard desktop account when Windows can provide it.

### Moving from an older copy

- **Update checks:** **Settings → WinCore Manager updates → Check for updates**. With **Automatically update on startup** on (the default), eligible updates are installed when the app opens.
- **From an older portable copy:** close it, extract the new ZIP into a new folder, then copy `settings.json` and the whole `Data\` folder into the new `WinCoreManager\` folder. Leave the new binaries and `WinCoreManager.package.sha256*` files as they are.

<details>
<summary>From a copy that cannot update itself, or from 0.2.0-rc.5</summary>

**From the old 0.2.0-rc.5 installer:**

1. Close the app and extract the new ZIP outside the installation folders.
2. Copy `%LOCALAPPDATA%\WinCoreManager\settings.json` next to `WinCoreManager.exe` and set `"PortableMode": true` in it.
3. Copy `history.db` (with `history.db-wal` and `history.db-shm` if present), `Quarantine\`, `AppKits\` and `AppIconCache\` into `WinCoreManager\Data\`.
4. After checking the new copy, uninstall the old entry and choose **No** if asked to delete `%LOCALAPPDATA%\WinCoreManager`.

</details>

## Updating WinCore Manager

**Automatically update on startup** is on by default. WinCore checks the official GitHub Releases when it opens. The portable edition downloads and applies an eligible, verified update and then restarts. The installed edition shows an update notice. When you choose to install it, WinCore verifies the Setup package and requests Windows administrator consent. Open the installed app from Start after Setup completes. Turn the setting off to stop startup checks. You can still check for updates manually.

- Auto-updating the portable edition requires an authenticated copy, a release with a `.zip.sig` signature and a writable portable folder. The installed updater uses the signed Setup EXE and distribution manifest.
- The updater checks the package size, SHA-256, ECDSA P-256 signature, version and channel. Downgrades are refused.
- Portable updates back up the current files and roll back if the new version fails to open. The included recovery tool handles interrupted portable updates. Settings and `Data\` are kept. [Recovery guide](tasks/RECUPERACAO-RECOVERY.md)
- If an update cannot be applied safely (offline, verification failure, an operation that must not be interrupted, no suitable session), the installed version starts normally.
- From an administrator session, a portable update needs the same desktop account and WinCore reopens in standard mode.
- Closing the startup screen postpones the update.

**ECDSA P-256 is not Authenticode.** The P-256 signature lets WinCore authenticate its own update packages. It does not sign the executable for Windows, and the published binaries have no Authenticode signature.

## Security and privacy

- **Data recovery first.** Operations that change your system ask for confirmation. Removed files go to quarantine before anything is permanently deleted, backups are verified before Registry entries are removed, and interrupted operations can be recovered from the history. Recovery never overwrites existing data.
- **Signed updates.** Update packages are checked with an ECDSA P-256 signature, a SHA-256 hash and a signed manifest before installation, and failed updates are rolled back.
- Windows policy can still block operations. The automatic self-update follows its own setting, and the daily WinGet maintenance described above changes only the App Installer, and only when the installed version is older than the supported one.
- There is no account and no telemetry. The network is used for the update check and download, WinGet and the Microsoft Store, Windows Update driver searches, app icons, the internet speed test when you run it, and links you open.
- The history, preferences and backups stay on your computer. The Process Monitor history stores executable name, PID, action, time and result, not paths, arguments or samples.
- The optional **SensorHost** service cannot be installed in this version: its setup requires a production Authenticode signature.

| Data | Location |
| --- | --- |
| Preferences (`settings.json`) | Beside `WinCoreManager.exe` in portable mode (the ZIP default), otherwise `%LOCALAPPDATA%\WinCoreManager` |
| History, quarantine, kits and icon cache | `Data\` beside the executable, or `%LOCALAPPDATA%\WinCoreManager` outside portable mode |
| Leftover folders on their way to the Recycle Bin | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevated) or `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Update staging and recovery | `.wincore-update\` and `Recovery\` in the application folder |
| Interrupted WinGet operations and the daily maintenance record; startup, privacy, tweak and sensor backups | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` and, for machine-wide changes, `%ProgramFiles%` |

Report vulnerabilities as described in the [security policy](SECURITY.md).

## Known limitations

- The published Windows binaries have no Authenticode signature. Windows SmartScreen may warn about an unknown publisher. The ECDSA P-256 signature authenticates update packages; it is not a substitute for Authenticode.
- Queue continuity does not override real conflicts, such as another active installation or a busy package manager. Confirming an app with multiple installed versions depends on what the local inventory exposes.
- Download percentage, speed and estimated time remaining depend on what WinGet and the installer report. Some packages expose only a percentage or an indeterminate state. SFC, DISM and CHKDSK progress depends on what those tools report.
- Icon resolution depends on resources available on the computer; some applications may still show a generic icon.
- The daily App Installer check runs during startup and cannot be turned off or rescheduled in this version. It does not update other apps.
- **Start WinCore Manager with Windows** is a manual per-user option. Another Windows account, session or copy keeps its own startup state.
- Restoring the running window across elevation levels is limited by Windows integrity rules. When the copy cannot be restored, the app reports the condition and does not start a duplicate.
- No per-process network monitoring, and no memory or disk stress test.
- Per-process GPU figures depend on Windows performance counters and can be unavailable.
- CPU temperature needs the conditions in [My Computer and Sensors](#my-computer-and-sensors). Motherboard temperatures are not shown.
- Validation covers specific scenarios. Driver installation, repairs, uninstalls, startup, policy and service changes can behave differently depending on the hardware and Windows configuration. Keep a backup or restore point.
- Compatibility with the minimum WinGet version (1.12.470) was checked in source code, not by running that version.
- Leftover folders go to the Recycle Bin from a protected staging folder, so Explorer's **Restore** returns them there, not to their original location.
- A driver restore point depends on Windows accepting the request.
- On the Dashboard, **Continue in standard mode** does not hide the administrator card.
- Version 0.2.0-rc.5 checks only stable releases and has no signed manifest, so moving from it is manual.

## Technology

C# and WPF on .NET 10, self-contained for Windows x64. Main components: CommunityToolkit.Mvvm, SQLite (Microsoft.Data.Sqlite), LibreHardwareMonitorLib, Microsoft Edge WebView2, WinGet, the Windows Update Agent and WMI. Licenses are in the [third-party notices](THIRD-PARTY-NOTICES.md).

## Build from source

You need Windows, the .NET SDK pinned in [global.json](global.json) and, for the release script, the Visual C++ build tools (native AOT helper).

```powershell
dotnet restore WinCoreManager.sln
```

```powershell
dotnet build WinCoreManager.sln -c Release --no-restore
```

```powershell
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

Run test collections in series: WPF and localization tests share process state. Three cross-volume quarantine tests need `WINCORE_QUARANTINE_SECOND_VOLUME` set to a local NTFS volume other than the `TEMP` one.

To build the installer, portable ZIP, source ZIP, distribution manifest and `SHA256SUMS.txt`, set `WINCORE_INNO_COMPILER` to the pinned Inno Setup 7.1.1 x64 `ISCC.exe` and run:

```powershell
.\tools\New-PortableRelease.ps1
```

For an authenticated release with an external P-256 signer (the private key stays outside the repository):

```powershell
.\tools\New-PortableRelease.ps1 -PublishedBuild `
  -PortablePublicKeyFile $PublicKeySpkiBase64Path `
  -PortableSigner $ExternalP256SignerPath -ApprovedSpkiSha256 $ApprovedSpkiSha256
```

Signed publication is subject to `tools/Assert-ReleaseGate.ps1` and the release checks; see the [P-256 release guide](docs/UPDATER-P256.md) (in Portuguese).

| Path | Contents |
| --- | --- |
| `src/` | WPF application, SensorHost projects and the update and recovery helper |
| `tests/`, `tools/` | Automated tests, packaging scripts and verification harnesses |
| `distribution/Licencas/` | Third-party license and notice texts, bundled in the portable ZIP |
| `docs/` | Portuguese README, release notes, licensing and design notes, screenshots |

Suggestions, bug reports and community contributions are welcome: see the [contribution guide](CONTRIBUTING.md), and remove personal data from logs and screenshots before attaching them.

## Official links

- [Official site](https://wincoremanager.pages.dev)
- [Repository](https://github.com/rsehenth/WinCore-Manager)
- [Releases and downloads](https://github.com/rsehenth/WinCore-Manager/releases)
- [Issues](https://github.com/rsehenth/WinCore-Manager/issues)
- [Security policy](SECURITY.md)
- [Changelog](CHANGELOG.md)

## License

The combined WinCore Manager application is distributed under the [GNU General Public License version 3](LICENSE). Each release provides the matching source ZIP next to the installer and the portable ZIP. Third-party components keep their own notices and license terms; the full texts are in [`distribution/Licencas/`](distribution/Licencas/). See [distribution and source instructions](docs/LICENSING.md), [third-party notices](THIRD-PARTY-NOTICES.md) and the [original MIT notice](distribution/Licencas/LICENSE-WinCore-Original-MIT.txt) for earlier WinCore code.

### Third-party trademarks and software

WinCore Manager is a free, independent, non-commercial project. Third-party names, trademarks, logos and software belong to their respective owners and are shown only for identification and reference.

WinCore Manager claims no ownership, official representation, sponsorship or affiliation with the developers of the products shown.

Third-party software remains subject to its own licenses and terms of use.

## Author

Created by [Lucas Sehnem](https://github.com/rsehenth).
