English | [Português (Brasil)](docs/README.pt-BR.md)

<p align="center">
  <img src="src/WinCoreManager/Assets/logo.png" alt="WinCore Manager logo" width="140">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">Supervised maintenance and diagnostics for Windows 10 and 11, in one portable app.</p>

WinCore Manager brings application and driver updates, system repair, uninstalling, startup, cleanup, Windows settings and hardware information into a single window. It reads first, shows what it found and asks for confirmation before it changes anything. It is written in C# with WPF on .NET 10.

**Status: release candidate, not a stable release.** The latest published pre-release is [v1.0.0-rc.14](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0-rc.14). The source tree now carries version 1.0.0-rc.16 — prepared, not yet published — with changes that are **not in that download**: the new visual identity, updater hardening and safer removal of ProgramData leftovers. Read [Known limitations](#known-limitations) before using it.

**Contents:** [Screenshots](#screenshots), [Features](#features), [Installation](#portable-installation), [Requirements](#system-requirements), [Security](#security-and-permissions), [App updates](#updating-wincore-manager), [Languages and themes](#languages-and-themes), [Limitations](#known-limitations), [Build](#build-from-source), [License](#license), [Author](#author)

## Screenshots

Real captures of the application built from this source tree (not of the published rc.14 download), running on Windows 11 without administrator rights. Hardware, drive and installed-app names are covered with solid bars. Select an image to see it at full size.

![Dashboard with CPU, memory, GPU and disk gauges, Windows status and shortcuts (Dark theme)](docs/assets/screenshots/dashboard-dark.png)

<table>
  <tr>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/dashboard-light.png"><img src="docs/assets/screenshots/dashboard-light.png" alt="Dashboard in the Light theme"></a><br><b>Dashboard (Light)</b></td>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/cleanup-light.png"><img src="docs/assets/screenshots/cleanup-light.png" alt="Cleanup page with disk usage and the size of each cleanup category"></a><br><b>Cleanup</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/maintenance-dark.png"><img src="docs/assets/screenshots/maintenance-dark.png" alt="Maintenance page with Full Repair, SFC, DISM, CHKDSK, DNS and drive health"></a><br><b>Maintenance</b></td>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/uninstaller-light.png"><img src="docs/assets/screenshots/uninstaller-light.png" alt="Uninstaller with summary cards and the installed app table"></a><br><b>Uninstaller</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/startup-light.png"><img src="docs/assets/screenshots/startup-light.png" alt="Startup page with entry counts, sources and on/off switches"></a><br><b>Startup</b></td>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/updates-dark.png"><img src="docs/assets/screenshots/updates-dark.png" alt="Updates page with the list of available WinGet updates and the log"></a><br><b>Updates</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/app-center-dark.png"><img src="docs/assets/screenshots/app-center-dark.png" alt="App Center with recommended apps, categories and the selection panel"></a><br><b>App Center</b></td>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/tweaks-light.png"><img src="docs/assets/screenshots/tweaks-light.png" alt="Tweaks page with power and File Explorer settings"></a><br><b>Tweaks</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/computer-light.png"><img src="docs/assets/screenshots/computer-light.png" alt="My Computer with summary cards and expandable hardware categories"></a><br><b>My Computer</b></td>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/settings-dark.png"><img src="docs/assets/screenshots/settings-dark.png" alt="Settings with theme, language and WinCore updates"></a><br><b>Settings</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="docs/assets/screenshots/about-light.png"><img src="docs/assets/screenshots/about-light.png" alt="About page with the application identity and feature list"></a><br><b>About</b></td>
    <td width="50%" valign="top" align="center"><img src="docs/assets/screenshots/splash-light.png" alt="Splash screen in the Light theme" width="300"><br><img src="docs/assets/screenshots/splash-dark.png" alt="Splash screen in the Dark theme" width="300"><br><b>Splash screen</b></td>
  </tr>
</table>

## Features

### Dashboard

Live gauges for CPU, memory, GPU and system drive usage, Windows edition and activation status, a hardware summary, drive health, recent activity and shortcuts to the main areas.

### Updates

- Finds application updates through WinGet, with summary cards, a filter and a log.
- You review the selected queue before it starts and follow each package, with the current phase and diagnostics on failure.
- Updates can be hidden, and interrupted operations have supervised recovery.

### Driver Updater

- Lists installed drivers and connected devices.
- Queries Windows Update only when you select **Check for updates**. Windows Update is the single source; WinCore keeps no driver catalog.
- Separates offers from installable updates and explains why an offer cannot be selected.
- Exports third-party (OEM) driver packages as a backup.
- Installs selected updates after confirmation, with administrator rights: it exports the applicable OEM packages, requests a restore point when Windows allows it and checks the installed version.

### Maintenance

- SFC VerifyOnly and Scannow, DISM CheckHealth, ScanHealth and RestoreHealth, CHKDSK `/scan` and DNS cache flush, each after confirmation and with administrator rights.
- **Full Repair** runs DISM RestoreHealth and then SFC Scannow if DISM succeeds.
- Cancellation is reported at once, with a wait counter. Checks stop; a repair is interrupted only after you confirm an explicit warning, and only the process WinCore started is ended. A step that cannot be interrupted safely finishes, and no further step starts.
- Drive health with SMART or NVMe data where Windows exposes it.

### Uninstaller

- Lists installed programs, with technical components kept apart, and runs their own uninstallers one at a time.
- Verifies the Registry and Windows Installer context. For machine-wide executable uninstallers it checks Windows permissions on the file and its folder, and ties your confirmation to the file's digest. Entries that fail these checks stay blocked.
- Looks for leftovers afterwards. Eligible files go to quarantine and eligible Registry keys are backed up before removal.
- Eligible leftover folders in ProgramData can be sent to the Recycle Bin one at a time (supervised): WinCore checks path, ownership and contents again, never falls back to permanent deletion, and asks again after elevation. See the [restore limitation](#known-limitations).
- Has a separate view for removing eligible optional Windows apps.

### Startup

Shows Registry Run entries, Startup folder shortcuts, scheduled tasks and Store app startup tasks. Eligible entries can be turned off and back on. Others are read only or open in Windows. Entries that affect all users need administrator rights.

### Cleanup and space analysis

- Measures temporary files and caches by category (Windows, browsers, applications, development tools), shows a preview and removes only what you select and confirm.
- Handles the Recycle Bin and opens Windows Disk Cleanup.
- **Advanced Space Analysis** scans a drive or folder, ranks and maps space use, and can confirm duplicate files by SHA-256 for you to review.

### Tweaks

Power plan, display and sleep timeouts, File Explorer options for file extensions and hidden items, System Restore information and a shortcut to Windows performance options. Changes made here can be undone where the page offers it.

### Privacy & Security

- Seven Windows privacy policies: advertising ID, optional diagnostic data, tailored experiences, Windows tips, feedback requests, writing personalization and clipboard sync. Changing them requires administrator rights and each change can be undone.
- Reads Microsoft Defender, SmartScreen, firewall and UAC status without changing them.

### My Computer

Windows and hardware inventory: processor, graphics, memory, storage, motherboard and firmware, network, displays and more. Browse it by category or as a persistent, expandable **Full list**.

### Sensors

- Processor utilization and clock, memory use, and drive health and temperatures.
- NVIDIA temperature, clocks, power, video memory and fans where the driver reports them, and GPU utilization from Windows.
- CPU temperature on supported Intel processors only when WinCore runs as administrator and the [PawnIO](https://pawnio.eu/) 2.2 or later driver is already installed. Unavailable readings are shown as unavailable.

### App Center

- 30 recommended apps by category. Many install directly through WinGet or the Microsoft Store; the others link to the publisher.
- Searches the `winget` and `msstore` sources by name or exact ID.
- Checks which apps are already installed only when you select **Check installed**.
- Multiple selection, saved kits, install queue and history. You review the list before anything starts.
- Can enable .NET Framework 3.5 through Windows servicing on supported builds.

### History, Settings and About

A searchable local record of operations and results, with configurable retention. Settings cover theme, language, restarting as administrator, WinCore updates and where data is stored. About shows the version and a short description of each area.

## Portable installation

WinCore Manager is distributed as a self-contained Windows x64 portable ZIP. There is no installer.

1. From the [releases page](https://github.com/rsehenth/WinCore-Manager/releases), download `WinCoreManager-<version>-win-x64-portable.zip` and `SHA256SUMS.txt`.
2. Compare the hash with the line for that file in `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\WinCoreManager-*-win-x64-portable.zip -Algorithm SHA256
   ```

3. Extract it into a **new folder you can write to**, for example `D:\Apps\WinCoreManager`. Do not extract into `%ProgramFiles%` or over an older copy.
4. Open `WinCoreManager\WinCoreManager.exe`. Starting the app does not request administrator rights.

The binaries are not Authenticode-signed, so Windows SmartScreen may warn about an unknown publisher. This is a reputation warning, not a malware detection: see [docs/SIGNING.md](docs/SIGNING.md) for exactly what it is, how releases get signed, and how to verify a download yourself.

### Moving from an older version

Builds up to `0.2.0-rc.5` need one manual migration.

**From an older portable copy:** close the app, extract the new ZIP into a new folder, then copy `settings.json` and the whole `Data\` folder into the new `WinCoreManager\` folder. Leave the new binaries and `WinCoreManager.package.sha256*` files untouched. Check your history and preferences before deleting the old folder.

**From the old `0.2.0-rc.5` installer:**

1. Close the app and extract the new ZIP into a new folder, outside the installation folders.
2. Copy `%LOCALAPPDATA%\WinCoreManager\settings.json` next to `WinCoreManager.exe` and set `"PortableMode": true` in it.
3. Copy `history.db` (with `history.db-wal` and `history.db-shm` if present), `Quarantine\`, `AppKits\` and `AppIconCache\` into `WinCoreManager\Data\`.
4. Leave the other backups where they are; the portable app keeps using them. After checking the new copy, uninstall the old entry and choose **No** if asked to delete `%LOCALAPPDATA%\WinCoreManager`.

## System requirements

- Windows 10 or 11, 64-bit (x64).
- No .NET installation: the runtime is included in the ZIP.
- [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Microsoft App Installer) 1.12.470 or later for Updates and App Center installations.
- Administrator rights for maintenance, device-wide policies, driver backup and installation, and entries that affect all users.

## Security and permissions

- The app starts with your current permissions. When something needs more, it says so and Windows asks through UAC. The Dashboard and Settings can restart it as administrator.
- Operations that change the system ask for confirmation. Windows policy can still block them.
- In an administrator session, WinGet runs under your standard desktop account when Windows can provide it, and otherwise in the elevated context.
- The optional **SensorHost** service, meant for CPU and motherboard temperatures without elevating the app, cannot be installed in this version: its setup requires a production Authenticode signature.
- Two different signatures are involved. **P-256** is WinCore's own signature, used by the app to authenticate its update packages. **Authenticode** is the Windows publisher signature. Neither is present in the binaries published so far.
- There is no account and no telemetry. The app uses the network for its own update check (which you can turn off), WinGet, Windows Update driver searches, app icons and the links you open.

| Data | Location |
| --- | --- |
| Preferences (`settings.json`) | Beside `WinCoreManager.exe` in portable mode (the ZIP default), otherwise `%LOCALAPPDATA%\WinCoreManager` |
| History, quarantine, kits and icon cache | `Data\` beside the executable, or `%LOCALAPPDATA%\WinCoreManager` outside portable mode |
| Leftover folders on their way to the Recycle Bin | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevated) or `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Update staging and recovery | `.wincore-update\` and `Recovery\` in the application folder |
| Interrupted WinGet operations, and startup, privacy, tweak and sensor backups | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` and, for machine-wide changes, `%ProgramFiles%` |

Report vulnerabilities as described in the [security policy](SECURITY.md).

## Updating WinCore Manager

- WinCore checks the official GitHub Releases at startup (optional) or when you ask, on the Stable or Prerelease channel. A publisher-pinned copy prefers a compatible signed offer; otherwise it offers a compatible Windows x64 portable ZIP. Nothing is applied without your confirmation.
- Applying an update inside the app requires all of the following: a build that carries the publisher's ECDSA P-256 public key, a signed package manifest in your copy, a `.zip.sig` signature on the release, and a session without administrator rights.
- When they are met, the ZIP size, SHA-256, signature and manifest are verified, the current files are backed up and replaced, and the app restarts. A failed update is rolled back, including when the new version does not open its main window, and `Recovery\WinCoreManager.Recover.exe` handles interrupted ones ([recovery guide, in Portuguese](tasks/RECUPERACAO-RECOVERY.md)). Your settings and `Data\` are kept. The recovery helper is checked against a publisher-signed declaration before it is relied on.
- **The published 1.0.0-rc.14 cannot install updates by itself.** It detects newer versions, and **Download ZIP** in Settings saves the package to a folder you choose, with real download progress and a cancel button. You install it by extracting it yourself. In an administrator session the download button is not offered.
- The size and SHA-256 of that download are checked against the metadata GitHub reports. This is an integrity check, not a publisher signature: it does not prove who built the file.
- There is no public P-256-signed release yet. The release gate accepts signed publication only for a tag-coherent version (`X.Y.Z` or `X.Y.Z-rc.N`), and requires the production P-256 signing identity and its approved fingerprint.
- Future authenticated releases will carry the public P-256 key in the app and signed ZIPs and manifests. After one manual migration to such a build, later versions can be installed from inside the app, after you confirm.

## Languages and themes

- English (United States) and Portuguese (Brazil), switched immediately in Settings.
- Light (default) and Dark themes. The app also follows Windows high contrast mode.
- A splash screen with the WinCore logo shows start-up progress in your theme and language while the main window loads.

## Known limitations

- Release candidate; the publicly released Windows binaries do not have Authenticode signatures.
- In-app update installation requires an authenticated build and signed releases.
- Version `0.2.0-rc.5` checks only stable releases and has no signed manifest, so moving from it is manual.
- SensorHost setup is blocked. Motherboard temperatures are not shown, and CPU temperature needs the conditions described in [Sensors](#sensors).
- Validation relies on automated tests and checks on a real PC. Driver installation, app installation, real uninstalls, startup changes and repairs have not been signed off across physical hardware. Keep a backup or restore point.
- Leftover folders go to the Recycle Bin from a protected staging folder. After that, Explorer's **Restore** puts the folder back in the staging folder, not in its original ProgramData location. Move it back by hand if you need it there.
- A driver restore point depends on Windows accepting the request.
- Readings and available actions vary with hardware, drivers, Windows edition and policy.

## Build from source

You need Windows, the .NET SDK version pinned in [global.json](global.json) and, for the release script, the Visual C++ build tools (native AOT helper).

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

Build the portable ZIP, the corresponding source ZIP and `SHA256SUMS.txt`:

```powershell
.\tools\New-PortableRelease.ps1
```

For an authenticated release with an external P-256 signer (the private key stays outside the repository):

```powershell
.\tools\New-PortableRelease.ps1 -PublishedBuild `
  -PortablePublicKeyFile $PublicKeySpkiBase64Path `
  -PortableSigner $ExternalP256SignerPath -ApprovedSpkiSha256 $ApprovedSpkiSha256
```

Signed publication is subject to `tools/Assert-ReleaseGate.ps1` and the release checks. `-PublishedBuild` requires P-256 signing and the approved SPKI SHA-256 fingerprint (`-ApprovedSpkiSha256`). It checks the clean checkout, official `main` and the exact commit's `ci.yml` push run before and after the build. The publication script checks the sources against that commit, verifies the signed portable ZIP and its Published build metadata, and requires the local and remote tag to resolve to the same commit before publication. See the [P-256 release guide](docs/UPDATER-P256.md).

| Path | Contents |
| --- | --- |
| `src/` | WPF application, SensorHost projects and the update and recovery helper |
| `tests/`, `tools/` | Automated tests, packaging scripts and verification harnesses |
| `distribution/Licencas/` | License texts bundled in the portable ZIP |
| `docs/` | Portuguese README, licensing and design notes, screenshots |

Contributions and bug reports are welcome. See the [contribution guide](CONTRIBUTING.md) and remove personal data from logs and screenshots before attaching them to an [issue](https://github.com/rsehenth/WinCore-Manager/issues).

## License

The combined WinCore Manager application is distributed under the [GNU General Public License version 3](LICENSE). Each release provides the corresponding source ZIP next to the portable ZIP. Components keep their own notices and terms: see [distribution and source instructions](docs/LICENSING.md), [third-party notices](THIRD-PARTY-NOTICES.md) and the [original MIT notice](LICENSE-WinCore-Original-MIT.txt) for earlier WinCore code. Changes are listed in the [changelog](CHANGELOG.md).

## Author

Created by [Lucas Sehnem](https://github.com/rsehenth).
