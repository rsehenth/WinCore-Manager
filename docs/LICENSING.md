# WinCore Manager 1.0.0-rc.27: licensing and distribution

The combined WinCore Manager application is distributed under GNU GPL version 3 (`LICENSE`). The portable ZIP carries the license and component notices (`Licencas\`, plus the Bulk Crap Uninstaller files in its root). Distribute `WinCoreManager-1.0.0-rc.27-win-x64-portable.zip` and `WinCoreManager-1.0.0-rc.27-source.zip` together through the same download channel. `SHA256SUMS.txt` identifies both archives.

## Components and corresponding source

In the repository and source ZIP, the license and notice files named below are in `distribution/Licencas/`; the main `LICENSE` stays at the root.

- The Windows driver inventory and the driver eligibility and presentation logic include code adapted from StellarHub under GPLv3. The App Center and application icon service also reuse adaptations from StellarHub. `NOTICE-StellarHub.md` lists source paths and the upstream revision; `distribution/Licencas/StellarHub.LICENSE.txt` (packaged as `Licencas\StellarHub.LICENSE.txt`) contains its license text.
- The uninstaller incorporates Apache-2.0 adaptations from Bulk Crap Uninstaller. `NOTICE-BCUninstaller.md` identifies the changed files and preserves upstream attribution. `LICENSE-BCUninstaller.txt` contains the Apache-2.0 text.
- `LICENSE-WinCore-Original-MIT.txt` preserves the license and copyright of original WinCore code previously released under MIT. The combined application is covered by `LICENSE`.
- The corresponding source ZIP includes the WinCore ports in their editable C# and XAML form, build configuration, packaging scripts, tests, recovery and sensor helper sources, assets, the updater signing documentation (`docs/UPDATER-P256.md`) and legal notices. The pinned SDK is in `global.json`. The portable build uses `tools/New-PortableRelease.ps1`. Repository URLs, exact versions and licensing terms for unmodified separate dependencies are in `THIRD-PARTY-NOTICES.md`.
- No private signing key is part of the source or the binaries.
- WinGet, Microsoft Store and optional Windows features are supplied by Windows. App Center downloads from third-party publishers on request. Their installers and logos are absent from the WinCore distribution.

## Distribuição

O aplicativo combinado é distribuído sob GPLv3. Disponibilize o ZIP portátil e o ZIP de código-fonte correspondente pelo mesmo canal. Os hashes de ambos constam em `SHA256SUMS.txt`. Os avisos de terceiros preservam os termos de cada componente. O ZIP de fontes inclui a versão editável dos portes, a configuração de build, os scripts de empacotamento e o código dos auxiliares.
