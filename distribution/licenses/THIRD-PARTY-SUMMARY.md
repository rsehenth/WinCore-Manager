# Third-party licenses and notices

The full component licenses and notices accompany the Windows installer and portable ZIP. In both binary distributions this summary is named `AVISOS.md` and is located in `Licencas/`. The two Bulk Crap Uninstaller files are next to the application executable. See `THIRD-PARTY-NOTICES.md` and `LICENSING.md` for source locations, attribution, and corresponding source.

| Component | Version or revision | License and attribution |
| --- | --- | --- |
| .NET and Windows Desktop/WPF | 10.0.16 | MIT. Microsoft, .NET Foundation and contributors. See `NET-*` and `WPF-*`. |
| CommunityToolkit.Mvvm | 8.4.0 | MIT. .NET Foundation and contributors. See `CommunityToolkit-MVVM-*`. |
| Microsoft.Data.Sqlite and Microsoft.Data.Sqlite.Core | 10.0.15 | MIT. Copyright Microsoft Corporation. See `NET-LICENSE.txt`. |
| Microsoft.Extensions.DependencyInjection and Abstractions | 10.0.0 | MIT. Copyright Microsoft Corporation. See `NET-LICENSE.txt` and `Microsoft-Extensions-DI-*`. |
| System.Management, System.CodeDom and System.IO.Ports | See `THIRD-PARTY-NOTICES.md` | MIT. Copyright Microsoft Corporation. See `NET-LICENSE.txt` and the respective `System-*-THIRD-PARTY-NOTICES.txt` files. |
| SQLitePCLRaw bundle, config, core and provider | 3.0.5 | Apache-2.0. Copyright 2014–2026 SourceGear, LLC, per package metadata. See `SQLitePCLRaw-LICENSE.txt`. |
| SQLite (`e_sqlite3.dll`) | 3.53.4 | Public domain. See `SQLite-NuGet-LICENSE.txt`. |
| Microsoft.Web.WebView2 SDK | 1.0.4370.26 | BSD-3-Clause-style package license. Copyright Microsoft Corporation. See `Microsoft-Web-WebView2-LICENSE.txt` and `Microsoft-Web-WebView2-NOTICE.txt`. The system WebView2 Runtime is supplied separately. |
| YamlDotNet | 18.1.2 | MIT. Copyright Antoine Aubry and contributors. See `YamlDotNet.LICENSE.txt`. |
| LibreHardwareMonitorLib and sensor dependencies | See `THIRD-PARTY-NOTICES.md` | Preserve the LibreHardwareMonitorLib, PawnIO.Modules, BlackSharp.Core, DiskInfoToolkit, RAMSPDToolkit-NDD, HidSharp and Mono.Posix.NETStandard texts and notices. The optional PawnIO driver is supplied separately. |
| StellarHub | `b06b84b5a55f82d1e78fdf18640dd835d957fe30`; benchmark tag `v3.0.0` | GPL-3.0. Esteban Arosemena and contributors. See `StellarHub.LICENSE.txt` and `NOTICE-StellarHub.md` for the driver inventory, App Center, icons and Benchmark ports. |
| Bulk Crap Uninstaller | Reference 6.3.0 | Apache-2.0. Marcin Szeniak (Klocman). See `LICENSE-BCUninstaller.txt` and `NOTICE-BCUninstaller.md` next to the executable. |
| BitBroom | v1.2.6, `7117bc6cb4b031289dc5b0f01bf312b4c201ce7f` | MIT. Copyright (c) 2026 BitBroom Contributors. See `BitBroom.LICENSE.txt` for the adapted cleanup rules and enumeration. |
| UniGetUI | `ff61c877c4f8d6052b3910722b430cc10025efe4` | MIT. Copyright (c) 2025 Martí Climent. See `UniGetUI.LICENSE.txt` for the adapted WinGet source diagnostics. |
| DiskScope | `fc4ac0e15813071625d633969d12a438dc48592c` | MIT. Copyright (c) 2026 Syntaxo. See `DiskScope.LICENSE.txt` for the adapted read-only ATA and NVMe SMART queries. |
| DNS Hop | v2.4.10, `edc2ccd6bdf942e2fbddb64b6a1506b219db1e17` | GPL-3.0. center2055 and contributors. See `NOTICE-DNSHop.md` for the transport, diagnostics and recommendation adaptations. |
| DnsClient.NET and Heijden.Dns | 1.8.0 | DnsClient.NET is Apache-2.0, Copyright 2024 Michael Conrad. Heijden.Dns is MIT. See `DnsClient.NET-LICENSE.txt` and `DnsClient.NET-THIRD-PARTY-NOTICES.txt`. |
| NETworkManager | `7ce8a82032ee9106399d9c899d0a8113f9b332f0` | GPL-3.0. See `NOTICE-NETworkManager.md` for the adaptation of traceroute, latency and diagnostic concepts. |
| WirePeep | `61ae14391151ca9f209223e62c98fae3df5482b8` | MIT. Copyright (c) 2020 Bill Menees. See `WirePeep-LICENSE.txt` and `NOTICE-WirePeep.md` for the monitoring and interruption-grouping concepts. |
| UnhobbleX 0.0.1 | `a94d24443fe70670b5e4f76e961624e5a92862e6` | MIT. Copyright (c) 2026 UnhobbleX authors. Unmodified official `PhysXLoader.dll`. See `UnhobbleX-LICENSE.txt`, `UnhobbleX-THIRD-PARTY-NOTICES.txt` and `NOTICE-UnhobbleX.md`. |
| PresentMon 2.6.1 | `95d0312ab564d89f4b98278a3501ba347259f6cb` | MIT. Copyright (C) 2017-2024 Intel Corporation. Unmodified official x64 console application. See `PresentMon-LICENSE.txt`, `PresentMon-THIRD-PARTY.txt` and `NOTICE-PresentMon.md`. |
| Cloudflare Speedtest | `564a2c113a0e2c014dc6377c13375524c252c3ee` | MIT. Copyright (c) 2023 Cloudflare. See `CloudflareSpeedtest-LICENSE.txt` and `NOTICE-CloudflareSpeedtest.md` for the historical diagnostics integration. |
| LibreSpeed | CLI `8ff85efeb8e290101ac9e6959ad09ba03e15b8fe`, web `172e15bf45c3fd00b20825c1f084c44701fd7aa0` | LGPL-3.0. See `LibreSpeed-LICENSE.txt` and `NOTICE-LibreSpeed.md` for the historical diagnostics integration. |

