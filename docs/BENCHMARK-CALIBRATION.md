# WinCore Score calibration — WCS-2 methodology

This document defines **how** the WinCore Score references are calibrated with WinCore's own engine and **when** the WCS-2
methodology can take effect. The current state is recorded in [BENCHMARK.md](BENCHMARK.md) (section 3) and in the reference
catalog (`BenchmarkMethodology`). WCS-1 remains active. The 19 experimental WCS-2 slots have the `Preliminary` state after the
first collection and await calibration across the full matrix in section 3.

## 1. Principles

1. **The engine calibrates the engine.** WCS-2 only accepts references measured by WinCore's own kernels and scenes (SHA-256
   CNG, managed BLAKE2b, zlib-ng, native copy/compare, unbuffered Win32 I/O with IOCP, WebGL2 scenes in WebView2/ANGLE).
   Results from other benchmarks (PassMark CPU scores, CrystalDiskMark rates, StellarHub scores) **are not direct
   equivalents** and are not accepted without a full methodological validation — which, by definition, is the work of WCS-2
   on its own hardware.
2. **Nothing is invented.** A WCS-2 slot only receives a measured value, with the raw data attached and verifiable. Without
   enough empirical data, WCS-1 remains provisional and active.
3. **The owner's computer is not a reference by authority.** A machine only enters the reference set as "mid-range" with
   documented evidence: its specification compared with a market distribution of the period (section 3).
4. **Comparisons only within a methodology.** `WCS-1` records are never compared with `WCS-2` (the interface and exports
   filter by methodology), and old records are never silently recalculated.
5. **Every reference has a verifiable record.** Identifier and version, unit of measurement, hardware used, execution
   conditions, measured result, verifiable source and validation state — structured in `BenchmarkReferenceSlot`.

## 2. Validation states (`ReferenceState`)

