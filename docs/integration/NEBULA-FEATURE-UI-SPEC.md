# Integration specification — new Nebula screens

The five screens are in `tools/NebulaFeaturesHarness` with synthetic data. Nothing in `src/` was changed: the menu, the ViewModels and the
application services remain the same.

## Run

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project tools/NebulaFeaturesHarness -c Release -- --page apps --theme Dark --lang pt-BR
```

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" test tests/NebulaFeaturesHarness.Tests -c Release
```

`--page`: `apps`, `startup`, `privacy`, `windows`, `drivers`. Screenshots: `--out <folder>`. Both projects stay outside the solution.

## Steps to bring a screen into the application

1. Copy the view to `src/WinCoreManager/Views`, `Components/*` and `Themes/FeatureStyles.xaml` (once only).
2. In the XAML: `xmlns:loc` becomes `clr-namespace:WinCoreManager.Localization`; adjust `x:Class`, `xmlns:c`, `xmlns:h` (without `;assembly=`) and the
   `Source` of the dictionary (`/NebulaFeaturesHarness;component/…`). `{loc:Loc}` and `{loc:Localized}` have the same names on purpose.
3. Copy the keys used from `tools/NebulaFeaturesHarness/Strings*.resx` (see "Texts").
4. Connect to the real ViewModel, usually through a presentation adapter (see "Bindings").
5. Only then add the page to the menu.

The harness resolves the text when the screen loads. In the application, `{loc:Loc}` switches language live, but texts built in the ViewModel
(`SelectedText`, `InstallText`, `CountText` and similar) must be recalculated when `LocalizationService.Culture` changes, as
`EssentialsViewModel` already does.

## Texts

| Item | Action |
| --- | --- |
| Prefixes `AppHub.`, `Privacy.`, `Drivers.`, `Common.` | New. If a service returns formatted text with arguments, include the prefix in the `BuildCatalog` of `LocExtension.cs`. |
| `Startup.`, `Optional.` | Already recognized. |
| `Text.Format` / `Text.Get` | Replace with `LocalizationService.Current.Format` / `[key]`. |
| `Optional.Description`, `Suggested`, `Others`, `SelectEligible`, `Clear`, `RemoveCount`, `Empty` | Already exist in the application with different text. Keep the application's text unless a product decision says otherwise. |
| `Text.Of(pt, en)` in `SampleData.cs` | Sample data only. In the application, name, description and consequence come from resources indexed by the item identifier. |

## Reusable components

| Component | Input | Use |
| --- | --- | --- |
| `Components/AppIcon` | `Source` (ImageSource), `FilePath`, `Title` | Service icon; otherwise the local file icon; otherwise initials. UNC, relative paths and non-fixed drives are not queried. |
| `Components/SearchField` | `Query` (TwoWay), `Placeholder` | Search with icon and helper text. |
| `StatusBadge` (DataTemplate) | `{ Text, Tone }` | `Neutral`, `Success`, `Warning`, `Danger`, `Info`, `Locked`. Glyph + text + tone. |
| `SelectableCard` (CheckBox Style) | `IsChecked`, `IsEnabled` | Card checkable by mouse and keyboard. |
| `EmptyPanel` (HeaderedContentControl Style) | `Tag` = geometry, `Header`, content | Empty state. |
| `IconButton`, `Cell` | — | Icon button (always with an accessible name) and a cell with ellipsis. |

## Rules the integration must keep

- Without a reading, show `—`; never `0`, a percentage or an estimated size. Indeterminate bar when `Percent` is null.
- Install, remove, change privacy and restore a driver all go through confirmation. Reuse `UninstallConfirmDialog`, `MaintenanceConfirmDialog` or
  `LocalizedDialog`. The `UninstallConfirmDialog` button says "Uninstall": installing or backing up requires one of the other three.
- Startup toggle only where there is a command (`Entry.CanChange`). `OnSwitchClick` returns the drawing to the value read; do not remove it.
- Defender, SmartScreen, memory integrity, firewall and encryption: read-only, with an official shortcut. Do not create a toggle.
- Open only URIs from a fixed list (`windowsdefender:`, `ms-settings:`, official catalog pages).
- Nothing restarts the computer on its own.

## Expected bindings

The full types are in `tools/NebulaFeaturesHarness/Contracts.cs`. `(T)` = TwoWay.

### App Center — `AppHubView`

