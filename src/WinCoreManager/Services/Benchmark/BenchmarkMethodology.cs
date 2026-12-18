namespace WinCoreManager.Services.Benchmark;

/// <summary>Estado de validação de uma referência da metodologia (docs/BENCHMARK-CALIBRATION.md).</summary>
public enum ReferenceState
{
    /// <summary>Slot definido, aguardando medição com o próprio motor em hardware de referência (WCS-2).</summary>
    AwaitingCalibration,
    /// <summary>Herdada do motor de origem (StellarHub 3.0.0) com método idêntico: mesmas cenas WebGL2 no mesmo
    /// WebView2/ANGLE, mesma E/S Win32 com IOCP, cópias e comparações nativas vetorizadas nos dois casos.</summary>
    Inherited,
    /// <summary>Provisória: os kernels desta implementação não são idênticos aos do motor de origem
    /// (processador na WCS-1: BLAKE2b gerenciado e zlib-ng contra os C do CPython).</summary>
    Provisional,
    /// <summary>Medida com o próprio WinCore em uma única máquina real e documentada; amostra insuficiente para a
    /// calibração completa (o protocolo exige matriz de máquinas de referência) — a metodologia permanece experimental.</summary>
    Preliminary,
    /// <summary>Medida com o próprio WinCore em hardware de referência documentado, com dados brutos verificáveis.</summary>
    Calibrated,
}

/// <summary>
/// Registro verificável de uma referência. Todo valor que entra na pontuação precisa de um: identificador e versão da
/// metodologia, unidade de medida, hardware utilizado, condições de execução, resultado medido, origem verificável e
/// estado de validação. Referências <see cref="ReferenceState.AwaitingCalibration"/> têm valor nulo por definição.
/// </summary>
public sealed record BenchmarkReferenceSlot(
    string Id, string Methodology, string Unit, string Hardware, string Conditions, double? Value, string Origin,
    ReferenceState State);

/// <summary>
/// Conjunto completo de referências de uma metodologia. Imutável: calibrar a WCS-2 acrescenta uma nova instância em
/// <see cref="BenchmarkMethodology"/> e troca o conjunto ativo — os kernels e as fórmulas do motor não mudam. As unidades
/// são as das medições do próprio motor (MB/s, GB/s, ns, cenas/s); 1000 pontos = valor de referência.
/// </summary>
public sealed record BenchmarkReferenceSet(
    string Methodology,
    bool CpuProvisional,
    IReadOnlyDictionary<string, double> CpuSingle,   // MB/s, 1 thread
    IReadOnlyDictionary<string, double> CpuMulti,    // MB/s, uma thread por processador lógico
    double MemoryCopy, double MemoryRead, double MemoryWrite, double MemoryLatency, // GB/s; ns
    IReadOnlyDictionary<string, double> Disk,        // MB/s (chaves seq_q8_read … rnd_q1_write)
    double GpuFill, double GpuGeometry)              // cenas por segundo, 1920 × 1080
{
    public (double Copy, double Read, double Write, double Latency) Memory => (MemoryCopy, MemoryRead, MemoryWrite, MemoryLatency);
    public (double Fill, double Geometry) Gpu => (GpuFill, GpuGeometry);
}

/// <summary>
/// Catálogo das metodologias do WinCore Score. A WCS-1 permanece ativa (processador provisório) até a calibração em
/// hardware de referência; a WCS-2 tem um candidato experimental medido pelo próprio motor em uma única máquina
/// (<see cref="Experimental"/>, slots <see cref="ReferenceState.Preliminary"/>) e só é ativada quando os critérios do
/// protocolo forem satisfeitos — nunca com valores convertidos de outros benchmarks (docs/BENCHMARK-CALIBRATION.md).
/// </summary>
public static class BenchmarkMethodology
{
    public const string Wcs2 = "WCS-2";

    /// <summary>Conjunto ativo. WCS-1: referências do StellarHub 3.0.0; processador provisório (kernels .NET ≠ CPython).</summary>
    public static readonly BenchmarkReferenceSet Active = new(
        "WCS-1", CpuProvisional: true,
        CpuSingle: new Dictionary<string, double> { ["sha256"] = 1330, ["blake2b"] = 495, ["zlib_c"] = 11.2, ["zlib_d"] = 246 },
        CpuMulti: new Dictionary<string, double> { ["sha256"] = 8300, ["blake2b"] = 1830, ["zlib_c"] = 59.5, ["zlib_d"] = 890 },
        MemoryCopy: 24, MemoryRead: 52, MemoryWrite: 31, MemoryLatency: 78,
        Disk: new Dictionary<string, double>
        {
            ["seq_q8_read"] = 6000, ["seq_q8_write"] = 5000, ["rnd_q32_read"] = 300, ["rnd_q1_read"] = 42, ["rnd_q1_write"] = 75,
        },
        GpuFill: 143, GpuGeometry: 383);

