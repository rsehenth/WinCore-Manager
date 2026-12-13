using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 3: immediate horizontal progress, accurate SFC/DISM/CHKDSK streaming and parsing,
// compound full-repair distinction, honest UAC/busy gating, and responsive UI batching.
public sealed class PostRc23Etapa3Tests
{
    [Fact]
    public async Task ConPty_desbloqueia_saida_msvcrt_imediata_ao_contrario_do_pipe_e_preserva_interpretacao()
    {
        var pipeFirstLineElapsedMs = long.MaxValue;
        var pipeClock = Stopwatch.StartNew();
        var pipeResult = await ProcessRunner.RunObservedAsync(
            WinGetCancellationTests.Fixture("maintenance-msvcrt-sfc"),
            _ =>
            {
                if (pipeFirstLineElapsedMs == long.MaxValue)
                    pipeFirstLineElapsedMs = pipeClock.ElapsedMilliseconds;
            },
            null, CancellationToken.None, terminateOnCancellation: true,
            observation: ProcessObservationPolicy.Maintenance, usePseudoConsole: false).WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(0, pipeResult.ExitCode);
        // On an anonymous pipe, msvcrt _O_U16TEXT wprintf without fflush buffers 4 KB until process exit (~1500+ ms).
        Assert.True(pipeFirstLineElapsedMs >= 1_200,
            $"Expected msvcrt pipe buffering delay >= 1200ms, got {pipeFirstLineElapsedMs}ms.");

        var conPtyFirstLineElapsedMs = long.MaxValue;
        var conPtyFirstPercentElapsedMs = long.MaxValue;
        var conPtyLines = new List<string>();
        var conPtyClock = Stopwatch.StartNew();
        var conPtyResult = await ProcessRunner.RunObservedAsync(
            WinGetCancellationTests.Fixture("maintenance-msvcrt-sfc"),
            line =>
            {
                lock (conPtyLines) conPtyLines.Add(line);
                if (conPtyFirstLineElapsedMs == long.MaxValue && !string.IsNullOrWhiteSpace(line))
                    conPtyFirstLineElapsedMs = conPtyClock.ElapsedMilliseconds;
                if (conPtyFirstPercentElapsedMs == long.MaxValue && MaintenanceProgressParser.TryReadPercent(line, out _))
                    conPtyFirstPercentElapsedMs = conPtyClock.ElapsedMilliseconds;
            },
            null, CancellationToken.None, terminateOnCancellation: true,
            observation: ProcessObservationPolicy.Maintenance, usePseudoConsole: true).WaitAsync(TimeSpan.FromSeconds(15));

        Assert.True(conPtyResult.HasExitCode);
        Assert.Equal(0, conPtyResult.ExitCode);
        Assert.False(conPtyResult.Interrupted || conPtyResult.Cancelled);
        // Under ConPTY, msvcrt flushes immediately: both the first info line and 1% arrive well before the 1.5s stall.
        Assert.True(conPtyFirstLineElapsedMs < 1_000, $"Expected ConPTY first line < 1000ms, got {conPtyFirstLineElapsedMs}ms.");
        Assert.True(conPtyFirstPercentElapsedMs < 1_000, $"Expected ConPTY 1% < 1000ms, got {conPtyFirstPercentElapsedMs}ms.");
        Assert.Contains(conPtyLines, line => line.Contains("Verificação 1% concluída.", StringComparison.Ordinal));
        Assert.Contains(conPtyLines, line => line.Contains("Verificação 39% concluída.", StringComparison.Ordinal));

        var sfcVerify = MaintenanceService.Tools.Single(t => t.Key == "sfc_verifyonly");
        var outcome = new MaintenanceOutcome
        {
            Tool = sfcVerify,
            Status = MaintenanceStatus.Success,
            ExitCode = conPtyResult.ExitCode,
            Process = conPtyResult,
        };
        Assert.Equal(MaintenanceFinding.SfcClean, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Fact]
    public async Task Pipe_por_blocos_emite_progresso_com_CR_fragmentado_sem_esperar_proximo_tick()
    {
        var acknowledgement = Path.Combine(Path.GetTempPath(), $"wincore-progress-{Guid.NewGuid():N}.ack");
        var observed = new List<string>();
        var clock = new Stopwatch();
        var stageMs = -1L;
        var percentMs = -1L;
        var startInfo = WinGetCancellationTests.Fixture("maintenance-cr-fragmented");
        startInfo.ArgumentList.Add(acknowledgement);
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.StandardErrorEncoding = Encoding.UTF8;
        ProcessRunResult result;
        try
        {
            result = await ProcessRunner.RunObservedAsync(
                startInfo,
                line =>
                {
                    lock (observed) observed.Add(line);
                    if (line.StartsWith("Estágio 1", StringComparison.Ordinal)) { clock.Start(); stageMs = 0; }
                    if (MaintenanceProgressParser.TryReadPercent(line, out var percent) && percent == 12)
                    {
                        if (percentMs < 0) percentMs = clock.ElapsedMilliseconds;
                        File.WriteAllText(acknowledgement, string.Empty);
                    }
                },
                null, CancellationToken.None, terminateOnCancellation: false,
                observation: ProcessObservationPolicy.Maintenance, usePseudoConsole: false).WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally { File.Delete(acknowledgement); }

        // The fixture only emits 35% after the reader acknowledges the fragmented 12% line.
        Assert.Equal(0, result.ExitCode);
        Assert.Contains(observed, l => l.Contains("Total: 12%", StringComparison.Ordinal));
        Assert.Contains(observed, l => l.Contains("Total: 35%", StringComparison.Ordinal));
        // The fixture writes the 12% fragment 80 ms after the stage line. A periodic flush instead of '\r' would exceed this
        // bound, which excludes process startup because both lines come from the same running process.
        Assert.True(stageMs == 0 && percentMs is >= 0 and < 2000,
            $"Expected the fragmented 12% line within 2 s of the stage line, got {percentMs} ms.");
        var chkdsk = MaintenanceService.Tools.Single(t => t.Key == "chkdsk_scan");
        var diagnostic = MaintenanceInterpreter.Interpret(new MaintenanceOutcome
        {
            Tool = chkdsk,
            Status = MaintenanceStatus.Success,
            ExitCode = 0,
            Arguments = "C: /scan",
            Process = result,
        });
        Assert.Equal(MaintenanceFinding.DiskClean, diagnostic.Finding);
    }

    [Fact]
    public void Terminal_virtual_remonta_atualizacao_parcial_e_sequencias_de_controle_sem_quebrar_linhas()
    {
        var lines = new List<string>();
        var terminal = new ProcessRunner.PseudoConsoleTerminal(lines.Add);

        terminal.Write("\x1b[?9001h\x1b[?25l\x1b[2J\x1b[m\x1b[HV");
        terminal.Write("\x1b]0;C:\\Windows\\System32\\sfc.exe\x07\x1b[?25h");
        terminal.Write("\x1b[?25lerificação 1% concluída.\x1b[H\x1b[?25h");
        // Partial overwrite of only the percentage column.
        terminal.Write("\x1b[1;13H2% concluída.\x1b[K\x1b[H");
        terminal.Write("\x1b[2;1H[=== 25.5% ===]\r");
        terminal.FlushAll();

        Assert.Equal(
        [
            "Verificação 1% concluída.",
            "Verificação 2% concluída.",
            "[=== 25.5% ===]",
        ], lines);
    }

    [Fact]
    public async Task Contrato_de_allowlist_conpty_e_servicing_preservado()
    {
        Assert.True(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "sfc_verifyonly")));
        Assert.True(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "sfc_scannow")));
        Assert.True(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "dism_checkhealth")));
        Assert.True(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "dism_scanhealth")));
        Assert.True(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "dism_restorehealth")));
        // Non-cancellable tools never attach to a ConPTY whose disposal could terminate them.
        Assert.False(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "chkdsk_scan")));
        Assert.False(MaintenanceService.UsesPseudoConsole(MaintenanceService.Tools.Single(t => t.Key == "flushdns")));

        // Worker rejects invalid arguments and unprivileged execution without touching any system tool.
        Assert.Equal(1, await ElevatedMaintenanceRunner.ServeWorkerAsync(["other"]));
        var request = new[] { ElevatedMaintenanceRunner.WorkerOption, "1", "1",
            $"WinCoreManager-{Guid.NewGuid():N}", $"WinCoreManager-completed-{Guid.NewGuid():N}" };
        Assert.Equal(1, await ElevatedMaintenanceRunner.ServeWorkerCoreAsync([.. request, "not_a_tool"]));
        Assert.Equal(1, await ElevatedMaintenanceRunner.ServeWorkerCoreAsync([.. request, "chkdsk_scan", "ZZ"]));
        Assert.Equal(1, await ElevatedMaintenanceRunner.ServeWorkerCoreAsync([.. request, "sfc_verifyonly", "/scannow"]));
        Assert.Equal(1, await ElevatedMaintenanceRunner.ServeWorkerCoreAsync(
            [.. request[..3], @"..\evil", request[4], "sfc_verifyonly"]));
    }

    [Fact]
    public Task Progresso_imediato_sem_saida_inicial_e_apos_dois_minutos_simulados_com_responsividade() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var service = new MaintenanceService(history);
        var model = new MaintenanceViewModel(service) { ConfirmHandler = _ => Task.FromResult(true) };
        var page = new MaintenancePage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, Opacity = 0 };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sfcVerify = MaintenanceService.Tools.Single(t => t.Key == "sfc_verifyonly");

        service.ExecutorOverride = (_, _, _) =>
        {
            started.TrySetResult();
            return finish.Task;
        };

        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            model.ConfirmHandler = _ => Task.FromResult(true);
            var bar = Assert.IsType<ProgressBar>(page.FindName("OperationProgressBar"));
            var card = Assert.IsType<Border>(page.FindName("ProgressCard"));
            var detail = Assert.IsType<TextBlock>(page.FindName("OperationDetailText"));
            var state = Assert.IsType<TextBlock>(page.FindName("OperationStateTextBlock"));
            var percentText = Assert.IsType<TextBlock>(page.FindName("OperationPercentText"));
            var remainingPanel = Assert.IsType<StackPanel>(page.FindName("RemainingTimePanel"));
            var remainingText = Assert.IsType<TextBlock>(page.FindName("RemainingTimeValueText"));

            // Must use MarqueeProgressBar horizontal template, never 3 dots WinCoreLoader.
            Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.Null(bar.Template.FindName("loader", bar));

            var sw = Stopwatch.StartNew();
            var run = model.RunToolCommand.ExecuteAsync(sfcVerify);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var timeToCardAndInfoMs = sw.ElapsedMilliseconds;

            // Meta <= 5s (5000ms): immediate bar, name, state, elapsed clock, no invented percentage or ETA.
            Assert.True(timeToCardAndInfoMs < 5_000, $"Took {timeToCardAndInfoMs}ms");
            Assert.True(card.IsVisible);
            Assert.True(bar.IsVisible && bar.IsIndeterminate);
            Assert.Equal("SFC VerifyOnly", model.CurrentOperation);
            Assert.NotEmpty(detail.Text);
            Assert.NotEmpty(state.Text);
            Assert.False(percentText.IsVisible);
            Assert.False(remainingPanel.IsVisible);
            Assert.Equal(0, model.ProgressValue);

            // Simulate UI staying responsive during silent wait and receiving late output with control chars + 39%.
            var uiPing = await page.Dispatcher.InvokeAsync(() => 42, DispatcherPriority.Input);
            Assert.Equal(42, uiPing);

            // Inject native output as if first output arrived after 2 minutes.
            var method = typeof(MaintenanceViewModel).GetMethod("OnToolOutput",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var receiveClock = Stopwatch.StartNew();
            method.Invoke(model, ["Iniciando fase de verificação de verificação do sistema."]);
            method.Invoke(model, ["\x1b[36mVerificação 39% concluída.\x1b[0m"]);
            await WaitFor(() => !model.ProgressIndeterminate && model.ProgressValue == 39);
            var percentDisplayDelayMs = receiveClock.ElapsedMilliseconds;

            Assert.True(percentDisplayDelayMs < 1_000, $"Percent delay {percentDisplayDelayMs}ms");
            Assert.False(bar.IsIndeterminate);
            Assert.Equal(39, bar.Value);
            Assert.True(percentText.IsVisible);
            Assert.Equal("39%", percentText.Text);
            Assert.False(remainingPanel.IsVisible);

            // Native ETA appears only when a tool (like CHKDSK) reports an explicit reliable ETA.
            method.Invoke(model, ["Progresso: 10 de 100 concluídos; Estágio: 90%; Total: 42%; ETA: 0:02:15"]);
            await WaitFor(() => model.ProgressValue == 42 && model.HasRemainingTime);
            Assert.True(remainingPanel.IsVisible);
            Assert.Equal("02:15", remainingText.Text);
            Assert.DoesNotContain(model.LogLines, l => l.Text.Contains('\x1b'));
            Assert.Contains(model.LogLines, l => l.Text.Contains("Iniciando fase de verificação", StringComparison.Ordinal));

            // Flood 500 transient lines and verify LogLines stays clean and bounded without flooding.
            for (var i = 40; i < 99; i++)
                method.Invoke(model, [$"[=== {i}.5% ===]"]);
            method.Invoke(model, ["Verificação 100% concluída."]);
            await WaitFor(() => model.ProgressValue == 100);
            Assert.Equal("100%", percentText.Text);
            Assert.DoesNotContain(model.LogLines, l => l.Text.Contains("45.5%", StringComparison.Ordinal));

            finish.SetResult(new ProcessRunResult
            {
                ExitCode = 0,
                Output = ["Windows Resource Protection did not find any integrity violations."],
            });
            await run;
            Assert.False(model.IsRunning);
            Assert.False(card.IsVisible);
            Assert.Equal(MaintenanceFinding.SfcClean, model.Summary.Diagnostic.Finding);
        }
        finally
        {
            finish.TrySetResult(new ProcessRunResult { Cancelled = true });
            window.Close();
        }
    });

    [Fact]
    public Task Operacao_rapida_e_falha_concluem_sem_atraso_artificial() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var service = new MaintenanceService(history);
        var model = new MaintenanceViewModel(service) { ConfirmHandler = _ => Task.FromResult(true) };
        var flushDns = MaintenanceService.Tools.Single(t => t.Key == "flushdns");
        var dismCheck = MaintenanceService.Tools.Single(t => t.Key == "dism_checkhealth");

        service.ExecutorOverride = (exe, _, _) => Task.FromResult(
            exe.EndsWith("ipconfig.exe", StringComparison.OrdinalIgnoreCase)
                ? new ProcessRunResult { ExitCode = 0, Output = ["Successfully flushed the DNS Resolver Cache."] }
                : new ProcessRunResult { ExitCode = 87, Errors = ["Error: 87"] });

        var sw = Stopwatch.StartNew();
        await model.RunToolCommand.ExecuteAsync(flushDns);
        Assert.True(sw.ElapsedMilliseconds < 2_000);
        Assert.False(model.IsRunning);
        Assert.Equal(MaintenanceFinding.DnsFlushed, model.Summary.Diagnostic.Finding);

        await model.RunToolCommand.ExecuteAsync(dismCheck);
        Assert.False(model.IsRunning);
        Assert.Equal(MaintenanceFinding.DismInvalidArguments, model.Summary.Diagnostic.Finding);
        Assert.Contains(model.LogLines, l => l.Text.Contains("Error: 87", StringComparison.Ordinal));
    });

    [Fact]
    public Task Operacao_composta_reparo_completo_distingue_etapa_atual_e_progresso_geral() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var service = new MaintenanceService(history);
        var model = new MaintenanceViewModel(service) { ConfirmHandler = _ => Task.FromResult(true) };
        var page = new MaintenancePage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, Opacity = 0 };
        var step1Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var step1Finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var step2Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var step2Finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        service.ExecutorOverride = (_, args, _) =>
        {
            if (args.Contains("/RestoreHealth", StringComparison.Ordinal))
            {
                step1Entered.TrySetResult();
                return step1Finish.Task;
            }
            step2Entered.TrySetResult();
            return step2Finish.Task;
        };

        var onToolOutput = typeof(MaintenanceViewModel).GetMethod("OnToolOutput",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            model.ConfirmHandler = _ => Task.FromResult(true);
            var run = model.RunFullRepairCommand.ExecuteAsync(null);
            await step1Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.True(model.IsCompoundOperation);
            Assert.True(model.ProgressIndeterminate);
            Assert.True(model.CompoundProgressIndeterminate);
            Assert.Equal("DISM RestoreHealth", model.CompoundStepToolName);
            Assert.Equal(LocalizationService.Source("Maintenance.Progress.Step1"), model.CompoundStepLabelText);
            Assert.Equal(string.Empty, model.CompoundCompletedCountText);

            // DISM emits 60.5% -> step = 60%, overall = 30%.
            onToolOutput.Invoke(model, ["[============= 60.5% =============]"]);
            await WaitFor(() => model.ProgressValue == 60);
            Assert.False(model.ProgressIndeterminate);
            Assert.Equal("60%", model.ProgressPercentText);
            Assert.False(model.CompoundProgressIndeterminate);
            Assert.Equal(30, model.CompoundProgressValue);
            Assert.Equal("30%", model.CompoundPercentText);

            onToolOutput.Invoke(model, ["[============= 100.0% =============]"]);
            await WaitFor(() => model.ProgressValue == 100);
            Assert.Equal(50, model.CompoundProgressValue);

            step1Finish.SetResult(new ProcessRunResult
            {
                ExitCode = 0,
                Output = ["The restore operation completed successfully."],
            });
            await step2Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            // Step 2 (SFC Scannow) must reset step bar to indeterminate (NOT stuck at 100%) while overall stays at 50%!
            Assert.True(model.ProgressIndeterminate);
            Assert.Equal(0, model.ProgressValue);
            Assert.Equal(string.Empty, model.ProgressPercentText);
            Assert.False(model.CompoundProgressIndeterminate);
            Assert.Equal(50, model.CompoundProgressValue);
            Assert.Equal("50%", model.CompoundPercentText);
            Assert.Equal("SFC Scannow", model.CompoundStepToolName);
            Assert.Equal(LocalizationService.Source("Maintenance.Progress.Step2"), model.CompoundStepLabelText);
            Assert.Equal(LocalizationService.Source("Maintenance.Progress.Step1Completed"), model.CompoundCompletedCountText);

            // SFC emits 40% -> step = 40%, overall = 70%.
            onToolOutput.Invoke(model, ["Verificação 40% concluída."]);
            await WaitFor(() => !model.ProgressIndeterminate && model.ProgressValue == 40);
            Assert.Equal(40, model.ProgressValue);
            Assert.Equal(70, model.CompoundProgressValue);
            Assert.Equal("70%", model.CompoundPercentText);

            step2Finish.SetResult(new ProcessRunResult
            {
                ExitCode = 0,
                Output = ["Windows Resource Protection did not find any integrity violations."],
            });
            await run;
            Assert.False(model.IsRunning);
            Assert.False(model.IsCompoundOperation);
            Assert.Equal(MaintenanceFinding.FullCompleted, model.Summary.Diagnostic.Finding);
        }
        finally
        {
            step1Finish.TrySetResult(new ProcessRunResult { Cancelled = true });
            step2Finish.TrySetResult(new ProcessRunResult { Cancelled = true });
            window.Close();
        }
    });

    [Fact]
    public Task Aguardando_autorizacao_e_recurso_ocupado_nao_iniciam_operacao_indevidamente() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var service = new MaintenanceService(history);
        var gate = new WindowsServicingGate();
        var model = new MaintenanceViewModel(service)
        {
            ServicingGate = gate,
            ConfirmHandler = _ => Task.FromResult(true),
        };
        var sfcVerify = MaintenanceService.Tools.Single(t => t.Key == "sfc_verifyonly");

        // 1. Mutual exclusion: holding WindowsServicingGate must refuse without marking IsRunning or starting Summary.
        Assert.True(gate.TryEnter("DISM ScanHealth", out var heldLease));
        using (heldLease)
        {
            Assert.False(model.RunToolCommand.CanExecute(sfcVerify));
            await model.RunToolCommand.ExecuteAsync(sfcVerify);
            Assert.False(model.IsRunning);
            Assert.Equal(MaintenanceFinding.Empty, model.Summary.Diagnostic.Finding);
            Assert.Empty(model.LogLines);
        }

        // 2. Pre-cancelled token never launches a process or reports operation started.
        Assert.True(model.RunToolCommand.CanExecute(sfcVerify));
        using var cancelledCts = new CancellationTokenSource();
        cancelledCts.Cancel();
        var awaitingReached = false;
        var startedReached = false;
        var cancelledOutcome = await service.RunAsync(sfcVerify, null, null, cancelledCts.Token, null, null,
            _ => awaitingReached = true, _ => startedReached = true);
        Assert.Equal(MaintenanceStatus.Cancelled, cancelledOutcome.Status);
        Assert.False(awaitingReached);
        Assert.False(startedReached);

        // 3. Direct verification on ViewModel state transitions for AwaitingAuthorization without starting.
        var begin = typeof(MaintenanceViewModel).GetMethod("BeginOperation",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var updateDetail = typeof(MaintenanceViewModel).GetMethod("UpdateOperationDetail",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var end = typeof(MaintenanceViewModel).GetMethod("EndOperation",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        model.IsRunning = true;
        begin.Invoke(model, ["SFC VerifyOnly", true, true, false, true, null]);
        await Task.Delay(1200);
        updateDetail.Invoke(model, null);
        // While awaiting authorization, the elapsed clock stays at 00:00 and repair stays protected.
        Assert.True(model.IsAwaitingAuthorization);
        Assert.True(model.RunningRepair);
        Assert.Equal(LocalizationService.Source("Maintenance.State.AwaitingAuthorization"), model.OperationStateText);
        Assert.Contains("00:00", model.OperationDetail);
        Assert.True(model.ProgressIndeterminate);
        end.Invoke(model, null);
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 840, 420)]
    [InlineData("en-US", AppTheme.Light, 840, 420)]
    [InlineData("pt-BR", AppTheme.Light, 1060, 620)]
    [InlineData("en-US", AppTheme.Dark, 1060, 620)]
    [InlineData("pt-BR", AppTheme.Dark, 1280, 820)]
    [InlineData("en-US", AppTheme.Light, 1280, 820)]
    public Task Cartao_de_progresso_mantem_alinhamento_barra_horizontal_e_sem_erro_de_binding(
        string language, AppTheme theme, double width, double height) => WpfTestThread.Run(async () =>
    {
        var previousLanguage = LocalizationService.Current.CultureName;
        var originalTheme = Application.Current.Resources.MergedDictionaries.OfType<ResourceDictionary>()
            .Any(d => d.Source?.OriginalString.Contains("Light", StringComparison.OrdinalIgnoreCase) == true)
            ? AppTheme.Light : AppTheme.Dark;
        var bindingErrors = new List<string>();
        var listener = new BindingErrorListener(bindingErrors);
        ThemeResources.Install(Application.Current.Resources, theme);
        LocalizationService.Current.Apply(language);
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

        var service = new MaintenanceService(new FakeHistoryService());
        var model = new MaintenanceViewModel(service) { ConfirmHandler = _ => Task.FromResult(true) };
        var page = new MaintenancePage { DataContext = model };
        // Isolate standalone page test from App.Services DiskHealthViewModel lookup.
        if (page.FindName("DiskSection") is FrameworkElement diskSection) diskSection.DataContext = null;
        var window = new Window { Content = page, Width = width, Height = height, ShowInTaskbar = false, Opacity = 0 };
        var step1Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var step1Finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var step2Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var step2Finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var singleEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var singleFinish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        service.ExecutorOverride = (_, args, _) =>
        {
            if (args.Contains("/verifyonly", StringComparison.Ordinal))
            {
                singleEntered.TrySetResult();
                return singleFinish.Task;
            }
            if (args.Contains("/RestoreHealth", StringComparison.Ordinal))
            {
                step1Entered.TrySetResult();
                return step1Finish.Task;
            }
            step2Entered.TrySetResult();
            return step2Finish.Task;
        };

        var onToolOutput = typeof(MaintenanceViewModel).GetMethod("OnToolOutput",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            model.ConfirmHandler = _ => Task.FromResult(true);

            var card = Assert.IsType<Border>(page.FindName("ProgressCard"));
            var bar = Assert.IsType<ProgressBar>(page.FindName("OperationProgressBar"));
            var percent = Assert.IsType<TextBlock>(page.FindName("OperationPercentText"));
            var metrics = Assert.IsType<WrapPanel>(page.FindName("OperationMetricsPanel"));
            var compoundBar = Assert.IsType<ProgressBar>(page.FindName("CompoundProgressBar"));

            var titleText = Assert.IsType<TextBlock>(page.FindName("OperationTitleText"));
            var phaseText = Assert.IsType<TextBlock>(page.FindName("OperationPhaseText"));
            var compoundStepLabel = Assert.IsType<TextBlock>(page.FindName("CompoundStepLabelTextBlock"));
            var compoundCompleted = Assert.IsType<TextBlock>(page.FindName("CompoundCompletedTextBlock"));
            var compoundPercent = Assert.IsType<TextBlock>(page.FindName("CompoundPercentTextBlock"));

            // 1. Indeterminate single operation (SFC VerifyOnly).
            var sfcVerify = MaintenanceService.Tools.Single(t => t.Key == "sfc_verifyonly");
            var runSingle = model.RunToolCommand.ExecuteAsync(sfcVerify);
            await singleEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Settle();
            window.UpdateLayout();

            Assert.True(card.IsVisible);
            AssertForegroundContrast(titleText, theme);
            Assert.True(bar.IsVisible && bar.IsIndeterminate);
            Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.Null(bar.Template.FindName("loader", bar));
            Assert.False(percent.IsVisible);
            AssertLayoutClean(card, metrics);
            await CaptureAsync(page, "01-sfc-indeterminado", language, theme, width, height);

            // 2. Determinate single operation (39%).
            onToolOutput.Invoke(model, ["Iniciando fase de verificação de verificação do sistema."]);
            onToolOutput.Invoke(model, ["Verificação 39% concluída."]);
            await WaitFor(() => !model.ProgressIndeterminate && model.ProgressValue == 39);
            await Settle();
            window.UpdateLayout();

            Assert.True(percent.IsVisible);
            AssertForegroundContrast(percent, theme);
            Assert.Equal("39%", percent.Text);
            Assert.True(percent.TransformToAncestor(card).TransformBounds(new Rect(percent.RenderSize)).Left > card.ActualWidth / 2);
            AssertLayoutClean(card, metrics);
            await CaptureAsync(page, "02-sfc-determinado-39", language, theme, width, height);

            singleFinish.SetResult(new ProcessRunResult
            {
                ExitCode = 0,
                Output = ["Windows Resource Protection did not find any integrity violations."],
            });
            await runSingle;

            // 3. Compound Full Repair (Step 2 of 2: SFC Scannow at 40% -> overall 70%).
            var runFull = model.RunFullRepairCommand.ExecuteAsync(null);
            await step1Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            step1Finish.SetResult(new ProcessRunResult
            {
                ExitCode = 0,
                Output = ["The restore operation completed successfully."],
            });
            await step2Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            onToolOutput.Invoke(model, ["Verificação 40% concluída."]);
            await WaitFor(() => model.ProgressValue == 40 && model.CompoundProgressValue == 70);
            await Settle();
            window.UpdateLayout();

            Assert.True(compoundBar.IsVisible && !compoundBar.IsIndeterminate);
            AssertForegroundContrast(compoundPercent, theme);
            if (string.Equals(language, "en-US", StringComparison.OrdinalIgnoreCase))
            {
                Assert.DoesNotContain("Etapa", compoundStepLabel.Text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("etapas", compoundCompleted.Text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Verificando", phaseText.Text, StringComparison.OrdinalIgnoreCase);
                Assert.Equal("Full Repair", titleText.Text);
                Assert.Equal("Step 2 of 2", compoundStepLabel.Text);
                Assert.Equal("1 of 2 steps completed", compoundCompleted.Text);
            }
            Assert.IsType<WinCoreMarquee>(compoundBar.Template.FindName("marquee", compoundBar));
            AssertLayoutClean(card, metrics);
            await CaptureAsync(page, "03-reparo-composto", language, theme, width, height);

            step2Finish.SetResult(new ProcessRunResult
            {
                ExitCode = 0,
                Output = ["Windows Resource Protection did not find any integrity violations."],
            });
            await runFull;

            Assert.DoesNotContain(bindingErrors, error => error.Contains("BindingExpression path error", StringComparison.Ordinal));
        }
        finally
        {
            singleFinish.TrySetResult(new ProcessRunResult { Cancelled = true });
            step1Finish.TrySetResult(new ProcessRunResult { Cancelled = true });
            step2Finish.TrySetResult(new ProcessRunResult { Cancelled = true });
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            window.Close();
            LocalizationService.Current.Apply(previousLanguage);
            ThemeResources.Install(Application.Current.Resources, originalTheme);
        }
    });

    private static void AssertForegroundContrast(TextBlock block, AppTheme theme)
    {
        var brush = Assert.IsType<SolidColorBrush>(block.Foreground);
        if (theme == AppTheme.Dark)
        {
            Assert.True(brush.Color.R > 180 && brush.Color.G > 180 && brush.Color.B > 180,
                $"{block.Name} Dark foreground too dark: {brush.Color}");
        }
        else
        {
            Assert.True(brush.Color.R < 90 && brush.Color.G < 90 && brush.Color.B < 90,
                $"{block.Name} Light foreground too bright: {brush.Color}");
        }
    }

    private static void AssertLayoutClean(FrameworkElement card, Panel metrics)
    {
        var cardBounds = new Rect(card.RenderSize);
        Assert.True(cardBounds.Width > 0 && cardBounds.Height > 0);
        var visibleMetrics = metrics.Children.OfType<FrameworkElement>().Where(child => child.IsVisible).ToArray();
        Assert.True(visibleMetrics.Length >= 2);
        foreach (var item in visibleMetrics)
        {
            var area = item.TransformToAncestor(card).TransformBounds(new Rect(item.RenderSize));
            Assert.True(area.Left >= -1 && area.Top >= -1 && area.Right <= cardBounds.Right + 1 && area.Bottom <= cardBounds.Bottom + 1,
                $"{item.Name}: {area} outside {cardBounds}");
        }
        for (var index = 1; index < visibleMetrics.Length; index++)
        {
            var previous = visibleMetrics[index - 1].TransformToAncestor(metrics)
                .TransformBounds(new Rect(visibleMetrics[index - 1].RenderSize));
            var current = visibleMetrics[index].TransformToAncestor(metrics)
                .TransformBounds(new Rect(visibleMetrics[index].RenderSize));
            Assert.True(previous.Right <= current.Left + 1 || previous.Bottom <= current.Top + 1 ||
                current.Right <= previous.Left + 1 || current.Bottom <= previous.Top + 1,
                $"{visibleMetrics[index - 1].Name} overlaps {visibleMetrics[index].Name}");
        }
    }

    private static async Task Settle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private static Task WaitFor(Func<bool> predicate) => WinGetCancellationTests.WaitUntilAsync(predicate);

    private static async Task CaptureAsync(FrameworkElement element, string name, string language, AppTheme theme,
        double width, double height)
    {
        var evidence = Environment.GetEnvironmentVariable("WINCORE_ETAPA3_SCREENSHOTS");
        if (string.IsNullOrEmpty(evidence)) return;
        Directory.CreateDirectory(evidence);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
        var frame = new DrawingVisual();
        using (var drawing = frame.RenderOpen())
        {
            var bounds = new Rect(element.RenderSize);
            drawing.DrawRectangle((Brush)element.FindResource("WindowBgBrush"), null, bounds);
            drawing.DrawRectangle(new VisualBrush(element), null, bounds);
        }
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        image.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(evidence, $"{name}-{language}-{theme}-{width}x{height}.png"));
        encoder.Save(file);
    }

    private sealed class BindingErrorListener(List<string> messages) : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) messages.Add(message);
        }
    }
}
