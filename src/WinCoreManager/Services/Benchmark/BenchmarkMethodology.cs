namespace WinCoreManager.Services.Benchmark;

/// <summary>Estado de validação de uma referência da metodologia (docs/BENCHMARK-CALIBRACAO.md).</summary>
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
/// Catálogo das metodologias do WinCore Score. A WCS-1 permanece ativa com o processador provisório até existir
/// calibração em hardware de referência; a WCS-2 está estruturada (slots abaixo) e só é ativada com dados medidos
/// pelo próprio motor — nunca com valores convertidos de outros benchmarks (docs/BENCHMARK-CALIBRACAO.md).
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

    /// <summary>Conjunto de referências da metodologia pedida; null enquanto ela não existir (WCS-2 não calibrada, nome desconhecido).</summary>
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

    /// <summary>Slots da WCS-2: definidos, sem valor medido, prontos para receber a calibração (docs/BENCHMARK-CALIBRACAO.md).</summary>
    public static IReadOnlyList<BenchmarkReferenceSlot> Wcs2Slots { get; } =
        Wcs1Slots.Select(s => new BenchmarkReferenceSlot(s.Id, Wcs2, s.Unit,
            "a registrar: máquina(s) de referência com especificação completa (protocolo, seção 3)",
            "a registrar: WinCore completo, escala 1, conforme o protocolo; mediana de no mínimo 5 execuções por máquina",
            null, "a anexar: exportações JSON das execuções e o relatório de agregação", ReferenceState.AwaitingCalibration)).ToArray();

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