    private static readonly Dictionary<string, BenchmarkReferenceSet> Sets = new(StringComparer.Ordinal)
    {
        [Active.Methodology] = Active,
    };

    /// <summary>Conjunto de referências da metodologia pedida; null enquanto ela não estiver em vigor (a WCS-2 tem
    /// candidato experimental em <see cref="Experimental"/> e só passa a resolver quando adotada; nomes desconhecidos).</summary>
    public static BenchmarkReferenceSet? Resolve(string? methodology) =>
        methodology is not null && Sets.TryGetValue(methodology, out var set) ? set : null;

    /// <summary>Identificadores das referências inválidas (não finitas ou &lt;= 0). Um conjunto com problemas não entra em vigor.</summary>
    public static IReadOnlyList<string> Validate(BenchmarkReferenceSet set)
    {
        var problems = new List<string>();
        var invalid = (double v) => !double.IsFinite(v) || v <= 0;
        problems.AddRange(set.CpuSingle.Where(r => invalid(r.Value)).Select(r => "cpu.single." + r.Key));
        problems.AddRange(set.CpuMulti.Where(r => invalid(r.Value)).Select(r => "cpu.multi." + r.Key));
        var m = set.Memory;
        if (invalid(m.Copy)) problems.Add("memory.copy");
        if (invalid(m.Read)) problems.Add("memory.read");
        if (invalid(m.Write)) problems.Add("memory.write");
        if (invalid(m.Latency)) problems.Add("memory.latency");
        problems.AddRange(set.Disk.Where(r => invalid(r.Value)).Select(r => "disk." + r.Key));
        if (invalid(set.GpuFill)) problems.Add("gpu.fill");
        if (invalid(set.GpuGeometry)) problems.Add("gpu.geometry");
        return problems;
    }

    /// <summary>Catálogo completo (WCS-1 medida, WCS-2 aguardando calibração), na ordem em que a pontuação usa.</summary>
    public static IReadOnlyList<BenchmarkReferenceSlot> All => Wcs1Slots.Concat(Wcs2Slots).ToArray();

    /// <summary>Referências da WCS-1 em vigor, com origem e estado de validação.</summary>
    public static IReadOnlyList<BenchmarkReferenceSlot> Wcs1Slots { get; } =
    [
        Cpu("cpu.single.sha256", "MB/s", 1330),
        Cpu("cpu.single.blake2b", "MB/s", 495),
        Cpu("cpu.single.zlib_c", "MB/s", 11.2),
        Cpu("cpu.single.zlib_d", "MB/s", 246),
        Cpu("cpu.multi.sha256", "MB/s", 8300),
        Cpu("cpu.multi.blake2b", "MB/s", 1830),
        Cpu("cpu.multi.zlib_c", "MB/s", 59.5),
        Cpu("cpu.multi.zlib_d", "MB/s", 890),
        Inherited("memory.copy", "GB/s", 24),
        Inherited("memory.read", "GB/s", 52),
        Inherited("memory.write", "GB/s", 31),
        Inherited("memory.latency", "ns", 78),
        Inherited("disk.seq_q8_read", "MB/s", 6000),
        Inherited("disk.seq_q8_write", "MB/s", 5000),
        Inherited("disk.rnd_q32_read", "MB/s", 300),
        Inherited("disk.rnd_q1_read", "MB/s", 42),
        Inherited("disk.rnd_q1_write", "MB/s", 75),
        Inherited("gpu.fill", "cenas/s", 143),
        Inherited("gpu.geometry", "cenas/s", 383),
    ];

    /// <summary>
    /// Candidata WCS-2: medianas medidas pelo próprio motor na primeira referência empírica (uma única máquina —
    /// docs/BENCHMARK-CALIBRATION.md, seção 7). Experimental: os valores não são usados pela pontuação (a ativa segue
    /// sendo a WCS-1) e <see cref="Resolve"/> só passa a devolvê-los quando a calibração completa for adotada.
    /// </summary>
    public static readonly BenchmarkReferenceSet Experimental = new(
        Wcs2, CpuProvisional: false,
        CpuSingle: new Dictionary<string, double> { ["sha256"] = 2160, ["blake2b"] = 245, ["zlib_c"] = 34.4, ["zlib_d"] = 737 },
        CpuMulti: new Dictionary<string, double> { ["sha256"] = 28800, ["blake2b"] = 2890, ["zlib_c"] = 473, ["zlib_d"] = 10200 },
        MemoryCopy: 18.6, MemoryRead: 38.8, MemoryWrite: 22.1, MemoryLatency: 90.4,
        Disk: new Dictionary<string, double>
        {
            ["seq_q8_read"] = 6950, ["seq_q8_write"] = 5760, ["rnd_q32_read"] = 784, ["rnd_q1_read"] = 46.3, ["rnd_q1_write"] = 213,
        },
        GpuFill: 358, GpuGeometry: 869);