The native Cloudflare and LibreSpeed diagnostics engines were removed in Stage 06D. Network Diagnostics opens external speed-test sites in the default browser on request. The separate Benchmark module retains its user-initiated network test. Provider terms and policies apply.

Optional NVML integration uses the NVIDIA driver installed on the system. WinCore Manager distributes only its API-calling code. [NVIDIA NVML documentation](https://docs.nvidia.com/deploy/nvml-api/latest/index.html)

The WinDirStat Team logo was resized for App Center under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). The embedded VSCodium icon is the unmodified `paulo22s` design by [psergiojr](https://github.com/psergiojr/vscodium-logo-ideas), under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The file is byte-identical to the [upstream ICO](https://github.com/VSCodium/icons/blob/b96d266673cd1d7a09d4ddd869c669fcb7a1e8ba/icons/win32/nobg/blue1/paulo22s.ico) and [VSCodium's Windows icon](https://github.com/VSCodium/vscodium/blob/822731d026fbdad499a488542b56c96c08e9e68d/src/stable/resources/win32/code.ico). See `THIRD-PARTY-NOTICES.md` for the other App Center assets, the embedded audio, and the Blender Open Data and IEEE registry datasets. See `NOTICE-IEEE-OUI.md` for the registry snapshot and its provenance. The original WinCore Manager MIT terms are in `LICENSE-WinCore-Original-MIT.txt`, and the combined application's GPL-3.0 terms are in `WinCoreManager-LICENSE.txt`.
