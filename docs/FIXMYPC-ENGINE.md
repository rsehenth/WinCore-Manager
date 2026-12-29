# FixMyPC engine

FixMyPC reads what the services of WinCore Manager already know about the computer, says what deserves attention and runs only the
actions a person chose, reviewed and confirmed. It uses no artificial intelligence and sends nothing about the computer anywhere.

The code is in `src/WinCoreManager/Services/FixMyPc/`. The application builds the engine only when something asks for it
(`App.xaml.cs`), and `MainViewModel.Attach` gives it the locks of the existing pages.

## Flow

1. `FixMyPcEngine.AnalyzeAsync(request, progress)` reads the sources in parallel and returns a `FixAnalysis`. It never starts a tool.
2. `Recommendations` holds what was concluded, from the most to the least important. `Checks` holds tools that nobody needs to run.
3. `CreatePlan(selections)` accepts only actions and targets that this analysis offered, puts them in order and runs nothing.
4. `plan.Confirm()` is the yes of the person to that exact plan. The fingerprint covers the plan, the order, each action, target and scope.
5. `RunAsync(plan, confirmation, progress)` runs one step at a time and returns a `FixRun`, with the state of each step and the analysis
   updated with what changed.
6. `UndoAsync(step)` puts back a step whose `CanUndo` is true. It only undoes the change that the step itself made. `Cancel()` stops an analysis or a run.

`RunAsync`, `UndoAsync` and `CreatePlan` belong to the interface thread, like the locks they use. Starting a second operation while one is
in progress throws `InvalidOperationException`. After a run or a new analysis, older plans are refused.

## Profiles

| Source | Quick | Complete |
| --- | --- | --- |
| Hardware diagnosis | Quick, a few seconds | Quick, or one minute of sensors when `DetailedHardware` is on |
| Cleanup | Reports, dumps, thumbnails and driver caches | Also the temporary folder, npm, pip and NuGet |
| Startup, update history, network adapters, protections, file extensions, System Restore | Yes | Yes |
| Privacy settings, busy processes (12 seconds), registered programs | No | Yes |
| Updates through WinGet (contacts its catalogs) | No | Only when `OnlineUpdates` is on |
| Connectivity diagnosis (contacts public servers) | No | Only when `OnlineConnectivity` is on |

Each source has its own limit: 12 seconds in the quick profile and 60 in the complete one. The hardware diagnosis has 110. A source that
fails, hangs or is refused leaves its part out, and `sources.coverage` tells how many checks are missing. A list that the Updates page
already has is used in both profiles, because it costs nothing.

## Levels

| Level | Meaning |
| --- | --- |
| `ConfirmedProblem` | The evidence shows that something is wrong. |
| `Indication` | Something may be wrong and needs a look. |
| `Opportunity` | Nothing is wrong, but there is a measured gain. |
| `Prevention` | Nothing is wrong. It lowers a risk. |
| `Optional` | Nobody needs to do it. It never has a severity. |
| `Unavailable` | It could not be read. It is never a problem. |

There is no score. A computer with nothing to recommend gets an empty list, or only the note about what could not be read.

## Rules

The conclusions of the [hardware diagnosis](HARDWARE-DIAGNOSIS.md) come ready and keep their words, severity and confidence.
`FixMyPcRules.HardwareLinks` only gives some of them another level, a page or an action. The other rules are:

| Rule | Limit and reason |
| --- | --- |
| `sources.coverage` | Counts what was not read, once, instead of one warning for each check. |
| `windows.check` | Suggests DISM and SFC checks only after shutdowns on different days or file system errors, which can cut a file short. |
| `windows.files`, `windows.image`, `windows.wmi`, `volume.scan` | Only from the answer of a tool that ran in this session. A repair is recommended only after a check found damage. |
| `cleanup.files` | From 100 MiB in one category. It is an opportunity only when the Windows volume is low on space; otherwise it is optional. A folder that was not read to the end says that its size covers only what was analyzed. |
| `cleanup.recycle-bin` | From 1 GiB. It holds personal files, so it only opens the Cleanup page. |
| `updates.winget`, `updates.available`, `updates.unknown` | From the WinGet list, without the offers the person hid. An unknown version is not called an update. A list the Updates page already had is used when nobody asked for a new one; the card, the area and the exported file then tell the date of that list and that this analysis did not refresh it. |
| `updates.failing` | Two failures in 30 days since the last success. |
| `startup.impact` | High impact measured by Windows. The name or the maker of the program never counts. |
| `startup.missing` | Windows answered that the file does not exist on a fixed local drive. |
| `startup.duplicate` | The same file with the same arguments, twice. It only opens the page. |
| `process.load` | Use during the whole window: 12 seconds of processor, 50 MB/s of disk, a quarter of the memory, or half of the graphics card. It is always optional, because a game or a render does the same. |
| `network.connection` | No connected adapter, no usable address, no gateway or no DNS server. One adapter that works is enough. |
| `network.internet` | From the connectivity diagnosis. Blocked ping alone is not a missing connection, and speed is never deduced. |
| `security.protection` | A protection Windows reports as off. It does not look for malware. |
| `privacy.sharing` | Three of five settings that share data for ads or optional diagnostics. |
| `settings.extensions`, `settings.restore` | Hidden file extensions; System Restore off or without points. |
| `programs.entries` | Registered programs whose folder is gone. Only a count: size, name and use never suggest removal. |

## Actions

FixMyPC has no command of its own. Each action is an entry of `FixActions`, run by the service that already owns it, with the target the
analysis found.

