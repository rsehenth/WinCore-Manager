using System.IO;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Testes da estrutura de metodologias (WCS-1/WCS-2), da classificação de desempenho e da compatibilidade do histórico.
// Nenhum teste executa benchmark intensivo: o teste de interface usa durações reduzidas e dispensa disco e GPU.

public sealed class BenchmarkMethodologyTests
{
    // ------------------------------------------------------------------ catálogo de referências

    [Fact]
    public void Wcs1_references_are_complete_finite_and_positive()
    {
        Assert.Equal("WCS-1", BenchmarkMethodology.Active.Methodology);
        Assert.True(BenchmarkMethodology.Active.CpuProvisional);
        Assert.Empty(BenchmarkMethodology.Validate(BenchmarkMethodology.Active));
        Assert.Equal(CpuBenchmark.Kernels.Order(), BenchmarkMethodology.Active.CpuSingle.Keys.Order());
        Assert.Equal(BenchmarkMethodology.Active.CpuSingle.Keys.Order(), BenchmarkMethodology.Active.CpuMulti.Keys.Order());
        Assert.Equal(5, BenchmarkMethodology.Active.Disk.Count);
        Assert.Equal(19, BenchmarkMethodology.Wcs1Slots.Count);
    }

    [Fact]
    public void Wcs2_is_experimental_until_adopted_and_its_slots_are_measured_on_one_machine()
    {
        Assert.Null(BenchmarkMethodology.Resolve(BenchmarkMethodology.Wcs2));
        Assert.Null(BenchmarkMethodology.Resolve(null));
        Assert.Null(BenchmarkMethodology.Resolve("WCS-9"));
        Assert.Same(BenchmarkMethodology.Active, BenchmarkMethodology.Resolve("WCS-1"));

        // os slots cobrem exatamente as métricas que a pontuação usa e carregam as medianas da primeira máquina real
        Assert.Equal(BenchmarkMethodology.Wcs1Slots.Select(s => s.Id).Order(), BenchmarkMethodology.Wcs2Slots.Select(s => s.Id).Order());
        Assert.All(BenchmarkMethodology.Wcs2Slots, s =>
        {
            Assert.Equal("WCS-2", s.Methodology);
            Assert.Equal(ReferenceState.Preliminary, s.State);
            Assert.True(s.Value > 0); // medido, nunca inventado
            Assert.NotEmpty(s.Unit);
            Assert.NotEmpty(s.Hardware);
            Assert.NotEmpty(s.Conditions);
            Assert.NotEmpty(s.Origin);
        });
    }

    [Fact]
    public void Experimental_wcs2_is_complete_valid_and_never_active()
    {
        Assert.Equal("WCS-2", BenchmarkMethodology.Experimental.Methodology);
        Assert.False(BenchmarkMethodology.Experimental.CpuProvisional);
        Assert.Empty(BenchmarkMethodology.Validate(BenchmarkMethodology.Experimental));
        Assert.Equal(BenchmarkMethodology.Wcs2Slots.Select(s => s.Id).Order(),
            new[]
            {
                BenchmarkMethodology.Experimental.CpuSingle.Keys.Select(k => "cpu.single." + k),
                BenchmarkMethodology.Experimental.CpuMulti.Keys.Select(k => "cpu.multi." + k),
                (string[])["memory.copy", "memory.read", "memory.write", "memory.latency"],
                BenchmarkMethodology.Experimental.Disk.Keys.Select(k => "disk." + k),
                (string[])["gpu.fill", "gpu.geometry"],
            }.SelectMany(ids => ids).Order());
        // o conjunto experimental não entra em vigor: a ativa segue sendo a WCS-1 provisória
        Assert.Equal("WCS-1", BenchmarkScoring.Methodology);
        Assert.True(BenchmarkScoring.CpuReferencesProvisional);
        Assert.NotSame(BenchmarkMethodology.Experimental, BenchmarkMethodology.Active);
        // a normalização com o conjunto experimental é coerente: a máquina de referência faz 1000 pontos
        Assert.Equal(1000, BenchmarkScoring.Gpu(BenchmarkMethodology.Experimental.Gpu.Fill, BenchmarkMethodology.Experimental.Gpu.Geometry,
            BenchmarkMethodology.Experimental));
        Assert.Equal(1000, BenchmarkScoring.CpuPart(BenchmarkMethodology.Experimental.CpuSingle, multi: false,
            BenchmarkMethodology.Experimental));
    }

