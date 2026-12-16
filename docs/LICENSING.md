# WinCore Manager: licensing and distribution

The combined WinCore Manager application is distributed under GNU GPL version 3 (`LICENSE`). Both Windows binary distributions carry the license and component notices (`Licencas\`, plus the Bulk Crap Uninstaller files in the application root). Offer the matching `WinCoreManager-<version>-source.zip` alongside the portable ZIP and installer EXE through the same download channel. `SHA256SUMS.txt` identifies all three files.

## Components and corresponding source

In the repository and source ZIP, the license and notice files named below are in `distribution/Licencas/`; the main `LICENSE` stays at the root.

- The Windows driver inventory and the driver eligibility and presentation logic include code adapted from StellarHub under GPLv3. The App Center and application icon service also reuse adaptations from StellarHub. `NOTICE-StellarHub.md` lists source paths and the upstream revision; `distribution/Licencas/StellarHub.LICENSE.txt` (packaged as `Licencas\StellarHub.LICENSE.txt`) contains its license text.
- The uninstaller incorporates Apache-2.0 adaptations from Bulk Crap Uninstaller. `NOTICE-BCUninstaller.md` identifies the changed files and preserves upstream attribution. `LICENSE-BCUninstaller.txt` contains the Apache-2.0 text.
- `LICENSE-WinCore-Original-MIT.txt` preserves the license and copyright of original WinCore code previously released under MIT. The combined application is covered by `LICENSE`.
- The corresponding source ZIP includes the WinCore ports in their editable C# and XAML form, build configuration, packaging scripts, tests, recovery and sensor helper sources, assets, the updater signing documentation (`docs/UPDATER-P256.md`) and legal notices. The pinned SDK is in `global.json`. The portable build uses `tools/New-PortableRelease.ps1`. Repository URLs, exact versions and licensing terms for unmodified separate dependencies are in `THIRD-PARTY-NOTICES.md`.
- The Network Diagnostics tab reimplements in original C# concepts and protocols informed by NETworkManager (GPL-3.0), WirePeep (MIT), Cloudflare Speedtest (MIT) and LibreSpeed (LGPL-3.0). Their commits, notices and license texts are in `distribution/Licencas/` (`NOTICE-NETworkManager.md`, `NOTICE-WirePeep.md`, `NOTICE-CloudflareSpeedtest.md`, `NOTICE-LibreSpeed.md` and the corresponding `*-LICENSE.txt` files) and in `THIRD-PARTY-NOTICES.md`. Public measurement endpoints belong to their providers, are used only after explicit user action and are subject to those providers' terms and privacy policies.
- No private signing key is part of the source or the binaries.
- WinGet, Microsoft Store and optional Windows features are supplied separately. App Center downloads from third-party publishers on request. The WinCore release contains local artwork that identifies some of those applications. See the artwork and audio notices in [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).

## Distribuição

O aplicativo combinado é distribuído sob GPLv3. Disponibilize o ZIP de código-fonte correspondente junto ao ZIP portátil e ao instalador EXE pelo mesmo canal. Os hashes dos três arquivos constam em `SHA256SUMS.txt`. Os avisos de terceiros registram os termos de cada componente. O ZIP de fontes inclui a versão editável dos portes, a configuração de build, os scripts de empacotamento e o código dos auxiliares.
