# UnhobbleX

[UnhobbleX](https://github.com/villevu/UnhobbleX), version `0.0.1`, commit `a94d24443fe70670b5e4f76e961624e5a92862e6`. Copyright (c) 2026 UnhobbleX authors. MIT. See `UnhobbleX-LICENSE.txt`.

WinCore Manager redistributes one file of the official release, without changes: `UnhobbleX-files/loader/PhysXLoader.dll`, published here as `Components/UnhobbleX/PhysXLoader.dll`.

| Item | Value |
| --- | --- |
| Release archive | `UnhobbleX-0.0.1-windows.zip`, SHA-256 `46E1CE3998A229AF370C0710384691EAEE100159986AD80E6FFFAF47052D2462` |
| Redistributed file | 1,730,560 bytes, 32-bit, SHA-256 `96002CAD648F0DC7FF82BA2F22104D1DF9C4EAC2BEC7F1321F79190DA6653A14` |
| Corresponding source | [Tag `v0.0.1`](https://github.com/villevu/UnhobbleX/tree/a94d24443fe70670b5e4f76e961624e5a92862e6/loader) |

The file contains glyph outlines from the DejaVu fonts, derived from Bitstream Vera. Their terms are in `UnhobbleX-THIRD-PARTY-NOTICES.txt`, which also covers parts of the upstream release that WinCore Manager does not distribute.

The compatibility list, the known PhysX builds, the default thread counts and the installer layouts in `src/WinCoreManager/Services/GamingBoost/` were transcribed from `tools/UnhobbleX/Games.cs` and `Cores.cs` at the same commit. The rest of that folder is WinCore Manager code. The upstream panel, mini-game, sounds and game add-ons are not distributed.

No NVIDIA or AGEIA file is distributed. When a game needs its original PhysX library, WinCore Manager copies it from the PhysX installer that is already in the user's own game folder.