| Action | Service | Administrator | Cancel | Undo | How the end is checked |
| --- | --- | --- | --- | --- | --- |
| `windows.check-image`, `windows.scan-image` | DISM | Yes | Anytime | Nothing to undo | Answer of the tool |
| `windows.verify-files` | SFC, verify only | Yes | Anytime | Nothing to undo | Answer of the tool |
| `windows.verify-wmi` | WMI repository check | Yes | Anytime | Nothing to undo | Answer of the tool |
| `volume.scan` | CHKDSK, online scan | Yes | No | No | Answer of the tool |
| `windows.repair-image` | DISM, restore health | Yes | Only with a second consent | No | Another check |
| `windows.repair-files` | SFC, scan now | Yes | Only with a second consent | No | Another check |
| `network.flush-dns` | DNS cache | Yes | No | Nothing to undo | Answer of the tool |
| `startup.disable` | Startup page, one entry | Depends on the entry | Between steps | Yes | Setting read again |
| `settings.show-extensions` | Tweaks | No | Between steps | Yes | Setting read again |
| `cleanup.files` | Cleanup page, one category | No | Anytime | No | Items left |

- A plan reads first, then repairs, then changes settings, then deletes. The Windows repairs wait for the volume scan, and the file repair
  waits for the image repair. When one does not succeed, the ones that depend on it are not run and the others go on.
- `FixMyPcRules.HoldOf` says why an action cannot run. The page shows the action with its reason and nothing to select, and the executor asks the same question again
  before each step. The Maintenance page is not affected.
- `MaintenanceOnly`: both Windows repairs are recommended here and run on the Maintenance page until they are validated on real computers. The way to
  run them stays in the engine behind `RepairsReleased`, which the application never sets.
- `DiskUnknown`: the volume scan may correct small errors, so it also needs drives that answered. It is held back when the hardware reading failed, was cancelled, could not
  read the drives or their events, or when any drive did not tell its health. The checks that only read stay available.
- `DiskAtRisk`: with signs of a failing drive, the volume scan and both repairs are held back. The advice is a
  backup. Volumes are not matched to drives, so one drive at risk, or without an answer, holds back all of them. The risk stays until the drives and the events are both read again: a failed reading never clears it.
- The cleanup uses the scan the person reviewed. A file that changed or appeared later is kept. A folder too large to read in time keeps what was already found, and the
  analysis ends as partial; only the files found can be cleaned.
- A repair that ends well is `Unverified` until another check confirms it. A check that finds damage is `Verified`: it did its job.

`FixStepState` is `Verified`, `Unverified`, `Partial`, `Failed`, `Cancelled`, `RestartRequired`, `ProblemPersists` or `NotRun`, and
`FixReason` says why.

## What each module does here

| Module | Use | Notes |
| --- | --- | --- |
| Hardware diagnosis, My Computer, Sensors | Integrated | One session, without a second reading |
| Maintenance | Integrated | Checks, online scan and DNS cache. The repairs are recommended and open the page |
| Maintenance: offline CHKDSK, WMI repair, full repair, startup options | Individual review | On the page |
| Cleanup: Windows, driver and developer leftovers | Integrated | Ten categories of the existing engine |
| Cleanup: browsers, Discord, Recycle Bin | Individual review | They hold personal data |
| Startup | Integrated | One entry at a time; protected entries are never offered |
| Tweaks: file extensions | Integrated | |
| Tweaks: power plans, animations and the others | Not appropriate | Personal preference without evidence of a problem |
| Updates | Individual review | The page has the queue, the protections and the preparation of WinGet |
| Privacy and Security | Individual review | Each protection has its own confirmation in Windows |
| Disk health, Process Monitor, System Restore | Recommendation only | |
| Network diagnosis | Recommendation only | The DNS benchmark stays on its page. FixMyPC never changes DNS, TCP/IP or adapters |
| Uninstaller | Recommendation only | |
| Gaming Boost | Not appropriate | It works for one game session, not for the computer |

## Privacy

`FixFacts` and `DiagnosticSession.Facts` have paths, addresses and serial numbers. They stay in memory: they are not serialized and
`FixFacts` prints only its own name. `FixReport` is the only shape that may be saved, compared or exported. Its fields are copied one by
one, names that came from the computer are left out, and `FixMyPcTests` keeps the list of what is allowed.

## The page

`FixMyPcViewModel` holds the session that the five tabs of `FixMyPcPage` show. Opening the page or changing tabs analyzes nothing, and the
engine is only built by the first analysis.

- A request with `HardwareOnly` runs only the hardware diagnosis. When the system was already analyzed, `Current` keeps what is known about
  it and takes the new hardware.
- The plan on the screen is the one that `Confirm()` accepts. Choosing something else, or a new analysis, discards it. A plan with something
  that cannot be undone, or that may restart Windows, asks once more; interrupting a repair has its own warning.
- `FixMyPcHistoryStore` keeps the 50 newest reports in `fixmypc-history.json`, next to the other histories. A report has no plan, so an old
  entry can be read and exported and never run.
- `FixDocument` is what the history detail, the HTML and the TXT show. The HTML has everything inside it, asks for nothing on the internet
  and treats every value as text.

## What it cannot do

- A result says what the tools reported. It does not prove that the computer is fast, safe or free of malware.
- Each elevated tool and each elevated startup entry asks Windows for permission on its own.
- Use of the graphics card by program is only known with the detailed hardware diagnosis.
- The answers of the maintenance tools are remembered only until the next analysis.

## Seeing the results

`tools/VisualHarness --fixmypc quick|complete|catalog|scenarios|simulate --out <folder>` writes the texts, the reports and the measurements.
The real modes only analyze. `--detailed`, `--online`, `--cancel-after <seconds>` and `--runs <n>` change the analysis.

`tools/VisualHarness --fixmypc page --out <folder>` captures the page over an invented computer, with `--language`, `--theme`,
`--high-contrast`, `--size` and `--scale`. The simulation is compiled only into the harness and the tests.
