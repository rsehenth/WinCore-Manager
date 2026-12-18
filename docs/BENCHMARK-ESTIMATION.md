# Hardware index v1

The Benchmark page uses a hardware index on first open. The calculation is local, uses the Windows inventory, and does not run
tests, access the network or save results. The index has its own scale. [WCS-1](BENCHMARK.md) remains the methodology for
measurements. [WCS-2](BENCHMARK-CALIBRATION.md) remains experimental.

## Evidence and coverage

| Component | Evidence | 1,000-point reference |
| --- | --- | --- |
| CPU | Median Cycles render result in Blender 4.5.0 for Windows, matched by the identified model. Cores and threads must be present and consistent. For models with the core count in the name, the inventory must confirm that number. | Ryzen 5 5600, 149.03 samples/min |
| GPU | Median Cycles render result of the hardware adapter with the most dedicated memory in DXGI. The index resolves the exact model, with normalization of spaces and trademarks. Desktop, Laptop GPU, Ti and SUPER models remain distinct. | GeForce RTX 3060, 2,140.76 samples/min |
| RAM | Lowest configured speed among DDR4 or DDR5 modules of a uniform type, with reported speeds and a sum of capacities equal to the installed memory. The speed represents the theoretical bandwidth per 64-bit bus. | DDR4-3200, 25,600 MB/s per bus |
| Disk | Sequential read published by the manufacturer for the model and technology identified on the selected volume. The volume capacity is not part of the formula. | Samsung 970 EVO Plus, up to 3,500 MB/s |

The [embedded catalog](../src/WinCoreManager/Assets/Benchmark/blender-4.5.0-windows.tsv) contains 245 CPU entries and 146 GPU
entries from the query of December 3, 2026. The extraction uses Windows rows with a positive median and at least ten results.
The GPU query starts from the data of all backends and excludes the names present in the CPU query, keeping NVIDIA, AMD and
Intel. When normalized names match within the same category, the median of the entry with the most results is used. The
source describes the samples as Blender Benchmark results and distributes the dataset under **CC0 1.0**.
[Blender methodology](https://opendata.blender.org/about/) · [License and data](https://opendata.blender.org/download/) ·
[CPU query](https://opendata.blender.org/benchmarks/query/?blender_version=4.5.0&compute_type=CPU&operating_system=Windows&group_by=device_name) ·
[Windows query](https://opendata.blender.org/benchmarks/query/?blender_version=4.5.0&operating_system=Windows&group_by=device_name)

To verify the extraction's source data, append `&response_type=datatables` to both queries. The responses used had SHA-256
`407C4E09C3E974499DFB46CAB79463198C44097DF3020AE9BE860BF070A9C663` (CPU) and
`EA1C7285B6695EBB002B470ABFE382046BD795AA9CAAE25B1E125775BBBE9933` (Windows). The public queries continue to return results.
The catalog embeds the extraction's medians, rounded to two decimal places.

RAM speeds follow the relation `MT/s × 8 bytes` for 64 bits. The index uses the speed configured per module and omits the RAM
contribution when a reading is missing or the types differ. Capacity validates the module inventory. Latency and active
channels require other evidence. [Kingston bandwidth table](https://www.kingston.com/en/memory/memory-population-rules) ·
[DDR4/DDR5 bus](https://www.kingston.com/en/blog/pc-performance/ddr-memory-generation-differences)

| Storage | Technology | Reference sequential read | Source |
| --- | --- | ---: | --- |
| Samsung 970 EVO Plus | NVMe | 3,500 MB/s | [Samsung](https://download.semiconductor.samsung.com/resources/brochure/SSD_970_PRO_EVO_Plus_Brochure_210712_10129514071798.pdf#page=1) |
| Samsung 990 PRO | NVMe | 7,450 MB/s | [Samsung](https://www.samsung.com/us/memory-storage/nvme-ssd/990-pro-1tb-nvme-pcie-gen-4-mz-v9p1t0b-am/) |
| WD_BLACK SN850X 1/2/4 TB and 8 TB | NVMe | 7,300 and 7,200 MB/s, respectively | [SanDisk](https://documents.sandisk.com/content/dam/asset-library/en_us/assets/public/sandisk/product/internal-drives/wd-black-ssd/data-sheet-wd-black-sn850x-nvme-ssd.pdf#page=2) |
| Samsung 870 EVO | SATA SSD | 560 MB/s | [Samsung](https://download.semiconductor.samsung.com/resources/data-sheet/Samsung_SSD_870_EVO_Data_Sheet_Rev1.1_230509_10129500071091.pdf#page=3) |
| Seagate BarraCuda ST2000DM008 | HDD | 220 MB/s | [Seagate](https://www.seagate.com/www-content/datasheets/pdfs/3-5-barracudaDS1900-11-1806US-en_US.pdf#page=3) |

Storage rates are factual values from the datasheets. The distribution includes only names and numeric values. The published
sequential read indicates the model's potential. Latency, IOPS, writes, disk health, cache and the effective link width are
outside the index.

## Calculation and classification

1. Divide each signal by its reference. CPU and GPU need references to compute a total.
2. Compute the weighted geometric mean of the available ratios. The weights are 35% for CPU, 35% for GPU, 15% for RAM and 15% for
   disk. Redistribute the weights proportionally when RAM or disk is missing.
3. Multiply by 1,000 and round to the nearest integer. The bands are Basic below 650, Mid-range from 650 to 1,399,
   High performance from 1,400 to 2,299, and Enthusiast from 2,300.

Moderate confidence means four references are available. Limited confidence means two or three. The categories describe the
coverage of the references. The model does not calculate a statistical interval. Power, cooling, drivers and GPU selection by
WebView2 can change the measured performance. The index represents the loads of the sources and does not predict WCS-1 points,
gaming performance or bottlenecks.

## Selection on the Overview tab

1. Show the original score of the most recent compatible complete session.
2. When there are four compatible individual tests, show the WCS-1 composition. It uses the most recent valid measurement of each
   component and keeps the provisional indication for the CPU.
3. Show the hardware index when there are references for the CPU and the primary GPU.
4. Report that the overall score is unavailable when evidence is missing.

For the Overview tab, compatibility requires WCS-1 and the active engine version, a valid completion, and matching CPU and
topology, RAM and adapter set. The RAM profile is also compared when recorded. The graphics result must use an adapter present in
the inventory, hardware rendering and the methodology's resolution. The disk must match the selected volume and use a size
accepted by the engine. The stored identity combines the volume GUID, the file system and, when the inventory confirms the
association, the identity and characteristics of the disk. Only the SHA-256 fingerprint is persisted. The drive letter can change
if the volume remains the same. The process confirms the GUID before and after the disk measurement. The inventory is refreshed
when the page opens, and drive refresh lets storage changes be checked.
[Volume identification in Windows](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getvolumenameforvolumemountpointw)

Older records stored only the drive letter. The Overview tab cannot verify the disk identity for those records. They remain in
history, with the existing details, comparisons and exports. Partial sessions remain available in history. The composition and
the index exist only on the Overview tab, without synthetic rows or changes to the stored scores.
