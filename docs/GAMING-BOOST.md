# Gaming Boost

Gaming Boost applies improvements to compatible games, one game at a time, and can undo them. The first integrated component is [UnhobbleX](https://github.com/villevu/UnhobbleX) 0.0.1, by the UnhobbleX authors, under the MIT license. Credits and hashes are in [NOTICE-UnhobbleX.md](../distribution/licenses/NOTICE-UnhobbleX.md).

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

The manifest is written before the first change. If activation fails, the original files return at once. If the computer stops in the middle, the page shows "Recovery needed" and **Restore files** finishes the job. A file that changed after activation, for example in a game update, is left as it is.

Game files are never changed while the game is open, and WinCore Manager never closes a game. It does not change the game's settings or the NVIDIA PhysX setting. Verifying the game files in the store also brings the original loader back.

Removing WinCore Manager does not undo an activation. Turn it off in each game first.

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
