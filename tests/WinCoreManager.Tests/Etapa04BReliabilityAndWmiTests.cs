using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class Etapa04BReliabilityAndWmiTests
{
    private static readonly (string Name, AppTheme Theme, bool HighContrast)[] FiveThemes =
    [
        ("Dark", AppTheme.Dark, false),
        ("Light", AppTheme.Light, false),
        ("FullBlack", AppTheme.FullBlack, false),
        ("FullWhite", AppTheme.FullWhite, false),
        ("HighContrast", AppTheme.Light, true),
    ];

    [Fact]
    public void Wmi_verification_uses_trusted_wbem_path_fixed_readonly_arguments_and_administrator_flow()
    {
        var tool = MaintenanceService.Tools.Single(candidate => candidate.Key == MaintenanceService.WmiVerifyRepositoryKey);

        Assert.True(Path.IsPathFullyQualified(tool.SystemExecutable));
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "wbem", "winmgmt.exe"), tool.SystemExecutable, ignoreCase: true);
        Assert.Equal("/verifyrepository", tool.Arguments);
        Assert.Equal("winmgmt.exe /verifyrepository", tool.DisplayCommand);
        Assert.True(tool.RequiresElevation);
        Assert.False(tool.UsesServicingStack);
        Assert.False(tool.SharesPackageChangeResources);
        Assert.True(tool.UserCancellable);
        Assert.False(tool.ConfirmTermination);
        Assert.DoesNotContain("/salvagerepository", tool.DisplayCommand, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/resetrepository", tool.DisplayCommand, StringComparison.OrdinalIgnoreCase);
        Assert.All(MaintenanceService.Tools, candidate =>
        {
            Assert.DoesNotContain("/salvagerepository", candidate.Arguments, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("/resetrepository", candidate.Arguments, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("WMI repository is consistent", MaintenanceFinding.WmiRepositoryConsistent)]
    [InlineData("O repositório WMI é consistente.", MaintenanceFinding.WmiRepositoryConsistent)]
    [InlineData("El repositorio de WMI es coherente.", MaintenanceFinding.WmiRepositoryConsistent)]
    [InlineData("WMI repository is inconsistent", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData("Repository is not consistent", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData("O repositório WMI não é consistente.", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData("El repositorio WMI es incoherente.", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData("Repository is consistent\nRepository is inconsistent", MaintenanceFinding.Inconclusive)]
    [InlineData("", MaintenanceFinding.Inconclusive)]
    public void Wmi_interpreter_distinguishes_consistent_and_inconsistent_evidence_without_inferring_corruption(
        string output, MaintenanceFinding expected)
    {
        var outcome = Outcome(exitCode: 0, output);
        Assert.Equal(expected, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Theory]
    [InlineData(1358, "", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData(1358, "Texto localizado sem frase reconhecida", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData(1358, "ERROR_INTERNAL_DB_CORRUPTION", MaintenanceFinding.WmiRepositoryInconsistent)]
    [InlineData(1358, "WMI repository is consistent.", MaintenanceFinding.Inconclusive)]
    [InlineData(1, "WMI repository verification failed", MaintenanceFinding.WmiCheckFailed)]
    [InlineData(2, "", MaintenanceFinding.WmiCheckFailed)]
    [InlineData(5, "", MaintenanceFinding.AccessDenied)]
    [InlineData(740, "", MaintenanceFinding.AccessDenied)]
    [InlineData(1, "Acesso negado.", MaintenanceFinding.AccessDenied)]
    [InlineData(1, "Acceso denegado.", MaintenanceFinding.AccessDenied)]
    [InlineData(0, "Acesso negado.", MaintenanceFinding.AccessDenied)]
    public void Wmi_interpreter_considers_documented_return_codes_access_and_localized_failures(
        int exitCode, string output, MaintenanceFinding expected)
    {
        var outcome = Outcome(exitCode, output);
        Assert.Equal(expected, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Fact]
    public void Wmi_interpreter_handles_cancellation_interruption_start_failure_and_incomplete_capture()
    {
        Assert.Equal(MaintenanceFinding.Cancelled,
            MaintenanceInterpreter.Interpret(Outcome(0, "WMI repository is consistent", MaintenanceStatus.Cancelled)).Finding);
        Assert.Equal(MaintenanceFinding.Interrupted,
            MaintenanceInterpreter.Interpret(Outcome(0, "WMI repository is consistent", MaintenanceStatus.Interrupted)).Finding);
        var incomplete = Outcome(0, "WMI repository is consistent");
        incomplete.Process = new ProcessRunResult
        {
            ExitCode = 0,
            Output = ["WMI repository is consistent"],
            OutputIncomplete = true,
        };
        Assert.Equal(MaintenanceFinding.Inconclusive, MaintenanceInterpreter.Interpret(incomplete).Finding);

        var denied = Outcome(0, "");
        denied.Process = new ProcessRunResult { StartFailed = true, StartErrorCode = 5 };
        Assert.Equal(MaintenanceFinding.AccessDenied, MaintenanceInterpreter.Interpret(denied).Finding);
    }

    [Theory]
    [InlineData(MaintenanceFinding.WmiRepositoryConsistent, "Maintenance.Summary.Status.Clean",
        "Maintenance.Summary.Result.WmiRepositoryConsistent", "Maintenance.Summary.Next.None")]
    [InlineData(MaintenanceFinding.WmiRepositoryInconsistent, "Maintenance.Summary.Status.Problems",
        "Maintenance.Summary.Result.WmiRepositoryInconsistent", "Maintenance.Summary.Next.WmiInconsistent")]
    [InlineData(MaintenanceFinding.WmiCheckFailed, "Maintenance.Summary.Status.Failed",
        "Maintenance.Summary.Result.WmiCheckFailed", "Maintenance.Summary.Next.WmiFailed")]
    [InlineData(MaintenanceFinding.AccessDenied, "Maintenance.Summary.Status.Failed",
        "Maintenance.Summary.Result.AccessDenied", "Maintenance.Summary.Next.WmiAccess")]
    [InlineData(MaintenanceFinding.Cancelled, "Maintenance.Summary.Status.Cancelled",
        "Maintenance.Summary.Result.Cancelled", "Maintenance.Summary.Next.RepeatWhenReady")]
    [InlineData(MaintenanceFinding.Inconclusive, "Maintenance.Summary.Status.Inconclusive",
        "Maintenance.Summary.Result.Inconclusive", "Maintenance.Summary.Next.CheckLog")]
    public void Wmi_summary_has_didactic_localized_analysis_result_and_recommendation(
        MaintenanceFinding finding, string statusKey, string resultKey, string recommendationKey)
    {
        var summary = new MaintenanceSummary(MaintenanceService.WmiVerifyRepositoryKey,
            LocalizationService.Source("Maintenance.WmiReport.Title"), new(finding), []);
        var display = MaintenanceSummaryDisplay.Create(summary);

        Assert.Equal("Maintenance.Summary.Analysis.wmi_verifyrepository", display.Analysis!.Keys[0]);
        Assert.Equal(statusKey, display.Status.Keys[0]);
        Assert.Equal(resultKey, display.Result.Keys[0]);
        Assert.Equal(recommendationKey, display.Recommendation!.Keys[0]);

        foreach (var cultureName in new[] { "pt-BR", "en-US", "es-ES" })
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            foreach (var message in new[] { display.Analysis!, display.Status, display.Result, display.Recommendation! })
            {
                var rendered = message.Render(culture);
                Assert.NotEmpty(rendered);
                Assert.DoesNotContain("Maintenance.Summary.", rendered);
                Assert.DoesNotContain("/salvagerepository", rendered, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("/resetrepository", rendered, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Native_reliability_monitor_uses_absolute_perfmon_and_fixed_rel_arguments()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32", "perfmon.exe");
        Assert.Equal(expected, NativeMaintenanceLauncher.Resolve("perfmon.exe"), ignoreCase: true);
        Assert.Equal("/rel", NativeMaintenanceLauncher.ArgumentsFor("perfmon.exe"));
        Assert.Equal("", NativeMaintenanceLauncher.ArgumentsFor("mrt.exe"));
        Assert.Equal("", NativeMaintenanceLauncher.ArgumentsFor("mdsched.exe"));
        Assert.Throws<ArgumentException>(() => NativeMaintenanceLauncher.Resolve("other.exe"));
        Assert.Throws<ArgumentException>(() => NativeMaintenanceLauncher.ArgumentsFor("other.exe"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_reliability_monitor_launch_uses_absolute_path_fixed_argument_and_no_shell_association_when_elevated(bool elevated)
    {
        ProcessStartInfo? captured = null;
        var launcher = new NativeMaintenanceLauncher
        {
            Elevated = () => elevated,
            Exists = _ => true,
            Start = info => { captured = info; return null; },
        };

        var (status, process) = launcher.Launch("perfmon.exe");

        Assert.Equal(NativeLaunchStatus.Failed, status);
        Assert.Null(process);
        Assert.NotNull(captured);
        Assert.Equal(NativeMaintenanceLauncher.Resolve("perfmon.exe"), captured!.FileName);
        Assert.Equal("/rel", captured!.Arguments);
        Assert.Equal(!elevated, captured!.UseShellExecute);
        Assert.Equal(Path.GetDirectoryName(NativeMaintenanceLauncher.Resolve("perfmon.exe")), captured!.WorkingDirectory);
    }

    [Fact]
    public Task Native_reliability_monitor_opens_only_on_explicit_user_action() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var model = new MaintenanceViewModel(new MaintenanceService(history), FakeWindowsEvents()) { ConfirmHandler = _ => Task.FromResult(true) };
        var released = false;
        var launches = 0;
        model.TryReserveNativeWindow = (out IDisposable? lease) => { lease = new DelegateLease(() => released = true); return true; };
        model.SelfUpdateBusy = () => false;
        model.NativeLauncher = new NativeMaintenanceLauncher
        {
            Exists = _ => true,
            Start = _ => { launches++; return System.Diagnostics.Process.GetCurrentProcess(); },
        };
        var page = new MaintenancePage { DataContext = model };
        Assert.Equal(0, launches);

        var running = model.OpenNativeToolCommand.ExecuteAsync("perfmon");
        Assert.Equal(1, launches);
        Assert.True(model.IsRunning);
        Assert.Equal("perfmon", model.Summary.ToolKey);
        Assert.Equal(MaintenanceFinding.Inconclusive, model.Summary.Diagnostic.Finding);
        Assert.Equal("Maintenance.Summary.Analysis.perfmon", model.SummaryDisplay.Analysis!.Keys[0]);
        Assert.False(model.OpenNativeToolCommand.CanExecute("perfmon"));

        model.StopNativeObservation();
        await running;
        Assert.True(released);
        Assert.False(model.IsRunning);
        var record = Assert.Single(history.Records);
        Assert.Equal(HistoryType.Maintenance, record.Type);
        Assert.Equal(LocalizationService.Source("Maintenance.Native.Reliability.Title"), record.Target);
        Assert.Equal("perfmon.exe", record.Details);
        Assert.Equal(HistoryStatus.Interrupted, record.Status);
    });

    [Fact]
    public Task Wmi_verification_reuses_maintenance_service_concurrency_history_cancellation_and_summary_log() =>
        WpfTestThread.Run(async () =>
        {
            const string consistentOutput = "WMI repository is consistent";
            const string inconsistentOutput = "WMI repository is inconsistent";
            const string failedOutput = "WMI repository verification failed";
            var history = new FakeHistoryService();
            var calls = 0;
            var service = new MaintenanceService(history)
            {
                ExecutorOverride = (path, arguments, _) =>
                {
                    calls++;
                    Assert.Equal(Path.Combine(Environment.SystemDirectory, "wbem", "winmgmt.exe"), path, ignoreCase: true);
                    Assert.Equal("/verifyrepository", arguments);
                    return Task.FromResult(calls switch
                    {
                        1 => new ProcessRunResult { ExitCode = 0, Output = [consistentOutput] },
                        2 => new ProcessRunResult { ExitCode = 1, Output = [failedOutput] },
                        _ => new ProcessRunResult { ExitCode = 1358, Output = [inconsistentOutput] },
                    });
                },
            };
            var model = new MaintenanceViewModel(service, FakeWindowsEvents()) { ConfirmHandler = _ => Task.FromResult(true) };
            var page = new MaintenancePage { DataContext = model };
            if (page.FindName("DiskSection") is FrameworkElement disk) disk.DataContext = null;
            var window = new Window
            {
                Content = page, Width = 1200, Height = 850, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                model.ConfirmHandler = _ => Task.FromResult(true);
                model.ResultTabIndex = 1;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var tool = model.WmiCheckTool;
                Assert.Same(MaintenanceService.Tools.Single(candidate => candidate.Key == MaintenanceService.WmiVerifyRepositoryKey), tool);

                await model.RunToolCommand.ExecuteAsync(tool);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(MaintenanceFinding.WmiRepositoryConsistent, model.Summary.Diagnostic.Finding);
                Assert.Contains(consistentOutput, model.LogLines.Select(line => line.Text));
                Assert.Contains(model.LogLines, line => line.Text.Contains("winmgmt.exe /verifyrepository", StringComparison.OrdinalIgnoreCase));
                Assert.Contains("consistente", Assert.IsType<TextBlock>(page.FindName("SummaryResult")).Text);
                Assert.True(Assert.IsType<TextBlock>(page.FindName("SummaryRecommendation")).IsVisible);
                Assert.Contains("não indica necessidade de reparo",
                    Assert.IsType<TextBlock>(page.FindName("SummaryRecommendation")).Text);

                await model.RunToolCommand.ExecuteAsync(tool);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(MaintenanceFinding.WmiCheckFailed, model.Summary.Diagnostic.Finding);
                var failedResult = Assert.IsType<TextBlock>(page.FindName("SummaryResult")).Text;
                Assert.Contains("não confirma inconsistência", failedResult);
                Assert.NotEqual(MaintenanceFinding.WmiRepositoryInconsistent, model.Summary.Diagnostic.Finding);

                LocalizationService.Current.Apply("en-US");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var englishResult = Assert.IsType<TextBlock>(page.FindName("SummaryResult")).Text;
                Assert.Contains("does not confirm repository inconsistency", englishResult);
                Assert.Contains("Review the log", Assert.IsType<TextBlock>(page.FindName("SummaryRecommendation")).Text);
                LocalizationService.Current.Apply("es-ES");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains("no confirma una inconsistencia", Assert.IsType<TextBlock>(page.FindName("SummaryResult")).Text);
                LocalizationService.Current.Apply("pt-BR");

                await model.RunToolCommand.ExecuteAsync(tool);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(MaintenanceFinding.WmiRepositoryInconsistent, model.Summary.Diagnostic.Finding);
                Assert.Contains("suporte", Assert.IsType<TextBlock>(page.FindName("SummaryRecommendation")).Text);

                var records = history.Records.Where(record => record.Type == HistoryType.Maintenance).ToArray();
                Assert.Equal(3, records.Length);
                Assert.All(records, record =>
                {
                    Assert.Equal(LocalizationService.Source("Maintenance.WmiReport.Title"), record.Target);
                    Assert.Equal("winmgmt.exe /verifyrepository", record.Details);
                });
                Assert.Equal([HistoryStatus.Success, HistoryStatus.Failure, HistoryStatus.Failure],
                    records.Select(record => record.Status).ToArray());

                var waiting = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                CancellationToken token = default;
                service.ExecutorOverride = (_, _, cancellation) =>
                {
                    token = cancellation;
                    return waiting.Task;
                };
                var active = model.RunToolCommand.ExecuteAsync(tool);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(model.IsRunning);
                Assert.False(model.RunToolCommand.CanExecute(tool));
                Assert.False(model.RunToolCommand.CanExecute(model.Tools.Single(candidate => candidate.Key == "sfc_verifyonly")));
                model.CancelCommand.Execute(null);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(token.IsCancellationRequested);
                waiting.SetResult(new ProcessRunResult { ExitCode = -1, Cancelled = true });
                await active;
                Assert.Equal(MaintenanceFinding.Cancelled, model.Summary.Diagnostic.Finding);
                Assert.False(model.IsRunning);
                Assert.Equal(4, history.Records.Count);
                Assert.Equal(HistoryStatus.Cancelled, history.Records[^1].Status);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Maintenance_cards_fill_the_adjacent_empty_slots_in_all_themes_and_languages_and_are_accessible() =>
        WpfTestThread.Run(async () =>
        {
            var model = new MaintenanceViewModel(new MaintenanceService(new FakeHistoryService()), FakeWindowsEvents())
            {
                ConfirmHandler = _ => Task.FromResult(true),
            };
            var page = new MaintenancePage { DataContext = model };
            if (page.FindName("DiskSection") is FrameworkElement disk) disk.DataContext = null;
            var window = new Window
            {
                Content = page, Width = 1500, Height = 950, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                foreach (var (themeName, theme, highContrast) in FiveThemes)
                {
                    ThemeResources.Install(Application.Current.Resources, theme, highContrast);
                    foreach (var language in new[] { "pt-BR", "en-US", "es-ES" })
                    {
                        LocalizationService.Current.Apply(language);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        window.UpdateLayout();

                        var loc = LocalizationService.Current;
                        var reliabilityTitle = loc["Maintenance.Native.Reliability.Title"];
                        var reliabilityAction = loc["Maintenance.Native.Reliability.Action"];
                        var wmiTitle = loc["Maintenance.WmiReport.Title"];
                        var wmiAction = loc["Maintenance.RunCheck"];
                        var visibleText = Descendants<TextBlock>(page).Select(block => block.Text).ToArray();
                        Assert.Contains(reliabilityTitle, visibleText);
                        Assert.Contains(loc["Maintenance.Native.Reliability.Description"], visibleText);
                        Assert.Contains(wmiTitle, visibleText);
                        Assert.Contains(loc["Maintenance.WmiReport.Description"], visibleText);
                        Assert.All(new[] { reliabilityTitle, wmiTitle }, title =>
                            Assert.DoesNotContain("Maintenance.", title, StringComparison.Ordinal));

                        var reliabilityButton = Descendants<Button>(page)
                            .Single(button => AutomationProperties.GetName(button) == reliabilityTitle);
                        var wmiButton = Assert.IsType<Button>(page.FindName("WmiVerifyButton"));
                        Assert.Equal(reliabilityAction, reliabilityButton.Content);
                        Assert.Equal(wmiAction, wmiButton.Content);
                        Assert.Equal(wmiTitle, AutomationProperties.GetName(wmiButton));
                        Assert.True(reliabilityButton.Focusable && reliabilityButton.IsTabStop);
                        Assert.True(wmiButton.Focusable && wmiButton.IsTabStop);
                        Assert.True(reliabilityButton.ActualWidth > 0 && reliabilityButton.ActualHeight > 0);
                        Assert.True(wmiButton.ActualWidth > 0 && wmiButton.ActualHeight > 0);
                        Assert.DoesNotContain("Maintenance.", reliabilityButton.Content as string ?? "");
                        Assert.DoesNotContain("Maintenance.", wmiButton.Content as string ?? "");

                        var reliabilityCard = Assert.Single(Descendants<Border>(page),
                            border => border.Name == "ReliabilityCard");
                        var wmiCard = Assert.IsType<Border>(page.FindName("WmiVerificationCard"));
                        var explorerCard = Assert.IsType<Border>(page.FindName("ExplorerRestartCard"));
                        Assert.All(new[] { reliabilityCard, wmiCard }, card =>
                        {
                            Assert.NotNull(Assert.Single(Descendants<Image>(card)).Source);
                            Assert.All(Descendants<TextBlock>(card).Where(block => block.Text.Length > 40),
                                block => Assert.Equal(TextWrapping.Wrap, block.TextWrapping));
                            Assert.True(card.ActualWidth > 0 && card.ActualHeight > 0);
                        });

                        var toolGrid = Descendants<ItemsControl>(page)
                            .Single(control => ReferenceEquals(control.ItemsSource, model.ToolCards));
                        Assert.Single(Descendants<FrameworkElement>(toolGrid),
                            element => element is Border && element.Name == "ReliabilityCard");
                        DependencyObject current = reliabilityCard;
                        while (current is not Helpers.TileGrid)
                            current = VisualTreeHelper.GetParent(current) ??
                                throw new InvalidOperationException("Reliability card is not inside the tool TileGrid.");
                        var panel = (Helpers.TileGrid)current;
                        var reliabilityPresenter = (FrameworkElement)Descendants<ContentPresenter>(panel)
                            .Single(presenter => ReferenceEquals(presenter.Content, model.ToolCards[^1]));
                        var flushDnsPresenter = Descendants<ContentPresenter>(panel)
                            .Single(presenter => presenter.Content is MaintenanceToolDef { Key: "flushdns" });
                        var reliabilityTop = reliabilityPresenter.TranslatePoint(default, panel);
                        var flushTop = flushDnsPresenter.TranslatePoint(default, panel);
                        Assert.InRange(Math.Abs(reliabilityTop.Y - flushTop.Y), 0, 1);
                        Assert.True(reliabilityTop.X > flushTop.X,
                            $"{themeName}/{language}: reliability card is not beside Flush DNS ({reliabilityTop.X} <= {flushTop.X}).");
                        Assert.InRange(Math.Abs(reliabilityPresenter.ActualHeight - flushDnsPresenter.ActualHeight), 0, 2);

                        var explorerParent = Assert.IsType<ItemsControl>(explorerCard.Parent);
                        var explorerIndex = explorerParent.Items.IndexOf(explorerCard);
                        var wmiIndex = explorerParent.Items.IndexOf(wmiCard);
                        Assert.Equal(explorerIndex + 1, wmiIndex);
                        Assert.Equal(6, explorerParent.Items.Count);
                        Assert.Single(Descendants<Border>(explorerParent), border => border.Name == "ExplorerRestartCard");
                        Assert.Single(Descendants<Border>(explorerParent), border => border.Name == "WmiVerificationCard");
                        var explorerPosition = explorerCard.TranslatePoint(default, explorerParent);
                        var wmiPosition = wmiCard.TranslatePoint(default, explorerParent);
                        Assert.InRange(Math.Abs(wmiPosition.Y - explorerPosition.Y), 0, 1);
                        Assert.True(wmiPosition.X > explorerPosition.X,
                            $"{themeName}/{language}: WMI card is not beside the taskbar card ({wmiPosition.X} <= {explorerPosition.X}).");
                        Assert.InRange(Math.Abs(wmiCard.ActualHeight - explorerCard.ActualHeight), 0, 2);
                    }
                }
            }
            finally
            {
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
                LocalizationService.Current.Apply("pt-BR");
                window.Close();
            }
        });

    [Fact]
    public Task About_official_site_link_is_visible_localized_and_opens_only_on_explicit_user_action() =>
        WpfTestThread.Run(async () =>
        {
            var navigation = new RecordingNavigation();
            var about = new AboutViewModel(navigation);
            Assert.Empty(navigation.Urls);
            var page = new AboutPage { DataContext = about };
            var window = new Window
            {
                Content = page, Width = 1160, Height = 760, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                foreach (var (themeName, theme, highContrast) in FiveThemes)
                {
                    ThemeResources.Install(Application.Current.Resources, theme, highContrast);
                    foreach (var language in new[] { "pt-BR", "en-US", "es-ES" })
                    {
                        LocalizationService.Current.Apply(language);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        window.UpdateLayout();
                        var loc = LocalizationService.Current;
                        var siteTitle = loc["About.OfficialSite"];
                        var card = Assert.IsType<Border>(page.FindName("OfficialSiteCard"));
                        var link = Assert.IsType<Button>(page.FindName("OfficialSiteLink"));
                        var address = Assert.IsType<TextBlock>(page.FindName("AboutOfficialSiteAddress"));
                        var icon = Assert.Single(Descendants<System.Windows.Shapes.Path>(card));
                        Assert.Contains(Descendants<TextBlock>(card), block => block.Text == siteTitle);
                        Assert.Equal("https://wincoremanager.pages.dev/", about.OfficialSiteUrl);
                        Assert.Equal("https://wincoremanager.pages.dev/", address.Text);
                        Assert.Same(Application.Current.FindResource("Icon.Website"), icon.Data);
                        Assert.Equal(siteTitle, AutomationProperties.GetName(link));
                        Assert.True(link.Focusable && link.IsTabStop);
                        Assert.True(link.ActualWidth > 0 && link.ActualHeight > 0);
                        Assert.True(link.ActualWidth <= card.ActualWidth + 1, $"{themeName}/{language}: site link overflows card.");
                        Assert.Equal(TextWrapping.Wrap, address.TextWrapping);
                        Assert.DoesNotContain("About.", siteTitle, StringComparison.Ordinal);
                    }
                }

                LocalizationService.Current.Apply("pt-BR");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                Assert.Empty(navigation.Urls);
                var button = Assert.IsType<Button>(page.FindName("OfficialSiteLink"));
                var invoke = Assert.IsAssignableFrom<IInvokeProvider>(
                    new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke));
                invoke.Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("https://wincoremanager.pages.dev/", Assert.Single(navigation.Urls));
                Assert.Empty(about.LinkMessage);

                Assert.Equal("Lucas Sehnem", Assert.IsType<TextBlock>(page.FindName("AboutAuthor")).Text);
                Assert.NotEmpty(Assert.IsType<TextBlock>(page.FindName("AboutLicense")).Text);
                var features = Assert.IsType<Helpers.TileGrid>(page.FindName("FeatureGrid"));
                Assert.Equal(19, features.Children.Count);
                Assert.Contains(Descendants<Button>(page), candidate => Equals(candidate.Content, "Experimente o FixMyPC"));

                var failing = new RecordingNavigation { Result = false };
                var failedAbout = new AboutViewModel(failing);
                failedAbout.OpenOfficialSiteCommand.Execute(null);
                Assert.Equal("https://wincoremanager.pages.dev/", Assert.Single(failing.Urls));
                Assert.NotEmpty(failedAbout.LinkMessage);
            }
            finally
            {
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
                LocalizationService.Current.Apply("pt-BR");
                window.Close();
            }
        });

    [Fact]
    public void Official_site_whitelist_accepts_only_the_exact_approved_address()
    {
        Assert.Equal("https://wincoremanager.pages.dev/", WindowsExternalNavigation.OfficialSite.AbsoluteUri);
        Assert.True(WindowsExternalNavigation.IsAllowedWeb(new Uri("https://wincoremanager.pages.dev/")));
        Assert.False(WindowsExternalNavigation.IsAllowedWeb(new Uri("http://wincoremanager.pages.dev/")));
        Assert.False(WindowsExternalNavigation.IsAllowedWeb(new Uri("https://wincoremanager.pages.dev.evil.test/")));
        Assert.False(WindowsExternalNavigation.IsAllowedWeb(new Uri("https://wincoremanager.pages.dev/other")));
        Assert.False(WindowsExternalNavigation.IsAllowedWeb(new Uri("https://example.com/")));
    }

    [Fact]
    public void New_tools_are_not_duplicated_on_other_pages_and_event_viewer_remains_only_in_maintenance()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WinCoreManager.sln")))
            directory = directory.Parent;
        var views = Path.Combine(directory!.FullName, "src", "WinCoreManager", "Views");
        var files = Directory.EnumerateFiles(views, "*.xaml").ToArray();
        Assert.Contains("Maintenance.Native.Reliability.Title", File.ReadAllText(Path.Combine(views, "MaintenancePage.xaml")));
        Assert.Contains("Maintenance.WmiReport.Title", File.ReadAllText(Path.Combine(views, "MaintenancePage.xaml")));
        Assert.All(files.Where(file => Path.GetFileName(file) != "MaintenancePage.xaml"), file =>
        {
            var xaml = File.ReadAllText(file);
            Assert.DoesNotContain("Maintenance.Native.Reliability.Title", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain("Maintenance.WmiReport.Title", xaml, StringComparison.Ordinal);
        });
        var maintenance = File.ReadAllText(Path.Combine(views, "MaintenancePage.xaml"));
        Assert.Equal(2, Count(maintenance, "Maintenance.Native.Reliability.Title"));
        Assert.Equal(2, Count(maintenance, "Maintenance.WmiReport.Title"));
        Assert.Contains("WindowsEventsCard", maintenance, StringComparison.Ordinal);
        Assert.DoesNotContain("Visualizador de Eventos", maintenance, StringComparison.Ordinal);
    }

    [Fact]
    public void New_localization_keys_are_present_and_distinct_in_three_languages()
    {
        string[] keys =
        [
            "About.OfficialSite",
            "Maintenance.Native.Reliability.Title",
            "Maintenance.Native.Reliability.Description",
            "Maintenance.Native.Reliability.Action",
            "Maintenance.Summary.Analysis.perfmon",
            "Maintenance.WmiReport.Title",
            "Maintenance.WmiReport.Description",
            "Maintenance.WmiReport.Effects",
            "Maintenance.WmiReport.Duration",
            "Maintenance.Phase.WmiVerify",
            "Maintenance.Summary.Analysis.wmi_verifyrepository",
            "Maintenance.Summary.Result.WmiRepositoryConsistent",
            "Maintenance.Summary.Result.WmiRepositoryInconsistent",
            "Maintenance.Summary.Result.WmiCheckFailed",
            "Maintenance.Summary.Next.WmiInconsistent",
            "Maintenance.Summary.Next.WmiFailed",
            "Maintenance.Summary.Next.WmiAccess",
        ];
        foreach (var key in keys)
        {
            var pt = LocalizationService.Resources.GetString(key, CultureInfo.GetCultureInfo("pt-BR"));
            var en = LocalizationService.Resources.GetString(key, CultureInfo.GetCultureInfo("en-US"));
            var es = LocalizationService.Resources.GetString(key, CultureInfo.GetCultureInfo("es-ES"));
            Assert.False(string.IsNullOrWhiteSpace(pt), key);
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.False(string.IsNullOrWhiteSpace(es), key);
            Assert.NotEqual(pt, en);
            Assert.NotEqual(pt, es);
        }
    }

    private static WindowsEventsViewModel FakeWindowsEvents() =>
        new(() => Task.FromResult(new WindowsEventsResult([], [], false)));

    private static MaintenanceOutcome Outcome(int exitCode, string output, MaintenanceStatus? status = null)
    {
        var tool = MaintenanceService.Tools.Single(candidate => candidate.Key == MaintenanceService.WmiVerifyRepositoryKey);
        return new MaintenanceOutcome
        {
            Tool = tool,
            ExitCode = exitCode,
            Status = status ?? (exitCode == 0 ? MaintenanceStatus.Success : MaintenanceStatus.Failed),
            Arguments = tool.Arguments,
            Process = new ProcessRunResult
            {
                ExitCode = exitCode,
                Output = output.Length == 0 ? [] : [output],
            },
        };
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class DelegateLease(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    private sealed class RecordingNavigation : IExternalNavigation
    {
        public bool Result { get; init; } = true;
        public List<string> Urls { get; } = [];
        public bool OpenWeb(Uri uri) { Urls.Add(uri.AbsoluteUri); return Result; }
        public bool OpenFileLocation(string path) => false;
    }
}
