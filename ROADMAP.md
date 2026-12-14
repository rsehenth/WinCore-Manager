# WinCore Manager — Public Roadmap

This roadmap describes the current release, the planned `1.0.1` maintenance update, and longer-term goals for users. Priorities may adjust based on testing, technical constraints, and community feedback, and no release dates or third-party approvals are promised.

## Current version (`v1.0.0`)

Available now on the [official Releases page](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0) as an x64 Windows installer (`setup.exe`), a portable ZIP, and a matching source archive:

- **Dashboard:** live CPU, memory, GPU, and system drive gauges, Windows status, drive health, recent activity, and performance summary.
- **Updates:** supervised batch application updates via WinGet with queue review, live download/install progress, and interrupted-queue recovery.
- **Driver Updater:** Windows Update driver inspection, OEM driver package export backup, and confirmed installation.
- **Maintenance:** supervised SFC, DISM, CHKDSK `/scan`, DNS flush, Disk Health summary, and read-only Windows Events viewer.
- **Advanced Uninstaller:** program listing, optional leftover investigation, verifiable Registry backups, quarantine, and recovery.
- **Startup, Cleanup & Tweaks:** startup item management, category cleanup, Advanced Space Analysis (with SHA-256 duplicate confirmation), and reversible Windows tweaks.
- **Privacy & Security:** privacy policy controls, security status overview, and Windows Services inspector.
- **My Computer, Sensors, Process Monitor & Widget:** hardware inventory, drive/GPU/CPU telemetry, process management, and floating desktop widget.
- **Benchmark & App Center:** WinCore Score (WCS-1) benchmarks, thermal-protected CPU/GPU stress tests, and 75 curated apps.
- **Trilingual & themed UI:** English (United States), Português (Brasil), and Español, in Light, Dark, and Windows High Contrast modes.

## Next update — `1.0.1` (in development)

Planned refinements for the next maintenance release:

- Better failure diagnostics in **Updates** (clearer error explanations and safe detail copying).
- Better **Disk Health** presentation across Maintenance and Sensors (including explicit indication when a drive does not report remaining life percentage).
- **Process Monitor** refinements (live total RAM usage indicator and clearer process details toggle).
- Fix for the **App Center** History empty-state message visibility.
- Redesigned **Updates** batch review window with clearer visual hierarchy.
- Repository documentation, issue/PR templates, and community structure improvements.

## Future goals

- **WinGet catalog distribution:** prepare packaging for submission under the intended package identifier `br.WinCoreManager`. **Status:** not yet available in the WinGet catalog; submission and approval occur after preparation and review.
- **Authenticode code signing:** evaluate and pursue code signing (such as SignPath Foundation or an equivalent certificate path), **dependent on eligibility and third-party approval**.
- **Continuous stability improvements:** strengthen automated test reliability, CI stability, and hardware/Windows edge-case handling.
- **User-feedback refinements:** prioritize usability, diagnostics, and maintenance improvements informed by real-world community feedback.
