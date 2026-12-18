# NOTICE — StellarHub (GPL-3.0)

WinCore Manager incorporates code ported or adapted from [StellarHub](https://github.com/estebanarosemena/StellarHub), © Esteban Arosemena (with Claude), under the **GNU General Public License, version 3.0**.

- Upstream revision: `b06b84b5a55f82d1e78fdf18640dd835d957fe30` (branch `main`, November 29, 2026).
- Full license: [StellarHub.LICENSE.txt](StellarHub.LICENSE.txt).

## Derived files

| WinCore Manager file | StellarHub source | Adaptation |
| --- | --- | --- |
| `src/WinCoreManager/Services/Uninstaller/RegisteredProgramIcon.cs` | `stellarhub/engine/removal/icons.py` (`get_icon`, `_hicon_png`, `parse_icon_spec`) | Ports icon extraction via SHDefExtractIconW and persistent caching with modification-time and size invalidation and negative entries. |
| Class `ProgramIconCache` in `src/WinCoreManager/Services/Uninstaller/RegisteredProgramIcon.cs` | `stellarhub/engine/removal/icons.py` (cache de disco) | Ports the on-disk PNG cache. |
| `src/WinCoreManager/Services/Uninstaller/ProgramIconFallback.cs` | `stellarhub/engine/removal/icons.py` (`_shell_png`, `type_icon`, `_index_png`) | Ports generic app icon retrieval via the system image list. |
| `src/WinCoreManager/Services/Uninstaller/ProgramIconSource.cs` | `stellarhub/engine/removal/icons.py` (`_exes_in`, `_guess_dirs`) | Ports selection of the program's own executable from its installation directory. |
| `src/WinCoreManager/Services/Uninstaller/ProgramIconService.cs` | `stellarhub/engine/removal/icons.py` (`_candidates`) + `stellarhub/engine/updater.py` (`_norm`, `_match`) | Ports the candidate chain and normalized program name matching. |
| `src/WinCoreManager/Services/Functional/AppCenterIcons.cs` (display chain) | `stellarhub/engine/removal/icons.py` + `stellarhub/engine/updater.py` (`icon_for`) | Adapts the display candidate order and fallback. |
| `src/WinCoreManager/Services/Uninstaller/MachineUninstallPolicy.cs` (`MatchesRegistration`) | `stellarhub/engine/removal/programs.py` (`msi_installed`, `msi_info`) + BCU model | Verifies ProductCode and the exact Windows Installer context, and rereads the ARP entry when present. |
| `src/WinCoreManager/Services/Uninstaller/WindowsMsiInventory.cs` (`ReadProductProperty`) | `stellarhub/engine/removal/programs.py` (`msi_info`) | Ports Windows Installer product property reads. |
| `src/WinCoreManager/Services/WinGetService.cs` (`RunInUserContextAsync` — elevated-context fallback) | Behavior of `stellarhub/engine/updater.py` (`_exe`/`_winget_ex` run WinGet in the current context, with or without elevation) | Runs WinGet in the elevated desktop account context when the same account's standard context is unavailable. |
| `src/WinCoreManager/Services/Hardware/DriverInformationInventory.cs` | `stellarhub/engine/drivers.py` (`present_devices`, `_devices_for`) | Adapts the local read-only inventory. |
| `src/WinCoreManager/Services/Functional/DriverSetupApi.cs` | `stellarhub/engine/drivers.py` (`present_devices`, `_devices_for`) | Enumerates known and present PnP instances via SetupAPI and reads all hardware and compatible IDs. |
| `src/WinCoreManager/Services/Functional/AppCenter.cs` and `ViewModels/AppHubPresentation.cs` | `stellarhub/engine/hangar.py` (`install`, `install_command`), `stellarhub/ui/js/modules/hangar.js` (`toggleSel`, `toInstall`, `renderCatalog`) | Adapts sequential queuing, selection and installed-state markers to the existing catalog. Uses WinCore WinGet checks and the same history for official MSI and Windows features. |
| `tests/WinCoreManager.Tests/FunctionalPortTests.cs` | Behavior of `icons.py`/`programs.py` | Tests the ported behavior. |
| `src/WinCoreManager/Services/Uninstaller/OfficialAppx.cs` and `OptionalWindowsApps.cs` | `stellarhub/engine/debloat.py` (`_installed`, `_provisioned`, `apps_scan`, `remove_script`) | Adapts the catalog to actual inventory, one row per installed app, removal by full name and a separate option to remove provisioning. WinCore Manager supplies identity validation, protection policy and post-operation verification. |

## Benchmark module

The module ports Benchmark Testing from StellarHub 3.0.0 “Orion,” tag `v3.0.0`, at the same revision. See [the benchmark guide](../../docs/BENCHMARK.md) in the source tree for methodology and the full inventory.

| WinCore Manager file | StellarHub source | Adaptation |
| --- | --- | --- |
| `src/WinCoreManager/Services/Benchmark/BenchmarkScoring.cs` | `stellarhub/engine/benchmark.py` (`REF`, `_geo`, `score_*`, `overall`) | Ports normalization and weights. |
| `src/WinCoreManager/Services/Benchmark/CpuTopology.cs` | `stellarhub/engine/benchmark.py` (`topology`, `_pin`, `_full_speed`) | Ports processor topology with processor-group affinity. |
| `src/WinCoreManager/Services/Benchmark/CpuBenchmark.cs` | `stellarhub/engine/benchmark.py` (`_cpu_data`, `_run_kernel`, `cpu`) | Ports kernels and single- and multi-threaded measurement. |
| `src/WinCoreManager/Services/Benchmark/MemoryBenchmark.cs` | `stellarhub/engine/benchmark.py` (`_par`, `_chase_build`, `_chase`, `memory`) | Ports the test with native memory. |
| `src/WinCoreManager/Services/Benchmark/DiskBenchmark.cs` | `stellarhub/engine/benchmark.py` (`DISK_TESTS`, `_qd_run`, `_drain`, `_sweep`, `disk`) | Ports unbuffered I/O via IOCP and the `FILE_FLAG_DELETE_ON_CLOSE` test file, with additional safeguards. |
| `src/WinCoreManager/Services/Benchmark/NetworkBenchmark.cs` (removed in 1.1.4) | `stellarhub/engine/benchmark.py` (`_transfer`, `network`) | Ported transfer and network measurement. The built-in speed test was retired in 1.1.4; previously stored network records remain readable. |
| `src/WinCoreManager/Services/Benchmark/StressTest.cs` | `stellarhub/engine/benchmark.py` (`stress_cpu`) and `stellarhub/ui/js/modules/benchmark.js` (`throttleCheck`, `runStress`) | Ports verified load and throttling detection with WinCore Manager thermal protection. |
| `src/WinCoreManager/Services/Benchmark/BenchmarkHistory.cs` | `stellarhub/engine/benchmark.py` (`save_run`, `delete_run`, `clear_history`) | Ports local benchmark history. |
| `src/WinCoreManager/Services/Benchmark/GpuBenchmark.cs` | `stellarhub/ui/js/modules/benchmark.js` (ANGLE name, software detection, `scoreGpu`) | Ports GPU scoring, ANGLE naming and software renderer detection. |
| `src/WinCoreManager/Assets/Benchmark/gpu-bench.html` | `stellarhub/ui/js/modules/benchmark.js` (`SCENES`, `GLSL_NOISE`, `icosphere`, `persp`, `lookAt`, `mul4`, `glBench`, `gpuTest`) | Ports the WebGL2 scenes and measurement loop with minimal changes. |
| `tests/WinCoreManager.Tests/BenchmarkTests.cs` | `tests/test_benchmark.py` | Equivalent and additional tests. |

## Distribution obligations

1. Distributions containing the derivative work, including the portable ZIP and installer, are licensed under GPL-3.0. Provide the complete corresponding source of the combined product and the build and packaging scripts under GPL-3.0, sections 4 and 6.
2. Private use without distribution does not trigger these obligations.
3. The original WinCore Manager MIT license remains applicable to its original parts. The derived parts listed above remain under GPL-3.0.
4. The software is provided without warranty as stated in GPL-3.0, sections 15 and 16.

Thanks to Esteban Arosemena and to the [Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller) community (Apache-2.0), whose implementations informed the behavior of the uninstaller.
