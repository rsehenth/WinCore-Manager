# Documentation Index — WinCore Manager

This index organizes user guides, security/licensing references, technical documentation, release notes, and historical validation records without altering repository paths referenced by scripts and tests.

## User documentation

- [README (English)](../README.md) — Product overview, download, verification, features, requirements, and build guide.
- [README (Português - Brasil)](README.pt-BR.md) — Apresentação completa em português.
- [Public Roadmap](../ROADMAP.md) — Current release (`v1.1.0`), distribution/community status, and future goals.
- [Changelog](../CHANGELOG.md) — Version-by-version summary of changes and limitations.
- [Support](../SUPPORT.md) — Help channels, bug reporting rules, and privacy checklist.
- [Recovery Guide (PT / EN / ES)](../tasks/RECUPERACAO-RECOVERY.md) — Portable update rollback and `WinCoreManager.Recover.exe` instructions (bundled in portable distributions).
- [v1.1.0 Release Notes](releases/v1.1.0.md), [v1.0.2 Release Notes](releases/v1.0.2.md), [v1.0.1 Release Notes](releases/v1.0.1.md) and [v1.0.0 Release Notes](releases/v1.0.0.md) — Release notes for the official stable releases.
- [Benchmark Methodology (`WCS-1`)](BENCHMARK.md) — Scoring, stress-test thermal protection, and benchmark design (Portuguese).

## Security, signing, and licensing

- [Security Policy](../SECURITY.md) — Responsible disclosure and GitHub private vulnerability reporting.
- [Verify a Release](../CODE_SIGNING.md) — Public instructions for checking SHA-256, release signatures, and build provenance.
- [Code Signing & SmartScreen](SIGNING.md) — Why SmartScreen warns on unsigned binaries and the Authenticode signing pipeline (Portuguese).
- [Updater P-256 Verification](UPDATER-P256.md) — ECDSA P-256 package/manifest signing and custody workflow (Portuguese).
- [Licensing & Distribution](LICENSING.md) — GPLv3 compliance and corresponding source package rules.
- [Third-Party Notices](../THIRD-PARTY-NOTICES.md) — Upstream libraries, versions, and licenses (plus full texts in [`../distribution/Licencas/`](../distribution/Licencas/)).
- [License (GPL-3.0)](../LICENSE) — Combined application license.

## Community and governance

- [Contributing](../CONTRIBUTING.md) — Branching, localization sync (`Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx`), fixture-only tests, and PR guidelines.
- [Code of Conduct](../CODE_OF_CONDUCT.md) — Community standards and enforcement.

## Technical and design documentation

- [Nebula Design System](design/NEBULA-DESIGN-SYSTEM.md) — Theme tokens, typography, spacing, and UI component rules.
- [Nebula Asset Map](design/NEBULA-ASSET-MAP.md) — Asset inventory and mapping.
- [Functional UI Contracts](integration/FUNCTIONAL-UI-CONTRACTS.md) — UI integration contracts and [fixtures](integration/FUNCTIONAL-UI-FIXTURES.json).
- [Nebula Feature UI Spec](integration/NEBULA-FEATURE-UI-SPEC.md) — UI specification for feature modules.
- [Release Menu Automation](RELEASE-MENU.md) — Official release menu checks and signing gate (`Release-WinCore.cmd`).
- [Benchmark Calibration](BENCHMARK-CALIBRACAO.md) & [Hardware Index Estimate](BENCHMARK-ESTIMATIVA.md) — Experimental WCS-2 calibration data in [`benchmark/wcs2/`](benchmark/wcs2/).
- [App Center Expansion](APPCENTER-EXPANSAO.md), [Local Logos](APPCENTER-ICONES-LOCAIS.md) & [App Icons](ICONES-APLICATIVOS.md) — Catalog expansion and icon resolution notes.
- [RC.18 Privacy & Services Matrix](rc18-privacy-services.md) — Privacy and Windows services validation notes.

## Release notes & historical planning/stage logs

- **Official release notes:** [`releases/`](releases/) (`v1.1.0.md`, `v1.0.2.md`, `v1.0.1.md`, `v1.0.0.md` and release candidates `v1.0.0-rc.16.md` – `v1.0.0-rc.27.md`).
- **1.0.1 internal planning & stage reports:** [1.0.1 Roadmap](stable-1.0.1-roadmap.md), [1.0.1 Backlog](stable-1.0.1-backlog.md), [Etapas 01–02](stable-1.0.1-etapa01-02-atualizacoes-smart.md), [Etapas 03–04](stable-1.0.1-etapa03-04-processos-historico.md), [Etapa 05](stable-1.0.1-etapa05-revisar-selecao.md), [Etapa 05B](stable-1.0.1-etapa05B-visibilidade-comunidade.md), [Etapa 05C](stable-1.0.1-etapa05C-seguranca-winget-ci.md), [Etapa 06](stable-1.0.1-etapa06-integracao-validacao.md), [Etapa 08B](stable-1.0.1-etapa08B-distribuicao-visibilidade.md).
- **1.0.0 & Post-RC.26 historical records:** `stable-1.0.0-*.md` and `post-rc26-*.md` files preserved in `docs/` for traceability.
- **Local verification evidence:** Build logs, `.trx` test runs, and raw capture artifacts are kept strictly outside Git in local evidence folders (`D:\Testes\WinCoreManager-Evidence\...`).