| State | Meaning | Where it stands today |
| --- | --- | --- |
| `AwaitingCalibration` | Slot defined, awaiting measurement with the engine itself | No WCS-2 slot (all measured in the first reference) |
| `Inherited` | Inherited from StellarHub 3.0.0 with an identical method (same scene in the same WebView2; same IOCP I/O; native copy) | WCS-1 GPU, memory and disk |
| `Provisional` | The kernels of this implementation differ from those of the source engine | WCS-1 processor (managed BLAKE2b and zlib-ng against CPython's C code; SHA-256 CNG against `hashlib`) |
| `Preliminary` | Measured with the engine itself on a single real machine; sample insufficient for full calibration | All 19 WCS-2 slots (first empirical reference, section 7) |
| `Calibrated` | Measured with WinCore itself on documented reference hardware | None — this is the goal of full calibration |

`Inherited` references (GPU, memory, disk) are reusable because **the method is the same** in both engines. Even so, WCS-2
replaces them with values measured in WinCore, removing the dependency on an unverified estimated machine.

## 3. Reference machines

- **Minimum matrix:** three machines of distinct classes — entry, mid-range and high-end — with **at least one hybrid
  processor** (P/E cores) and **at least one with a dedicated GPU**, and one with integrated graphics only. Machines with the
  same specification count once.
- **Record per machine (mandatory):** processor model (architecture, generation, cores/threads, hybrid), memory (type,
  frequency, channels), storage (model, interface, capacity), GPU (model, driver with date), Windows (version and build),
  power plan and approximate ambient temperature.
- **"Mid-range" classification with evidence:** attach the specification and compare it with the market distribution of the
  generation (for example, the position of the core count, RAM and storage among desktop sales of the period). The machine's
  classification is justified in the calibration material, not assumed.
- **Sanity check:** the profiles of the machines must be consistent with each other (single-thread of the entry machine below
  the mid-range, which is below the high-end, in every kernel); inconsistencies invalidate the round and require a new
  collection.

## 4. Execution protocol (per machine)

- **Environment:** notebook plugged in (or desktop), high-performance power plan, **elevated** session (PawnIO sensors), no
  noticeable other load (check on the Sensors panel), machine cool before the first run, run in the foreground with the window
  visible (the graphics scene needs frames).
- **Runs:** at least **5 complete runs** (CPU + GPU + memory + disk), scale 1, **discarding the first** (file and cache
  warm-up). The relative interquartile range (IQR/median) of each metric per machine must stay within the limits in section 5;
  otherwise, investigate (thermal, antivirus, background update) and repeat.
- **Processor:** no overclock; clock and temperature registers noted before and after (the test summary already shows the
  per-core scaling and the multi/single ratio — large divergences between runs invalidate the round).
  - *Hybrids:* the multi test runs one thread per logical processor with group affinity; the WCS-2 multi reference reflects the
    machine's hybrid scaling (P+E). Hybrid machines enter the set like any other; the report records the `scaling` per
    efficiency class for audit.
  - *Cryptographic differences:* the four kernels are calibrated separately, and the relative profile between them (CNG's
    SHA-NI/AVX, managed BLAKE2b, zlib-ng with SIMD) is part of the engine's behavior — it is not "corrected" to match another
    implementation.
  - *Cache and hardware acceleration:* nothing is disabled (SHA instructions, AVX2/AVX-512 and zlib-ng SIMD are part of the
    engine); the reference hardware records the supported extensions for reproduction.
- **Memory:** 256 MB buffers (depending on the RAM available to the test), latency by dependent random chase over 64 MB.
  Known limitation: L3 ≥ 96 MB (X3D) can retain part of the buffer and reduce the measured latency — record these cases.
  Precision: GB/s to two decimal places, latency in ns to one.
- **Storage:** documented target volume (model, interface, NVMe/SATA), antivirus recorded (the `%TEMP%` test goes through the
  file system filters), no manual TRIM in the middle of the round, volume with free space (the test requires file size + the
  larger of 1 GiB and 5%). A thermally saturated SSD distorts the round — respect the interval between runs.
- **Graphics:** fixed 1920 × 1080 in a dedicated framebuffer, WebView2/ANGLE, visible window, correct adapter (check the ANGLE
  renderer and the hybrid notebook warning), measurement by fences with discarded warm-up. Software rendering is never used as
  a reference.

## 5. Aggregation

For each metric (the 19 slots in section 2):

1. **Per machine:** median of the valid runs (≥ 4 after discarding).
2. **Acceptable dispersion per machine:** IQR/median ≤ 10% (CPU, memory, disk) and ≤ 15% (GPU). Above that, the metric is
   flagged and the machine's round does not enter until a new collection.
3. **Across machines:** geometric mean of the machines' medians — consistent with the geometric normalization of the score.
   The report also records each machine's median, so the choice of a single anchor (if any) is explicit and justified.
4. **Output:** `tools/New-Wcs2Reference.ps1` takes the JSON exports, applies the rules above and emits the proposed
   `BenchmarkReferenceSet` (values rounded to 3 significant figures) with the dispersion summary. The tool aggregates; it
   **does not adopt**: adoption is a reviewed commit with the data attached.

## 6. Adopting WCS-2

1. Add to `BenchmarkMethodology` the new `BenchmarkReferenceSet` instance (`"WCS-2"`, `CpuProvisional: false`) and switch the
   `Active` set; update the WCS-2 slots to `Calibrated` with the origin = collection commit/data.
2. Update `docs/BENCHMARK.md` (reference table, provisional markings) and this document with the round's material.
3. The history keeps the `WCS-1` records as they are; the interface, evolution charts and comparisons start using only `WCS-2`
   records. No old value is rewritten.
4. Review the performance class cut-offs (`BenchmarkScoring.Tier`) against the new anchor and record the decision.

Until the steps above exist with real data, **WCS-1 remains provisional and active** — and the processor score remains marked
as such in the interface, in history and in the exports.

## 7. First empirical reference (2026-12-03) — experimental WCS-2

First collection round with WinCore's real engine, on **a single machine**. It **does not meet** the criteria of full
calibration (the matrix of at least three machines in section 3): the 19 WCS-2 slots stay in `ReferenceState.Preliminary`, the
`BenchmarkMethodology.Experimental` set exists as a candidate **without taking effect** (`Resolve("WCS-2")` remains null and
scoring stays on WCS-1), and this section records everything the protocol requires.

### 7.1 Machine and conditions

- Intel Core i7-12700KF (12 cores / 20 threads, hybrid P+E), NVIDIA GeForce RTX 3080 Ti 12 GB, 32 GB DDR4, Corsair MP600 PRO XT
  1 TB (system volume, 186 GB free), Windows 11 Enterprise 26H2 (build 26300).
- Elevated session (UAC) for CPU thermal reading via PawnIO/LibreHardwareMonitor; an independent thermal guard in the collection
  harness: CPU ≥ 95 °C, GPU ≥ 85 °C or NVMe ≥ 75 °C cancel the run in progress; a thermal reading that disappears for more than
  10 s does too.
- Thermal sampling every 2 s recorded in a log; cooling between runs until CPU ≤ 55 °C and GPU ≤ rest + 2 °C.
- 1 GB disk file; no network test; no stress test; no Windows setting changed.
- Background load: one instance of the owner's WinCore Manager stayed running (light sensor polling) and the browser was closed
  during the complete runs.

### 7.2 What was executed

| Round | Runs | Engine | Note |
| --- | --- | --- | --- |
| Complete (batch 1) | 3 partial | before fixes | no GPU because of bug P1 in the graphics host (7.3); disk, memory and processor valid and used |
| Complete (batch 2) | 2 complete + 1 canceled | navigation guard fixed | the canceled run stopped at the thermal guard (CPU 95 °C) — mechanism validated; no disk write |
| Complete (batch 3) | 3 complete | outdated harness binary | intended to measure only the processor; valid disk/memory/graphics data, processor with the initial tier |
| Processor only (attempt) | 1 | fixed 500 ms warm-up — insufficient | confirmed that a stable tier requires adaptive warm-up (7.3) |
| Processor only | 3 | after the warm-up fix (7.3) | basis of the 8 CPU metrics |
| Memory only | 3 | after the fixes | investigation of latency dispersion; excluded from the reference (different run condition) |

- **Disk writes:** 8 runs with the full disk test ≈ **40 GB** (5 GB per run: preparation + 4 write tests of 1 GB) — **above the
  combined budget of ~15 GB**, because of the restarted rounds (7.3). Real wear on the SSD is negligible, but the overrun is
  recorded. Processor-only and memory-only runs do not write to disk.
- The run canceled by temperature did not produce a usable record and was not included in the aggregation.

### 7.3 Engine corrections required by the collection

1. **Graphics host (P1):** the navigation guard of `GpuBenchHost` canceled the **own** navigation of `NavigateToString` — its
   internal URI is not stable across WebView2 versions (`about:blank` in some, `data:text/html;base64,...` in others). The
   graphics test never produced a score (`Benchmark.Gpu.HostUnavailable`), and every complete run came out partial without GPU.
   Fix: the first navigation is accepted (it is the embedded content), and any later navigation remains blocked. This was the
   first real validation of the graphics host (the audit listed it as pending) and was only possible thanks to the collection.
2. **Processor kernel warm-up:** managed BLAKE2b measured **93–94 MB/s** in freshly started processes and **245.9 MB/s** in the
   second test of the same process (81% dispersion between runs) — .NET's tiered JIT only promotes the kernel to the optimized
   tier (PGO + inlining) after thousands of calls, and a one-call warm-up measures the initial tier. Fix: adaptive warm-up (the
   kernel runs until throughput stabilizes, 3 s ceiling). After the fix: 203 / 245.3 / 247.8 MB/s (9.1% dispersion). The native
   kernels (SHA-256 CNG, zlib-ng) were not affected.

### 7.4 Results — medians per metric (basis of the 19 `Preliminary` slots)

| Metric | Median | Dispersion | Runs | State |
| --- | --- | --- | --- | --- |
| cpu.single.sha256 | 2160 MB/s | 0.1% | 3 | stable |
| cpu.single.blake2b | 245 MB/s | 9.1% | 3 | stable (after the 7.3 fix; was 81%) |
| cpu.single.zlib_c | 34.4 MB/s | 1.2% | 3 | stable |
| cpu.single.zlib_d | 737 MB/s | 0.8% | 3 | stable |
| cpu.multi.sha256 | 28,800 MB/s | 1.6% | 3 | stable |
| cpu.multi.blake2b | 2890 MB/s | 0.6% | 3 | stable |
| cpu.multi.zlib_c | 473 MB/s | 1.2% | 3 | stable |
| cpu.multi.zlib_d | 10,200 MB/s | 2.1% | 3 | stable |
| memory.copy | 18.6 GB/s | 2.8% | 6 | stable |
| memory.read | 38.8 GB/s | 2.1% | 6 | stable |
| memory.write | 22.1 GB/s | 4.8% | 6 | stable |
| memory.latency | 90.4 ns | 10.5% | 6 | **caveat** |
| disk.seq_q8_read | 6950 MB/s | 0.6% | 6 | stable |
| disk.seq_q8_write | 5760 MB/s | 3.1% | 6 | stable |
| disk.rnd_q32_read | 784 MB/s | 8.1% | 6 | stable |
| disk.rnd_q1_read | 46.3 MB/s | 23.4% | 6 | **caveat** |
| disk.rnd_q1_write | 213 MB/s | 13.2% | 6 | **caveat** |
| gpu.fill | 358 scenes/s | 1.0% | 3 | stable |
| gpu.geometry | 869 scenes/s | 1.2% | 3 | stable |

Investigation of the metrics with caveats (protocol threshold: 10% IQR/median):

- **disk.rnd_q1 (read/write):** queue-depth-1 latency is inherently sensitive to background I/O (file system filters, sensor
  polling of the running instance); with n = 6 the IQR is still dominated by these events. Collecting more samples would exceed
  the session's write budget — accepted with a caveat and to be revalidated in full calibration.
- **memory.latency:** 10.5% — 0.5 points above the threshold. The memory-only re-collection (cool condition, 92.2–97.6 ns)
  confirmed that the variation is real and not an artifact of mixed conditions; accepted with a caveat.
- **cpu.single.blake2b:** resolved by the warm-up fix (7.3); the remaining variation (203–248) is within the threshold.

### 7.5 WCS-2 status

- **Experimental.** The 19 slots are `Preliminary`; the `BenchmarkMethodology.Experimental` set exists as a candidate, and
  scoring remains on the provisional WCS-1. Comparisons remain restricted to each record's methodology, and no history was
  recalculated.
- **What is still missing for `Calibrated`:** a matrix of at least three machines of distinct classes (section 3, including one
  hybrid), median per machine and geometric aggregation across machines with dispersion within the thresholds, raw data
  attached, and a reviewed adoption (section 6). This machine alone does not define the "mid-range" anchor — it is a high-end
  graphics profile (RTX 3080 Ti ≈ 2.5× the WCS-1 reference) with DDR4 memory below it.
- The raw data and aggregation reports of the original collection were archived outside the public tree during the 1.1.3
  documentation cleanup (source tag `v1.1.2`, commit `dca7cd9195fa9ff6cf41db491c6cd8ecaab3d0b1`). The SHA-256 hashes of the 22
  files remain in [`benchmark/wcs2/CHECKSUMS.sha256`](benchmark/wcs2/CHECKSUMS.sha256) for traceability and verification on
  restoration.
