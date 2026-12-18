# WinCore Benchmark — WCS-1 methodology

The **Benchmark** module of WinCore Manager has seven tabs: Overview, Processor, Graphics, Memory, Disks, Stress test
and History. The tests and normalization were ported from the *Benchmark Testing* module of
[StellarHub 3.0.0 "Orion"](https://github.com/estebanarosemena/StellarHub/tree/v3.0.0) (tag `v3.0.0`, commit
`b06b84b5a55f82d1e78fdf18640dd835d957fe30`), © Esteban Arosemena, GPL-3.0. See the inventory in section 6 and
[NOTICE-StellarHub.md](../distribution/licenses/NOTICE-StellarHub.md).

- **Engine version:** `1.0.0` (`BenchmarkScoring.EngineVersion`)
- **Methodology:** `WCS-1` (`BenchmarkScoring.Methodology`). Each history record stores both. Comparisons (delta,
  trend, "compared with") only use records from the same methodology.
- **Comparisons in the interface:** besides the methodology, they require the same hardware; for disks, the same drive
  and file size; for graphics, the same renderer and resolution; for the full benchmark, the same components. The mark on
  the bars and the ring is the reference (1000 points). Processor and graphics usage, clock and temperature curves are
  valid only for the open session and are not saved.

## 1. Equivalence map

| StellarHub 3.0.0 | WinCore Manager |
| --- | --- |
| `stellarhub/engine/benchmark.py` — Python + ctypes, jobs with `job.progress`/`job.cancelled` | `src/WinCoreManager/Services/Benchmark/*` — C#/.NET 10, `IProgress<BenchmarkProgress>` + `CancellationToken` |
| `stellarhub/engine/jobs.py` (one job at a time, cooperative cancellation) | `BenchmarkViewModel.Run` — `SemaphoreSlim` (one test at a time), user cancellation and a maximum time per test type |
| pywebview JS ↔ Python bridge (`SH.engine`, `SH.job`) | Direct calls from the ViewModel to the engine; JSON `postMessage` messages only between the graphics test WebView2 and the WPF host |
| `stellarhub/ui/js/modules/benchmark.js` (HTML interface) | `Views/BenchmarkPage.xaml` + `ViewModels/BenchmarkViewModel*.cs` (original WPF interface, WinCore design system) |
| `glBench()` and WebGL2 scenes in `benchmark.js` | `Assets/Benchmark/gpu-bench.html` (scenes and measurement loop ported) in `Views/GpuBenchHost.cs` (isolated WebView2) |
| `telemetry.py` / `sensors.py` (PDH, ACPI, external monitor) | `SensorPanelViewModel` + existing `SensorScheduler` (LibreHardwareMonitor with elevated PawnIO or SensorHost, NVML, Windows GPU counters) via `SensorPanelTelemetry` |
| `benchmarks.json` in `%APPDATA%\StellarHub` | `benchmarks.json` in the WinCore data folder (`ISettingsService.DataDirectory`, portable when WinCore is portable) |
| `stellarhub/ui/css/modules/benchmark.css` | Not ported: `ScoreRing`, `MeterBar` and `LineChart` components (`Components/BenchmarkVisuals.cs`) and existing tokens |
| `stellarhub/ui/i18n/pt/benchmark.json` | `Benchmark.*` keys in `Localization/Strings.resx` (pt-BR) and `Strings.en-US.resx` |
| `tests/test_benchmark.py` | `tests/WinCoreManager.Tests/BenchmarkTests.cs` |

### Graphics test decision: WebView2 + WebGL2

StellarHub runs its interface in WebView2 (pywebview on Windows) and measures the GPU with WebGL2 through ANGLE and
Direct3D 11. WinCore uses the **same engine** (WebView2 Runtime, which ships with Windows 11) with the **same scenes,
shaders, geometry and measurement loop**. This keeps the graphics methodology identical without writing a Direct3D
engine. A native alternative (Direct3D 11 through interop) showed no proven advantage for this scope and would require
reimplementing and recalibrating both scenes.