| Level | Properties | Commands |
| --- | --- | --- |
| Page | `SelectedTab`(T: 0 catalog, 1 kits, 2 queue, 3 history), `SearchText`(T), `FilterOptions`, `SelectedFilter`(T), `Categories{Name,Count}`, `SelectedCategory`(T), `Groups{Name,Apps}`, `Selected`, `HasSelection`, `SelectedText`, `InstallText`, `InstalledText`, `KitName`(T), `IsLoading`, `IsEmpty`, `Error` | `Refresh`, `Install`, `ClearSelection`, `Remove(app)`, `OpenPage(app)`, `SaveKit` |
| App | `Name`, `Publisher`, `Description`, `Icon`, `IconPath`, `IsSelected`(T), `CanSelect`, `Installed`, `ManualOnly`, `State{Text,Tone}` | — |
| Kits | `Kits{Name,Description,Apps,CountText,HasMissing,IsCustom}` | `SelectKit(kit)`, `DeleteKit(kit)` |
| Queue | `Queue{Name,Icon,IconPath,Stage,Detail,IsActive,IsIndeterminate,PercentValue,PercentText,CanCancel,CanRetry}`, `HasQueue`, `IsQueueEmpty`, `QueueDone`, `QueueTotal`, `QueueText`, `RestartRequired` | `CancelItem(item)`, `Retry(item)`, `CancelAll` |
| History | `History{WhenText,Name,Version,Result,Detail}`, `IsHistoryEmpty` | — |

### Startup — `StartupView`

Uses the names of the existing `StartupViewModel` and `StartupRow`. A test connects the screen to the real RC4 ViewModel.

| Field | Status |
| --- | --- |
| `Rows`, `SelectedRow`, `SearchText`, `StatusOptions`, `SelectedStatus`, `SourceOptions`, `SelectedSource`, `TotalCount`, `EnabledCount`, `DisabledCount`, `CountText`, `Message`, `Warning`, `HasSelection`, `IsBusy`; `Refresh`, `Cancel`, `Change`, `OpenNative`, `OpenLocation` | Exist |
| Filters | In the harness, `DisplayMemberPath="Label"`. In the application, return to `ItemTemplate="{StaticResource LocalizedLabelTemplate}"` |
| `row.Impact` (text) | **New and optional.** Absent or null shows "Not measured" |
| Icon | `AppIcon FilePath="{Binding FilePath}"`; no new field |
| `x:Name` | `StartupGrid`, `StartupSearch`, `StatusFilter`, `OriginFilter`, `SummaryCards`, `EntryDetails` preserved |

Integration: replace the content of `StartupPage.xaml`, add `OnSwitchClick` and the column rule to the code-behind.

### Privacy and Security — `PrivacyView` (new page)

| Level | Properties | Commands |
| --- | --- | --- |
| Page | `SelectedTab`(T: 0 overview … 4 history), `IsLoading`, `Error`, `Message`, `ToReviewText`, `ProtectionsText`, `ChangesText` | `Refresh` |
| Findings | `Findings{Title,Description,Severity,ActionLabel,TargetTab}` | `OpenFinding(f)` |
| Settings | `Tracking`, `Permissions` = `{Name,Settings[]}`; `IsTrackingEmpty`, `IsPermissionsEmpty`; item `{Name,Description,Consequence,State,RequiresAdmin,CanChange,ChangeLabel,CanUndo,UnavailableReason}` | `Change(item)`, `Undo(item)` |
| Security | `Security{Name,Description,State,Guidance,LinkLabel,Link}` | `OpenOfficial(item)` |
| History | `History{WhenText,Setting,From,To,Result,CanUndo}`, `IsHistoryEmpty` | `UndoChange(change)` |

### Windows apps — `WindowsAppsView`

Replaces the content of `OptionalWindowsAppsWindow.xaml`. It keeps the `x:Name`s and the handlers of the current code-behind: `Search`, `Category`,
`ShowAbsent`, `Controls`, `AppList`, `Suggested(Title)`, `Others(Title)`, `Empty`, `Status`, `Progress`, `CancelBatch`, `Remove`, `CloseButton`;
`OnFilter`, `OnSelectSuggested`, `OnSelectEligible`, `OnClear`, `OnRefresh`, `OnRemove`, `OnCancelBatch`, `OnStoreLink`.

One difference: `Search` is a `SearchField`, not a `TextBox`. Replace `Search.Text` with `Search.Query`, and `TextChanged` with observing
`QueryProperty` (the harness shows how). `Search.Focus()` must focus the inner box (`MoveFocus`).

| Row field | Status in `OptionalAppRow` |
| --- | --- |
| `Name`, `Eligible`, `IsSelected`, `Summary`, `Impact`, `Identity`, `Method`, `StoreLinkVisibility` | Exist |
| `Icon` / `IconPath` | New (AppX package logo) |
| `Classification{Text,Tone}`, `Protection{Text,Tone}` | New, derived from `App.State` and `Definition` (they are internal; the binding needs a public property) |
| `ProtectionReason`, `Dependencies` | New. Visible reason without expanding; empty when eligible |