    /// <summary>Slots da WCS-2 com as medianas da primeira referência empírica (<see cref="ReferenceState.Preliminary"/>:
    /// máquina única, amostra insuficiente para a calibração completa — docs/BENCHMARK-CALIBRATION.md, seção 7).</summary>
    public static IReadOnlyList<BenchmarkReferenceSlot> Wcs2Slots { get; } =
    [
        Empirical("cpu.single.sha256", "MB/s", 2160),
        Empirical("cpu.single.blake2b", "MB/s", 245),
        Empirical("cpu.single.zlib_c", "MB/s", 34.4),
        Empirical("cpu.single.zlib_d", "MB/s", 737),
        Empirical("cpu.multi.sha256", "MB/s", 28800),
        Empirical("cpu.multi.blake2b", "MB/s", 2890),
        Empirical("cpu.multi.zlib_c", "MB/s", 473),
        Empirical("cpu.multi.zlib_d", "MB/s", 10200),
        Empirical("memory.copy", "GB/s", 18.6),
        Empirical("memory.read", "GB/s", 38.8),
        Empirical("memory.write", "GB/s", 22.1),
        Empirical("memory.latency", "ns", 90.4),
        Empirical("disk.seq_q8_read", "MB/s", 6950),
        Empirical("disk.seq_q8_write", "MB/s", 5760),
        Empirical("disk.rnd_q32_read", "MB/s", 784),
        Empirical("disk.rnd_q1_read", "MB/s", 46.3),
        Empirical("disk.rnd_q1_write", "MB/s", 213),
        Empirical("gpu.fill", "cenas/s", 358),
        Empirical("gpu.geometry", "cenas/s", 869),
    ];

    private static BenchmarkReferenceSlot Empirical(string id, string unit, double value) => new(id, Wcs2, unit,
        "Primeira referência empírica: Intel Core i7-12700KF (12 núcleos/20 threads híbrido), NVIDIA GeForce RTX 3080 Ti 12 GB, " +
        "32 GB DDR4, Corsair MP600 PRO XT 1 TB (NVMe), Windows 11 Enterprise 26H2 — máquina do proprietário, não homologada " +
        "como intermediária pelo protocolo (seção 3)",
        "WinCore 1.0.0, escala 1, sessão elevada com porte térmico (CPU ≤ 95 °C, GPU ≤ 85 °C, NVMe ≤ 75 °C); mediana de 3 " +
        "execuções do componente (processador, pós-correção do aquecimento JIT) ou de 6 execuções completas+parciais " +
        "(memória e disco) ou de 3 execuções completas (gráficos); dispersão por métrica na seção 7",
        value, "docs/BENCHMARK-CALIBRATION.md, seção 7 (dados brutos em docs/benchmark/wcs2/)", ReferenceState.Preliminary);

    private static BenchmarkReferenceSlot Cpu(string id, string unit, double value) => new(id, "WCS-1", unit,
        "Estimativa do StellarHub 3.0.0: desktop intermediário de 2023 (CPU de 6 núcleos, GPU classe RTX 4060, DDR5 em dois " +
        "canais, NVMe PCIe 4.0) — máquina não verificada e não homologada no WinCore",
        "kernels .NET (SHA-256 CNG, BLAKE2b gerenciado, zlib-ng) sob o laço de medição do WinCore; diferem dos kernels " +
        "CPython usados na referência original",
        value, "stellarhub/engine/benchmark.py REF (port em BenchmarkScoring.cs)", ReferenceState.Provisional);

    private static BenchmarkReferenceSlot Inherited(string id, string unit, double value) => new(id, "WCS-1", unit,
        "Estimativa do StellarHub 3.0.0: desktop intermediário de 2023 (CPU de 6 núcleos, GPU classe RTX 4060, DDR5 em dois " +
        "canais, NVMe PCIe 4.0) — máquina não verificada e não homologada no WinCore",
        "método idêntico ao do motor de origem (mesmas cenas WebGL2 no mesmo WebView2; mesma E/S Win32 sem buffer com IOCP; " +
        "cópia e comparação nativas vetorizadas), então a referência é reutilizada",
        value, "stellarhub/engine/benchmark.py REF (port em BenchmarkScoring.cs)", ReferenceState.Inherited);
}
