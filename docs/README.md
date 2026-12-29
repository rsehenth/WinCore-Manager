# Documentation Index — WinCore Manager

This index organizes the active user guides, security and verification references, technical documentation, release notes, and licensing records. Paths consumed by scripts, packaging, the application, tests, historical release notes, or the official website are preserved.

## User documentation

- [README (English)](../README.md) — Product overview, download, verification, features, requirements, and build guide.
- [README (Português - Brasil)](README.pt-BR.md) — Apresentação completa em português.
- [Public Roadmap](../ROADMAP.md) — Current release, distribution/community status, and future goals.
- [Changelog](../CHANGELOG.md) — Version-by-version summary of changes and limitations.
- [Support](../SUPPORT.md) — Help channels, bug reporting rules, and privacy checklist.
- [Recovery Guide (PT / EN / ES)](../tasks/RECUPERACAO-RECOVERY.md) — Portable update rollback and `WinCoreManager.Recover.exe` instructions (bundled in portable distributions).
- [Portable Migration Guide](PORTABLE-MIGRATION.md) — Manual migration for portable copies coming from 1.0.1 or earlier (bundled in portable packages as `MIGRACAO-PORTATIL.md`).
- [Release Notes](releases/) — Draft notes for upcoming [`v1.2.0`](releases/v1.2.0.md) (not yet published) and official notes for stable releases [`v1.1.10`](releases/v1.1.10.md), [`v1.1.9`](releases/v1.1.9.md), `v1.1.8`, `v1.1.7`, `v1.1.6`, `v1.1.5`, `v1.1.4`, `v1.1.3`, `v1.1.2`, `v1.1.1`, `v1.1.0`, `v1.0.2`, `v1.0.1`, `v1.0.0`, and release candidates `v1.0.0-rc.16`–`v1.0.0-rc.27`.

## Security, signing, and publication

- [Security Policy](../SECURITY.md) — Responsible disclosure and GitHub private vulnerability reporting.
- [Verify a Release](../CODE_SIGNING.md) — Public instructions for checking SHA-256, release signatures, and build provenance.
- [Code Signing & SmartScreen](SIGNING.md) — SmartScreen reputation warning and the Authenticode signing pipeline.
- [Updater P-256 Verification](UPDATER-P256.md) — ECDSA P-256 package/manifest signing and custody workflow.
- [Privacy and Services](security/PRIVACY-SERVICES.md) — Privacy policy controls, Windows service handling, backups, limits, and mandatory homologation matrix.
- [WinGet and Publication Controls](security/WINGET-PUBLICATION.md) — WinGet manifest contract, ARP/update separation, publication gates, and pending validation.

## Licensing and provenance

- [Licensing & Distribution](LICENSING.md) — GPLv3 compliance and corresponding source package rules.
- [Third-Party Notices](../THIRD-PARTY-NOTICES.md) — Upstream libraries, versions, and licenses (plus full texts in [`../distribution/licenses/`](../distribution/licenses/)).
- [License (GPL-3.0)](../LICENSE) — Combined application license.
- [App Center Icon Provenance](APP-CENTER-LOCAL-ICONS.md) — Local artwork provenance and recorded restrictions.
- [App Center Expansion](APP-CENTER-EXPANSION.md) — Catalog sources, coverage, and icon decisions.
- [Hardware Index Estimate](BENCHMARK-ESTIMATION.md) — Blender Open Data and storage reference sources, extraction criteria, and hashes.

## Technical and engineering documentation

- [Advanced Diagnostics engine](FIXMYPC-ENGINE.md) and [hardware diagnosis](HARDWARE-DIAGNOSIS.md) — Sources, rules, limits and confirmation contract.
- [Architecture and Technical Contracts](engineering/ARCHITECTURE.md) — Distribution, update/recovery, data paths, release assets, and contract boundaries.
- [Residue, Quarantine, and Recovery](engineering/RESIDUE-RECOVERY.md) — KTM, registry, ProgramData/ACL, cross-volume quarantine, backup/receipt states, and native validation limits.
- [Network & Internet](engineering/NETWORK-DIAGNOSTICS.md) — DNS benchmark, network scanner, diagnostics, transport validation, limits, and speed-test decisions.
- [Benchmark Methodology (`WCS-1`)](BENCHMARK.md) — Scoring, stress-test thermal protection, and benchmark design (Portuguese).
- [Benchmark Calibration (`WCS-2`)](BENCHMARK-CALIBRATION.md) — Experimental calibration protocol, results, and limits (Portuguese).
- [WCS-2 Checksum Manifest](benchmark/wcs2/CHECKSUMS.sha256) — SHA-256 of the 22 archived raw calibration files.
- [Nebula Design System](design/NEBULA-DESIGN-SYSTEM.md) — Theme tokens, typography, spacing, and UI component rules.
- [Nebula Asset Map](design/NEBULA-ASSET-MAP.md) — Asset inventory and mapping.
- [Functional UI Contracts](integration/FUNCTIONAL-UI-CONTRACTS.md) — UI integration contracts and [fixtures](integration/FUNCTIONAL-UI-FIXTURES.json).
- [App Icon Resolution](APPLICATION-ICONS.md) — Generic read-only icon resolution and audit guidance.
- [Release Menu Automation](RELEASE-MENU.md) — Official release menu checks and signing gate (`Release-WinCore.cmd`).
- [Distribution SBOM](sbom/README.md) — Inventory scope, generation procedure, and validation rules.

## Community and governance

- [Contributing](../CONTRIBUTING.md) — Branching, localization sync (`Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx`), fixture-only tests, and PR guidelines.
- [Code of Conduct](../CODE_OF_CONDUCT.md) — Community standards and enforcement.
- [Agent Instructions](../AGENTS.md) — Repository rules for defect investigation, release editorial standard, and safety guards.

## Historical records and cleanup policy

- Historical stage reports, completed roadmaps/backlogs, intermediate stage screenshots, and raw WCS-2 calibration files were moved out of the public documentation tree in the 1.1.3 documentation cleanup. Originals are preserved outside Git in the local evidence archive with path, origin commit, SHA-256, and destination manifest (`origin tag v1.1.2`, commit `dca7cd9195fa9ff6cf41db491c6cd8ecaab3d0b1`).
- Git history, tags, commits, and published releases were not rewritten. Historical release notes under [`releases/`](releases/) and `CHANGELOG.md` remain unchanged.
- `docs/rc18-privacy-services.md` remains as a short compatibility page for historical links and anchors; its current content is consolidated in [Privacy and Services](security/PRIVACY-SERVICES.md).
- Local build logs, `.trx` test runs, and raw capture artifacts remain outside Git in local evidence folders.