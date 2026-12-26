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

Each version also needs its entry in `src/WinCoreManager/Localization/WhatsNew.json`, the summary that the app shows once after an
update: the main changes in plain language, in the three languages, with measured numbers only. The window needs no change.

The menu publishes the notes file of the approved commit. Since 1.1.1, running `tools/Publish-GitHubRelease.ps1` directly requires
`-NotesFile` with the content of the reviewed notes of the approved commit. The gate validates the titles, the language order and
the categories in the notes and in the matching changelog entry. Human review confirms the languages, the equivalence of the
translation, and the clarity and accuracy of the text. The commit must contain the new version in `Directory.Build.props`, include
`docs/releases/v<version>.md` with the title `# WinCore Manager v<version>`, and have approved CI.

## Roles and custody

- The owner performs production signing and approves publication. No AI agent is authorized to access the production private key
  or to ask for its passphrase.
- The public SPKI file and its SHA-256 fingerprint come from the custody record. The private key stays outside the checkout and the
  staging folder.
- Publication requires the owner's explicit approval of the exact tag and commit, as described below.

[Custody and publication procedure](UPDATER-P256.md)

## Preconditions

Run the procedure only in a Windows session **without elevation**. The menu refuses option 1 in an elevated session.

Use the dedicated **official checkout**: a Git worktree or clone of the official repository, on the `main` branch, with no detached
HEAD, `origin` pointing to the official GitHub repository, and no changes (untracked files included). Do not prepare a release
from a development branch or from a checkout with local changes. Replace the placeholders in the examples with your own paths.

Check the commit and the CI of the approved SHA before opening the menu:

```powershell
Set-Location -LiteralPath '<official-checkout>'
git rev-parse HEAD
git status --porcelain --untracked-files=all
.\tools\Assert-ReleaseGate.ps1 -Commit '<approved-commit-sha>'
```

The gate fails unless HEAD equals the approved SHA, the checkout is clean, HEAD is contained in the official `main` branch, and the
latest push run of `ci.yml` for that SHA concluded successfully with the `build-test` job successful. It prints the verified CI run.
It uses GitHub CLI (`gh`), so `gh` must be installed and able to query the official repository.

Set the compiler in the **same PowerShell session**, before starting the menu, and confirm that it exists:

```powershell
$env:WINCORE_INNO_COMPILER = '<tools-folder>\inno-7.1.1\compiler\ISCC.exe'
Test-Path -LiteralPath $env:WINCORE_INNO_COMPILER -PathType Leaf   # must print True
```

- The compiler must be Inno Setup 7.1.1 x64 (`ISCC.exe`). The packager checks the SHA-256 of `ISCC.exe`, `ISCmplr.dll`,
  `Setup.e64` and `SetupLdr.e64` against the pinned values and stops on a mismatch.
- The menu does not check the compiler when it starts. A missing or wrong compiler stops the packaging after the portable build, so
  check it before starting.
- Optional: `tools\Install-PinnedInnoCompiler.ps1 -ToolDirectory <tools-folder>` provisions the pinned compiler in portable mode and
  returns the path of `ISCC.exe`. It checks the SHA-256 of the downloaded bootstrap.
- `Release-WinCore.cmd` receives the variable only when it is started from this same session. Double-clicking the file in
  Explorer does not pass it.

Other prerequisites:

- The .NET SDK version in `global.json` must be available as `dotnet.exe` on `PATH` or in the per-user `.dotnet` folder.
- `python` must be available on `PATH`. The packaging and publication scripts call it.
- For a new output folder, the menu also checks the .NET x64 runtime required by SensorHost, the Visual Studio C++ x64 tools with
  `link.exe`, and the Windows SDK x64 libraries for UM and UCRT.

## Procedure

Start the menu from the same PowerShell session:

```powershell
.\Release-WinCore.cmd
```

### 1. Prepare the release (option 1)

Option 1 validates the checkout, builds and signs the artifacts, and then validates them:

