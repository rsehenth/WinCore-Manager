# RC4 functional contracts

The application composition exposes `MainViewModel.Essentials`, `Startup`, `Privacy`, `WindowsApps` and `Drivers`. The last three are
registered in the application and may be null in legacy test compositions. The Nebula integration adds the bindings, navigation and dialogs
to the existing surfaces. Each change command requires the confirmation callbacks described below. A missing or refused callback prevents
the change.

Use [FUNCTIONAL-UI-FIXTURES.json](FUNCTIONAL-UI-FIXTURES.json) to simulate interface states. The JSON is illustrative, with enums by name and
fictitious data. The tests in the `WinCoreManager.Tests` project exercise the services with simulated providers.

## App Center

`EssentialsViewModel` keeps the existing `Results`, `SearchText`, `Category`, `OpenPageCommand` and `RefreshCommand`.

| Contract | Behavior |
| --- | --- |
| `CanUseAppCenter`, `EssentialAppCard.CanInstall` and `Detection` | Mark the entries with an exact WinGet catalog ID. Detection is `Installed`, `NotInstalled` or `NotVerified`. The remaining records can open the official site through the existing command. |
| `SelectedAppIds`, `IsAppSelected(id)`, `SetAppSelected(id, bool)` | The selection persists across filters. The confirmation and the queue use the selected order. |
| `ConfirmInstallation(packages)` | List the name and WinGet ID. Ask for consent for interactive installers, possible UAC prompts, and acceptance of the package/source terms. Return `true` only after confirmation. |
| `InstallSelectedAppsCommand`, `InstallSelectedAppsCancelCommand` | One installer at a time, with the common package reservation. Cancel returns to the queue. If the active run becomes uncertain or requires a restart, the reservation is recorded for the existing interruption review in Updates. |
| `InstallationProgress`, `LastInstallReport` | `Stage` can carry a `UpdateOperation.*` key or an error identifier. `Percent` only accompanies a download with WinGet data. Treat `Waiting` with `QueueBlocked` as a suspended queue. `HistoryIncomplete` indicates a recording failure independent of the installation result. |
| `RefreshAppCenterCommand`, `RefreshAppCenterCancelCommand` | Query history, kits and the installed identity in the catalog in the background. The earlier RC4 detection remains available in `RefreshCommand`. |
| `LoadAppIconAsync(id, token)` | Loads a vendor icon when a valid source is registered. Returns a frozen `BitmapSource` or `null`. Request it only for visible cards and use the Nebula fallback. |
| `AppKits`, `SaveAppKitCommand(name)`, `DeleteAppKitCommand(name)`, `SelectAppKit(kit)` | Reusable local kits, with names of up to 64 characters and at most 32 kits. Selecting a kit fills the selection for review. |
| `AppInstallationHistory`, `AppCenterError` | History also appears in the `AppInstall` type filter. Error identifiers of the surface include `RefreshFailed`, `InstallationFailed`, `KitSaveFailed` and `KitDeleteFailed`. |

Per-app operation states in `AppInstallState`: `Waiting`, `Installing`, `AlreadyInstalled`, `Installed`, `Failed`, `Cancelled`,
`Interrupted`, `RestartRequired`. Show the exit code returned by the installer when available. A final `Installed` result requires exit
code zero and a new query of the installed package.

## Startup

Use `StartupViewModel.Rows`, `ChangeCommand(StartupRow)`, `CancelCommand` and `OpenNativeCommand(StartupRow)`. The same button toggles the
state of a task that has passed the policy. In the reverse direction, it restores the previous state when a matching backup exists. Use
`StartupRow.Entry.CanChange`, `StartupRow.Entry.Stored`, `StartupRow.CanManageInWindows`, `Details` and `Warning` to determine actions and
messages.

| Source | Operation contract |
| --- | --- |
| HKCU Run and the personal folder shortcuts | RC4 flow with the StartupApproved state, persistent backup and verification. The HKCU Run view is shared by WOW64. |
| HKLM Run in 32 and 64 bits | RC4 flow, with elevation and the protection policy. |
| `ScheduledTask` | The action requires a non-elevated session, a logon task exclusive to the current SID, an interactive token, least privilege, and a signed local executable. The task must have a direct action, with no arguments. Microsoft, boot, privileged or protected tasks go to Task Scheduler. |
| `StoreTask` | The declaration comes from the current package manifest. The state is `Unknown`. `OpenNativeCommand` opens the native startup apps page. |
| Common folder | Protected inventory. Eligible folder changes occur in the personal shortcuts. |

## Privacy and Security

Use `PrivacyViewModel.Options`, `Protections`, `LastChange`, `IsChanging` and `RefreshCommand`. Pass the ID to `RestrictCommand` or
`UndoCommand` according to `CanApply` and `CanUndo`. The `ConfirmChange(PrivacyOption, bool undo)` callback must explain the effect and whether
the action applies to the user or to the device. The commands can be canceled before writing. The write confirmation represents the re-reading of
the policy value. The effective state depends on the edition, corporate policies and the Windows component. Earlier settings prevent replacement.
Undo with backup removes the policy created by WinCore.

| ID | Effect of the available policy |
| --- | --- |
| `advertising-id` | Restrict the advertising ID. |
| `optional-diagnostics` | Limit diagnostics to the required level. |
| `tailored-experiences` | Restrict the use of diagnostic data in tailored experiences for the current user. |
| `activity-history` | Prevent new activity publications through the Windows API. |
| `windows-tips` | Prevent Windows tips in compatible editions. |
| `feedback-requests` | Prevent Microsoft feedback requests. |
| `writing-personalization` | Restrict optional writing and typing data sent to improve recognition at Microsoft. |
| `clipboard-sync` | Restrict clipboard synchronization across devices. |