WebView2 isolation: a dedicated data folder (`<data>\BenchmarkWebView`); DevTools, menus, shortcuts, zoom, autofill and
dialogs disabled; navigation and new windows blocked; the page loaded from an embedded resource with CSP
`default-src 'none'` (no network). The WebGL context is destroyed (`WEBGL_lose_context`) at the end of each test, and
WebView2 is disposed when the page leaves the screen.

## 2. Tests

| Test | Mechanism | Duration (scale 1) |
| --- | --- | --- |
| **Processor** | SHA-256 (CNG) and BLAKE2b-512 (RFC 7693, managed) over 1 MiB; zlib compression and decompression (optimal level) of 256 KiB of deterministic text. First 1 thread (1.25 s per algorithm), then one thread per logical processor (2 s each), each pinned with `SetThreadGroupAffinity` to its processor and group. Adaptive warm-up per thread: the kernel runs until throughput stabilizes (3 s ceiling), because managed kernels only reach the optimized JIT tier after thousands of calls, and a small fixed warm-up would make the score depend on the process history. EcoQoS is disabled **only for the thread** (`SetThreadInformation(ThreadPowerThrottling)`); nothing global changes. | ~15–20 s |
| **Topology** | `GetLogicalProcessorInformationEx(RelationProcessorCore)`: efficiency class (P-cores/E-cores), SMT and all processor groups (more than 64 logical processors). | — |
| **Memory** | Two aligned native buffers of 256 MB (128 MB with 1–3 GB free; refused below 1 GB). Copy (`Buffer.MemoryCopy`), read (comparison of equal buffers, 2 bytes read per byte) and write (`Span.Fill`) split across up to 8 threads; best of 8 passes. Latency: dependent random chase over 64 MB minus the same chase over 16 KB (L1), median of 12 rounds. Memory released in `finally`. | ~3 s |
| **Disks** | Exclusive temporary file; I/O with `FILE_FLAG_NO_BUFFERING` + `FILE_FLAG_WRITE_THROUGH`, `VirtualAlloc` buffers, real queue through an I/O completion port (`GetQueuedCompletionStatusEx`). SEQ1M Q8, SEQ1M Q1, RND4K Q32, RND4K Q1, read and write, 3 s each. MB/s, IOPS (random) and average latency (Q1). | ~25 s + preparation |
| **Graphics** | Nebula by raymarching (fill and shaders) and a field of 9000 instanced asteroids (geometry), 1920 × 1080 in a dedicated framebuffer. Throughput = completed scenes per second, counted by GPU fences in a 6 s window after warm-up (3 s for the first scene, 1.5 s for the second). | ~20 s |

### Disk test safeguards

- Never opens a volume or a physical disk; uses only a file `WinCoreBench-<pid>-<guid>.tmp` created with `CREATE_NEW` (it
  never opens or truncates an existing file).
- Dedicated `WinCoreBenchmark` folder in `%TEMP%` (when on the chosen volume) or at the root of the volume. The folder and
  all its ancestors cannot be junctions or symbolic links, and the final handle path (`GetFinalPathNameByHandle`) must be
  exactly the expected one.
- Required free space: file size + the larger of 1 GiB and 5% of the volume. Sizes: 64 MB, 256 MB, 1 GB, 4 GB.
- Alignment: the logical sector size (`GetDiskFreeSpace`) must divide 4096; otherwise the test is refused.
- Limited volume writes: preparation (1 × file) + at most 1 × file per write test (≈ 5 × the chosen size).
- The maintenance handle uses `FILE_FLAG_DELETE_ON_CLOSE`: Windows deletes the file even if the process is terminated.
  On completion, failure or cancellation, the file is also removed, and the folder created by the test is deleted if empty.
- Cancellation and errors: `CancelIoEx` and collection of pending completions; if they do not return within 10 s, the
  buffers are intentionally kept allocated (the kernel could still write to them).
- `WinCoreBench-*` files left behind by a process that no longer exists are swept; no other file in the folder is touched.

