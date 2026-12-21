# Agent Instructions — WinCore Manager

These rules apply to every AI agent working in this repository. They are permanent until the owner changes them. If a task conflicts with a safeguard below, stop and ask the owner before acting. Simplifying this document never removes a safeguard.

## 1. Documentation and language

- English is the default for public technical documentation, file and directory names, new code comments, and commit messages.
- Write commit messages as short summaries in the `type: summary` or `type(scope): summary` form already used in the history, for example `fix(startup): ...` or `tests: ...`.
- The application stays trilingual: EN-US, PT-BR and ES-ES. Its strings live in `src/WinCoreManager/Localization/`.
- Preserve `docs/README.pt-BR.md`, the Portuguese README.
- Do not create intermediate reports, temporary backlogs or repetitive documentation inside the repository. Keep only public documentation that is useful, current and necessary.
- Keep technical reports, logs, lab captures and development evidence outside the repository, in `D:\Testes\WinCoreManager-Evidence`.
- Preserve licenses, attributions, legal notices and package compatibility contracts, including `THIRD-PARTY-NOTICES.md` and `distribution/licenses/`.

## 2. Defect investigation

- Before investigating, define verifiable hypotheses, targeted tests and stop criteria proportional to the severity and impact.
- Prioritize reproducible errors, confirmed regressions and security risks. Do not repeat tests or suites without new evidence or a technical justification.
- Archive historical defects that were not reproduced, without declaring them fixed. Record the evidence, hypotheses and residual risks. Reopen the investigation when relevant technical evidence appears.
- Never use archiving to dismiss signs of critical security, integrity or data-loss problems. Assess the risk and take proportional action.
- Keep diagnostics useful and safe: limit collection, protect sensitive data, and do not mask original exceptions. Document limitations and residual risks.

### Archived: DFC-02

**ARCHIVED — NOT RECENTLY REPRODUCED.** The historical missing-file error on first run was not reproduced in recent checks; its root cause remains unknown. Preserve the existing instrumentation and history. Reopen the investigation only with relevant technical evidence, such as a real occurrence, a log, a stack trace or a reliable reproduction.

## 3. Forbidden system calls (Windows crash protection)

- Never use `RegRenameKey`, `NtRenameKey` or `ZwRenameKey`, in the product or in tests. On Windows 11 build 26300, `NtRenameKey` caused three blue screens (0x3B in `nt!CmpKeySecurityIncrementReferenceCount`, 2026-12-11). To move a key, recreate it, verify it and delete the source through the verified handle, as `ResidueRegistryMutation` does with `RestoreVerified` and `DeleteVerified`.
- `Stage13B_NoAssemblyImportsRegistryKeyRename` and `RegistryRenameGuardTests` enforce this rule without calling the kernel. They scan sources and scripts in `src`, `tests` and `tools` (comments ignored), assembly imports and chains, and the test output binaries. `tools/Test-ReleaseChecksums.ps1` scans the portable package binaries. Do not remove or weaken them.
- Do not write tests that reproduce a system crash. Identify the defect by reading the code and the dump. A test may exercise only the corrected route.
- Real disk I/O workloads stay behind `WINCORE_REAL_DISK_IO=1` (`[RealDiskIoFact]`). Run the full suite through the crash-safe runner described in section 6.

## 4. Test policy

- Create a new test only when there is a concrete functional risk, a relevant regression, a security requirement or critical behavior that needs automated protection.
- Before creating a test, check for equivalent existing coverage. Prefer extending an existing test.
- Do not create tests solely for colors, images, decorative icons, shadows, gradients, corner radii, visual positioning or other aesthetic preferences.
- Keep functional accessibility tests, navigation, commands, critical states and required contrast.
- Do not test trivial framework behavior, automatic properties or internal details without functional relevance.
- Avoid excessive matrices of language, theme, resolution and DPI.
- Do not create unnecessary test classes or projects. Organize tests by functional domain, not by stage number or version.
- Do not set an arbitrary number of tests per feature.
- Never remove or weaken security tests just to reduce run time.
- Preserve `RegistryRenameGuardTests`, `Stage13B_NoAssemblyImportsRegistryKeyRename`, `RealDiskIoFact` and all other mandatory protections.
- Make sure tests clean up the processes, temporary files, fixtures and resources they create.
- Never hide failures, timeouts, missing results or improperly ignored tests.

## 5. Test execution

