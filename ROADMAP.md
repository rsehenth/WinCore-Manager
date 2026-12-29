# WinCore Manager — Public Roadmap

This roadmap describes the current release, distribution and community status, and longer-term goals for users. Priorities may adjust based on testing, technical constraints, and community feedback, and no release dates or third-party approvals are promised.

## Current version (`v1.2.0`)

Available now on the [official Releases page](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.2.0) as an x64 Windows installer (`setup.exe`), a portable ZIP, and a matching source archive. The release keeps the same eight-artifact distribution contract, including `SHA256SUMS.txt`, the signed distribution manifest and detached `.sig` signatures.

The changes in each version are listed in the [changelog](CHANGELOG.md).

### Maintenance improvements in `1.0.1`

- **Updates:** a failed attempt can open diagnostics from the current batch or history; diagnostics identify the source of return codes and let users copy the relevant details.
- **Disk Health:** Maintenance and Advanced Sensors distinguish SMART condition from remaining life and display the latter when the drive reports a documented value.
- **Process Monitor:** total RAM usage is shown in real time and the process details expander is easier to find.
- **App Center:** the complete empty-history message is shown.
- **Review Selection:** app names, identifiers and current and target versions are presented in a scrollable list before updates are applied.
- **Documentation and community:** public roadmap, contribution and support guides, issue/PR templates, and download-verification instructions.
- **Verification:** official `1.0.1` SHA-256 checksums and ECDSA P-256 signatures were verified, and the binary commit matches `12438c2c372f899ee7cf011e13cf9d6421b77c4e`.

### Core capabilities (since `1.0.0`)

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

## Distribution, community and trust status

- **WinGet catalog:** package identifier `br.WinCoreManager` version `1.2.0` is submitted to [`microsoft/winget-pkgs`](https://github.com/microsoft/winget-pkgs/pull/506295) (the pull request was opened with `1.0.1` and updated on 2026-12-29). **Status:** open pull request; the Contributor License Agreement is signed and catalog review is pending. WinCore Manager is **not yet available in the official WinGet catalog**.
- **VirusTotal:** public SHA-256 lookups on 2026-12-14 returned no existing analysis for the `1.0.1` binaries. With owner authorization, `WinCoreManager.exe` and `WinCoreManager.dll` were registered, but analysis could not complete because the service required reCAPTCHA; the remaining public files await manual/API upload. No vendor detections were produced; VirusTotal results are not a certification or a guarantee of safety.
- **Official website:** [`https://wincoremanager.pages.dev/`](https://wincoremanager.pages.dev/) — updated and live for `1.0.1`, with production indexation enabled and verified, previews kept `noindex`, and canonical, hreflang, `robots.txt`, `sitemap.xml` and `llms.txt` validated publicly.
- **Community:** GitHub Discussions is enabled alongside Issues, Support, Contributing, Code of Conduct, issue/PR templates and this public roadmap. Bug reports, ideas and questions use those official channels.
- **Package signing:** releases use the project's ECDSA P-256 signature on packages and the distribution manifest. Windows Authenticode and SignPath remain future goals with no implementation date, subject to third-party eligibility and approval.

## Future goals

- **Continuous stability improvements:** strengthen automated test reliability, CI stability, and hardware/Windows edge-case handling.
- **User-feedback refinements:** prioritize usability, diagnostics, and maintenance improvements informed by real-world community feedback.
- **Authenticode / SignPath code signing:** future goal with no implementation date.
