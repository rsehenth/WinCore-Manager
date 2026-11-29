using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Microsoft.Extensions.DependencyInjection;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureAdvancedCapture(IServiceCollection services)
    {
        if (Args["advanced-nebula"] == "connected")
        {
            services.AddSingleton<IAdvancedSensorEndpoint, VisualSensorEndpoint>();
            services.AddSingleton<IAdvancedSetupProvider, VisualSetupProvider>();
        }
        services.AddSingleton(sp => new AdvancedSensors(new FunctionalStateStore(Path.GetFullPath(Path.Combine(Args["out"], "capture-preferences"))),
            sp.GetRequiredService<IAdvancedSensorEndpoint>(), sp.GetRequiredService<IAdvancedSetupProvider>()));
    }

    private static async Task CaptureAdvanced(Window window, MainViewModel model, string output, string tag, double scale)
    {
        var advanced = model.Settings.Advanced!;
        if (advanced.CheckCommand.ExecutionTask is { } check) await check;
        if (!advanced.NeedsOnboarding) throw new InvalidOperationException("The capture directory must use a fresh profile.");

        _ = window.Dispatcher.BeginInvoke(new Action(async () =>
        {
            await Settle(350);
            var dialog = Application.Current.Windows.OfType<AdvancedOnboardingWindow>().Single();
            Shot((FrameworkElement)dialog.Content, Path.Combine(output, $"{tag}-01-primeira-execucao.png"), scale);
            var button = Args["advanced-nebula"] == "limited" ? dialog.ContinueLimited : dialog.EnableAdvanced;
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        }));
        await advanced.RunFirstUseAsync(window, showOutcome: false);
        if (advanced.NeedsOnboarding) throw new InvalidOperationException("The first-use decision was not persisted.");

        model.NavItems.Single(item => ReferenceEquals(item.ViewModel, model.Settings)).IsSelected = true;
        await Settle(250);
        var settings = Descendant<AdvancedSensorsSettings>(window);
        settings.BringIntoView();
        await Settle(350);
        Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-02-configuracoes.png"), scale);

        model.NavItems.Single(item => ReferenceEquals(item.ViewModel, model.Sensors)).IsSelected = true;
        model.Sensors.SetActive(true);
        if (Args["advanced-nebula"] == "connected")
        {
            model.Sensors.ShowDetails = true;
            model.Sensors.ShowCpuCores = true;
        }

        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (model.Sensors.Host is not null && model.Sensors.Groups.Any(group => group.Id == "cpu/system" &&
                group.Readings.Any(reading => reading.Unit == "%" && reading.State == ReadingState.Available)))
                break;
            await Settle(200);
        }
        if (model.Sensors.Host is null) throw new InvalidOperationException("No sensor host status reached WPF.");
        await Settle(400);
        Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-03-sensores.png"), scale);
    }

    private sealed class VisualSetupProvider : IAdvancedSetupProvider
    {
        public Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token) =>
            Task.FromResult(AdvancedSetupResult.Applied);
    }

    private sealed class VisualSensorEndpoint : IAdvancedSensorEndpoint
    {
        public (PawnIoAvailability, string?) DetectPawnIo() => (PawnIoAvailability.Detected, "2.2.0.0");
        public Task<SensorHostResult> InspectAsync(CancellationToken token) =>
            Task.FromResult(new SensorHostResult(SensorConnection.Connected, Snapshot([])));
        public Task<SensorHostResult> ReadAsync(CancellationToken token) =>
            Task.FromResult(new SensorHostResult(SensorConnection.Connected, Snapshot(
            [
                new("/intelcpu/0/temperature/0", SensorArea.Cpu, "CPU Package", 57, SensorState.Ok, null, "/intelcpu/0", "Intel Core i7-12700KF"),
                new("/intelcpu/0/temperature/1", SensorArea.Cpu, "P-Core #1", 47, SensorState.Ok, null, "/intelcpu/0", "Intel Core i7-12700KF"),
                new("/intelcpu/0/temperature/2", SensorArea.Cpu, "P-Core #2", 49, SensorState.Ok, null, "/intelcpu/0", "Intel Core i7-12700KF"),
                new("/lpc/nct6796dr/0/temperature/0", SensorArea.Motherboard, "CPU Core", 62.5, SensorState.Ok, null, "/lpc/nct6796dr/0", "Nuvoton NCT6796D-R"),
                new("/lpc/nct6796dr/0/temperature/1", SensorArea.Motherboard, "Temperature #1", 17, SensorState.Ok, null, "/lpc/nct6796dr/0", "Nuvoton NCT6796D-R"),
                new("/lpc/nct6796dr/0/temperature/2", SensorArea.Motherboard, "Temperature #2", 42, SensorState.Ok, null, "/lpc/nct6796dr/0", "Nuvoton NCT6796D-R"),
                new("/lpc/nct6796dr/0/temperature/6", SensorArea.Motherboard, "Temperature #6", 1, SensorState.Ok, null, "/lpc/nct6796dr/0", "Nuvoton NCT6796D-R"),
            ])));

        private static WinCore.SensorContracts.SensorSnapshot Snapshot(IReadOnlyList<SensorReading> readings) =>
            new(DateTimeOffset.UtcNow, SensorProtocol.HostVersion, true, "2.2.0.0", SensorState.Ok, readings, null);
    }
}