- During development, run only the tests directly related to the change.
- Purely documentation changes need no build and no full suite, unless an operational dependency is proven.
- Do not repeat builds or tests that were already approved, unless there is a justification.
- Reserve the full suite for integrated validation, final audit and release preparation.
- Official CI must keep approving the exact commit SHA intended for publication.
- Preserve the isolation of real, privileged and global-state operations.
- New test classes stay isolated until their independence is proven.
- Never copy a `.git` file that is linked to another worktree into disposable snapshots: git commands run in such a copy write to the real branch of the original worktree.

## 6. Test runner and isolation

The verified runner lives outside the repository, at `D:\Testes\WinCoreManager-TestRuns\Run-VerifiedTests.ps1`. Run the full suite, and any suite that touches risky areas, through it.

- It snapshots the repository into `D:\Testes\Temp\WinCoreManager\verified-runs` (with its own minimal `.git`, never copying a worktree `.git` link) and tests the snapshot, so editing the worktree during a run does not change what is tested.
- Crash-safe logging and flush limitation: it records, in the run folder under `D:\Testes\WinCoreManager-TestRuns\runs`, the commit, `git status`, diff, code hashes, `unit-metrics.csv` and `summary.json`. Every line of `verified.log` is written with `FileOptions.WriteThrough` and `Flush($false)` (bypassing managed and OS page caches). Durable `Flush($true)` (`FlushFileBuffers`) runs immediately on phase boundaries, failures, anomalies, gates, `KTM-STATUS` and `RUN-END`, and periodically at most every 250 lines or 10 seconds. On an abrupt power loss or BSOD, lines written since the last durable flush (up to 250 `VERIFIED` lines or ~10 seconds) may still sit in the drive's volatile write cache and be lost; phase boundaries, failures and anomalies already recorded are flushed immediately.
- Isolation `Auto` (the default): classes listed in `tests\WinCoreManager.Tests\TestIsolation.txt` share serial batches of up to `-BatchSize` classes (default 25). All other classes run one per process. A listed class is moved back to its own process (logged as `DEMOTED`) when its code matches a risk marker (registry or KTM, real processes, updater or recovery, elevation, real disk, IPC, Windows platform services or process-wide state) or when it belongs to the CI gate.
- Controlled parallelization: normal runs are capped at 2 workers (`-MaxParallel 2`, the default; do not raise it without owner approval). Only previously audited independent units enter the parallel lane: `TestIsolation.txt` batches (passing all risk markers and not belonging to a CI gate) and isolated classes explicitly listed in the runner's audited allowlist (using GUID temp directories and ephemeral ports or GUID IPC, with no serial-only risk markers). Every isolated class still executes in its own OS process.
- Serial-only lane: new classes and classes with unknown risk stay isolated and serial by default. CI gates, Registry and KTM tests, real disk I/O, elevation, platform/service adapters, benchmark timing tests and other sensitive operations remain strictly serial, executing one at a time only after the parallel lane drains.
- `-MaxParallel 1` forces full serial execution across all units (useful for diagnostics or maximum conservatism). `-Isolation PerClass` and `-PerTest` are diagnostic modes that also force serial execution and disable batching. Without `TestIsolation.txt`, no class shares a process.
- Every discovered case, including parameterized ones, needs exactly one result in both per-unit and global multiset reconciliation. A failure, crash, timeout, or a missing, duplicate (`GLOBAL-DUPLICATE`), or out-of-plan result fails the unit and the run (exit code 1). Outcomes are recorded in a history per case so a later passing or duplicate result never hides an earlier failure. There are no retries.
- On timeout or abnormal exit, the runner terminates only process trees it spawned (verifying PID and start time UTC).
- CI gate: when a run includes tests from the `ci.yml` filter that contains `RegistryRenameGuardTests`, each case must finish with exactly one `VERIFIED` result (never skipped or duplicated). A full run includes all of them.
- Build reuse policy: `WorkRoot\build-stamp.json` (outside the snapshot) lets compatible reruns reuse compiled Release artifacts only when `head`, `treeHash`, `uncommitted=0`, SDK, `dotnet` path, `snapshot\.git\HEAD`, DLL SHA-256 and `.deps.json` SHA-256 all match; any mismatch forces a clean rebuild (`BUILD-REUSE-REJECTED`). For final release audits, prefer a cold build with `-NoBuildReuse` and an explicit `-ExpectedSha`.
- Passing `-Repo` explicitly is mandatory (there is no default path). `-ExpectedSha` (7–40 hex characters) rejects a mismatched `HEAD` before snapshot, build or tests.
- `-ExcludeClass` skips classes (wildcards allowed); each one appears as `EXCLUDED` in the log. `-Report` shows the summary of the last run after a restart (including multiple open units if interrupted in parallel).
- Do not change the runner, its allowlist or its safety markers to make a test pass. Changes to them require owner authorization.

