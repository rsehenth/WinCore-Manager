# Hardware diagnosis engine

A local, read-only engine that answers what the evidence on this computer allows to say about its hardware. FixMyPC shows its results. It never starts by itself, sends nothing anywhere and changes nothing. The same facts always give the same answer: no AI, no score.

Code: `src/WinCoreManager/Services/HardwareDiagnosis/`.

## How it works

1. `HardwareDiagnosisService.RunAsync(profile, progress, token)` reads nine sources in parallel: processor, graphics, memory, board, drives, volumes, devices, events and sensors. Each has a 20 second limit. A source that fails, hangs or is refused leaves only its own part out.
2. What was read becomes `HardwareFacts`. The rules in `DiagnosticRules` are pure functions of it.
3. Correlations join results that tell the same story into one alert. The results stay, with `AlertId` set, so a screen can hide the repetition.

It reuses the providers of My Computer, Disk Health, the sensor session and the event reader. In the application the sensors come from the open `SensorPanelViewModel` (`SensorPanelDiagnosis`), because a sensor session accepts one reader. `SchedulerDiagnosticSensors` is only for a process without the panel.

| Profile | Sensors | Can say a condition persists |
|---|---|---|
| Quick | 3 snapshots (about 4 s, 10 s at most) | No |
| Detailed | 60 s | Yes |

60 seconds is the shortest window that holds two drive temperature readings (one every 45 s) and leaves room for a 30 second condition that starts late.

## Words used

- **State**: `Normal`, `Attention`, `Indication` (suspicion), `Confirmed` (the component, its driver or Windows said so), `Inconclusive`, `Unavailable`, `NotApplicable`.
- **Severity** is how much it matters if true. **Confidence** is how well the evidence supports it. They are independent.
- **Sustained**: 30 s without a break, or 80% of the samples over at least 30 s.
- **Events**: records less than 5 minutes apart are one incident. *Recent* is 7 days. *Recurring* is 3 incidents on 2 different days, the last one recent. These windows are WinCore choices, not vendor limits. When one event fills the reading limit, each event is read again with a limit of its own, so a noisy one never hides the others.
- A missing reading is `Unavailable`. It is never zero and never normal.

## Rules

| Rule | Evidence | Condition |
|---|---|---|
| `cpu.identity`, `gpu.identity`, `ram.identity`, `board.identity` | WMI, SMBIOS, DXGI, NVML | Identification only |
| `cpu.load` | GetSystemTimes | 90% sustained: attention, not a fault |
| `cpu.thermal` | LibreHardwareMonitor | Within 1 °C of the limit the processor reports (TjMax). Idle means median load below 30% |
| `cpu.limit` | `% Performance Limit`, Kernel-Processor-Power 37 | Below 99.5% sustained, or the event recurring [1] |
| `gpu.thermal` | NVML clock reasons, temperature and limit | Thermal slowdown bits `0x20`, `0x40` [2], or temperature at the reported limit |
| `gpu.slowdown` | NVML clock reasons | Power brake `0x80`, or hardware slowdown `0x08` without the thermal bit [2] |
| `gpu.memory` | NVML, GPU Adapter Memory | 95% sustained; pressure only if shared memory is also 10% of the card. Cards below 512 MiB do not apply |
| `gpu.driver` | Display 4101, nvlddmkm 153 naming a TDR | Recurrence |
| `ram.pressure` | GlobalMemoryStatusEx, low memory notification [3], commit limit, page reads | 93% used with less than 1.5 GiB free, Windows low memory signal, or 90% of the commit limit. Page reads (1000/s) only count together with one of these |
| `ram.test` | MemoryDiagnostics-Results | Last finished test in 90 days |
| `ram.errors` | WHEA 46, 47 | Fatal, or recurrence |
| `disk.status` | MSFT_PhysicalDisk, failure prediction, NVMe critical warning | What the drive or Windows says |
| `disk.integrity` | NVMe media errors, hard drive sectors | Any count above zero |
| `disk.wear` | NVMe percentage used and spare, Windows wear | 100% used, or spare below the drive threshold |
| `disk.thermal` | Drive temperature | The limit the drive reports, or its own warning |
| `disk.events` | disk 7, 11, 51, 52, 153; stornvme and storahci 11, 129 | 7 and 52 count alone, the others by recurrence |
| `volume.space` | MSFT_Volume | System volume below 20 GB [4]; others below 20 GB and 10% |
| `volume.state` | MSFT_Volume codes `0xD00D`, `0xD00E`, `0xD00F` | What Windows already recorded; nothing is scanned |
| `volume.events` | Ntfs 55 | Recurrence |
| `cooling.fans` | NVML | Reading only; feeds a correlation |
| `system.fatal`, `system.corrected` | WHEA 1, 18, 20 and 17, 19 | Recurrence; never blames a component |
| `system.shutdown` | Kernel-Power 41 | Recurrence; says how many have a stop code |
| `system.devices` | Win32_PnPEntity error codes | 28 no driver, 43 reported by the driver [5]; 22 and 45 are ignored |

