# Privacy and services — validation matrix

> Current technical document, consolidated in the 1.1.3 documentation cleanup from the original RC.18 record. The historical page at
> `docs/rc18-privacy-services.md` remains a short redirect to preserve links and anchors in release notes and the changelog. The full original
> historical content is preserved in the external archive of the cleanup.

## Root cause of the blocks

1. `WindowsPrivacyPlatform.PolicyWritesValidated` was fixed at `false` and blocked applying and restoring the seven options, on any computer. It was
   removed. The decision is now made per option (`WindowsPrivacyPlatform.Authorize`).
2. `ManagementEvidence` treated any non-zero return from `NetGetAadJoinInformation` as a failure. On a computer without Entra ID, the function returns
   `S_FALSE` (1), which is a success code, with a null pointer. Because of this, the authority stayed `Unknown` on personal computers. This blocked privacy and
   also the background apps control of PR #19, which uses the same probe. Now only a negative HRESULT (`FAILED`) counts as a failure.
3. A corporate account merely registered in Windows (workplace join, `DSREG_JOIN_TYPE = 2`) was treated as a managed device. It does not give the organization
   policy authority over the device. Entra join (`1`), domain and MDM still indicate organizational management, and an unknown join type results in unknown
   authority.

## Per-option decision (privacy)

Before offering the change, and again immediately before writing (`CompareExchange` → `CanWrite`), WinCore checks:

| Condition | Result |
|---|---|
| Domain, Entra ID (device) or MDM detected | Externally managed: read-only |
| Domain, Entra or MDM probe failed | Blocked due to insufficient evidence |
| The option's own MDM policy in `PolicyManager\current\{device,SID}\<Area>` (value or `_ProviderSet`) | Externally managed for this option |
| Failure reading the PolicyManager | Blocked due to insufficient evidence |
| Value already present in the policies key, without a WinCore backup | External policy (local or domain): read-only |
| Edition without policy support | Unavailable in this Windows version |
| Session without elevation or an account different from the desktop account | Requires an administrator or the same account |

No precedence between GPO and MDM is assumed: any administrative source for the option blocks the write. WinCore only creates a missing policy value, and
only removes it if it still holds the value written by WinCore.

### Matrix of the seven options

Source: Policy CSP (learn.microsoft.com/windows/client-management/mdm/policy-csp-privacy, -experience, -system, -textinput).

| Option | Controlled setting | Policy key (restrictive value) | Policy CSP (MDM) | Scope | Requirements | Known limitations |
|---|---|---|---|---|---|---|
| advertising-id | Turns off the advertising ID | `HKLM\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo\DisabledByGroupPolicy` (1) | Privacy/DisableAdvertisingId | Device | Win10 1607+, Pro/Enterprise/Education | The user's preference is not read |
| optional-diagnostics | Limits diagnostics to the required level | `HKLM\…\DataCollection\AllowTelemetry` (1) | System/AllowTelemetry | Device | Win10 2004+, Pro/Enterprise/Education | Required diagnostics continue; the value 0 is valid only in Enterprise and Education editions |
| tailored-experiences | Turns off tailored experiences with diagnostic data | `HKCU\SOFTWARE\Policies\Microsoft\Windows\CloudContent\DisableTailoredExperiencesWithDiagnosticData` (1) | Experience/AllowTailoredExperiencesWithDiagnosticData | User | Win10 1703+; same account as the desktop | The user's preference is not read |
| windows-tips | Turns off Windows tips | `HKLM\…\CloudContent\DisableSoftLanding` (1) | Experience/AllowWindowsTips | Device | Enterprise/Education only | Not effective in the Pro edition (documented) |
| feedback-requests | Hides feedback requests | `HKLM\…\DataCollection\DoNotShowFeedbackNotifications` (1) | Experience/DoNotShowFeedbackNotifications | Device | Win10 1607+, Pro/Enterprise/Education | The local preference (`HKCU\Software\Microsoft\Siuf\Rules`) is read only in the documented combinations |
| writing-personalization | Turns off data collection to improve writing | `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\TextInput\AllowLinguisticDataCollection` (0) | TextInput/AllowLinguisticDataCollection | Device | Win10 1607+, Pro/Enterprise/Education | Does not prove all personalization behavior |
| clipboard-sync | Turns off clipboard synchronization across devices | `HKLM\…\System\AllowCrossDeviceClipboard` (0) | Privacy/AllowCrossDeviceClipboard | Device | Win10 1809+, Pro/Enterprise/Education | The account's preference is not read |

### Displayed state and source