### Driver updater — `DriversView` (new module)

| Level | Properties | Commands |
| --- | --- | --- |
| Page | `SelectedTab`(T), `IsSearching`, `Error`, `Message`, `RestartRequired`, `InstalledCount`, `UpdateCount`, `ProblemCount`, `LastSearchText` (texts; `—` without a reading) | `Search`, `Cancel` |
| Updates | `Updates`, `HasUpdates`, `IsUpToDate`, `AllSelected`(T), `SelectionText`, `BackupBeforeInstall`(T), `InstallationEnabled`, `IsInstallationLocked` | `Install` |
| Update | `Device`, `Manufacturer`, `Class`, `InstalledVersion`, `AvailableVersion`, `Source`, `Signature`, `SizeText`, `RequiresRestart` (`bool?`), `RestartText`, `IsSelected`(T), `CanSelect`, `HasStage`, `Stage`, `IsActive`, `IsIndeterminate`, `PercentValue`, `Error` | — |
| Devices | `SearchText`(T), `Devices{Device,Manufacturer,Class,Version,Date,Signature,State}` | — |
| Backup | `Backups{WhenText,Contents,Size,Path}`, `IsBackupsEmpty` | `Backup`, `Restore(b)`, `OpenFolder(b)` |
| History | `History{WhenText,Device,Change,Result,Detail}`, `IsHistoryEmpty` | — |

## Snapshot of the in-progress backend (2026-11-27)

Reading of the `sol-functional-rc4` copy, done only to point out differences. The screens do **not** depend on these files, and they may have
changed.

| Screen | In the backend | Adaptation needed |
| --- | --- | --- |
| App Center | `EssentialsViewModel.AppCenter.cs`: `SelectedAppIds`, `InstallationProgress{AppId,State,Stage,ExitCode,Percent}`, `AppKits{Name,AppIds}`, `AppInstallationHistory`, `AppCenterError`; `InstallSelectedApps`, `SaveAppKit(name)`, `DeleteAppKit(name)`, `ConfirmInstallation` | `IsSelected` ↔ `SelectedAppIds`; `AppInstallState` → `Stage{Text,Tone}` (includes `AlreadyInstalled`, `Interrupted`, `RestartRequired`); the page's `RestartRequired` = some item in that state. I did not see "retry item" or "cancel one item": hide them with `CanRetry`/`CanCancel` false |
| Privacy | `PrivacyViewModel`: `Options{Option.Id,State,CanApply,CanUndo}`, `Protections{Id,State,Evidence}`, `LastChange`; `Restrict(id)`, `Undo(id)` | 7 options (`advertising-id`, `optional-diagnostics`, `tailored-experiences`, `activity-history`, `windows-tips`, `feedback-requests`, `writing-personalization`): texts by `Id`. No permissions (the tab shows the empty state), no history list (read from `HistoryService` or hide `UndoChange`), and no findings (derive from `Options` and `Protections`). `ConfiguredExternally` → `Locked` + reason; `PendingRecovery` → `Warning` |
| Drivers | `DriversViewModel`: `Installed`, `Search{Candidates,Partial,RestartPending}`, `History`, `Plan`, `LastBackup`, `InstallationEnabled` (today `false`), `Error`; `SearchUpdates`, `ReadInventory`, `Prepare(ids)`, `Backup(inf)` | `InstallationEnabled` maps directly. A candidate has no size (`—`) and no installed version (match by `HardwareId`). `DriverRebootBehavior`: `Never`→false, `Always`→true, others→null. `SignatureVerified` null → "Not verified". No restore: hide `Restore`. `Partial` needs a warning in `Message` |
| Windows apps | `WindowsAppsViewModel`: `Apps`, `RemoveSelected(packageFullNames)`, `ConfirmRemoval` | There is a separate `WindowsAppRow` in the backend; check the names before binding |
| Startup | `StartupViewModel` changed (Store tasks) | The names used by the screen stay the same in the snapshot; run the real ViewModel test after the merge |
| Texts | `Strings*.resx` changed | Merge the keys by hand |

## Assets

No new files. The screens use geometries from `Themes/Icons.xaml` (`Box`, `Power`, `Shield`, `Cpu`, `Windows`, `Download`, `History`, `Check`,
`External`) and Segoe Fluent glyphs already used in the application. The goat logo (`app.ico`) does not change. Third-party logos were neither downloaded
nor included: the icon comes from the system or the service, with initials as the fallback.