    [Fact]
    public void Wcs1_slots_record_origin_and_validation_state()
    {
        Assert.All(BenchmarkMethodology.Wcs1Slots, s =>
        {
            Assert.Equal("WCS-1", s.Methodology);
            Assert.True(s.Value > 0);
            Assert.NotEmpty(s.Unit);
            Assert.NotEmpty(s.Origin);
        });
        Assert.All(BenchmarkMethodology.Wcs1Slots.Where(s => s.Id.StartsWith("cpu.")), s => Assert.Equal(ReferenceState.Provisional, s.State));
        Assert.All(BenchmarkMethodology.Wcs1Slots.Where(s => !s.Id.StartsWith("cpu.")), s => Assert.Equal(ReferenceState.Inherited, s.State));
        Assert.Equal("ns", BenchmarkMethodology.Wcs1Slots.Single(s => s.Id == "memory.latency").Unit);
    }

    // ------------------------------------------------------------------ normalização e ponderação por conjunto

    [Fact]
    public void Invalid_references_are_detected_and_produce_no_score()
    {
        Assert.Contains("gpu.fill", BenchmarkMethodology.Validate(BenchmarkMethodology.Active with { GpuFill = 0 }));
        Assert.Contains("gpu.fill", BenchmarkMethodology.Validate(BenchmarkMethodology.Active with { GpuFill = double.NaN }));
        Assert.Contains("gpu.fill", BenchmarkMethodology.Validate(BenchmarkMethodology.Active with { GpuFill = double.PositiveInfinity }));
        Assert.Contains("memory.latency", BenchmarkMethodology.Validate(BenchmarkMethodology.Active with { MemoryLatency = -78 }));
        Assert.Contains("cpu.single.sha256", BenchmarkMethodology.Validate(BenchmarkMethodology.Active with
        {
            CpuSingle = BenchmarkMethodology.Active.CpuSingle.ToDictionary(r => r.Key, r => r.Key == "sha256" ? 0d : r.Value),
        }));

        // referências inválidas não geram exceção nem pontuação absurda: as razões não finitas são ignoradas
        Assert.Null(BenchmarkScoring.Gpu(300, 600, BenchmarkMethodology.Active with { GpuFill = 0, GpuGeometry = -1 }));
    }

    [Fact]
    public void Scoring_accepts_any_reference_set_without_engine_changes()
    {
        var half = BenchmarkMethodology.Active with
        {
            CpuSingle = BenchmarkMethodology.Active.CpuSingle.ToDictionary(r => r.Key, r => r.Value / 2),
        };
        Assert.Equal(2 * BenchmarkScoring.CpuPart(BenchmarkMethodology.Active.CpuSingle, multi: false),
            BenchmarkScoring.CpuPart(BenchmarkMethodology.Active.CpuSingle, multi: false, half));

        Assert.Equal(1000, BenchmarkScoring.Gpu(100, 400, BenchmarkMethodology.Active with { GpuFill = 100, GpuGeometry = 400 }));

        // referência de latência dobrada melhora a nota (78 ns medidos contra 156 ns de referência: (156/78)^0,2)
        Assert.Equal(1149, BenchmarkScoring.Memory(24, 52, 31, 78, BenchmarkMethodology.Active with { MemoryLatency = 156 }));

        // referências de disco dobradas com as mesmas medições dividem a nota pela metade
        var disk = new Dictionary<string, DiskTestResult>
        {
            ["seq_q8"] = new(6000, 5000, null, null, null, null),
            ["rnd_q32"] = new(300, null, null, null, null, null),
            ["rnd_q1"] = new(42, 75, null, null, null, null),
        };
        Assert.Equal(1000, BenchmarkScoring.Disk(disk));
        var doubled = BenchmarkMethodology.Active.Disk.ToDictionary(r => r.Key, r => r.Value * 2);
        Assert.Equal(500, BenchmarkScoring.Disk(disk, BenchmarkMethodology.Active with { Disk = doubled }));
    }

