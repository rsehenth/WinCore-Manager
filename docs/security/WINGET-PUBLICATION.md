# WinGet, publication and distribution controls

Publication and security decisions consolidated from the distribution, signing and WinGet reports. The public status of the submission remains in the
[ROADMAP](../../ROADMAP.md) and in the official release notes.

## Identifier and WinGet manifest

- The intended identifier is `br.WinCoreManager`. The versioned manifests are in `manifests/b/br/WinCoreManager/1.0.1`, with five templates: default locale
  `en-US` and translations `pt-BR` and `es-ES`.
- Schema 1.28.0 accepts `br.WinCoreManager` and the `b/br/WinCoreManager` structure; the identifier is case-sensitive in the path. The usual convention is
  `Publisher.Package`; the `br` prefix does not identify the publisher under that convention, but no formal prohibition was found. The catalog may question the
  association; a change of prefix requires the owner's decision. Availability in the official catalog must not be announced before confirmation.
- The templates omit `InstallerUrl`, `InstallerSha256` and the release notes link until the real release; the required fields of the four template files pass the
  schema and `winget validate`. The installer file points only to the two required absences expected before the release.
- The installer declares `MinVersion=10.0`; the manifest uses `10.0.17763.0`, the documented floor of the WinGet client. The architecture is x64 per machine, the
  declared license is GPLv3, and the silent installation uses `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` (progress may use `/SILENT`; UAC remains mandatory
  even in silent mode; `[Run]` uses `skipifsilent`).
- In Inno Setup, exit code `0` indicates completion in the modes used, and `1`–`8` describe failure, cancellation or refusal; the manifest does not remap refusals
  to success. Setup uses `/NORESTART` on the silent path and `RestartApplications=no`; the absence of a restart must be checked in the WinGet matrix logs.
- The WinGet client correlates name, publisher, version and ARP key, and uses the catalog's SHA-256 to check the EXE. The app's own updater compares the assembly
  version with the release, distinguishes an installation from a portable copy, and requires the channel's ECDSA P-256 checks.
- The installed edition elevates the authenticated setup with `/WINCOREUPDATE /NORESTART /LANG=...` and waits for the exit of the installed instance. WinGet uses
  the normal mode, and the setup refuses installation/uninstallation while the application is open. The portable copy uses its own ZIP, transaction reservation,
  integrity verification and recovery; it is outside the catalog's initial package.
- The batch reservation of `SelfUpdateViewModel` coordinates operations started in WinCore; an external `winget.exe` works outside this reservation. Contention between
  two setup operations goes through the global mutex, a blocked marker while the installed edition is open, verification of the destination, and downgrade blocking.
  Concurrency of external WinGet with the updater handoff is a pending laboratory scenario; close the application and update one operation at a time under this condition.

## Publication, signing and integrity

- Each official release keeps eight artifacts: `setup.exe`, the portable ZIP, the matching source ZIP, the distribution manifest, `SHA256SUMS.txt` and three ECDSA
  P-256 signatures. The P-256 signature authenticates the updater's packages and manifest; it is independent of the Authenticode signature and of Git commit/tag
  signatures.
- The published binaries do not carry an Authenticode signature; the SmartScreen reputation warning is expected and is not malware detection. No change to the
  application bypasses the warning; the legitimate path is code signing and download reputation. See [CODE_SIGNING.md](../../CODE_SIGNING.md),
  [SIGNING.md](../SIGNING.md) and [UPDATER-P256.md](../UPDATER-P256.md).
- The Release Menu validates a clean tree, the official origin, the `main` branch, the CI of the exact commit, the approved notes from the Git blob, the tag,
  signatures, provenance, installer/ZIP parity, hashes and recovery before publishing; publication requires the owner's approval and does not use automatic notes
  or `--generate-notes`. The editorial standard and the notes contract are in [RELEASE-MENU.md](../RELEASE-MENU.md) and
  [RELEASE-TEMPLATE.md](../releases/RELEASE-TEMPLATE.md).
- The SBOM is not an official ninth asset without the owner's decision; publishing it would require reviewing names, checksums, verifiers and the remote count and
  digest check in the menu and the publisher. Procedure and scope in [sbom/README.md](../sbom/README.md).
- Provenance and licensing of components, logos, audio files and data follow the existing notices and inventories; the legal consolidation belongs to Step 04 and
  does not change the license files in this step.

## Pending validation

- The real matrix on an authorized disposable Windows machine still needs to exercise: silent, progress and interactive modes; elevation and UAC refusal; update
  1.0.0 → 1.0.1 and downgrade blocking; data preservation; ARP correlation; concurrency between external WinGet and the updater handoff; codes and logs; absence of a
  restart; and uninstallation through the registered command.
- Creating the PR in `microsoft/winget-pkgs`, the acceptance of the identifier and the prefix, catalog correlation, and effective resolution via
  `winget install/upgrade/uninstall --id br.WinCoreManager --exact` depend on authorization and external validation. Until confirmation, the README and the ROADMAP
  must continue to state that the product is not available in the official catalog.
