using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureRc20Concurrency(IServiceCollection services)
    {
        services.AddSingleton<Rc20Fixture>();
        services.AddSingleton<IWinGetService>(sp => sp.GetRequiredService<Rc20Fixture>());
        services.AddSingleton<IProgramInventoryService>(sp => sp.GetRequiredService<Rc20Fixture>());
        services.AddSingleton<IUninstallExecutor>(sp => sp.GetRequiredService<Rc20Fixture>());
        services.AddSingleton(sp => new MaintenanceService(sp.GetRequiredService<IHistoryService>())
        {
            ExecutorOverride = sp.GetRequiredService<Rc20Fixture>().MaintainAsync,
        });
        services.AddSingleton(sp => new MaintenanceViewModel(sp.GetRequiredService<MaintenanceService>(),
            new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult([], [], false)))));
    }

    private static async Task CaptureRc20ConcurrencyAsync(MainWindow window, MainViewModel vm, string directory, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<Rc20Fixture>();
        var log = new List<string> { $"Synthetic scenario · {LocalizationService.Current.CultureName} · {window.Width}×{window.Height} DIPs" };
        var maintenance = vm.Maintenance;
        var uninstall = vm.Uninstallers;
        var updates = vm.Updates;
        var dns = MaintenanceService.Tools.Single(tool => tool.Key == "flushdns");
        // Homologation scenario: a verification is compatible with app changes; only a repair conflicts.
        var verify = MaintenanceService.Tools.Single(tool => tool.Key == "sfc_verifyonly");
        var repair = MaintenanceService.Tools.Single(tool => tool.Key == "sfc_scannow");
        var active = new List<Task>();

        async Task NavigateAsync(ViewModelBase page)
        {
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            if (!ReferenceEquals(page, vm.CurrentViewModel)) throw new InvalidOperationException("Navigation failed.");
        }

        Button FindButton(ICommand command, object? parameter = null) =>
            Descendants<Button>(window).First(button => button.IsVisible && ReferenceEquals(button.Command, command) &&
                ReferenceEquals(button.CommandParameter, parameter));

        void RecordButton(ICommand command, bool enabled, string? reasonKey = null, object? parameter = null, params object[] arguments)
        {
            var button = FindButton(command, parameter);
            if (button.IsEnabled != enabled) throw new InvalidOperationException($"Unexpected button state: {button.Content}");
            if (reasonKey is not null)
            {
                var reason = arguments.Length == 0 ? LocalizationService.Current[reasonKey] : LocalizationService.Current.Format(reasonKey, arguments);
                if (button.ToolTip as string != reason || AutomationProperties.GetHelpText(button) != reason ||
                    !ToolTipService.GetShowOnDisabled(button))
                    throw new InvalidOperationException($"Missing localized text: {reason}");
            }
            log.Add($"{AutomationProperties.GetName(button)} / {button.IsEnabled} / {button.ToolTip}");
        }

        void Capture(string name) => Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);

        try
        {
            await NavigateAsync(uninstall);
            if (uninstall.LoadCommand.ExecutionTask is { } loadedUninstall) await loadedUninstall;
            uninstall.AllSelected = true;
            await NavigateAsync(updates);
            if (updates.LoadCommand.ExecutionTask is { } loadedUpdates) await loadedUpdates;
            updates.AllSelected = true;
            await NavigateAsync(maintenance);
            maintenance.ConfirmHandler = _ => Task.FromResult(true);
            active.Add(maintenance.RunToolCommand.ExecuteAsync(dns));
            await fixture.FirstMaintenance.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));

            await NavigateAsync(uninstall);
            RecordButton(uninstall.RefreshCommand, true);
            RecordButton(uninstall.UninstallSelectedCommand, true);
            Capture("01-dns-uninstall-available");

            await NavigateAsync(updates);
            RecordButton(updates.UpdateSelectedCommand, true);
            Capture("02-dns-updates-available");

            await NavigateAsync(uninstall);
            uninstall.ConfirmHandler = _ => Task.FromResult(true);
            active.Add(uninstall.UninstallSelectedCommand.ExecuteAsync(null));
            await fixture.Uninstall.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture("03a-uninstall-progress-during-dns");
            await NavigateAsync(maintenance);
            if (!maintenance.IsRunning || !uninstall.IsUninstalling) throw new InvalidOperationException("Expected two active operations.");
            Capture("03-dns-progress-during-uninstall");
            fixture.FirstMaintenance.Finish.TrySetResult();
            await active[0];
            await NavigateAsync(updates);
            RecordButton(updates.RefreshCommand, true);
            RecordButton(updates.UpdateSelectedCommand, false, "Message.PackageAction.UninstallRunning");
            Capture("04-uninstall-updates-conflict");
            await NavigateAsync(maintenance);
            RecordButton(maintenance.RunFullRepairCommand, false, "Message.PackageAction.UninstallRunning");
            RecordButton(maintenance.RunToolCommand, false, "Message.PackageAction.UninstallRunning", repair);
            RecordButton(maintenance.RunToolCommand, true, parameter: verify);
            RecordButton(maintenance.RunToolCommand, true, parameter: dns);
            Capture("05-uninstall-maintenance-available");
            FindButton(maintenance.RunToolCommand, dns).BringIntoView();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture("05a-dns-enabled");
            fixture.Uninstall.Finish.TrySetResult();
            await active[1];

            await NavigateAsync(updates);
            updates.ReviewBatch = _ => true;
            active.Add(updates.UpdateSelectedCommand.ExecuteAsync(null));
            await fixture.Update.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await NavigateAsync(uninstall);
            uninstall.AllSelected = true;
            RecordButton(uninstall.RefreshCommand, true);
            // RC.22: the reason names the item and queue position, in the display language.
            var updating = LocalizationService.Current.Format("UpdateOperation.QueuePosition", "Atlas Notes", 1, 1);
            RecordButton(uninstall.UninstallSelectedCommand, false, "Message.Uninstaller.UpdateRunningItem", null, updating);
            Capture("06-update-uninstall-available");
            await NavigateAsync(maintenance);
            RecordButton(maintenance.RunToolCommand, false, "Message.Uninstaller.UpdateRunningItem", repair, updating);
            RecordButton(maintenance.RunToolCommand, true, parameter: verify);
            FindButton(maintenance.RunToolCommand, repair).BringIntoView();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture("06a-update-repair-reason");

            await NavigateAsync(maintenance);
            maintenance.ConfirmHandler = _ => Task.FromResult(true);
            active.Add(maintenance.RunToolCommand.ExecuteAsync(dns));
            await fixture.SecondMaintenance.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            var updateToken = await fixture.Update.Started.Task;
            await maintenance.CancelCommand.ExecuteAsync(null);
            if (!(await fixture.SecondMaintenance.Started.Task).IsCancellationRequested || updateToken.IsCancellationRequested)
                throw new InvalidOperationException("Cancellation reached another module.");
            await NavigateAsync(updates);
            if (!updates.IsUpdating || !maintenance.IsCancelRequested) throw new InvalidOperationException("Active states changed.");
            Capture("07-update-progress-during-maintenance-cancel");
            await NavigateAsync(maintenance);
            Capture("08-maintenance-cancelling");
            fixture.SecondMaintenance.Finish.TrySetResult();
            fixture.Update.Finish.TrySetResult();
            await Task.WhenAll(active);

            await NavigateAsync(maintenance);
            maintenance.ConfirmHandler = _ => Task.FromResult(true);
            active.Add(maintenance.RunToolCommand.ExecuteAsync(verify));
            await fixture.Servicing.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await NavigateAsync(uninstall);
            uninstall.AllSelected = true;
            RecordButton(uninstall.RefreshCommand, true);
            RecordButton(uninstall.UninstallSelectedCommand, true);
            Capture("09-sfc-verifyonly-uninstall-available");
            await NavigateAsync(updates);
            RecordButton(updates.RefreshCommand, true);
            Capture("10-sfc-verifyonly-updates-inventory");
            fixture.Servicing.Finish.TrySetResult();
            await active[^1];

            await NavigateAsync(uninstall);
            RecordButton(uninstall.RefreshCommand, true);
            RecordButton(uninstall.UninstallSelectedCommand, true);
            if (!window.CanCloseNormally || !window.CanCloseForUpdate) throw new InvalidOperationException("Shell remained busy.");
            Capture("11-completed");
            File.WriteAllLines(Path.Combine(directory, $"{tag}-bindings.txt"), log);
        }
        finally
        {
            fixture.FirstMaintenance.Finish.TrySetResult();
            fixture.SecondMaintenance.Finish.TrySetResult();
            fixture.Servicing.Finish.TrySetResult();
            fixture.Uninstall.Finish.TrySetResult();
            fixture.Update.Finish.TrySetResult();
            await Task.WhenAll(active);
        }
    }

    private sealed class Rc20Fixture : IControlledWinGetService, IProgramInventoryService, IUninstallExecutor
    {
        private static readonly InstalledProgram Program = new()
        {
            Name = "Atlas Notes", Publisher = "Atlas Labs", DisplayVersion = "2.5.1",
            Kind = ProgramKind.Msi, MsiProductCode = new Guid("e33745a6-ccb3-4539-b65b-c28fa9dbef41"),
        };
        private int _maintenanceStarts;
        public Rc20Gate FirstMaintenance { get; } = new();
        public Rc20Gate SecondMaintenance { get; } = new();
        public Rc20Gate Servicing { get; } = new();
        public Rc20Gate Uninstall { get; } = new();
        public Rc20Gate Update { get; } = new();
        public Rc20Gate Repair { get; } = new();
        public string? ExecutablePath => null;
        public WinGetAvailability LastDetection => new() { IsInstalled = true, Version = "1.12.0" };
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastDetection);
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult
            {
                Packages = [new WinGetPackage { Name = Program.Name, Id = "Atlas.Notes", Source = "winget",
                    InstalledVersion = "2.5.1", AvailableVersion = "3.0.0" }],
            });

        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? output, CancellationToken token) =>
            throw new NotSupportedException("The fixture must use the supervised path.");

        public async Task<ProcessRunResult> UpgradeControlledAsync(WinGetPackage package, Action<string> output,
            WinGetProcessControl control, CancellationToken token)
        {
            control.RootIdentity = new(int.MaxValue, 1);
            output("Downloading https://example.invalid/atlas-notes.msi");
            output("32 MB / 80 MB");
            await Update.WaitAsync(token);
            return Completed(token);
        }

        public Task<string?> ReadInstalledVersionAsync(WinGetPackage package) => Task.FromResult<string?>(package.AvailableVersion);
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>([Program]);

        public async Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? output, CancellationToken token)
        {
            await Uninstall.WaitAsync(token);
            // Retain the fixture entry so the following snapshots can review the same package.
            return new UninstallExecutionResult { Program = plan.Program, Outcome = UninstallOutcome.Failure, ExitCode = 1 };
        }

        public async Task<ProcessRunResult> MaintainAsync(string executable, string arguments, CancellationToken token)
        {
            Rc20Gate gate;
            if (arguments == "/verifyonly") gate = Servicing;
            else if (arguments == "/scannow") gate = Repair;
            else if (arguments == "/flushdns") gate = ++_maintenanceStarts == 1 ? FirstMaintenance : SecondMaintenance;
            else throw new InvalidOperationException("Unexpected maintenance fixture command.");
            await gate.WaitAsync(token);
            return Completed(token);
        }

        private static ProcessRunResult Completed(CancellationToken token) => new()
        {
            Cancelled = token.IsCancellationRequested,
            Observation = new(ControlledProcessState.Exited, DelegatedProcessState.CompletionVerified),
        };
    }

    private sealed class Rc20Gate
    {
        public TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitAsync(CancellationToken token)
        {
            Started.TrySetResult(token);
            return Finish.Task;
        }
    }
}