    // ------------------------------------------------------------------ classificação de desempenho

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-100)]
    public void Classification_requires_a_positive_score(int? score) => Assert.Null(BenchmarkScoring.Tier(score));

    [Theory]
    [InlineData(1, BenchmarkTier.Basic)]
    [InlineData(599, BenchmarkTier.Basic)]
    [InlineData(600, BenchmarkTier.Intermediate)]
    [InlineData(1000, BenchmarkTier.Intermediate)]
    [InlineData(1499, BenchmarkTier.Intermediate)]
    [InlineData(1500, BenchmarkTier.HighPerformance)]
    [InlineData(2999, BenchmarkTier.HighPerformance)]
    [InlineData(3000, BenchmarkTier.Enthusiast)]
    [InlineData(int.MaxValue, BenchmarkTier.Enthusiast)]
    public void Classification_boundaries_follow_the_reference_scale(int score, BenchmarkTier tier) =>
        Assert.Equal(tier, BenchmarkScoring.Tier(score));

    // ------------------------------------------------------------------ histórico, versões e exportações

    [Fact]
    public void Legacy_history_loads_without_recalculating_or_rewriting_scores()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wincore-bench-methodology", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "benchmarks.json");
            // registro do esquema anterior: sem methodology, provisional, partial ou missing
            const string legacy = """{"v":1,"runs":[{"id":"r1","at":"2026-01-01T12:00:00-03:00","kind":"full","outcome":"completed","engineVersion":"1.0.0","seconds":70.0,"score":1234,"cpu":{"single":{"sha256":1200.0},"multi":{"sha256":9000.0},"scoreSingle":900,"scoreMulti":1100,"score":1030,"threads":16,"cores":8,"hybrid":false,"groups":1,"smt":true,"perCore":[],"seconds":15.0}}]}""";
            File.WriteAllText(path, legacy);
            var run = Assert.Single(new BenchmarkHistory(path).Load());
            Assert.Equal(1234, run.Score); // pontuação preservada exatamente como gravada
            Assert.Equal(BenchmarkScoring.Methodology, run.Methodology);
            Assert.False(run.Provisional); // campo ausente no arquivo vira o padrão; o arquivo não é reescrito
            Assert.True(BenchmarkScoring.IsProvisional(run)); // a marca derivada continua correta ao ler/exportar
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Future_methodology_round_trips_and_is_not_compared_with_the_active_one()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wincore-bench-methodology", Guid.NewGuid().ToString("N"));
        try
        {
            var history = new BenchmarkHistory(Path.Combine(dir, "benchmarks.json"));
            var future = new BenchmarkRun
            {
                Kind = BenchmarkKind.Cpu, At = DateTimeOffset.Now, Outcome = BenchmarkOutcome.Completed, Score = 2345,
                Methodology = "WCS-2", Cpu = new(new Dictionary<string, double>(), new Dictionary<string, double>(), 1100, 1200, 1150,
                    16, 8, false, 1, true, 1.09, [], 2),
            };
            history.Save(future);
            var loaded = Assert.Single(new BenchmarkHistory(history.Path).Load());
            Assert.Equal("WCS-2", loaded.Methodology);
            Assert.Equal(2345, loaded.Score);
            Assert.False(BenchmarkScoring.IsProvisional(loaded)); // não é da metodologia ativa: nem provisória nem comparável
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Exports_identify_methodology_provisional_and_partial()
    {
        var run = new BenchmarkRun
        {
            Id = "r1", Kind = BenchmarkKind.Full, At = DateTimeOffset.Now, Outcome = BenchmarkOutcome.Partial, Score = 900,
            Partial = true, Missing = ["gpu"], Methodology = "WCS-2",
        };
        var json = BenchmarkHistory.ExportJson([run]);
        Assert.Contains("\"methodology\": \"WCS-2\"", json);
        Assert.Contains("\"provisional\": false", json);
        Assert.Contains("\"partial\": true", json);
        var csv = BenchmarkHistory.ExportCsv([run]).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("id,at,kind,outcome,methodology,engine", csv[0]);
        Assert.Contains(",WCS-2,", csv[1]);
        Assert.Contains(",false,true,gpu,", csv[1]); // identificação no CSV: não provisória, parcial, gpu ausente
    }

    [Fact]
    public async Task Overview_shows_the_classification_distinct_from_partial_and_provisional_marks()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wincore-bench-methodology", Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new BenchmarkViewModel(new BenchmarkHistory(Path.Combine(dir, "benchmarks.json")))
            {
                DurationScale = 0.02,
                Telemetry = new FakeTelemetry(() => null),
                SelectedDrive = null, // sem disco e sem GPU: execução rápida e parcial
            };
            await vm.Run(BenchmarkKind.Full);
            var run = Assert.Single(vm.Runs);
            Assert.NotNull(run.Score);
            var tier = BenchmarkScoring.Tier(run.Score)!.Value;
            Assert.Equal(BenchmarkViewModel.L("Benchmark.Rating.Label", BenchmarkViewModel.TierName(tier)), vm.RatingText);
            Assert.NotEqual(vm.RatingText, vm.ProvisionalNote);
            Assert.Equal(1, vm.Explanation.Count(line => line.Contains(BenchmarkViewModel.TierName(tier))));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