## 3. Scoring (WinCore Score)

1000 points = reference value; twice the performance = twice the points. Each component is the geometric mean of its
measurements divided by the reference. The **WinCore Score** is the weighted geometric mean of the components:
**processor 30%, graphics 30%, disks 25%, memory 15%**. The internet is not part of the score.

| Component | Measurement | Reference (1000 points) | Weight within the component |
| --- | --- | --- | --- |
| Processor, 1 thread | SHA-256 / BLAKE2b / zlib comp. / zlib decomp. | 1330 / 495 / 11.2 / 246 MB/s | geometric mean; 35% of the processor |
| Processor, all threads | SHA-256 / BLAKE2b / zlib comp. / zlib decomp. | 8300 / 1830 / 59.5 / 890 MB/s | geometric mean; 65% of the processor |
| Memory | copy / read / write; latency | 24 / 52 / 31 GB/s; 78 ns | bandwidth^0.8 × (78/latency)^0.2 |
| Disks | SEQ1M Q8 read / write, RND4K Q32 read, RND4K Q1 read / write | 6000 / 5000 / 300 / 42 / 75 MB/s | 20% / 15% / 15% / 30% / 20% |
| Graphics | nebula / asteroids | 143 / 383 scenes/s | geometric mean |

**Source of the references.** The values are those of StellarHub 3.0.0 (estimated reference machine: a mid-range 2023
desktop — 6-core CPU, RTX 4060-class graphics, dual-channel DDR5, PCIe 4.0 NVMe SSD). Each reference has a verifiable
record with identifier, unit, hardware, conditions, result, source and validation state in the `BenchmarkMethodology`
catalog (`Services/Benchmark/BenchmarkMethodology.cs`) and in [BENCHMARK-CALIBRATION.md](BENCHMARK-CALIBRATION.md).

- **Graphics, disks and memory:** the method is the same (same scenes on the same WebView2 engine; same Win32 I/O with
  IOCP; vectorized native copies and comparisons in both cases). The references are reused (`ReferenceState.Inherited`).
- **Processor: provisional.** .NET kernels are not identical to CPython's: BLAKE2b is managed (StellarHub uses the C
  implementation in `hashlib`), and .NET 10 zlib is zlib-ng. The WinCore processor score is **not comparable** to the
  StellarHub score, and the CPU references must be recalibrated in a validation run on reference hardware. A
  recalibration produces the `WCS-2` methodology; `WCS-1` records stay in the history but are not compared with the new ones.

**Structure for WCS-2.** The next methodology has an **experimental candidate** measured by the engine itself on a single
real machine (first empirical reference, 2026-12-03): 19 slots in `BenchmarkMethodology.Wcs2Slots`
(`ReferenceState.Preliminary`) and the `BenchmarkMethodology.Experimental` set. It **does not take effect yet**: scoring
stays on the provisional WCS-1, and `Resolve("WCS-2")` returns the set only when full calibration is adopted. The protocol
requires a matrix of at least three machines from distinct classes, and this machine alone (high-end graphics, DDR4 below
the reference) does not define the "mid-range" anchor. The reference set is immutable (`BenchmarkReferenceSet`), and the
scoring accepts any set: adopting WCS-2 means switching the active set, without changing the engine. The protocol and the
full report of the round (medians, dispersion per metric, thermal class, engine corrections required by the collection,
and limitations) are in [BENCHMARK-CALIBRATION.md](BENCHMARK-CALIBRATION.md). The raw WCS-2 collection data were archived
outside the public tree during the 1.1.3 documentation cleanup; the SHA-256 hashes of the 22 files remain in
[`benchmark/wcs2/CHECKSUMS.sha256`](benchmark/wcs2/CHECKSUMS.sha256).

**Identifying a provisional score.** Every `WCS-1` score that includes the processor is marked as provisional
(`BenchmarkScoring.IsProvisional`):

