using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Tests;

namespace VisualHarness;

/// <summary>
/// Shows the hardware diagnosis while it has no screen. Read only.
/// --diagnose quick|detailed|scenarios|catalog --out folder [--language pt-BR] [--cancel-after seconds] [--runs n]
/// </summary>
internal static class DiagnosisLab
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
    };

    internal static int Run(string mode, string directory, string language, double? cancelAfter, int runs)
    {
        Directory.CreateDirectory(directory);
        var culture = CultureInfo.GetCultureInfo(language);
        switch (mode)
        {
            case "catalog":
                File.WriteAllText(Path.Combine(directory, $"catalogo-{culture.Name}.md"), Catalog(culture));
                return 0;
            case "scenarios":
                foreach (var (name, facts) in HardwareDiagnosisScenarios.All)
                {
                    var read = facts();
                    var (results, alerts) = HardwareDiagnosisService.Evaluate(read);
                    Save(directory, "simulado-" + name, culture, new(Guid.Empty, read.Profile, DiagnosticOutcome.Completed, read.At, read.At,
                        DiagnosticRules.Components(read), results, alerts, read.Sources, read));
                }
                return 0;
            default:
                return RealAsync(Enum.Parse<DiagnosticProfile>(mode, ignoreCase: true), directory, culture, cancelAfter, runs).GetAwaiter().GetResult();
        }
    }

    private static async Task<int> RealAsync(DiagnosticProfile profile, string directory, CultureInfo culture, double? cancelAfter, int runs)
    {
        var wmi = new HardwareWmi();
        var adapters = new DxgiGraphicsAdapters();
        var smart = new WindowsSmart();
        var scheduler = new SensorScheduler(new WindowsSensorFactory(new WindowsMemoryFacts(), adapters, wmi, smart), TimeProvider.System, TimeSpan.FromSeconds(2));
        var service = new HardwareDiagnosisService(new WindowsCpuProvider(wmi), new WindowsGpuProvider(wmi, adapters, new NvidiaMemoryCapacity(adapters)),
            new WindowsRamProvider(wmi, new WindowsMemoryFacts()), new WindowsBoardProvider(wmi, new WindowsSmbios()),
            new DiskHealthService(new WindowsStorageProvider(wmi), smart), wmi, HardwareDiagnosisService.ReadEvents, () => new SchedulerDiagnosticSensors(scheduler));
        var measures = new List<object>();
        for (var run = 1; run <= runs; run++)
        {
            var before = Measure();
            var allocated = GC.GetTotalAllocatedBytes();
            var clock = Stopwatch.StartNew();
            using var stop = new CancellationTokenSource();
            if (cancelAfter is { } seconds) stop.CancelAfter(TimeSpan.FromSeconds(seconds));
            var peak = before.PrivateMiB;
            using var sampler = new Timer(_ => peak = Math.Max(peak, Measure().PrivateMiB), null, 250, 250);
            var session = await service.RunAsync(profile, null, stop.Token);
            clock.Stop();
            await sampler.DisposeAsync();
            var after = Measure();
            var rules = Stopwatch.StartNew();
            for (var i = 0; i < 100; i++) HardwareDiagnosisService.Evaluate(session.Facts);
            rules.Stop();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            await Task.Delay(1500);
            var settled = Measure();
            measures.Add(new
            {
                run, profile, session.Outcome, wallSeconds = Math.Round(clock.Elapsed.TotalSeconds, 2),
                cpuSeconds = Math.Round((after.Cpu - before.Cpu).TotalSeconds, 2),
                cpuPercentOfComputer = Math.Round(100 * (after.Cpu - before.Cpu).TotalSeconds / clock.Elapsed.TotalSeconds / Environment.ProcessorCount, 2),
                allocatedMiB = Math.Round((GC.GetTotalAllocatedBytes() - allocated) / 1048576d, 1), rulesMilliseconds = Math.Round(rules.Elapsed.TotalMilliseconds / 100, 2),
                privateMiB = new { before = before.PrivateMiB, peak, settled = settled.PrivateMiB }, handles = new { before = before.Handles, settled = settled.Handles },
                threads = new { before = before.Threads, settled = settled.Threads }, snapshots = session.Facts.Snapshots.Count,
                sources = session.Sources.Select(source => new { source.Kind, source.State, source.Cancelled, ms = Math.Round(source.Took.TotalMilliseconds) }),
            });
            if (run == 1) Save(directory, "real-" + profile.ToString().ToLowerInvariant() + (cancelAfter is null ? "" : "-cancelada"), culture, session);
        }
        File.WriteAllText(Path.Combine(directory, $"medicao-{profile.ToString().ToLowerInvariant()}{(cancelAfter is null ? "" : "-cancelada")}.json"), JsonSerializer.Serialize(measures, Json));
        return 0;
    }

    private static (TimeSpan Cpu, double PrivateMiB, int Handles, int Threads) Measure()
    {
        using var process = Process.GetCurrentProcess();
        return (process.TotalProcessorTime, Math.Round(process.PrivateMemorySize64 / 1048576d, 1), process.HandleCount, process.Threads.Count);
    }

    private static void Save(string directory, string name, CultureInfo culture, DiagnosticSession session)
    {
        File.WriteAllText(Path.Combine(directory, $"{name}-{culture.Name}.txt"), Render(session, culture));
        // Facts stays out: it holds what the computer answered before any selection.
        File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(new
        {
            session.Profile, session.Outcome, session.StartedAt, session.FinishedAt, session.Inventory, session.Alerts, session.Results,
            Sources = session.Sources.Select(source => new { source.Kind, source.State, source.Cancelled, Milliseconds = Math.Round(source.Took.TotalMilliseconds) }),
        }, Json));
    }

    private static string Render(DiagnosticSession session, CultureInfo culture)
    {
        var text = new StringBuilder();
        text.AppendLine($"{DiagnosisText.Name(session.Profile, culture)} · {DiagnosisText.Name(session.Outcome, culture)} · {session.StartedAt.ToString("g", culture)}");
        foreach (var component in session.Inventory)
            text.AppendLine($"  [{component.Id}] {component.Name}: {string.Join("; ", component.Details.Select(Evidence))}");
        foreach (var alert in session.Alerts) Entry(alert.Id, alert.Component, alert.Verdict, []);
        foreach (var result in session.Results.OrderBy(result => result.State is DiagnosticState.Confirmed ? 0 : result.State is DiagnosticState.Indication ? 1
            : result.State is DiagnosticState.Attention ? 2 : result.State is DiagnosticState.Inconclusive ? 3 : result.State is DiagnosticState.Normal ? 4 : 5))
            Entry(result.RuleId, result.Component, result.Verdict, result.Evidence, result.AlertId);
        return text.ToString();

        string Evidence(DiagnosticEvidence evidence) => $"{DiagnosisText.Label(evidence, culture)} = {DiagnosisText.Value(evidence, culture)}";

        void Entry(string id, string? component, DiagnosticVerdict verdict, IReadOnlyList<DiagnosticEvidence> evidence, string? alert = null)
        {
            text.AppendLine().AppendLine($"{DiagnosisText.Name(verdict.State, culture)} · {DiagnosisText.Title(id, culture)}{(component is null ? "" : $" · {component}")}" +
                $"  ({id}/{verdict.Name}; {DiagnosisText.Name(verdict.Severity, culture)}/{DiagnosisText.Name(verdict.Confidence, culture)}{(alert is null ? "" : "; -> " + alert)})");
            text.AppendLine("  " + DiagnosisText.Finding(id, verdict, culture));
            if (evidence.Count > 0) text.AppendLine("  * " + string.Join("; ", evidence.Select(Evidence)));
            if (DiagnosisText.Advice(id, verdict, culture) is { } advice) text.AppendLine("  > " + advice);
            if (DiagnosisText.Limits(id, culture) is { } limits) text.AppendLine("  ! " + limits);
        }
    }

    private static string Catalog(CultureInfo culture)
    {
        var text = new StringBuilder();
        foreach (var rule in DiagnosticRules.All)
        {
            text.AppendLine($"## {rule.Id} · {DiagnosisText.Title(rule.Id, culture)}").AppendLine();
            foreach (var verdict in rule.Verdicts) Line(rule.Id, verdict);
            if (DiagnosisText.Limits(rule.Id, culture) is { } limits) text.AppendLine().AppendLine(limits);
            text.AppendLine();
        }
        foreach (var alert in DiagnosticRules.Correlations)
        {
            text.AppendLine($"## {alert.Id} · {DiagnosisText.Title(alert.Id, culture)}").AppendLine();
            Line(alert.Id, alert.Verdict);
            text.AppendLine();
        }
        return text.ToString();

        void Line(string id, DiagnosticVerdict verdict) => text.AppendLine($"- `{verdict.Name}` ({DiagnosisText.Name(verdict.State, culture)}; " +
            $"{DiagnosisText.Name(verdict.Severity, culture)}/{DiagnosisText.Name(verdict.Confidence, culture)}): {DiagnosisText.Finding(id, verdict, culture)}" +
            (DiagnosisText.Advice(id, verdict, culture) is { } advice ? $" → {advice}" : ""));
    }
}
