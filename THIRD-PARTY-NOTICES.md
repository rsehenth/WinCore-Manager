# Third-party notices

The combined WinCore Manager application is distributed under [GPL version 3](LICENSE). Original MIT attributions remain in [LICENSE-WinCore-Original-MIT.txt](distribution/Licencas/LICENSE-WinCore-Original-MIT.txt). See the [distribution and corresponding source instructions](docs/LICENSING.md).

Full texts and upstream notices for redistributed components are in [`distribution/Licencas/`](distribution/Licencas/) and [`src/WinCoreManager/ThirdParty/`](src/WinCoreManager/ThirdParty/). The binary distributions include this file and the combined project's GPLv3 text in `Licencas/WinCoreManager-LICENSE.txt`. The Bulk Crap Uninstaller license and notice are in the application root. Paths linked here are repository paths.

## Adapted source code

| Component | Version / origin | License | Use | Obligations |
| --- | --- | --- | --- | --- |
| [Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller), © 2017 Marcin Szeniak (Klocman) | Reference 6.3.0 | Apache-2.0 | Parts of the uninstaller and leftover services are ported or adapted | Keep file headers, state changes, include [the license](distribution/Licencas/LICENSE-BCUninstaller.txt) and [NOTICE](distribution/Licencas/NOTICE-BCUninstaller.md) |
| [StellarHub](https://github.com/estebanarosemena/StellarHub), © Esteban Arosemena (with Claude) | [b06b84b5a55f82d1e78fdf18640dd835d957fe30](https://github.com/estebanarosemena/StellarHub/tree/b06b84b5a55f82d1e78fdf18640dd835d957fe30) | **GPL-3.0** | Icon extraction pipeline, read-only driver inventory, MSI product verification model, the elevated-winget context approach and the Benchmark module (tag `v3.0.0`: scoring, CPU/memory/disk/network tests, stress load, WebGL2 scenes; see [docs/BENCHMARK.md](docs/BENCHMARK.md)) are ported or adapted | Keep file headers stating the origin, include the [full GPL-3.0 text](distribution/Licencas/StellarHub.LICENSE.txt) and [NOTICE](distribution/Licencas/NOTICE-StellarHub.md); **portions derived from StellarHub are distributed under GPL-3.0 — see the notice** |
| [Blender Open Data](https://opendata.blender.org/download/), Blender Foundation and contributors | Blender 4.5.0 on Windows, extracted 2026-12-03 | [**CC0 1.0**](https://creativecommons.org/publicdomain/zero/1.0/) | Device names, median scores and sample counts for the hardware index | Sources and extraction criteria in [docs/BENCHMARK-ESTIMATIVA.md](docs/BENCHMARK-ESTIMATIVA.md) |
| [BitBroom](https://github.com/pwnapplehat/BitBroom), Copyright (c) 2026 BitBroom Contributors | [v1.2.6, 7117bc6cb4b031289dc5b0f01bf312b4c201ce7f](https://github.com/pwnapplehat/BitBroom/tree/7117bc6cb4b031289dc5b0f01bf312b4c201ce7f) | MIT | Cleanup rules, metadata filtering and protected paths | Preserve the copyright and [full MIT license](distribution/Licencas/BitBroom.LICENSE.txt) |
| [UniGetUI](https://github.com/Devolutions/UniGetUI), Copyright (c) 2025 Martí Climent | [ff61c877c4f8d6052b3910722b430cc10025efe4](https://github.com/Devolutions/UniGetUI/tree/ff61c877c4f8d6052b3910722b430cc10025efe4) | MIT | WinGet listing exit-code and source-warning classification | Preserve the copyright and [full MIT license](distribution/Licencas/UniGetUI.LICENSE.txt) |
| [NETworkManager](https://github.com/BornToBeRoot/NETworkManager) | [7ce8a82032ee9106399d9c899d0a8113f9b332f0](https://github.com/BornToBeRoot/NETworkManager/tree/7ce8a82032ee9106399d9c899d0a8113f9b332f0) | GPL-3.0 | Traceroute hop decision logic, latency statistics and connectivity diagnostic concepts, reimplemented in original C# without importing its UI or binaries | Preserve file headers and [NOTICE](distribution/Licencas/NOTICE-NETworkManager.md); GPL-3.0 text already shipped as `WinCoreManager-LICENSE.txt` |
| [WirePeep](https://github.com/menees/WirePeep), Copyright (c) 2020 Bill Menees | [61ae14391151ca9f209223e62c98fae3df5482b8](https://github.com/menees/WirePeep/tree/61ae14391151ca9f209223e62c98fae3df5482b8) | MIT | Gateway/peer monitoring and interruption-grouping concepts, adapted into temporary bounded monitoring | Preserve copyright and [full MIT license](distribution/Licencas/WirePeep-LICENSE.txt); see [NOTICE](distribution/Licencas/NOTICE-WirePeep.md) |
| [Cloudflare Speedtest](https://github.com/cloudflare/speedtest), Copyright (c) 2023 Cloudflare | [564a2c113a0e2c014dc6377c13375524c252c3ee](https://github.com/cloudflare/speedtest/tree/564a2c113a0e2c014dc6377c13375524c252c3ee) | MIT | Historical methodological reference for the native speed-test engine developed in Stages 05E–06C; the engine was removed from the distributed product in Stage 06D and no code from it is present | Preserve copyright and [full MIT license](distribution/Licencas/CloudflareSpeedtest-LICENSE.txt); see historical [NOTICE](distribution/Licencas/NOTICE-CloudflareSpeedtest.md) |
| [LibreSpeed](https://github.com/librespeed/speedtest) and [speedtest-cli](https://github.com/librespeed/speedtest-cli) | [172e15bf45c3fd00b20825c1f084c44701fd7aa0](https://github.com/librespeed/speedtest/tree/172e15bf45c3fd00b20825c1f084c44701fd7aa0) / [8ff85efeb8e290101ac9e6959ad09ba03e15b8fe](https://github.com/librespeed/speedtest-cli/tree/8ff85efeb8e290101ac9e6959ad09ba03e15b8fe) | LGPL-3.0 (compatible with GPL-3.0) | Historical protocol and methodological reference for the native speed-test engine developed in Stages 05E–06C; the engine was removed from the distributed product in Stage 06D and no code from it is present | [LGPL-3.0 text](distribution/Licencas/LibreSpeed-LICENSE.txt); see historical [NOTICE](distribution/Licencas/NOTICE-LibreSpeed.md) |

[`NOTICE-BCUninstaller.md`](distribution/Licencas/NOTICE-BCUninstaller.md) lists every derived file. Those portions remain under Apache-2.0. It also credits Siderite for the Sift4 algorithm.

[`NOTICE-StellarHub.md`](distribution/Licencas/NOTICE-StellarHub.md) lists every file ported or adapted from StellarHub at commit `b06b84b5a55f82d1e78fdf18640dd835d957fe30`. **Those portions are a derivative work of GPL-3.0 software**: distributing a build that contains them (portable ZIP, installer, repository release) grants that distribution under GPL-3.0 and requires making the corresponding complete source available to recipients, including the modified WinCore files. Private, local, personal use does not trigger those obligations. The MIT license of the original WinCore Manager code keeps applying to the parts that are not derived from StellarHub; it does not replace GPL-3.0 for the derived portions.

BitBroom's `Catalog/CategoryCatalog.cs` informed the selected rules in `CleanupCatalog.cs`. `Engine/FileSystemWalker.cs` and `Engine/PathGuard.cs` informed metadata-first enumeration and path exclusions in `CleanupFiles.cs`. The WinCore implementation retains its existing NTFS identity checks and handle-based deletion.

UniGetUI's [`WinGetCliHelper.cs`](https://github.com/Devolutions/UniGetUI/blob/ff61c877c4f8d6052b3910722b430cc10025efe4/src/UniGetUI.PackageEngine.Managers.WinGet/ClientHelpers/WinGetCliHelper.cs) supplied the listing error classification adapted in `src/WinCoreManager/Services/WinGetService.cs`. WinCore applies it to verified catalogs individually and recognizes Portuguese WinGet diagnostics. UniGetUI’s operation cards and history views informed the layout of the queue and results. The WinCore clipboard actions are original code.

## Components redistributed in a self-contained build

| Component | Version | License | Attribution / texts |
| --- | --- | --- | --- |
| .NET runtime and Windows Desktop (WPF), © .NET Foundation and contributors | 10.0.15 (portable builds) | MIT, with upstream third-party notices | `NET-*`, `WPF-*` |
| CommunityToolkit.Mvvm, © .NET Foundation and Contributors | 8.4.0 | MIT | `CommunityToolkit-MVVM-*` |
| Microsoft.Data.Sqlite and Microsoft.Data.Sqlite.Core, © Microsoft Corporation | 10.0.15 | MIT | `NET-LICENSE.txt` |
| Microsoft.Extensions.DependencyInjection and Abstractions, © Microsoft Corporation | 10.0.0 | MIT | `Microsoft-Extensions-DI-*` |
| System.Management and System.CodeDom, © Microsoft Corporation | 10.0.14 | MIT | `System-Management-*`, `System-CodeDom-*` |
| SQLitePCLRaw (bundle, config, core, provider), © SourceGear, LLC | 3.0.5 | Apache-2.0 | `SQLitePCLRaw-LICENSE.txt` |
| SQLite native library (`e_sqlite3.dll`, NuGet package `SQLite`) | 3.53.4 | Public domain | `SQLite-NuGet-LICENSE.txt` |
| YamlDotNet, © Antoine Aubry and contributors | 18.1.0 | MIT | `YamlDotNet.LICENSE.txt` |
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/3d331e3370efb858411f19511373eff65a218701) | 0.9.6 | MPL-2.0, with upstream third-party components | `LibreHardwareMonitorLib-LICENSE.txt`, `LibreHardwareMonitorLib-THIRD-PARTY-NOTICES.txt` |
| [PawnIO.Modules](https://github.com/namazso/PawnIO.Modules/tree/0.1.6), copyright namazso and contributors | 0.1.6, signed modules embedded by LibreHardwareMonitor | LGPL-2.1-or-later | `PawnIO.Modules-LICENSE.txt` |
| [DiskInfoToolkit](https://github.com/Blacktempel/DiskInfoToolkit/tree/25319eae5781e75bcf141e844ceab2afe94d40ea) and [RAMSPDToolkit-NDD](https://github.com/Blacktempel/RAMSPDToolkit/tree/3b47b960e0830fef344624ad5e389675d5f0a1ce) | 1.1.2 / 1.4.2 | MPL-2.0 | `DiskInfoToolkit-LICENSE.txt`, `RAMSPDToolkit-NDD-LICENSE.txt` |
| [BlackSharp.Core](https://github.com/Blacktempel/BlackSharp/tree/c70b735c6cec123ee8a046ac4a0bc6c606f52cf0) | 1.0.7 | MPL-2.0 | `BlackSharp.Core-LICENSE.txt` |
| [HidSharp](https://www.nuget.org/packages/HidSharp/2.6.4), copyright James F. Bellinger | 2.6.4 | Apache-2.0 | `HidSharp-LICENSE.txt` |
| [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26) (SDK assemblies and x64 loader), © Microsoft Corporation | 1.0.4370.26 | BSD-3-Clause-style package license, with upstream notices | `Microsoft-Web-WebView2-LICENSE.txt`, `Microsoft-Web-WebView2-NOTICE.txt` |
| [Mono.Posix.NETStandard](https://www.nuget.org/packages/Mono.Posix.NETStandard/1.0.0) | 1.0.0 | MIT, with upstream third-party terms | `Mono.Posix.NETStandard-LICENSE.txt` |
| [System.IO.Ports](https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4) and matching native assets where applicable | 10.0.3 | MIT | `NET-LICENSE.txt`, `System-IO-Ports-THIRD-PARTY-NOTICES.txt` |

The monitoring assemblies are distributed as unmodified, separately replaceable DLLs. Their corresponding MPL source is available at the revisions linked above. Any distributed changes to MPL-covered files must be made available under MPL-2.0. The PawnIO module source, build scripts and dependencies are available at the linked 0.1.6 release. The component licenses permit replacing components and reverse engineering to debug modifications to the LGPL modules. The official driver enforces its own signed-module policy.

## Build and test dependencies (not redistributed)

| Component | Version | License |
| --- | --- | --- |
| Microsoft.NET.Test.Sdk, Microsoft.CodeCoverage, Microsoft.TestPlatform.* | 17.14.1 | MIT |
| xunit and xunit.runner.visualstudio | 2.9.3 / 3.1.1 | Apache-2.0 |
| xunit.analyzers, xunit.abstractions | 1.18.0 / 2.0.3 | Apache-2.0 (upstream repository) |
| Newtonsoft.Json (transitive) | 13.0.3 | MIT |

## Assets, fonts and external tools

- `src/WinCoreManager/Assets/app.ico` is the project's own mark.
- `bootstart.mp3` and `success.mp3` are embedded with redistribution authorization confirmed by the project owner. The repository does not establish authorship or the complete terms, including downstream redistribution or modification rights. The GPLv3 notice for the application does not establish a license for these recordings.
- The graphics benchmark uses the Microsoft Edge WebView2 Runtime installed separately on the user's machine. The release includes the SDK assemblies and loader.
- Fonts and interface glyphs (Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets, Cascadia Mono, Consolas) are referenced from the user's Windows installation and are not redistributed.
- NVIDIA NVML is called through the driver installed on the user's machine. No NVIDIA binary is distributed.
- The optional [PawnIO driver and installer](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0) are external to the package. The [driver license](https://github.com/namazso/PawnIO/blob/2.2.0/COPYING) is GPL-2.0-or-later with the upstream exception.
- [smartmontools 7.5](https://github.com/smartmontools/smartmontools/releases/tag/RELEASE_7_5) was used as an external diagnostic reference. The GPL-licensed executable and source are absent from the distributed application.
- WinGet, SFC, DISM, CHKDSK and other Windows tools are not distributed.
- The App Center can open publisher pages or install through WinGet, Windows servicing and verified publisher distribution. Installers and publisher icons retrieved on demand are outside the WinCore release archives. Their names and trademarks belong to their owners.

## App Center local logos

WinCore Manager is free software. RC.22 embeds 47 PNG assets from `Assets/AppLogos/` and retains the separately stored Stirling PDF artwork in `Assets/Icons/`. The Stable 1.0.0 cycle added the owner-provided MarkText artwork, bringing the folder to 48 PNG assets. These images identify applications the App Center offers through their own download sources. Names, trademarks, icons and logos belong to their respective owners. WinCore Manager claims no ownership of them and no affiliation with, sponsorship by or endorsement from their makers; its license grants no rights over them. Version 1.1.0 adds the WinDirStat logo (WinDirStat Team, licensed under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/), resized for the application icon). The other eight owner-supplied logos from Stage 07C (.NET Desktop Runtime 8/10/11, NVIDIA, Python, Qoder, OpenBot and Docker Desktop) were removed in Stage 08B because redistribution permission was not documented, and their App Center cards use generic category icons. Historical inventory and recorded restrictions: [docs/APPCENTER-ICONES-LOCAIS.md](docs/APPCENTER-ICONES-LOCAIS.md).

## DiskScope — MIT

Copyright (c) 2026 Syntaxo. WindowsSmart.cs adapts the read-only NVMe SMART
query and the ATA/NVMe attribute decoding from SmartProbe.cs, AtaSmart.cs
and NvmeHealth.cs at [DiskScope fc4ac0e](https://github.com/UnstableNT/diskscope/tree/fc4ac0e15813071625d633969d12a438dc48592c).
WinCore uses its existing Windows storage device identity checks. It adds stricter
validation, keeps unsupported metrics unavailable, and selects explicit Windows
query operations. See distribution/Licencas/DiskScope.LICENSE.txt, also shipped
in the Licencas directory in the portable package. The Sensors page shares this attributed
reader for ATA and NVMe telemetry. Windows storage, WDDM and disk performance counters
come from the installed Windows platform. Advanced Space Analysis uses the
project scanner and the .NET SHA-256 API. WinDirStat served as a workflow reference.

## DNS benchmark

- [DNS Hop v2.4.10](https://github.com/center2055/DNS-Hop/tree/edc2ccd6bdf942e2fbddb64b6a1506b219db1e17), GPL-3.0, center2055 and contributors. The transport, diagnostics, and recommendation adaptations are listed in [NOTICE-DNSHop.md](distribution/Licencas/NOTICE-DNSHop.md).
- [DnsClient.NET 1.8.0](https://www.nuget.org/packages/DnsClient/1.8.0), Apache-2.0, Copyright 2024 Michael Conrad. Includes DnsClient.dll and adapted portions of its UDP and TCP handlers. The [license](distribution/Licencas/DnsClient.NET-LICENSE.txt) and [Heijden.Dns attribution](distribution/Licencas/DnsClient.NET-THIRD-PARTY-NOTICES.txt) ship in Licencas.
- [dnsbench d0e98eb](https://github.com/handsomefox/dnsbench/tree/d0e98eb) and [VeloDNS 19d7b3c](https://github.com/karan-vk/velodns/tree/19d7b3c) informed interleaving, fail-fast, loopback test architecture and statistics. Their code and assets are absent from the WinCore Manager distribution.
- The embedded DNS catalog lists public service configuration and links to the providers' documentation. Provider marks identify the listed services.

## Network diagnostics and speed measurement

The Network Diagnostics tab uses original WinCore Manager code informed by NETworkManager and WirePeep, listed in the table above. No third-party UI, runtime, WebView or binary from those projects is redistributed. Notices and license texts ship in `distribution/Licencas/` (`NOTICE-NETworkManager.md`, `NOTICE-WirePeep.md`, `WirePeep-LICENSE.txt`). The historical notices and license texts for Cloudflare Speedtest and LibreSpeed (`NOTICE-CloudflareSpeedtest.md`, `NOTICE-LibreSpeed.md`, `CloudflareSpeedtest-LICENSE.txt`, `LibreSpeed-LICENSE.txt`) remain in the repository and package for traceability; no native speed-test engine code from those projects is present after Stage 06D.

- The native Cloudflare and LibreSpeed speed-test engines were temporarily removed from the distributed product because authorization to use the public providers' infrastructure is not proven and the 50 MB measurement methodology is not representative for high-speed connections. Native speed-test integration is postponed until provider authorization and a sufficiently representative measurement methodology exist. The earlier implementation remains in Git history (`6c44306` and `b2a809e`).
- The integrated speed test is not shown in the public Network Diagnostics interface, and the shared trigger remains disabled pending authorization; its status is recorded in Benchmark → Network. Network Diagnostics offers four fixed links that open in the default browser on explicit user action: Cloudflare (<https://speed.cloudflare.com/>), LibreSpeed (<https://librespeed.org/>), Fast.com (<https://fast.com/>) and Speedtest by Ookla (<https://www.speedtest.net/>, or `/pt` in Portuguese). Each service is subject to its provider's terms and privacy policy.
- The existing Network Benchmark module is separate from Network Diagnostics, is unchanged, and still uses `https://speed.cloudflare.com/` for its own user-initiated benchmark.
- Conclusions are based only on local evidence collected during the user-initiated run; inconclusive results and interface-attribution limitations are displayed, and responsibility is not automatically assigned to the router or internet provider.

## Windows installer

The Windows setup EXE and its generated uninstaller use the Inno Setup 7.1.1 x64 engine. The Inno Setup compiler is a build tool. The portable ZIP has no installer runtime. [Inno Setup License](https://jrsoftware.org/files/is/license.txt)

## Atribuições MAC do IEEE

Listagens públicas MA-L, MA-M e MA-S da IEEE Registration Authority. A base local compacta contém prefixos e organizações registradas. [Proveniência e condições de redistribuição](distribution/Licencas/NOTICE-IEEE-OUI.md).
