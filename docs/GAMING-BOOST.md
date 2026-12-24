# Gaming Boost

Gaming Boost keeps a library of the installed games, a profile for each one, and runs game sessions: a session applies a profile, follows the game and undoes the changes when the game closes. It can measure the frames of the game during a session, compare captures and point out what may have limited them. It promises no frame rate gain. It also integrates [UnhobbleX](https://github.com/villevu/UnhobbleX) 0.0.1, by the UnhobbleX authors, under the MIT license. Credits and hashes are in [NOTICE-UnhobbleX.md](../distribution/licenses/NOTICE-UnhobbleX.md).

## Library

Games come from local records only: Steam library folders and app manifests, the GOG registry entries, the Epic Games manifests, and the direct subfolders of a few usual places (`Games`, `GOG Games`, `Epic Games`). No disk is searched, no store account is used and nothing is downloaded. The Windows uninstall list does not say which programs are games, so it only helps to find the games in the UnhobbleX list. Xbox app games have no documented local record that a program can read reliably; add them by hand.

A game is identified by the identifier of its store, or by its folder when there is no store. The name never identifies it. Steam does not publish the game's program, so WinCore Manager looks for it in the game folder, skips installers, launchers and crash reporters, and lets you change the choice. Removing an entry never uninstalls the game or deletes its files.

The library is `gaming-boost.json` in the WinCore Manager data folder. A file written by a later version is not used and not overwritten; an unreadable one is kept with the extension `.unreadable`.

## Profiles and sessions

**Default** changes nothing. **Performance** uses the High performance power plan and above normal priority. Both are fixed; duplicate one, or create a profile, to choose each option. A created profile belongs to one game.

| Option | Scope | At the end of the session |
| --- | --- | --- |
| Power plan | Whole PC, among the plans that already exist | The earlier plan returns, unless you chose another one meanwhile |
| Priority: normal or above normal | The game process only | Ends with the game, or returns if the session ends first |
| UnhobbleX | The game folder | The original files return |
| Close programs | Programs you picked | Not reopened. They are asked to close and never forced |

A session records the original value in `gaming-session.json` before each change and removes the record after undoing it. After a crash, a restart or a power loss, the next start offers to restore. A value is restored only while the setting still has the value the session applied. The record can be edited by the user it belongs to, so it never authorizes anything that user could not do without administrator rights.

Ending a session never closes the game. The store launcher does not count as the game. A game that closes and opens again within 12 seconds stays in the same session, and a session waits up to 30 minutes for a game to open. Two sessions that want the same power plan share it, and the last one restores it; a second session that wants another plan reports that the option is in use. New sessions wait until an interrupted one is restored. No service or scheduled task exists: closing WinCore Manager ends the sessions first.

Game Mode, the graphics card per game and the Windows power mode have no documented interface for other programs to change them. The page opens the right Windows Settings page instead.

## Performance captures

A capture measures the frames the game of a running session presents. The user starts and stops it; apart from [live monitoring](#live-monitoring), nothing is measured at any other time. WinCore Manager runs the console application of [PresentMon](https://github.com/GameTechDev/PresentMon) 2.6.1 (Intel, MIT), which reads the frame events that Windows itself publishes (ETW). It loads nothing into the game, installs no driver or service, and records no image, sound or input. PresentMon ends with the measurement.

Windows lets only administrators and members of *Performance Log Users* read those events. For anyone else, Windows asks for approval when a capture or live monitoring starts. In both cases a second WinCore Manager process runs PresentMon. It measures the one process it was asked for, talks only to the WinCore Manager that started it, and ends with the measurement, at the latest after 12 hours. When WinCore Manager closes, crashes or is killed, that process ends PresentMon and its trace. Only the process WinCore Manager started and the trace with its own name are touched, so PresentMon used by other programs goes on. The file `Components\PresentMon\PresentMon.exe` is checked against its known SHA-256 every time, and is refused when it differs.

Frames are matched by process number and creation time, so a program that later gets the same number is never mixed in. When the game draws in another process than the one the session follows, the user can choose the program. When a process draws several images (swap chains), each one is kept apart, the one with the most frames is used, and the user can choose another one right after the capture.

A game that presents its frames in a way Windows does not report shows *Unavailable* with the reason. No number is ever estimated from the load of the graphics card or the processor.

### Live monitoring

Live monitoring supplies FPS and sensors to the overlay and to the *Performance* tab until the session ends or the user stops it. The user turns it on there, or in the overlay editor for every session of a game; it is off by default. It has no 15-minute limit, stores nothing, and keeps only the latest seconds of frames in memory; averages and lows cover the time since it started.

It and a capture share one run of PresentMon. A capture can start and end while monitoring is on, with its own duration, conditions and samples, and Windows does not ask again. When a capture ends while the overlay is shown, monitoring stays on, so the overlay does not lose its numbers; it can be stopped at any time. A capture of another program ends it first, because only one program is measured at a time. When a game restarts within its session, monitoring resumes by itself only if Windows does not need to ask for approval.

PresentMon reports lost frame events only when it ends. A capture that shares the run with live monitoring therefore cannot be marked for lost events; missing time still shows as gaps. For a measurement meant for comparison, capture with live monitoring off.

### Metrics

All results come from the valid frames of one image, with the same formulas for every capture (method 1). Frame time is the time between two calls with which the game hands over a frame. It is taken from the moments of those calls (`TimeInQPC`), because PresentMon writes frames that never reached the screen late and out of order, and its `MsBetweenPresents` is wrong for them.

| Metric | Definition |
|---|---|
| Average FPS | `1000 × frames ÷ sum of frame times`. Never the mean of FPS values. |
| 1% low, 0.1% low | `1000 ÷ mean of the slowest 1% (0.1%) of frame times`, rounded up to whole frames. Shown only when that share has at least 10 frames: 1,000 and 10,000 frames in total. |
| Percentiles P95, P99, P99.9 | Frame time below which that share of frames lies, interpolated between neighbours. A boundary, not a mean, so P99 and 1% low differ. P99.9 needs 10,000 frames. |
| Minimum and maximum FPS | Frames in the worst and in the best whole second. |
| Change between frames | Mean absolute difference between consecutive frame times. |
| Stutter | A frame of at least twice the median of the 30 frames before and the 30 after it, and at least 4 ms longer than it. A lasting change of frame rate is not a stutter. |
| Displayed FPS | Frames that reached the screen per second, from `MsBetweenDisplayChange`. Frames replaced before the refresh are *not displayed*. |
| Discarded frames | Rows without a usable frame time. Slow frames are never discarded. |
| Gaps | Moments in which two frames are further apart than the frame time explains. They are counted and left out of every value. |

A capture needs 5 seconds and 100 frames to count as complete. Frames that a driver generates between two rendered ones may be reported as presented, so results with and without frame generation are not comparable. Frame time is not input latency.

### Comparison

Captures of one game are marked as *before* or *after*. Each capture counts once: its metrics are computed first and then averaged. A difference is relevant from 3% (average FPS, median frame time), 5% (1% low, P95, P99), 10% (0.1% low, change between frames) or 25% and one per minute (stutters).

- With one capture on a side, a relevant difference is *observed, not confirmed*.
- With at least two on each side, it is *confirmed* only when it is also larger than the 95% confidence interval of the difference of the means (Welch's t interval). It is *no relevant difference* when the whole interval lies below the threshold, and *inconclusive* otherwise.

The page lists every recorded condition that differs and those nobody informed. It never says what caused a difference.

### Bottleneck diagnosis

The diagnosis needs 20 seconds and 1,000 frames, and combines signals second by second. A condition has to hold in at least 70% of the seconds unless noted. There is no percentage of certainty; a finding is *consistent evidence* or *indications*.

| Finding | Signals |
|---|---|
| Mostly limited by the GPU | The card worked on this game for at least 90% of the frame time. Consistent when the total load is 85% or more. |
| Mostly limited by the CPU | The card worked for less than 80%, the game prepared frames for at least 85% of the time, and its busiest thread used at least 85% of a core. Consistent from 95%, unless the frame rate is so steady that a limiter may be waiting in a loop. Where the threads are not known, a processor at 85% gives indications. |
| RAM pressure | Windows signals low memory, or 93% in use with less than 1.5 GB left, in at least 20% of the seconds. |
| Possible video memory pressure | 95% of the video memory in use in 30% of the seconds, with stutters in them. Never more than indications. |
| Possible thermal limit | High temperature together with a clock 10% lower while the load stays. The clock of the CPU is the one Windows measures (`% Processor Performance`), not the nominal one. The sensors do not say why a clock fell, so never more than indications. |
| Stutters together with disk activity | At least half of the seconds with a stutter had a busy disk, and at least twice as many as the others. |
| Artificial FPS cap | Steady frame rate, idle time on the card, and a match with the informed limit, vertical sync or a common limit. |
| Inconclusive | None of the above, or not enough data. |

High use of the card, a full processor, full video memory, a high temperature or an active disk never lead to a finding on their own.

### Files

Captures are kept in `Data\gaming-captures` (portable) or the data folder of WinCore Manager: one JSON file with conditions, results and one line per second, and one compressed CSV with the samples. When the samples of all captures reach 200 MB, new captures keep only their results. Nothing is deleted automatically; captures are deleted on the page.

Exports are a text report, a CSV with the metrics of all captures of the game, a CSV with every valid frame, and a JSON document (`"format": "wincore-game-capture", "version": 1`). They hold model names, versions and what the user typed in the conditions. They hold no folder, account, PC name, session or library identifier.

### Live data for other parts of the app

`IGameTelemetry` publishes an immutable `GameTelemetrySnapshot` four times per second while a capture runs, and nothing otherwise: current and average FPS, frame time, 1% low, and the readings of GPU, CPU, RAM, video memory, temperatures, clocks, power and disk. The Performance tab and the overlay read the same object. No consumer starts another measurement.

## Overlay

The overlay shows live numbers over the game during a session. It is an ordinary transparent window of WinCore Manager that stays on top, never takes focus, has no taskbar button and lets clicks through. Nothing is injected into the game, no driver is installed, no game file is changed and no anti-cheat is worked around.

- **Data.** It draws the numbers of live monitoring or of the running capture and nothing else. Showing or hiding it starts, restarts and stops nothing. Without either it shows the session time and says so; a value that is not known is a dash, never zero.
- **Editor.** Five presets (WinCore Performance, Minimal, Neon, Competitive, Hardware), colours, opacity, sizes, the metrics and their order, position and monitor, with a live preview. The preview numbers are illustrative, labelled as such and never stored. Settings are one default for every game or one per game, kept with its profile.
- **Position.** Six anchors or a custom place set by dragging or with the arrow keys. It stays inside the monitor when the resolution changes or the monitor is removed.
- **Shortcut.** One global shortcut shows and hides it (`Ctrl+Shift+O` by default), registered with `RegisterHotKey` only while a session runs. It needs `Ctrl`, `Alt`, `Win` or a function key, can be changed or turned off, and a shortcut owned by another program is reported.
- **When it is visible.** By default only while the game is the window in front.

It works over windowed and borderless games. **Exclusive full screen covers it**; choose borderless mode in the game. Protected games and anti-cheat software were not tested, and no compatibility with them is claimed.

## Shared profile file

A profile can be exported to a JSON file and imported on another PC. The file has no path, account, history or local identifier. Importing shows the content first, saves it for the game you choose, and does not apply it.

```json
{
  "format": "wincore-game-profile",
  "version": 1,
  "name": "My profile",
  "game": { "name": "Portal 2", "store": "steam", "storeId": "620", "executable": "portal2.exe" },
  "options": {
    "powerPlan": "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c",
    "priority": "aboveNormal",
    "closeApps": ["example.exe"],
    "unhobbleX": false
  }
}
```

| Field | Rule |
| --- | --- |
| `format`, `version` | `wincore-game-profile`; `1`, or `2` when the file carries overlay settings. A higher version is refused with a request to update |
| `overlay` | Optional, version 2 only: the overlay of the profile. The monitor and "Monitor performance during the session" stay on the PC that exported it. Unknown or out of range values fall back to the preset |
| `name` | Required, up to 80 characters |
| `game.name`, `game.store` | Required. `store` is `steam`, `gog`, `epic`, `manual` or `unknown` |
| `game.storeId`, `game.executable` | Optional. The identifier must have the format of its store; the executable is a file name without a folder |
| `options.powerPlan` | Optional plan GUID. A plan missing on the PC is skipped and reported |
| `options.priority` | `unchanged`, `normal` or `aboveNormal` |
| `options.closeApps` | Up to 20 `.exe` file names, without folders or arguments |
| `options.unhobbleX` | `true` or `false` |

The file is limited to 64 KB. A missing required field, a duplicate field or a value outside these rules refuses the whole file. Unknown fields are listed and ignored. The profile goes to the installed game with the same store identifier, or with the same name and executable; otherwise you choose the game.

## What UnhobbleX does

Some games from 2008 to 2013 run their PhysX effects (particles, debris, liquids, cloth) on a single processor core when PhysX runs on the CPU. UnhobbleX replaces the game's 32-bit `PhysXLoader.dll`. Its loader starts the PhysX library the game already uses and spreads part of that work over several cores, in memory. The PhysX library on disk is not modified.

It does nothing for games outside the list, for PhysX running on an NVIDIA graphics card, or when the game's PhysX effects are off.

## Compatible games

| Game | Executable | PhysX | Notes |
| --- | --- | --- | --- |
| Borderlands 2 | `Borderlands2.exe` | 2.8.4, in the game folder | |
| Metro 2033 (original) | `metro2033.exe` | 2.8.3 | Metro 2033 Redux is not compatible |
| Metro: Last Light (original) | `MetroLL.exe` | 2.8.3, in the game folder | Last Light Redux is not compatible |
| Mafia II (Classic) and Public Demo | `mafia2.exe` | 2.8.3 | Definitive Edition is not compatible |
| Batman: Arkham Asylum GOTY | `ShippingPC-BmGame.exe` | 2.8.1 | Upstream documents a small known difference in cloth |
| Batman: Arkham City GOTY | `BatmanAC.exe` | 2.8.4, in the game folder | |
| Mirror's Edge (2009) | `MirrorsEdge.exe` | 2.8.0 | Experimental upstream |
| Cryostasis Tech Demo | `cryostasis.exe` | 2.7.3 | Not in a store; add its folder |

A game is reported as compatible only when its executable is 32-bit and its PhysX library is one of the exact builds known to the integrated version. A missing or unreadable file is reported as "compatibility not confirmed", not as incompatible.

## What changes in a game folder

Activation always uses the exact mode, which is meant to keep the original effects. The experimental UnhobbleX+ and Max modes are not offered, and the in-game shortcuts that switch to them are disabled.

| File | Purpose |
| --- | --- |
| `PhysXLoader.dll` | The UnhobbleX loader |
| `PhysXLoader.dll.orig-wincore` | The file that was there before |
| `physx_par.txt`, `par_nokeys.txt`, `par_overlay.txt` | Thread count, shortcuts off, overlay off |
| `par_allow280.txt` | Mirror's Edge only |
| `UnhobbleX_PhysX\` | The PhysX library from the game's own installer, for games that bring one |
| `WinCoreGamingBoost\manifest.json` | SHA-256 of every file before and after |
| `physx_loader.log`, `unhobblex_working.txt` | Written by the loader while the game runs |

The manifest is written before the first change. If activation fails, the original files return at once. If the computer stops in the middle, the page shows "Recovery needed" and **Restore files** finishes the job. A file that changed after activation, for example in a game update, is left as it is. A log with the loader's file name that the loader did not write is also left, and reported.

With WinCore Manager running as administrator, the change is made with the rights of the signed-in user whenever they are enough. Only a folder that refuses them is written with administrator rights, and then the folder and every folder above it are held open so none can be swapped, and links are refused.

Game files are never changed while the game is open, and WinCore Manager never closes a game. It does not change the game's settings or the NVIDIA PhysX setting. Verifying the game files in the store also brings the original loader back.

Removing WinCore Manager does not undo an activation. Use **Restore every game** in the UnhobbleX tab first; it covers every folder where WinCore Manager turned UnhobbleX on, including games that left the library, and does not touch copies installed by other programs.

## Results published by upstream

These numbers were published by the UnhobbleX project. WinCore Manager did not measure them. Upstream used a Ryzen 7 3700X and an RTX 3090 and compared frame rates at the same moment of each scene in its comparison videos. They are instant values, not averages, and the published image does not state resolution or graphics settings.

| Game and scene | Original | UnhobbleX |
| --- | --- | --- |
| Metro: Last Light, recorded scene | 16 FPS | 245 FPS |
| Metro 2033, Frontline benchmark | 15 FPS | 133 FPS |
| Mafia II Classic, built-in benchmark | 16 FPS | 60 FPS |
| Borderlands 2, recorded fight | 37 FPS | 73 FPS |
| Cryostasis Tech Demo | 11 FPS | 125 FPS |

Scenes with few PhysX effects gain little or nothing.