| Alert | Needs |
|---|---|
| `alert.cpu-throttling` | Processor at its limit and performance limited at the same moments, sustained |
| `alert.gpu-cooling` | Sustained thermal slowdown and all fans of that card at zero |
| `alert.ram-faulty` | Failed memory test and recent memory errors in WHEA |
| `alert.disk-failing` | The drive reports damage and Windows recorded errors of that same drive since the last start |

## What it cannot say

- Which component caused a WHEA error, an unexpected shutdown or a driver reset. Event 41 does not prove a faulty power supply.
- Whether a temperature is high when the component does not report its own limit.
- Processor temperature without administrator rights or the advanced sensors.
- The reason for a slowdown on AMD and Intel graphics. Those paths were only tested with fixtures.
- To which drive an event from before the last start belongs: Windows numbers the drives again.
- Whether a firmware version is outdated, or when a drive will fail.

## Contract for the next step

- `DiagnosticSession` has the profile, outcome, inventory, results, alerts and sources with their state and duration. Cancelling returns a session with outcome `Cancelled` and what was read until then.
- Ids of rules, answers, components and evidence are stable codes. `DiagnosisText` is the only place that turns them into words; recommendations are the `.Advice` texts and exist only next to the answer that justifies them.
- `Facts` is for reuse in memory. **Do not save, show or export it**: it holds serial numbers and raw event fields. The other parts of the session hold none.
- One analysis at a time; a second call throws `InvalidOperationException`.
- A new rule is one entry in `DiagnosticRules.All` plus its texts in the three languages. A test fails if a text is missing.

## Seeing the results

```
VisualHarness --diagnose quick|detailed|scenarios|catalog --out <folder> [--language en-US] [--cancel-after 5] [--runs 3]
```

## Sources

1. Microsoft, [Event ID 37](https://learn.microsoft.com/en-us/troubleshoot/windows-server/setup-upgrade-and-drivers/event-id-37-windows-kernel-processor-power), and the description of the counter in Windows itself.
2. NVIDIA, [NVML clock event reasons](https://docs.nvidia.com/deploy/archive/R535/nvml-api/group__nvmlClocksEventReasons.html).
3. Microsoft, [CreateMemoryResourceNotification](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-creatememoryresourcenotification).
4. Microsoft, [free space for Windows updates](https://support.microsoft.com/en-us/windows/deployment/updates-lifecycle/free-up-space-for-windows-updates).
5. Microsoft, [CM_PROB_FAILED_POST_START](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/cm-prob-failed-post-start).

The meaning of the volume codes comes from the class definition in Windows 11, which differs from the [MSFT_Volume page](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-volume). The meaning of the events comes from the provider manifests in Windows 11.
