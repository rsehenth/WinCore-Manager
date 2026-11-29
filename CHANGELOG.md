# Changelog

## 0.2.0-rc.5 - 2026-11-29 (pre-release)

### Added

- Windows installer (Inno Setup) with per-user or all-users installation, choice of folder, optional
  shortcuts and an advanced-features page. It installs no service or driver. The portable ZIP remains.
- App Center 2.0: dynamic WinGet search (`winget` and `msstore`) by name or exact ID, multiple
  selection, application kits, queue and history.
- Privacy & Security page: eight Windows privacy policies with undo (administrator required) and
  read-only Defender, SmartScreen, firewall and UAC status.
- Driver Updater: installed driver inventory, Windows Update search and third-party package export.
  Driver installation is disabled.
- Windows Apps view for eligible optional apps; scheduled tasks and Store app tasks in Startup.
- SensorHost service, protected setup helper and Advanced Setup, with a first-run choice and a
  Settings card. Installation is blocked until the binaries have a production signature.

### Changed

- Dark is now the default theme.
- Refined Nebula interface and better accessibility: names read by assistive technology and switches
  that work through UI Automation.
- **CPU Package temperature now comes only from SensorHost, which cannot be installed in this release,
  so it is not shown.** rc.4 could show it from an elevated session with PawnIO.

### Fixed

- Security, stability and localization defects found in the internal audit, the virtual machine
  validation of the application and the final review, including SensorHost start-up race conditions,
  the .NET runtime prerequisite check, privacy permissions and History sorting.

### Known limitations

- Unsigned build. App Center installation, SensorHost temperatures on physical hardware and driver
  installation are not validated. The installer's install, upgrade and uninstall paths have not been
  tested on a clean system.

*Resumo em português:* primeira versão com instalador do Windows, Central de Apps 2.0, Privacidade e
Segurança, Atualizador de Drivers (sem instalação) e a configuração avançada preparada, porém
bloqueada por falta de assinatura. A temperatura da CPU deixa de aparecer até o SensorHost ser liberado.

## 0.2.0-rc.4 - 2026-11-27 (pre-release)

- Redesigned interface across every page and window, with dark, light and high contrast themes,
  vector icons and decorative art. The light theme remains the default.
- New goat logo as the application icon.
- Dashboard with live CPU, memory, GPU and system drive gauges, compact drive health, recent activity
  and quick links. The gauges reuse the Sensors monitoring session and pause when the window is inactive.
- Intel CPU Package temperature with optional per-core readings through a separately installed PawnIO
  driver, SATA SSD temperature and endurance estimates, and clearer unavailable states.
- The default window is larger (1280 x 820).
- Advanced Space Analysis with a configuration dialog, live file and folder previews, quick discovery,
  SHA-256 duplicate review, sortable rankings and a navigable space map.
- Sensors in the side navigation with drive activity, shared NVMe SMART readings and WDDM utilization
  where available. My Computer retains the hardware inventory and links to Sensors.
- App Center navigation label in both supported languages.
- Smaller self-contained portable ZIP with trimmed standalone update and recovery helpers.

## 0.1.0 - 2026-11-26 (pre-release)

First public version.

- Dashboard, Updates, Maintenance, Uninstaller, Startup, Cleanup, Tweaks, My Computer, Essentials, History, Settings and About.
- Application updates through WinGet with supervision, hidden updates and supervised recovery of interrupted operations.
- Leftover scan with backup before removal.
- Light and Dark themes; English (US) and Portuguese (Brazil).
- Portable, self-contained Windows x64 package with an independent Recovery assistant.
- Local operation history stored in SQLite.

In-app self-update is not enabled in this version.
