# Gaming Boost

Gaming Boost keeps a library of the installed games, a profile for each one, and runs game sessions: a session applies a profile, follows the game and undoes the changes when the game closes. It promises no frame rate gain. It also integrates [UnhobbleX](https://github.com/villevu/UnhobbleX) 0.0.1, by the UnhobbleX authors, under the MIT license. Credits and hashes are in [NOTICE-UnhobbleX.md](../distribution/licenses/NOTICE-UnhobbleX.md).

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
| `format`, `version` | Exactly `wincore-game-profile` and `1`. A higher version is refused with a request to update |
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
