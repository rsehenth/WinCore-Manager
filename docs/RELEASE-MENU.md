# Official release automation

## Mandatory editorial standard

Since 1.1.1, including pre-releases from that version onward, write each new `CHANGELOG.md` entry and each published GitHub
release note in two blocks. Use `English (EN-US)` first and `Português Brasil (PT-BR)` second. The application, the official
website and the existing documentation keep their trilingual support. Do not rewrite the historical changelog or edit the public
1.1.0 release.

Copy [the release template](releases/RELEASE-TEMPLATE.md) to `docs/releases/v<version>.md`. Use the languages as level-2 headings
and the categories as level-3 headings in the notes. In the changelog, use the version number as level 2, the languages as level 3
and the categories as level 4. Fill in the same applicable categories in both languages. The EN-US order is `What's New`,
`Improvements`, `Bug Fixes`, `Security` and `Downloads`. In PT-BR, use `Novidades`, `Melhorias`, `Correções`, `Segurança` and
`Downloads`. Omit empty sections. Do not use a `Limitations`, `Known Limitations` or equivalent section in the notes.

Before approving the commit, confirm that the text is professional, clear, accessible and objective, without repetition, excessive
promotion or excessive technical detail. Check each statement and announce only available features. Keep permanent information about
compatibility, requirements, digital signing, permissions and how the Advanced Sensors work in the technical documentation and the
FAQ. In the notes, keep the security warnings, relevant incompatibilities and essential migration instructions required for a safe
installation or update.

The menu publishes the notes file of the approved commit. Since 1.1.1, running `tools/Publish-GitHubRelease.ps1` directly requires
`-NotesFile` with the content of the reviewed notes of the approved commit. The gate validates the titles, the language order and
the categories in the notes and in the matching changelog entry. Human review confirms the languages, the equivalence of the
translation, and the clarity and accuracy of the text.

Double-click `Release-WinCore.cmd` in a non-elevated Windows session. Use a dedicated, clean checkout on the `main` branch. The
commit must contain the new version in `Directory.Build.props` and have approved CI. Before signing, include the official notes in
`docs/releases/v<version>.md` in the same commit. The title must be exactly `# WinCore Manager v<version>`. Write the content in
Markdown and valid UTF-8. Fill in at least one matching category in both languages.

1. Choose **Preparar release** (option 1, "Prepare release") and enter a new folder. The default is `artifacts/release-<version>` in the checkout. Before asking for
   the folder, the menu validates the repository, the official origin, the `main` branch, the working tree and the available commit.
   If the checkout is behind the official `main`, it shows the current commit and the official commit and asks you to type
   `ATUALIZAR` (UPDATE). The update uses only `git fetch` and fast-forward — never reset, clean, rebase, force push or origin
   change. A diverged, dirty checkout, one on another branch, or one with an incompatible origin is stopped with instructions. If
   the update changes the scripts of the Release Automation itself, close the window and open `Release-WinCore.cmd` again before
   continuing. After the checkout validation, the menu checks the CI of the exact commit and the official notes read from the
   approved commit. Missing or empty notes, notes with an invalid title or encoding, or notes outside the applicable editorial
   structure stop the preparation before the build and the signing. Then enter the public SPKI file, the SHA-256 confirmed by the
   custody record, and the provisioned P-256 executable. The menu checks the SDK in `global.json`, the SensorHost runtime, the C++
   components and the Windows SDK; the packager restores the project dependencies.
2. When the menu asks, type the absolute path of the encrypted PKCS#8 key. The entry is hidden. Keep the key outside the checkout and
   the staging folder. Type the passphrase directly into the signer at each request.
3. Check the version, the tag, the commit SHA, the eight hashes and the folder shown. The set includes the EXE installer, the
   portable ZIP, the source ZIP, the distribution manifest, `SHA256SUMS.txt` and the three ECDSA P-256 signatures. The packager
   rebuilds the EXE from the extracted ZIP and requires an identical SHA-256. Use Inno Setup 7.1.1 x64 pinned in
   `WINCORE_INNO_COMPILER`. The menu verifies signatures, provenance, integrity and recovery, and runs the smoke test of the
   extracted copy.
4. Choose **Publicar release** (option 2, "Publish release") after validation. Option 2 requires the same approved commit and the same artifacts. The tag
   `v<version>` must exist locally and on GitHub and point to the approved commit. The publisher repeats the parity check and asks
   for the full tag and SHA. The eight files and the approved notes are sent to a private draft. Before making it public, the
   publisher verifies the count, names, sizes, the remote SHA-256, CI and the tag identity. **Sair** (option 3, "Exit") closes the menu.

Use absolute paths on a local disk. If you choose a staging folder inside the checkout, use a folder ignored by Git. To resume, choose
**Preparar release**, enter the existing folder and type `VALIDAR` (VALIDATE). The eight artifacts go through signature, hash and
provenance verification, plus the smoke test. The menu resumes without asking for the private key path. If the folder is incomplete,
preserve it and use another one to rebuild. If the smoke test fails, the menu shows the path of the inspection copy.

The portable ZIP has a ceiling of **100 MiB (104,857,600 bytes)**. Packages at or below this ceiling still have to pass all other
checks. The packager enforces the ceiling when building the ZIP, and the artifact gate checks it again when validating or publishing
an existing release folder.

If the notes are missing or incompatible, preparing a new folder stops before signing, and option 2 refuses publication while
preserving the artifacts. Correcting the notes creates another SHA. Include the fix in a new official commit, wait for CI, and prepare
the artifacts in another folder.

The official publisher accepts in `-NotesFile` a UTF-8 copy of the approved notes. Publication remains subject to the Release Gate,
the identity of the tag and the artifacts, cryptographic verification and the owner's final approval.

Queries of GitHub state have up to three attempts on selected transient failures. Creation, upload and promotion are attempted once.
An existing release or draft for the same tag prevents a new creation. If an attempt fails, check the tag, the files and the remote
state before trying again. Keep any incomplete draft private.

[Custody and publication procedure](UPDATER-P256.md)

## Security release 1.0.2 checks

Preparation verifies the runtime and dependencies of the final artifacts, including the lookup of security advisories. The official
publication repeats the gate on the signed set before creating a draft on GitHub.

Before publishing, confirm the production signature checks and the gate result. Analyze the hashes of the installer and of the signed
official binaries on VirusTotal. For the announcement, use the instructions in the [1.0.2 release](releases/v1.0.2.md) about the
mandatory portable migration into a new folder and the shared x64 runtime of SensorHost.
