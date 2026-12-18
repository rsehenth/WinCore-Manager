# Residues, quarantine and recovery

Durable technical decisions of the Advanced Uninstaller, residue cleanup and recovery. This document preserves the invariants that must not be lost
during regression investigations; the code and the tests remain the source of truth for the current behavior.

## Scope and privilege

- Selective execution in the user profile uses the default token for user files and keys. Machine-level operations cover Program Files, Program Files (x86),
  ProgramData and HKLM, and use the already existing elevated instance of WinCore Manager, with the session, the SID and the protected attestation verified.
- There is no resident service, provisioned helper, installer, driver, or signing requirement for this route. The portable copy that starts the elevation must
  have its apphost, DLLs, dependencies and directories under the control of Administrators or SYSTEM; the portable data directory stays separate from the
  dependency paths.
- Machine mutation requires an evidence record written by the elevated instance at the moment of the pre-uninstall capture. The default storage is
  `%ProgramFiles%\WinCoreManager.MachineQuarantine`, with `Evidence` and `Selective`, a DACL restricted to SYSTEM and Administrators, owner Administrators,
  and the ancestor chain verified. Evidence expires after seven days; backups and receipts remain until recovery or a valid disposal.
- The default instance does not list or restore machine receipts; modes and journals do not mix. Receipts bind the SID, the physical scope, the path, the
  consent and the verified identity.

## ProgramData, ACL and administrative chain

- The `C:\ProgramData` root grants ordinary users the ability to create and modify children (`CI` with `WD/AD/WEA/WA`). The old guard, which required all
  ancestors to be under administrative control, blocked any machine-level execution or recovery in ProgramData, even when the vendor's folder was restricted.
- The guard was differentiated (finding E11-A01): for ancestors, it requires preventing replacement, renaming or redirection of the path (`DELETE`,
  `DELETE_CHILD`, `WRITE_DAC`, `WRITE_OWNER` and a trusted owner); for the immediate folder and the object, the link and object guard applies. The Program Files
  guard was not relaxed.
- Machine authority, identity verification, the protected attestation and SID separation remain required. Native qualification with a real elevated token in
  disposable ProgramData and Program Files remains pending.
- SACL and integrity labels: the audit SACL is read only when the process already holds `SeSecurityPrivilege`; WinCore does not enable the privilege silently.
  Without the privilege, the absence of reading is declared in the result and in Backups. A backup with a known SACL that cannot be restored is refused. A system
  ACL or a detectable integrity label prevents full-tree removal and pruning; the standalone removal of a value and recovery continue under their own guards.

## Registry and KTM

- KTM is the first choice for transactional removal and recovery of keys, values, subtrees, provable private protocols and orphaned ARP entries. Availability is
  verified per operation and per phase; a 6801 response before commit discards the transaction and revalidates everything before proceeding on the route without a
  transaction.
- An error at commit has an unknown result: the Registry decides whether the key or value still exists. After the commit, incomplete verification produces the
  `Inconclusive` state, never a silent `Failure`. There is no availability cache and no change to the Windows configuration.
- Standalone values, orphaned ARP, protocols/ProgIDs/Classes and subtrees still require KTM. Without KTM, no key is deleted by the selective flow: an eligible
  configuration leaf in Software receives a verified native backup and remains in place, with an explicit result. Recovery that would require writing to the
  Registry waits for KTM; reconciling an already completed state may occur without writing.
- **Prohibited rename API:** the product, the tests and the scripts must not import or call `RegRenameKey`, `NtRenameKey` or `ZwRenameKey`. On Windows 11
  build 26300, `NtRenameKey` caused blue screens `0x3B` in `nt!CmpKeySecurityIncrementReferenceCount` (2026-12-11). The guards
  `Stage13B_NoAssemblyImportsRegistryKeyRename`, `RegistryRenameGuardTests` and the binary scan in `Test-ReleaseChecksums.ps1` preserve this prohibition.