`Protections` is read-only. The IDs are `defender` (real-time), `firewall-domain`, `firewall-private`, `firewall-public`, `smartscreen`
(Explorer shell), `uac` and `memory-integrity` (HVCI running). Treat `Unknown` as an inconclusive reading. Keep `Evidence` to explain the origin.
The `Unconfirmed` state of a change indicates that the backup was preserved, and the interface should offer an inventory refresh.

## Windows apps

Use `WindowsAppsViewModel.RefreshCommand`, `InventoryAvailable` and `Apps`. A read failure is different from an empty inventory. Display `Name`,
`Family`, `FullName`, `Publisher`, `Version`, `CanRemove` and `ProtectionReason`.

| Reason | Suggested text |
| --- | --- |
| `Framework`, `Resource`, `Bundle`, `NonMain` | Support package, resource, bundle or companion package. |
| `NonRemovable` | Windows protects the package or did not confirm that it is removable. |
| `Dependency` | Another package depends on this one. |
| `Metadata`, `Identity` | Signature, state or identity insufficient to approve removal. |
| `OutsideCatalog` | Package outside the supervised removal catalog. |
| `Ambiguous` | More than one match for the package. |

Use `RemoveSelectedCommand(IReadOnlyList<string> fullNames)` only for eligible rows, and bind `ConfirmRemoval(UninstallConfirmationRequest)` to
the supervised dialog. `LatestResult`, `LastReport`, `IsRemoving` and `RemoveSelectedCancelCommand` expose progress and cancellation. `Error`
identifies `InventoryUnavailable`, `SelectionUnavailable`, `SelectionChanged` and `RemovalFailed`. The confirmation mentions possible loss of the
app's local data. The executor revalidates the identity and eligibility immediately before removal in the current profile.

## Drivers

| Contract | Behavior |
| --- | --- |
| `ReadInventoryCommand`, `Installed` | Manufacturer, provider, version, INF, presence of a signature and the signer as reported by Windows. |
| `SearchUpdatesCommand`, `SearchUpdatesCancelCommand`, `Search` | WUA explicitly queries Windows Update. Show `Partial`, `RestartPending` and `Candidates`. The version can be inferred from the title when WUA includes it. The date is reported by the API. `SignatureVerified=null` indicates that the signature is still unknown in the search. |
| `ReadHistoryCommand`, `History`, `HistoryComplete` | Combines the WUA history and the journal of supervised attempts. Reconciliation requires compatible identity, revision, client, origin and time. Preserve the operation, result, HRESULT and restart when known. |
| `PrepareCommand(IReadOnlyList<DriverIdentity>)`, `Plan` | Prepare the selected GUID and revision pairs, with hardware matches, INF entries eligible for export and the restart effect. `ImpactVerified` indicates that the minimum information was confirmed. |
| `ConfirmBackup(infNames)`, `BackupCommand`, `BackupCancelCommand`, `LastBackup` | Confirm the published `oem*.inf` names. The backup requires an elevated run and is stored in `%ProgramFiles%\WinCoreManager.DriverBackups\<guid>`, with the result per INF in `backup.json`. Handle divergences and cancellation. |
| `InstallationEnabled` and `Plan.ExecutorEnabled` | Both are false in the candidate. The UI shows the plan. The executor requires confirmation and revalidates the official revision in Windows, with mutations blocked until homologation. Direct recovery is unavailable. The panel shortcut opens Device Manager. |

`DriversViewModel.Error` exposes `InventoryFailed`, `SearchFailed`, `HistoryFailed`, `BackupFailed` and `InvalidSelection`. `IsWorking`
indicates an active operation.

## Uninstaller

The scanner keeps HKCU and HKLM records distinct even when the metadata matches. `UninstallerItemRow.ReadIconAsync(token)` lets you request the
icon registered at a verifiable local path, and returns `null` in other cases. The integration can keep the current presentation and call this
method when there is room for icons.

## Technical references

- [WinGet install](https://learn.microsoft.com/windows/package-manager/winget/install), [WinGet list](https://learn.microsoft.com/windows/package-manager/winget/list) and the [WinGet catalog](https://github.com/microsoft/winget-pkgs).
- [Task Scheduler RegisteredTask.Enabled](https://learn.microsoft.com/windows/win32/taskschd/registeredtask-enabled), [StartupTask](https://learn.microsoft.com/uwp/api/windows.applicationmodel.startuptask), [Get-AppxPackageManifest](https://learn.microsoft.com/powershell/module/appx/get-appxpackagemanifest) and [WOW64](https://learn.microsoft.com/windows/win32/winprog64/shared-registry-keys).
- [Privacy Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-privacy), [System Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-system), [Experience Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-experience) and [TextInput Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-textinput).
- [Get-AppxPackage](https://learn.microsoft.com/powershell/module/appx/get-appxpackage), [Windows Update Agent](https://learn.microsoft.com/windows/win32/api/_wua/), [Win32_PnPSignedDriver](https://learn.microsoft.com/previous-versions/windows/desktop/whqlprov/win32-pnpsigneddriver) and [PnPUtil](https://learn.microsoft.com/windows-hardware/drivers/devtest/pnputil-command-syntax).