### TestIsolation.txt

- Lists the classes allowed to share serial batches. The header of the file defines the rule.
- Add a class only after confirming that it uses fakes and exclusive temporary directories.
- Being listed is not a guarantee of sharing: a risk marker demotes the class to its own process.

## 7. Security and publication

- Preserve the 100 MiB (104,857,600 bytes) ceiling for the portable ZIP (`tools/Test-PortableReleaseFootprint.ps1`).
- Preserve the integrity, parity, recovery and validation of the packages.
- Do not change security mechanisms to make development or testing easier.
- No AI agent is authorized to access production private keys or to ask for their passphrase.
- Production ECDSA P-256 signing is performed exclusively by the owner. See `docs/SIGNING.md` and `docs/UPDATER-P256.md`.
- Push, merge, tag, publication and changes to the official version require explicit authorization from the owner.
- The official website has a separate repository and is not part of this project.

## 8. Release editorial standard

Mandatory since 1.1.1, for stable releases and for pre-releases from that version on. Do not retroactively change the `CHANGELOG.md` history or the public 1.1.0 release.

- Write each new `CHANGELOG.md` entry and each GitHub release note in two blocks: `English (EN-US)` first, then `Português Brasil (PT-BR)`. Do not use any other language in these entries, and never use Spanish in them.
- In the changelog, use the version as level 2, the languages as level 3 and the categories as level 4. In release notes, use the languages as level 2 and the categories as level 3.
- Fill in the same applicable categories in both languages and omit empty ones. EN-US categories, in order: `What's New`, `Improvements`, `Bug Fixes`, `Security`, `Downloads`. PT-BR categories, in order: `Novidades`, `Melhorias`, `Correções`, `Segurança`, `Downloads`. Never add a `Limitations`, `Known Limitations` or equivalent section.
- Write clearly, objectively and in accessible language. Avoid exaggerated promotion, repetition and excessive technical detail. Announce only available features and verifiable claims.
- Permanent information about compatibility, requirements, digital signing, permissions and Advanced Sensors belongs in the technical documentation and the FAQ. Release notes include security warnings, relevant incompatibilities and essential migration steps needed for a safe installation or update.
- Use the [release template](docs/releases/RELEASE-TEMPLATE.md) and follow the editorial review in [docs/RELEASE-MENU.md](docs/RELEASE-MENU.md).
- Do not publish automatic notes without review, and do not use the `--generate-notes` fallback of the direct publisher. Since 1.1.1, direct publication requires `-NotesFile` with the reviewed notes.

## 9. Temporary artifacts

- Use `D:\Testes\Temp\WinCoreManager` for disposable development artifacts, such as builds, fixtures and scratch output, whenever the tool or test supports it.
- Keep the default Windows TEMP directory in tests that depend on it. Do not redirect TEMP or TMP globally; if a process needs another location, set it only for that process.
- Remove only temporary files that your own task created, after confirming that the absolute path lies under the expected root and that no running process uses it.
- Keep the evidence needed for diagnosis or recovery in `D:\Testes\WinCoreManager-Evidence`, and record the origin and destination of any material moved there.
- Never delete pre-existing files, user data or artifacts belonging to other sessions without the owner's explicit authorization.
- Never copy `.git` pointers from worktrees into disposable snapshots.

## 10. Efficiency and scope

- Prefer simple, lightweight and reusable solutions.
- Avoid unnecessary dependencies, files, reports and tests.
- Do not expand a stage's scope without the owner's authorization.

## 11. Autonomy and restrictions

- Add a new operational restriction, block, confirmation requirement or limit on autonomy only with the owner's explicit authorization.
- Every restriction needs a concrete, demonstrable technical justification. The mere possibility of misuse does not justify blocking a legitimate feature.
- Prefer warnings proportional to the risk, informed selection, reversibility, quarantine and recovery over blanket blocks.
- Preserve the essential protections of Windows, of security mechanisms and of data integrity.
- During audits, report proposed new restrictions to the owner before implementing them. Change an approved operating policy only with the owner's approval, and state the change in the report.