- Moving or rebuilding a key uses creation of a new key, verification of `MatchesPath` (hive, view and physical path), writing and re-reading of values, native
  types, class, volatility, owner, group, DACL and SACL when available, and deletion only through the verified handle (`NtDeleteKey`). Nothing is written to a key
  that the flow itself did not create; an existing destination or a planted link is a conflict and is refused.
- Legacy `WinCoreQuarantine-<ID>` keys and old receipts remain readable. Legacy copies without proof of identity are not deleted automatically; reconciliation
  distinguishes completed, pending, conflicting and inconclusive states, and never overwrites an occupied destination.
- WOW64 redirection is accepted only for `SOFTWARE`; the physical path is opened in the 64-bit view. Siblings, ancestors, the parallel view and guard stamps are preserved.
- Concurrency limit: the Registry offers no atomic compare-and-exchange and no key locking without KTM. The earlier re-read and the later verification detect
  divergences, but the window between the last check and the deletion is not eliminated; a concurrent write lost in that window is reported and the backup remains
  recoverable. WinCore's internal lock does not prevent other processes.

## Files, directories and volumes

- Identity binds the object and the parent directory on NTFS; ancestors are pinned, and the file is opened by handle without write or delete sharing. Reparse points,
  junctions, symlinks, hard links, mount points, indirect paths and protected scopes are refused.
- On the same volume, quarantine prefers a handle-based move without replacement, preserving identity, streams and ACL. NTFS may recalculate inherited ACEs when the
  parent changes; the receipt records the original descriptor and binds the effective descriptor of the payload; recovery verifies and recomposes the original descriptor.
- On another fixed local NTFS volume, machine quarantine uses `<drive>:\WinCoreManager.MachineQuarantine` when the chain allows it; otherwise it uses the central protected
  journal. The fallback copies the main stream and the alternate streams, flushes, re-reads and compares SHA-256, promotes without replacement, uses
  `MOVEFILE_WRITE_THROUGH` to publish receipts, revalidates the source and removes through the handle. Restoration validates destination, inventory and volume,
  recomposes owner, group, DACL, attributes, creation and last-modified time before publishing, preserves the central backup and generates a new NTFS identity for a
  recreated file or directory.
- Fallback limits: ordinary files with supported attributes up to 1 GiB per object and up to 128 streams. Folders with streams or attributes outside the preservable set
  are not included in full removal. Recovery preserves metadata, but the identity of a recreated directory changes.
- Trees are classified per descendant; mixed folders preserve protected items and accept the selection of eligible ones. Deletion of an empty directory is requested from
  NTFS only when it is empty; a child created after the check makes the kernel refuse the deletion (Win32 145) without deleting the child. Checkpoints are individual: an
  intermediate failure may leave part of the tree locally and part in quarantine; staging associated with the receipt ID may remain for analysis.
- Recovery requires the same parent, the absence of the destination, backup integrity and a compatible volume. A conflict preserves the data and keeps the receipt open for
  a new attempt. An interruption before the final receipt is published leaves the state inconclusive; there is never a durability guarantee against power loss.
- The single inventory of backups and quarantine distinguishes available, recovered, completed, pending, inconclusive, conflict, volume unavailable and access denied.
  Explicit disposal is refused for pending or inconclusive states and for keys still parked; each result, including a failure, leaves a receipt and a coherent state in
  the History.

## Validation and residual risks

- Still pending native qualification in a disposable VM/elevated environment: real UAC acceptance and refusal, real writes and commits in HKLM in both views, real Program
  Files with administrative ACL, elevated creation of the protected storage, Administrator Protection, a positive SACL with `SeSecurityPrivilege`, a native symlink, a
  physically unavailable volume, real lack of space, real vMix/Streamlabs scenarios, administrative disposal, and historical anchors with real Authenticode/ACL.
- Accepted and declared limitations: suspension of Registry mutations without KTM, conservative retention of legacy copies without proof of identity, absence of SACL
  in backups without privilege, the concurrent-write window without KTM, and the absence of atomicity/durability against power loss.
- The historical defect DFC-02 (missing-file dialog on first run) remains archived as not recently reproduced and with an unknown cause, per `AGENTS.md`; preserve the
  instrumentation and reopen only with relevant technical evidence.