1. **Checkout.** If the checkout is behind official `main`, the menu shows both commits and asks you to type `ATUALIZAR` (UPDATE).
   The update uses only `git fetch` and fast-forward. It never uses reset, clean, rebase, force push or an origin change. A diverged,
   dirty, non-`main` or incompatible-origin checkout stops the operation with instructions.
2. **Release scripts changed.** If the update changed the Release Automation scripts, the menu closes. Run `.\Release-WinCore.cmd`
   again in the same PowerShell session, so the compiler variable is still set, and start again from option 1.
3. **Gate and version.** The menu runs the CI gate on HEAD and reads the version in `Directory.Build.props`. It shows the version,
   the tag `v<version>` and the commit SHA.
4. **Output folder.** Press Enter for the default `artifacts\release-<version>` inside the checkout (ignored by Git), or type an
   absolute path on a local disk. Use a path outside the checkout whenever possible. The path must not pass through junctions or
   symbolic links.
   - **Existing folder:** the menu asks you to type `VALIDAR` (VALIDATE) and then only validates the artifacts in that folder. Any
     other answer cancels the operation. See [Resume](#resume-after-a-restart).
   - **New folder:** the menu checks that the version is later than every published (non-draft) release, reads and validates
     `docs/releases/v<version>.md` at the approved commit, and checks the build dependencies. A failure here stops the operation
     before any signing.
5. **Public key.** Enter the path of the public SPKI file and the SHA-256 fingerprint from the custody record. The menu checks that the
   file is a canonical P-256 SPKI and that its fingerprint matches.
6. **Signer and private key (new folder only).** Enter the path of the provisioned P-256 signer executable. The menu checks that it
   answers its public verification probe. Then enter the absolute path of the encrypted PKCS#8 private key. The prompt is hidden.
   The key must be an existing local file outside the checkout and the output folder, and it must not be the public key or the signer.
   Type the passphrase into the signer when it asks, never into the menu.
7. **Packaging (new folder only).** The packager builds the portable ZIP, the source ZIP, the installer, the distribution manifest and
   the signatures. The installer is rebuilt from the extracted ZIP and must have the same SHA-256.
8. **Validation.** The menu verifies the checksums and the signatures against the approved SPKI and SHA. It extracts the portable ZIP
   into a temporary inspection folder under the user's TEMP folder, runs the package, release and recovery smoke tests, and removes the
   inspection folder on success. On failure, it keeps the folder and shows its path.

On success the menu prints the version, the output folder, the commit SHA and the SHA-256 of the eight artifacts. The menu stays open
and keeps the validated release in memory for option 2.

### 2. Check the eight artifacts

The set contains eight files, using `<version>` as the version:

| File | Purpose |
| --- | --- |
| `WinCoreManager-<version>-win-x64-setup.exe` | Installer |
| `WinCoreManager-<version>-win-x64-portable.zip` | Portable package |
| `WinCoreManager-<version>-win-x64-portable.zip.sig` | Production signature of the portable package |
| `WinCoreManager-<version>-win-x64-setup.exe.sig` | Production signature of the installer |
| `WinCoreManager-<version>-source.zip` | Source package |
| `WinCoreManager-<version>-win-x64-distribution.txt` | Distribution manifest |
| `WinCoreManager-<version>-win-x64-distribution.txt.sig` | Production signature of the distribution manifest |
| `SHA256SUMS.txt` | Checksums |

Before option 2, confirm that the version, the tag, the commit SHA, the eight hashes and the folder shown by the menu match the approved
release. Record the hashes in the approval record.

### 3. Verify the tags (local and remote)

Both tags must exist and resolve to the approved SHA. Check them from the official checkout:

```powershell
git cat-file -t 'refs/tags/v<version>'                                  # must print: tag (annotated)
git rev-parse --verify --quiet 'refs/tags/v<version>^{commit}'          # must print <approved-commit-sha>
git ls-remote --tags origin 'refs/tags/v<version>' 'refs/tags/v<version>^{}'
```

For an annotated tag, the remote `^{}` line must contain `<approved-commit-sha>`. The other line identifies the tag object.
The publisher repeats the commit check and refuses publication if either tag is missing or points elsewhere.

**If the tag is missing**, the scripts never create it. Create and push an annotated tag only after the owner explicitly authorizes it
for this exact SHA:

```powershell
git tag -a 'v<version>' '<approved-commit-sha>' -m 'WinCore Manager v<version>'
git push origin 'refs/tags/v<version>'
```

Then repeat the checks above.

**Never** overwrite a tag, move it, delete it or push it with `--force`. If a tag exists locally or remotely at another commit, stop and
report it to the owner. Do not change the tag to make a check pass.

### 4. Publish the release (option 2)

Keep the menu open between options 1 and 2. Option 2 is available only when the artifacts were validated in the current menu session.
If you start option 1 again, the in-memory validation is discarded and you must validate the folder again with `VALIDAR`.

Option 2 then:

1. Repeats the CI gate, reads the approved notes at the approved commit and compares them with the notes sent to GitHub.
2. Checks that the version is later than every published release, and that the local and remote tags resolve to the approved SHA.
3. Rechecks the SHA-256 of the eight artifacts, the checksums and signatures, the installer parity and the distribution security check.
4. Asks for owner approval. Type the tag, a space and the full commit SHA exactly as shown (`v<version> <approved-commit-sha>`).
5. Refuses to continue if GitHub already has a release or draft for the tag.
6. Creates a **private draft** with the eight files and the approved notes, and checks the number, names, sizes and SHA-256 digests of
   the uploaded assets.
7. Repeats the gate and the tag check, then promotes the exact draft to public.

When the release is published, the menu clears the validated release from memory.

### Resume after a restart

If the menu closes, or you need to validate the artifacts again:

1. Start `.\Release-WinCore.cmd` and choose option 1.
2. Enter the existing folder and type `VALIDAR`.
3. The menu verifies the eight artifacts (signatures, hashes, provenance, and the smoke tests). It does not ask for the private key path
   and does not rebuild or re-sign anything.
4. When validation succeeds, option 2 becomes available.

Signed artifacts already in a folder are reused only when they pass this validation. If the folder is incomplete or fails validation,
preserve it and choose a new folder to rebuild. A new folder requires the production signing step again.

## Failure handling

- **Notes or format errors** stop the preparation before signing. Correcting the notes creates a new commit and a new SHA. Pass the fix
  through CI and prepare the artifacts in a new folder. Artifacts for the old SHA cannot be reused.
- **Validation or smoke-test failures** keep the folder. The menu shows the path of the inspection copy. Preserve both for diagnosis.
- **Option 2 failures before the draft is created** publish nothing. Check the gate and the tags, then retry option 2 in the same menu session.
- **Failures after the draft is created** (upload, verification or promotion) leave a private draft. Keep it private. Do not delete it
  or publish it without the owner's decision. The publisher refuses to create a second release or draft for the same tag while one
  exists. Inspect the remote state with `gh api` on the releases endpoint of the official repository before taking any action.
- **GitHub queries** retry up to three times only for selected transient errors. Draft creation, upload and promotion are attempted
  once. If one of them fails, check the tag, the files and the remote state before trying again.
- After an error the menu stays open, except when the release scripts changed during the checkout update.
- Choose **Sair** (option 3, "Exit") to close the menu.

Use absolute paths on a local disk. If you choose a staging folder inside the checkout, use a folder ignored by Git.

The portable ZIP has a ceiling of **100 MiB (104,857,600 bytes)**. Packages at or below this ceiling still have to pass all other
checks. The packager enforces the ceiling when building the ZIP, and the artifact gate checks it again when validating or publishing
an existing release folder.

## Security release 1.0.2 checks

Preparation verifies the runtime and dependencies of the final artifacts, including the lookup of security advisories. The official
publication repeats the gate on the signed set before creating a draft on GitHub.

Before publishing, confirm the production signature checks and the gate result. Analyze the hashes of the installer and of the signed
official binaries on VirusTotal. For the announcement, use the instructions in the [1.0.2 release](releases/v1.0.2.md) about the
mandatory portable migration into a new folder and the shared x64 runtime of SensorHost.
