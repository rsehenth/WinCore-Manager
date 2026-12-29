using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.Tests;
using WinCoreManager.ViewModels;

namespace VisualHarness;

/// <summary>
/// Shows FixMyPC while it has no screen. The real modes only analyze: every way to run an action is closed first.
/// --fixmypc quick|complete|catalog|scenarios|simulate --out folder [--language pt-BR] [--detailed] [--online] [--cancel-after seconds] [--runs n]
/// </summary>
internal static class FixMyPcLab
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
    };

    internal static int RunOffline(string mode, string directory, string language)
    {
        Directory.CreateDirectory(directory);
        var culture = CultureInfo.GetCultureInfo(language);
        if (mode == "catalog") File.WriteAllText(Path.Combine(directory, $"catalogo-{culture.Name}.md"), Catalog(culture));
        else if (mode == "simulate") File.WriteAllText(Path.Combine(directory, $"execucao-simulada-{culture.Name}.txt"), SimulateAsync(culture).GetAwaiter().GetResult());
        else
            foreach (var (name, facts) in FixMyPcScenarios.All)
            {
                var read = facts();
                Save(directory, "simulado-" + name, culture, FixMyPcAnalyzer.Conclude(read, FixOutcome.Completed, read.At));
            }
        return 0;
    }

    /// <summary>The engine as the application builds it, with isolated settings and history.</summary>
    internal static async Task RunRealAsync(MainWindow window, IReadOnlyDictionary<string, string> args)
    {
        var directory = args["out"];
        var culture = CultureInfo.GetCultureInfo(args.GetValueOrDefault("language", "pt-BR"));
        var profile = Enum.Parse<FixProfile>(args["fixmypc"], ignoreCase: true);
        var online = args.ContainsKey("online");
        var request = new FixRequest(profile, args.ContainsKey("detailed"), online, online);
        double? cancelAfter = args.TryGetValue("cancel-after", out var after) ? double.Parse(after, CultureInfo.InvariantCulture) : null;
        window.WindowState = WindowState.Minimized;
        App.Services.GetRequiredService<MaintenanceService>().ExecutorOverride = (_, _, _) => throw new InvalidOperationException("The laboratory never runs a tool.");
        // The start of the app has its own work, which is not what is measured here.
        await Task.Delay(4000);
        var idle = await CpuPercentAsync(TimeSpan.FromSeconds(4));

        var unused = ((MainViewModel)window.DataContext).FixMyPc is null;
        var building = Stopwatch.StartNew();
        var engine = App.Services.GetRequiredService<FixMyPcEngine>();
        building.Stop();
        var runs = new List<object>();
        for (var run = 1; run <= int.Parse(args.GetValueOrDefault("runs", "1"), CultureInfo.InvariantCulture); run++)
        {
            var before = Measure();
            var allocated = GC.GetTotalAllocatedBytes();
            var peak = before.PrivateMiB;
            using var sampler = new Timer(_ => peak = Math.Max(peak, Measure().PrivateMiB), null, 250, 250);
            // How long the interface could not answer.
            var pulse = Stopwatch.StartNew();
            var stall = 0d;
            var last = 0d;
            var heart = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
            heart.Tick += (_, _) => { var now = pulse.Elapsed.TotalMilliseconds; stall = Math.Max(stall, now - last); last = now; };
            heart.Start();
            var clock = Stopwatch.StartNew();
            using var stop = new CancellationTokenSource();
            if (cancelAfter is { } seconds) stop.CancelAfter(TimeSpan.FromSeconds(seconds));
            var steps = new List<object>();
            var analysis = await engine.AnalyzeAsync(request, new Direct(value => { lock (steps) steps.Add(new { seconds = Math.Round(clock.Elapsed.TotalSeconds, 1), value.FinishedSources, value.TotalSources }); }), stop.Token);
            clock.Stop();
            heart.Stop();
            await sampler.DisposeAsync();
            var ended = Measure();
            var rules = Stopwatch.StartNew();
            for (var i = 0; i < 100; i++) FixMyPcRules.Evaluate(analysis.Facts);
            rules.Stop();
            await Task.Delay(1500);
            var idleAfter = await CpuPercentAsync(TimeSpan.FromSeconds(4));
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var settled = Measure();
            runs.Add(new
            {
                run, request, analysis.Outcome, wallSeconds = Math.Round(clock.Elapsed.TotalSeconds, 2), cpuSeconds = Math.Round((ended.Cpu - before.Cpu).TotalSeconds, 2),
                cpuPercentOfComputer = Math.Round(100 * (ended.Cpu - before.Cpu).TotalSeconds / clock.Elapsed.TotalSeconds / Environment.ProcessorCount, 2),
                allocatedMiB = Math.Round((GC.GetTotalAllocatedBytes() - allocated) / 1048576d, 1), longestInterfaceStallMs = Math.Round(stall),
                rulesMilliseconds = Math.Round(rules.Elapsed.TotalMilliseconds / 100, 3), idleCpuPercent = new { before = idle, after = idleAfter },
                privateMiB = new { before = before.PrivateMiB, peak, settled = settled.PrivateMiB }, handles = new { before = before.Handles, settled = settled.Handles },
                threads = new { before = before.Threads, settled = settled.Threads },
                sources = analysis.Sources.Select(source => new { source.Kind, source.State, source.Cancelled, ms = Math.Round(source.Took.TotalMilliseconds) }), progress = steps,
            });
            if (run == 1) Save(directory, "real-" + Name(), culture, analysis);
        }
        File.WriteAllText(Path.Combine(directory, $"medicao-{Name()}.json"), JsonSerializer.Serialize(new { notBuiltBeforeUse = unused, buildMs = Math.Round(building.Elapsed.TotalMilliseconds, 1), runs }, Json));

        string Name() => profile.ToString().ToLowerInvariant() + (request.DetailedHardware ? "-detalhada" : "") + (online ? "-online" : "") + (cancelAfter is null ? "" : "-cancelada");
    }

    /// <summary>--fixmypc open: the page of the application over this computer. It only analyzes.</summary>
    internal static async Task MeasurePageAsync(MainWindow window, string directory, Action<string> shot)
    {
        App.Services.GetRequiredService<MaintenanceService>().ExecutorOverride = (_, _, _) => throw new InvalidOperationException("The laboratory never runs a tool.");
        var main = (MainViewModel)window.DataContext;
        var page = main.FixMyPcPage!;
        var item = main.NavItems.Single(entry => ReferenceEquals(entry.ViewModel, page));
        var home = main.NavItems[0];
        await Task.Delay(4000);
        async Task<double> OpenAsync(WinCoreManager.ViewModels.NavItem target)
        {
            var clock = Stopwatch.StartNew();
            target.IsSelected = true;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            return Math.Round(clock.Elapsed.TotalMilliseconds, 1);
        }
        async Task<object> StateAsync(int seconds = 4)
        {
            var cpu = await CpuPercentAsync(TimeSpan.FromSeconds(seconds));
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var now = Measure();
            return new { idleCpuPercentOfComputer = cpu, now.PrivateMiB, managedMiB = Math.Round(GC.GetTotalMemory(true) / 1048576d, 1), now.Handles, now.Threads };
        }
        async Task<object> AnalyzeAsync(int? cancelAfter)
        {
            var (stall, last, pulse) = (0d, 0d, Stopwatch.StartNew());
            var heart = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
            heart.Tick += (_, _) => { var now = pulse.Elapsed.TotalMilliseconds; stall = Math.Max(stall, now - last); last = now; };
            heart.Start();
            var before = Measure().Cpu;
            var running = page.AnalyzeCommand.ExecuteAsync(null);
            if (cancelAfter is { } wait) { await Task.Delay(wait); page.CancelAnalysisCommand.Execute(null); }
            else { await Task.Delay(600); shot(Path.Combine(directory, "real-1-analisando.png")); }
            await running;
            pulse.Stop();
            heart.Stop();
            return new { seconds = Math.Round(pulse.Elapsed.TotalSeconds, 2), cpuSeconds = Math.Round((Measure().Cpu - before).TotalSeconds, 2), longestInterfaceStallMs = Math.Round(stall), page.OverallText, page.AnalysisInfo };
        }

        // Second by second, so the work of the first opening is not taken for idle work. Maintenance is the comparison.
        async Task<double[]> SecondsAsync()
        {
            var seconds = new double[8];
            for (var i = 0; i < seconds.Length; i++) seconds[i] = await CpuPercentAsync(TimeSpan.FromSeconds(1));
            return seconds;
        }

        var start = await StateAsync();
        await OpenAsync(main.NavItems.Single(entry => ReferenceEquals(entry.ViewModel, main.Maintenance)));
        var maintenanceSeconds = await SecondsAsync();
        await OpenAsync(home);
        await Task.Delay(1000);
        var first = await OpenAsync(item);
        var openSeconds = await SecondsAsync();
        var opened = await StateAsync();
        var engineBeforeAnalysis = main.FixMyPc is not null;
        await OpenAsync(home);
        var again = new List<double>();
        for (var i = 0; i < 5; i++) { again.Add(await OpenAsync(item)); await OpenAsync(home); }
        await OpenAsync(item);
        var complete = await AnalyzeAsync(null);
        await Task.Delay(1500);
        var after = await StateAsync();
        shot(Path.Combine(directory, "real-2-visao-geral.png"));
        page.SelectedTab = (int)FixTab.Hardware;
        await Task.Delay(500);
        shot(Path.Combine(directory, "real-3-hardware.png"));
        page.PickReportFile = _ => Path.Combine(directory, "real-relatorio.html");
        await page.ExportCommand.ExecuteAsync(null);
        page.PickReportFile = _ => Path.Combine(directory, "real-relatorio.txt");
        await page.ExportCommand.ExecuteAsync(null);
        page.SelectedTab = (int)FixTab.Overview;
        var cancelled = await AnalyzeAsync(700);
        await Task.Delay(1500);
        var afterCancel = await StateAsync();
        page.IsComplete = true;
        var whole = await AnalyzeAsync(null);
        page.SelectedTab = (int)FixTab.Hardware;
        var alone = Stopwatch.StartNew();
        await page.AnalyzeHardwareCommand.ExecuteAsync(null);
        alone.Stop();
        var systemKept = page.Areas.Any(area => area.HasCards);
        window.WindowState = WindowState.Minimized;
        await Task.Delay(1500);
        var minimized = await StateAsync(6);
        File.WriteAllText(Path.Combine(directory, "medicao-pagina.json"), JsonSerializer.Serialize(new
        {
            start, maintenanceSeconds, firstOpenMs = first, openSeconds, opened, engineBeforeAnalysis, reopenMs = again, quick = complete, after, cancelled, afterCancel, complete = whole, hardwareOnlySeconds = Math.Round(alone.Elapsed.TotalSeconds, 2), systemKept, minimized,
            history = page.HistoryRows.Select(row => row.Summary),
        }, Json));
    }

    private static async Task<double> CpuPercentAsync(TimeSpan window)
    {
        var before = Measure().Cpu;
        await Task.Delay(window);
        return Math.Round(100 * (Measure().Cpu - before) / window / Environment.ProcessorCount, 2);
    }

    private static (TimeSpan Cpu, double PrivateMiB, int Handles, int Threads) Measure()
    {
        using var process = Process.GetCurrentProcess();
        return (process.TotalProcessorTime, Math.Round(process.PrivateMemorySize64 / 1048576d, 1), process.HandleCount, process.Threads.Count);
    }

    private static void Save(string directory, string name, CultureInfo culture, FixAnalysis analysis)
    {
        File.WriteAllText(Path.Combine(directory, $"{name}-{culture.Name}.txt"), Render(analysis, culture));
        File.WriteAllText(Path.Combine(directory, name + ".json"), FixReport.From(analysis).ToJson());
    }

    private static string Render(FixAnalysis analysis, CultureInfo culture)
    {
        var text = new StringBuilder();
        text.AppendLine($"{FixMyPcText.Name(analysis.Request.Profile, culture)} · {FixMyPcText.Name(analysis.Outcome, culture)} · {analysis.StartedAt.ToString("g", culture)}");
        text.AppendLine(string.Join("; ", analysis.Sources.Select(source => $"{FixMyPcText.Name(source.Kind, culture)}: {source.State}")));
        foreach (var level in analysis.Recommendations.GroupBy(item => item.Answer.Level))
        {
            text.AppendLine().AppendLine("== " + FixMyPcText.Name(level.Key, culture));
            foreach (var item in level)
            {
                text.AppendLine($"{FixMyPcText.Title(item, culture)}{(item.Name is null ? "" : " · " + item.Name)}  ({item.RuleId}/{item.Answer.Name}; {FixMyPcText.Name(item.Area, culture)})");
                text.AppendLine("  " + FixMyPcText.Finding(item, culture));
                if (item.Evidence.Count > 0) text.AppendLine("  * " + Evidence(item.Evidence, culture));
                if (FixMyPcText.Advice(item, culture) is { } advice) text.AppendLine("  > " + advice);
                if (FixMyPcText.Limits(item, culture) is { } limits) text.AppendLine("  ! " + limits);
                foreach (var offer in item.Offers) text.AppendLine($"  [ ] {FixMyPcText.Name(FixActions.Find(offer.ActionId)!, culture)}{(offer.Name is null ? "" : " · " + offer.Name)}");
                if (item.Answer.Page is { } page) text.AppendLine("  -> " + FixMyPcText.Name(page, culture));
            }
        }
        text.AppendLine().AppendLine("== [ ] " + string.Join("; ", analysis.Checks.Select(offer => FixMyPcText.Name(FixActions.Find(offer.ActionId)!, culture) + (offer.Name is null ? "" : " · " + offer.Name))));
        return text.ToString();
    }

    private static string Evidence(IReadOnlyList<WinCoreManager.Services.HardwareDiagnosis.DiagnosticEvidence> evidence, CultureInfo culture) =>
        string.Join("; ", evidence.Select(value => $"{FixMyPcText.Label(value, culture)} = {FixMyPcText.Value(value, culture)}"));

    private static string Catalog(CultureInfo culture)
    {
        var text = new StringBuilder();
        foreach (var rule in FixMyPcRules.All)
        {
            text.AppendLine($"## {rule.Id} · {FixMyPcText.Title(Item(rule, rule.Answers[0]), culture)}").AppendLine();
            foreach (var answer in rule.Answers)
                text.AppendLine($"- `{answer.Name}` ({FixMyPcText.Name(answer.Level, culture)}{(answer.Page is { } page ? "; " + FixMyPcText.Name(page, culture) : "")}): {FixMyPcText.Finding(Item(rule, answer), culture)}" +
                    (FixMyPcText.Advice(Item(rule, answer), culture) is { } advice ? " → " + advice : "") + (answer.Actions.Length > 0 ? $" [{string.Join(", ", answer.Actions)}]" : ""));
            if (FixMyPcText.Limits(Item(rule, rule.Answers[0]), culture) is { } limits) text.AppendLine().AppendLine(limits);
            text.AppendLine();
        }
        foreach (var action in FixActions.All)
        {
            text.AppendLine($"## {action.Id} · {FixMyPcText.Name(action, culture)}").AppendLine();
            foreach (var line in new[] { FixMyPcText.Changes(action, culture), FixMyPcText.Benefit(action, culture), FixMyPcText.Risk(action, culture) }) text.AppendLine("- " + line);
            text.AppendLine($"- {FixMyPcText.Name(action.Risk, culture)}; {FixMyPcText.Name(action.Undo, culture)}; {FixMyPcText.Name(action.Cancel, culture)}; {FixMyPcText.Name(action.Verification, culture)}")
                .AppendLine($"- {action.Service}{(action.Definition is { } tool ? $": {Path.GetFileName(tool.SystemExecutable)} {tool.Arguments}; UAC: {tool.RequiresElevation}" : "")}").AppendLine();
        }
        return text.ToString();

        static FixRecommendation Item(FixRule rule, FixAnswer answer) => new(rule.Id, rule.Area, answer, "", null, false, [], [], default);
    }

    /// <summary>Whole conversations with the engine over invented tools and a disposable folder.</summary>
    private static async Task<string> SimulateAsync(CultureInfo culture)
    {
        var text = new StringBuilder();
        using (var bench = new FixMyPcBench(repairs: true))
        {
            await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
            bench.Answer = (command, _) => Task.FromResult(command.StartsWith("sfc", StringComparison.Ordinal)
                ? FixMyPcBench.Says("Windows Resource Protection found integrity violations.", 1) : FixMyPcBench.Says("The component store is repairable."));
            await Step(bench, "Verificar", (FixActions.ScanImage, "computer"), (FixActions.VerifyFiles, "computer"));
            bench.Answer = (_, _) => Task.FromResult(FixMyPcBench.Refused);
            await Step(bench, "Reparar, com a permissão recusada", (FixActions.RepairImage, "computer"), (FixActions.RepairFiles, "computer"));
            bench.Answer = (command, _) => Task.FromResult(command.StartsWith("sfc", StringComparison.Ordinal)
                ? FixMyPcBench.Says("Windows Resource Protection found corrupt files and successfully repaired them.")
                : command.StartsWith("dism", StringComparison.Ordinal) ? FixMyPcBench.Says("The restore operation completed successfully.") : FixMyPcBench.Healthy(command));
            await Step(bench, "Reparar", (FixActions.ScanVolume, "volume/C:"), (FixActions.RepairImage, "computer"), (FixActions.RepairFiles, "computer"));
            bench.Answer = (command, _) => Task.FromResult(FixMyPcBench.Healthy(command));
            await Step(bench, "Verificar de novo", (FixActions.VerifyFiles, "computer"));
        }
        using (var bench = new FixMyPcBench())
        {
            await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
            File.AppendAllText(Path.Combine(bench.Files, "2.dmp"), "changed");
            var heavy = bench.Engine.Current!.Offers.First(offer => offer.ActionId == FixActions.DisableStartup).Target;
            var run = await Step(bench, "Limpar, desativar e mostrar extensões (um arquivo mudou depois da análise)", (FixActions.CleanFiles, "cleanup/" + CleanupFiles.UserDumps), (FixActions.DisableStartup, heavy), (FixActions.ShowExtensions, "settings/extensions"));
            text.AppendLine("## Desfazer");
            foreach (var step in run.Results) Line(step.CanUndo ? await bench.Engine.UndoAsync(step) : step, step.CanUndo ? "desfeita" : "sem reversão");
            text.AppendLine().AppendLine("Arquivos que ficaram na pasta simulada: " + string.Join(", ", Directory.GetFiles(bench.Files).Select(Path.GetFileName)));
        }
        return text.ToString();

        async Task<FixRun> Step(FixMyPcBench bench, string title, params (string Action, string Target)[] choices)
        {
            var plan = bench.Engine.CreatePlan(choices.Select(choice => new FixSelection(choice.Action, choice.Target)));
            text.AppendLine($"## {title}").AppendLine($"Plano: {plan.Steps.Count} etapas; administrador: {plan.NeedsElevation}; pode reiniciar: {plan.MayRestart}; irreversível: {plan.HasIrreversible}; espaço: {plan.Reclaimable >> 20} MiB");
            var commands = bench.Commands.Count;
            var run = await bench.Engine.RunAsync(plan, plan.Confirm());
            foreach (var step in run.Results) Line(step, "");
            text.AppendLine("Comandos simulados: " + string.Join(" | ", bench.Commands.Skip(commands)));
            text.AppendLine("Depois: " + string.Join("; ", run.After.Recommendations.Where(item => item.RuleId.StartsWith("windows.", StringComparison.Ordinal)).Select(item => FixMyPcText.Finding(item, culture)))).AppendLine();
            return run;
        }

        void Line(FixStepResult step, string note) => text.AppendLine($"- {FixMyPcText.Name(step.Step.Action, culture)}: {FixMyPcText.Name(step.State, culture)}" +
            (step.Reason == FixReason.None ? "" : $" ({FixMyPcText.Name(step.Reason, culture)})") + $" | {Evidence(step.Before, culture)} => {Evidence(step.After, culture)} {note}");
    }

    private sealed class Direct(Action<FixProgress> report) : IProgress<FixProgress> { public void Report(FixProgress value) => report(value); }
}
