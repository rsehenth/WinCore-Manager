English | [Português (Brasil)](docs/README.pt-BR.md)

# WinCore Manager

<img src="src/WinCoreManager/Assets/logo.png" alt="" width="96">

A Windows desktop utility for supervised maintenance: application updates, uninstalling, startup, cleanup, privacy policies, drivers and hardware information in one place. Every change is reviewed before it runs. Built with C#, WPF and .NET 10 for x64 Windows 10 and 11.

**Version 0.2.0-rc.5, a pre-release.** It is unsigned, and some features are not available or not yet validated. Read [Known limitations](#known-limitations) before installing.

**Download:** [Installer](https://github.com/rsehenth/WinCore-Manager/releases/download/v0.2.0-rc.5/WinCoreManager-0.2.0-rc.5-win-x64-setup.exe) · [Portable ZIP](https://github.com/rsehenth/WinCore-Manager/releases/download/v0.2.0-rc.5/WinCoreManager-0.2.0-rc.5-win-x64-portable.zip) · [SHA256SUMS](https://github.com/rsehenth/WinCore-Manager/releases/download/v0.2.0-rc.5/SHA256SUMS.txt) · [All releases](https://github.com/rsehenth/WinCore-Manager/releases)

[Documentation](#features) · [Changelog](CHANGELOG.md) · [Report an issue](https://github.com/rsehenth/WinCore-Manager/issues) · [License](LICENSE)

## Screenshots

These show this version with demonstration data. Hardware, drivers, apps and readings are fictitious, not measurements of a real PC.

![Dashboard with usage gauges, Windows status, drive health and recent activity](docs/assets/screenshots/dashboard.png)

| App Center | Driver Updater |
| --- | --- |
| ![App Center with WinGet search results and two selected apps](docs/assets/screenshots/app-center.png) | ![Driver Updater listing installed devices](docs/assets/screenshots/drivers.png) |
| **Privacy & Security** | **My Computer** |
| ![Privacy policies with their current state](docs/assets/screenshots/privacy-security.png) | ![Hardware summary and inventory sections](docs/assets/screenshots/my-computer.png) |
| **Sensors** | **Settings, Advanced features** |
| ![Sensor cards for processor, memory, graphics card and drives](docs/assets/screenshots/sensors.png) | ![Advanced features card showing standard monitoring](docs/assets/screenshots/advanced-features.png) |

## Features

| Area | What it does |
| --- | --- |
| Dashboard | System and maintenance status, usage gauges, drive health and recent activity. |
| WinGet Updates | Finds updates, shows the selected queue for review, tracks each package with diagnostics, and offers supervised recovery of interrupted operations. |
| Maintenance | Runs SFC, DISM (CheckHealth, ScanHealth, RestoreHealth), CHKDSK `/scan` and DNS cache flush after confirmation. |
| Uninstaller | Lists installed programs and runs their uninstallers one at a time. Looks for leftovers; eligible files go to quarantine and eligible Registry keys are backed up first. |
| Windows Apps | Removes eligible optional Windows apps for the current user. Protected packages stay blocked. |
| Startup Manager | Shows Run entries, Startup folder shortcuts, scheduled tasks and Store app tasks. Eligible entries can be disabled and restored; others are read only. |
| Cleanup | Previews temporary files and caches by group and removes the ones you confirm. |
| Advanced Disk Analysis | Scans drives or a folder, ranks and maps space use, and confirms duplicate files by SHA-256. |
| Tweaks | A small set of power and File Explorer settings, with undo where available. |
| My Computer | Windows and hardware inventory. |
| Hardware Monitoring | CPU, memory and disk activity, GPU readings your driver exposes, and SATA/NVMe drive health. |
| App Center 2.0 | Recommended apps and dynamic WinGet search (`winget` and `msstore`) by name or exact ID, multiple selection, saved kits, queue and history. |
| Privacy & Security | Shows and applies eight Windows privacy policies with undo, and reads Defender, SmartScreen, firewall and UAC status without changing them. |
| Driver Updater | Lists installed drivers, searches Windows Update for newer ones and exports third-party driver packages as backup. It does not install drivers in this release. |
| History | A searchable local record of operations and results, with configurable retention. |
| Advanced Setup | A first-run choice and a Settings card for the optional monitoring component. Installation of that component is blocked in this release. |
| Interface | Dark (default), light and high contrast themes. English (United States) and Portuguese (Brazil). |

## Installation

Download from the [release page](https://github.com/rsehenth/WinCore-Manager/releases) and compare the SHA-256 with `SHA256SUMS.txt`:

```powershell
Get-FileHash .\WinCoreManager-0.2.0-rc.5-win-x64-setup.exe -Algorithm SHA256
```

The files are not code-signed, so SmartScreen and the User Account Control prompt show an unknown publisher.

**Installer.** Choose *only for me* (default folder `%LOCALAPPDATA%\Programs\WinCore Manager`, no administrator prompt) or *all users* (default `%ProgramFiles%\WinCore Manager`, asks for administrator approval). You can pick another folder; for an all-users installation outside Program Files the installer warns that standard users may be able to modify the program. Start menu and desktop shortcuts are optional. Running a newer installer updates the existing installation.

Uninstalling removes the program files and keeps your settings, history and backups. A per-user uninstall asks whether to delete `%LOCALAPPDATA%\WinCoreManager` as well; the default answer is no.

**Portable.** Extract the ZIP into a new folder you can write to and open `WinCoreManager\WinCoreManager.exe`.

### Installer or portable

| | Installer | Portable ZIP |
| --- | --- | --- |
| Where preferences and history live | `%LOCALAPPDATA%\WinCoreManager` | `settings.json` and `Data\` beside the executable |
| Shortcuts and uninstall entry | Yes | No |
| How to update | Run the newer installer | Extract the newer ZIP elsewhere, then move your data ([guide, Portuguese](tasks/RECUPERACAO-RECOVERY.md)) |
| Update and Recovery tools | Not included | Included |

Some data lives in your Windows profile in both cases; see [Privacy and security](#privacy-and-security).

## Advanced features and permissions

WinCore Manager starts as a standard user and never elevates its own interface. Individual actions that need administrator rights ask for it or tell you to reopen the app as administrator (privacy policies and driver export work that way).

The optional **SensorHost** component is meant to add CPU and motherboard temperatures through an on-demand Windows service. **It cannot be installed in this release:** the helper binaries have no production Authenticode signature and the administrative gate is closed at build time. The installer and the first run let you choose, say so plainly, and install no service or driver. The choice stays available in Settings.

When a signed build enables it, it will also need the machine-wide .NET 10 Runtime x64 and the [PawnIO](https://pawnio.eu/) driver, both installed by you. WinCore Manager does not install either.

## System requirements

- Windows 10 or 11, x64.
- The application includes its own .NET runtime.
- [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Microsoft App Installer) for Updates and App Center. Installing from App Center needs WinGet 1.12.470 or newer.

## Known limitations

- Unsigned pre-release.
- SensorHost cannot be installed, so **CPU Package temperature is not shown**. Version 0.2.0-rc.4 could show it from an elevated session with PawnIO. The new service's temperature readings have not been validated on physical hardware.
- Driver installation is disabled.
- Installing applications through App Center, including cancel and recovery, has not been validated end to end.
- The installer is new in this version. Its install, upgrade and uninstall paths have not yet been tested on a clean system.
- Not validated: SFC, DISM ScanHealth/RestoreHealth and CHKDSK repairs from the app, Recycle Bin and leftover removal, display scaling levels, screen readers, and the practical effect of the privacy policies (only the stored values were checked).
- In-app self-update only looks for stable releases, so it does not offer pre-releases. Update manually.

## Privacy and security

WinCore Manager has no account and sends no telemetry. It goes online to check GitHub for a newer release, and when you use features that rely on WinGet, Windows Update or a link you open.

| Data | Location |
| --- | --- |
| Preferences and SQLite history | `%LOCALAPPDATA%\WinCoreManager` (installed) or beside the executable (portable) |
| WinGet receipts and queue checkpoints | `%LOCALAPPDATA%\WinCoreManager` |
| Quarantine | `Quarantine` in the active data folder |
| Startup backups and tweak journal | `%APPDATA%\WinCoreManager\StartupBackups`, `%LOCALAPPDATA%\WinCoreManager\StartupRunBackups` and `Tweaks`; machine-wide backups under `%ProgramFiles%` |

Report vulnerabilities as described in the [security policy](SECURITY.md).

## Build from source

You need the .NET SDK pinned in [global.json](global.json). From the repository root:

```powershell
dotnet restore WinCoreManager.sln
```

```powershell
dotnet build WinCoreManager.sln -c Release --no-restore
```

```powershell
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

The Windows tests share WPF and language state, so run them in series. Three cross-volume cases need `WINCORE_QUARANTINE_SECOND_VOLUME` set to a local NTFS volume other than the one holding `TEMP`.

The release script builds the portable ZIP, the installer and `SHA256SUMS.txt` from the same binaries. It also needs the Visual C++ build tools and [Inno Setup](https://jrsoftware.org/isinfo.php) 6.7 or newer:

```powershell
.\tools\New-PortableRelease.ps1
```

| Path | Contents |
| --- | --- |
| `src/` | WPF application, SensorHost projects and the update helper |
| `tests/`, `tools/` | Automated tests, packaging scripts and development tools |
| `installer/` | Inno Setup script and artwork |
| `distribution/Licencas/` | Upstream license texts |
| `docs/` | Portuguese README, design notes and screenshots |

## Licenses

Original code is under the [MIT License](LICENSE). Components keep their own licenses: see [third-party notices](THIRD-PARTY-NOTICES.md), [LICENSE-BCUninstaller.txt](LICENSE-BCUninstaller.txt) and [NOTICE-BCUninstaller.md](NOTICE-BCUninstaller.md).

## Contributing

See the [contribution guide](CONTRIBUTING.md). [Issues](https://github.com/rsehenth/WinCore-Manager/issues) with the version, Windows version and steps to reproduce are welcome. Remove personal data from logs and screenshots.

## Credits

Created by [Lucas Sehnem](https://github.com/rsehenth).

- [Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller) by Marcin Szeniak, Apache-2.0.
- [BitBroom](https://github.com/pwnapplehat/BitBroom), MIT.
- [UniGetUI](https://github.com/Devolutions/UniGetUI), MIT.
- [DiskScope](https://github.com/UnstableNT/diskscope), MIT.
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), MPL-2.0.
- [Inno Setup](https://jrsoftware.org/isinfo.php) by Jordan Russell and Martijn Laan, used to build the installer.