- On the Overview tab: a warning badge below the WinCore Score ("Provisional score: the processor reference is still being
  calibrated…"), the "Understand your score" button and the "provisional score" prefix on the processor card.
- On the Processor tab: on the processor score line.
- In history: the `provisional: true` field on each saved record and the text "WCS-1 · provisional score" in the list.
- In exports: the `provisional` field in JSON and the `provisional` column in CSV.

**Partial score.** An unmeasured component (unavailable, failed or rendered by software) is left out of the average, and the
weights of the other components are renormalized. The record stores `partial: true` and the `missing` list; the interface
shows "Partial score: … was not measured". No missing measurement is replaced with an estimate.

**Overview.** The page prioritizes complete, compatible sessions, composes four individual measurements when possible, and
uses the [Hardware index v1](BENCHMARK-ESTIMATION.md) when there are enough references. The history keeps partial sessions.

**Measured performance class.** The Overview shows a class derived only from the score compared with the reference (1000
points = mid-range desktop, the same anchor used in normalization), in four bands kept provisional like WCS-1:

| WinCore Score (WCS-1) | Class |
| --- | --- |
| < 600 | Basic |
| 600 – 1499 | Mid-range |
| 1500 – 2999 | High performance |
| ≥ 3000 | Enthusiast |

Because of the geometric mean, reaching 1500 (or 3000) points requires ~1.5× (or ~3×) the reference in every component. The
cut-offs follow the scale and will be revisited when the references are calibrated (WCS-2). The class does **not** indicate
performance in specific games **nor** identify bottlenecks, and it is separate from the partial score and the provisional
result, which remain marked separately (`BenchmarkScoring.Tier`).

**Software rendering** (SwiftShader, WARP, Microsoft Basic Render Driver) never receives a GPU score. A renderer that is
different from the adapter with the most dedicated memory (hybrid notebook) is flagged.

The interface explanations are derived from the measurements (percentage of the reference, multithread scaling, latency,
random Q1 read); nothing about games or bottlenecks.

## 4. Stress test

Modes: processor, graphics, processor + graphics. Intensity: moderate (half of the logical processors; one scene per frame)
or full (all processors; GPU saturated). Durations: 1, 5 and 15 minutes. Explicit confirmation before starting.

**Thermal monitoring rule.** Every stress test (any intensity and any duration) requires a reliable and valid thermal
reading (`> 0 °C` and `≤ 125 °C`) from the chosen components, both to start (`StressGuard.CanStart`) and to continue
(`StressGuard.Check`). Without reliable thermal sensors, the stress test is blocked (moderate intensity does not guarantee
verifiable load or temperature reduction on integrated GPUs, high-refresh displays or CPUs with SMT).

- **CPU load:** SHA-256 of 1 MiB checked against the known value and, every 8 rounds, compression/decompression checked byte
  by byte. Any mismatch is a calculation error and stops the test.
- **GPU load:** the nebula scene in a continuous loop in WebView2; context loss, a terminated graphics process or a window
  without frames for 8 s is a graphics failure.
- **Engine protection** (`StressGuard`, evaluated every 500 ms on a thread-pool thread, outside the UI dispatcher):

| Condition | Action |
| --- | --- |
| CPU ≥ 95 °C / GPU ≥ 85 °C | stops (temperature) |
| a reading from a sensor that was responding disappears or becomes older than 8 s | stops (sensor loss) |
| no valid thermal reading from the chosen components within 12 s | stops (no thermal reading) |
| calculation error | stops |
| graphics failure | stops |
| cancellation | stops |
| planned duration + 5 s, or 20 min absolute | stops (maximum time) |

- **Before starting:** every mode requires a valid thermal reading from the chosen components. With the temperature 10 °C or
  less below the limit, the test does not start.
- **Limits:** they do not copy StellarHub's fixed 100 °C. 95 °C is below the 100–105 °C TjMax of current desktop CPUs; 85 °C
  is below the thermal throttling point of current GPUs. Known limitation: Ryzen 7000 operates up to 95 °C by design and may
  reach the limit under full load.
- **Sensors:** the same session as the Panel/Sensors page (LibreHardwareMonitor with PawnIO when elevated, SensorHost when
  available, NVML, Windows GPU counters). While a test runs, the benchmark keeps this session active even when the window is
  inactive, minimized or monitoring is paused (`SensorPanelViewModel.HoldMonitoring`).
- **Throttling:** a clock that drops ≥ 10% below the starting level under load > 60%; classified as thermal (temperature near
  the limit), power (GPU at maximum power draw) or plain clock drop. Port of `throttleCheck()`.
- **Process:** all load threads are background threads, and WebView2 is a child of the process; nothing survives closing
  WinCore. When the window is closed, the test is canceled and the engine is awaited.

## 5. History

`<data>\benchmarks.json`, most recent first, up to 300 records, atomic write (`.tmp` + swap); a damaged file is preserved
as `.bad`. Each record stores date and time, identified hardware (CPU, cores, threads, hybrid, RAM, adapters, Windows),
engine version, methodology, metrics, scores, duration, stress result and state (completed, partial, canceled, failed,
timed out). Preconditions refused before any measurement (for example, no free space) do not create a record. Individual
deletion and clearing with confirmation, and JSON and CSV export (CSV with formula-injection protection). Nothing is sent
outside the machine.

## 6. Code reused from StellarHub

| WinCore | Source (StellarHub 3.0.0) | Nature |
| --- | --- | --- |
| `Services/Benchmark/BenchmarkScoring.cs` | `benchmark.py`: `REF`, `CPU_W`, `DISK_W`, `OVERALL_W`, `_geo`, `_pts`, `score_*`, `overall` | Direct port; CPU references marked as provisional; scoring parameterized by reference set |
| `Services/Benchmark/BenchmarkMethodology.cs` | — (new) | Catalog of methodologies and references (id, unit, hardware, conditions, result, source, validation state); WCS-2 slots; tier classification in `BenchmarkScoring.Tier` |
| `tools/New-Wcs2Reference.ps1` | — (new) | Deterministic aggregation of JSON exports into the WCS-2 reference proposal (protocol in BENCHMARK-CALIBRATION.md) |
| `Services/Benchmark/CpuTopology.cs` | `benchmark.py`: `topology`, `_pin`, `_full_speed` | Port; group affinity (>64 LPs) and SMT flag added |
| `Services/Benchmark/CpuBenchmark.cs` | `benchmark.py`: `_WORDS`, `KERNELS`, `_cpu_data`, `_run_kernel`, `cpu` | Port; .NET kernels |
| `Services/Benchmark/MemoryBenchmark.cs` | `benchmark.py`: `_par`, `_chase_build`, `_chase`, `memory` | Port with native memory |
| `Services/Benchmark/DiskBenchmark.cs` | `benchmark.py`: `DISK_TESTS`, `_tmp_dir`, `_sweep`, `drives`, `_qd_run`, `_drain`, `_remove`, `disk` | Port; additional safeguards (CREATE_NEW, final path, reparse points, write budget, PID-based sweep) |
| `Services/Benchmark/NetworkBenchmark.cs` (removed in 1.1.4) | `benchmark.py`: `NET_HOST`, `_transfer`, `network` | Historical port with HttpClient; limit reduced to 200 MB per direction. The engine was retired in 1.1.4; stored network records remain readable, listed and exportable |
| `Services/Benchmark/StressTest.cs` | `benchmark.py`: `stress_cpu`; `benchmark.js`: `throttleCheck`, `runStress` summary | Port of the verified load and throttling detection; thermal protection rewritten |
| `Services/Benchmark/BenchmarkHistory.cs` | `benchmark.py`: `_read_history`, `_write_history`, `save_run`, `delete_run`, `clear_history` | Port; new JSON/CSV export |
| `Services/Benchmark/GpuBenchmark.cs` | `benchmark.js`: ANGLE name cleanup, software detection, `scoreGpu` | Port |
| `Assets/Benchmark/gpu-bench.html` | `benchmark.js`: `GLSL_NOISE`, `SCENES`, `icosphere`, `persp`, `lookAt`, `mul4`, `glBench`, `gpuTest` | Near-literal port; new message bridge and moderate mode |
| `tests/WinCoreManager.Tests/BenchmarkTests.cs` | `tests/test_benchmark.py` | Equivalent cases (scoring, history) and new ones (disk, stress, cancellation) |

The interface, ViewModel, telemetry, `Blake2b.cs`, visual components and the WebView2 host are WinCore code.

## 7. GPU compatibility (AMD and Intel)

GPU readings come from the sensors that already exist in WinCore:

| Vendor | Load | Temperature | Clock | Power | VRAM | Graphics test (score) | Graphics stress |
| --- | --- | --- | --- | --- | --- | --- | --- |
| NVIDIA (driver with NVML) | yes | yes | yes | yes | yes | yes | all combinations, with thermal protection |
| AMD | yes (Windows counters) | **no** | **no** | **no** | **no** | yes | **blocked (no thermal sensor)** |
| Intel (integrated or Arc) | yes (Windows counters) | **no** | **no** | **no** | **no** | yes | **blocked (no thermal sensor)** |

- The graphics test (WebGL2 through WebView2/ANGLE/Direct3D 11) runs on any adapter with Direct3D 11 and WebGL2, and the
  score is valid for AMD and Intel. Only the telemetry during the test is limited to GPU usage.
- WinCore does not yet read temperature, clock, power or VRAM from AMD and Intel GPUs (ADLX/IGCL are not integrated).
  Therefore, graphics stress on these cards is blocked until a reliable thermal reading exists. The summary shows
  "not reported" in these fields. GPU throttling detection depends on the clock and also does not work on them.
- Hybrid notebooks (Intel + NVIDIA/AMD): WebView2 requests `high-performance`, but Windows chooses the adapter. When the
  renderer is not the adapter with the most dedicated memory, the interface warns the user.
- No AMD or Intel GPU has been tested on real hardware in this PR.

## 8. Integration validation in RC.18

The integration uses a Release build and the serial suite with `xUnit.ParallelizeTestCollections=false` and
`WINCORE_TEST_COLLECTION_ORDER=forward`. The navigation, localization and presentation tests cover pt-BR and en-US in the
Dark and Light themes. Targeted filters exercise Benchmark and its integration with Sensors. The visual review of the eight
tabs uses the fixture mode of `VisualHarness`.

The engine tests use reduced loads, 1 MB disposable files, local fixture connections and simulated telemetry. The evidence
from real hardware comes from the collection already recorded in the [WCS-2 protocol](BENCHMARK-CALIBRATION.md).
[PR #16](https://github.com/rsehenth/WinCore-Manager/pull/16) records the integration results and the CI checks.

## 9. Known limitations

- Provisional processor references (section 3): WCS-2 has an experimental candidate measured on **a single machine**
  (section 7 of [BENCHMARK-CALIBRATION.md](BENCHMARK-CALIBRATION.md)); full calibration across a matrix of reference machines
  has not been done yet.
- The first empirical collection validated the graphics host and the engine on the machine recorded in the protocol.
  Validation on AMD and Intel GPUs, hybrid notebooks and systems with more than 64 logical processors is still pending.
- Publication remains conditional on [real validation of Privacy and Services](security/PRIVACY-SERVICES.md#mandatory-validation-before-publication).
- CPU temperature is only available with an elevated session (PawnIO) or SensorHost. In a standard session without
  SensorHost, the CPU stress test is blocked for lack of thermal protection. For AMD and Intel GPUs, see section 7.
- The graphics test needs the page to be visible (without frames, it stops). It measures WebGL2 throughput under ANGLE/Direct3D
  11, not gaming performance.
- The adapter used by WebView2 is chosen by Windows/Chromium (`powerPreference: high-performance`); WinCore does not force an
  adapter, it only flags when it is not the primary one.
- The disk test in `%TEMP%` measures the system volume through the file system (with antivirus filters active).
- Power supply (CPU power draw) is not read by WinCore's current sensors; only GPU power through NVML.