- **Observed state**: restricted by policy; policy present with another value; set by MDM; no policy (the user's preference applies, and it is not read);
  unknown when the reading fails. A missing value is never presented as enabled or disabled.
- **Source**: no policy; WinCore (with backup); local or domain policy; MDM; unknown.
- **Availability**: available; requires an administrator; same account; externally managed (organization or the option's MDM); external policy; blocked due to
  insufficient evidence; unavailable in this edition.

### Backup and restoration (privacy)

The v1 backup format was kept and is compatible with existing backups. It records the identifier, the original absence of the value (`Before = null`) and the
written value (`After`, DWORD). The backup is saved before the write. If the write is not confirmed by re-reading, the backup is preserved and the result
appears as unconfirmed. Restoration revalidates authority and permissions, and only removes the value if it is still the value written by WinCore. If another
source changed the value, the result is a conflict and the backup is preserved.

## Services

The catalog queries **16 services** in the Service Control Manager (SCM). **15 are potentially manageable**, under the conditions below. The running state
(running, stopped, transitioning or unavailable) is shown separately from the startup type (Automatic, Automatic (delayed start), Manual or Disabled). The
compact list has search, filters and per-service details.

| Service | Possible startup types | Specific restrictions |
|---|---|---|
| DiagTrack, dmwappushservice, RetailDemo, MapsBroker, SysMain, XboxGipSvc, XblAuthManager, XblGameSave, XboxNetApiSvc, lfsvc, PhoneSvc | Automatic, Automatic (delayed start), Manual, Disabled | Win32 services hosted by `svchost.exe` in System32, with the `-k` group. The four Xbox services are handled individually. |
| RemoteRegistry | Manual, Disabled | WinCore can stop the service when permitted. Starting and restarting are unavailable. |
| WerSvc | Automatic, Automatic (delayed start), Manual | Disabling is unavailable. |
| Spooler | Automatic, Automatic (delayed start), Manual, Disabled | Expected executable `spoolsv.exe`. With use by a physical or network printer, or when the use is uncertain, Manual, Disabled and Stop are unavailable. Restart can be offered if the other conditions allow it. |
| WSearch | Automatic, Automatic (delayed start), Manual, Disabled | Expected executable `SearchIndexer.exe`. The general dependency restrictions apply. |
| WbioSrvc | Read-only | Protected biometric service to preserve face or fingerprint sign-in. |

WinCore checks the existence, the Win32 identity, the expected image in System32, the startup type and the dependents in the SCM. Types outside the supported set
are protected. Without evidence about dependents, management is blocked. Known dependents prevent Disable, Stop and Restart. The mode already in use is omitted
from the options. Domain, Entra ID, MDM or the service configuration in the local GPO block the operation. Unknown authority, an unreadable security model or an
uninterpretable service line also block it. Access to the SCM and the rights for the action are verified by Windows. The interface offers to request elevation
when needed.

**Start** appears for a stopped service whose policy allows Automatic and whose current type permits running. **Stop** requires a running service, proof of no
dependents, and no detected use by the module. **Restart** requires the start conditions and proof of no dependents. The SCM may still refuse any action. WinCore
asks for confirmation, re-reads the state and the configuration, and verifies the final state. Restart only attempts the start after confirming the stop. The
history records the result, including when the action is left without confirmation. These controls change only the running state and are transient.

When changing the startup type, WinCore confirms with the user, acquires the backup repository lock, and re-reads the configuration and the backup. It records the
type, binary, mode and delay flag before writing. The change covers only the startup. In Manual or Disabled, the delay flag is preserved. The result is confirmed
by re-reading and goes to the history as `service-<name>`.

Restoration revalidates the identity, the written mode and, when applicable, the delay flag. It also revalidates local authority, the GPO and the permissions before
writing. It restores the original mode and its delay when applicable. External removal, replacement or reconfiguration produces a conflict and preserves the backup.
If the identity and the configuration already match the original state, only the backup is discarded. Earlier backups remain readable.

## Known limits

- Neither the Registry nor the SCM offers an atomic compare-and-swap. WinCore re-reads immediately before writing and verifies afterwards, but an external process
  may still act between the re-reading and the write. WinCore reports a conflict or an unconfirmed state when it detects a divergence. The window between reading and
  writing is not eliminated.
- WinCore's internal lock does not prevent changes by other processes.
- The local GPO is verified (see above). A security model applied manually with `secedit /configure`, however, is written only to the `secedit.sdb` database, which
  requires elevation and an export to be read, and is not detected. The later verification and the conditional restoration check the observed values and do not
  identify their origin in that scenario.
- User preferences (except the feedback frequency) are not read. As a result, the effective state without policy appears as "the user's preference applies".

References: https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetjoininformation ;
https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetaadjoininformation ;
https://learn.microsoft.com/en-us/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement ;
https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-controlpolicyconflict ;
https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-changeserviceconfigw

## Mandatory validation before publication

The development audit validated the flows with simulated providers and used the real platform for read-only queries. Policy writes, startup changes and
restorations, and execution controls still require real validation.

Use disposable VMs with snapshots, without the owner's data, on Windows 10 22H2 and Windows 11, with the Pro and Enterprise editions as each option requires:

1. Apply and restore the seven eligible privacy options. Check the Registry, the backup in `%ProgramFiles%\WinCoreManager.PrivacyBackups` and the history.
2. Cover the 15 eligible services that exist in the matrix. Validate the allowed modes, the restoration, including Automatic (delayed start), and the absence of an
   immediate effect on the running state. Check with `sc qc` and `sc query`.
3. Validate Start, Stop and Restart where they are available, including refusal by the SCM and the result without confirmation. Check the restrictions for
   RemoteRegistry, WerSvc, Spooler and dependents, and the protection of WbioSrvc.
4. Confirm refusal without rights, with a local GPO and under external management. Validate conflicts when another source modifies the Registry or the SCM after the
   backup. Confirm that restoration preserves the backup in conflict.
5. Record the Windows evidence, the backups and the history alongside the candidate.

Publication depends on this validation, even with CI approved.
