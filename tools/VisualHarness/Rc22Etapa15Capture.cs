using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureEtapa15Capture(IServiceCollection services)
    {
        ConfigureRc21Tweaks(services);
        services.AddSingleton<Etapa15PowerFixture>();
        services.AddSingleton<IHibernationPlatform>(sp => sp.GetRequiredService<Etapa15PowerFixture>());
        services.AddSingleton<IOptimizationPlatform, Etapa15SurfaceFixture>();
        services.AddSingleton(sp => new HibernationService(sp.GetRequiredService<IHibernationPlatform>(),
            new FunctionalStateStore(Path.GetFullPath(Path.Combine(Args["out"], "fixture-power"))), sp.GetRequiredService<IHistoryService>()));
    }

    private static async Task<int> ReadEtapa15HostAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var service = new OptimizationService(new WindowsOptimizationPlatform());
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var readings = await service.ReadAsync(true, limit.Token);
        var result = readings.Select(row => new
        {
            row.Definition.Id, State = row.Observation.State.ToString(), row.Observation.Detail, row.CanOpen,
        });
        await File.WriteAllTextAsync(Path.Combine(directory, "host-readonly.json"), JsonSerializer.Serialize(result,
            new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static async Task CaptureEtapa15Async(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        using var bindingLog = new TextWriterTraceListener(Path.Combine(directory, "bindings.log"));
        var source = PresentationTraceSources.DataBindingSource;
        source.Switch.Level = SourceLevels.Warning;
        source.Listeners.Add(bindingLog);
        var settings = main.Tweaks;
        var fixture = App.Services!.GetRequiredService<Etapa15PowerFixture>();
        var hibernation = App.Services!.GetRequiredService<HibernationService>();
        try
        {
            main.NavItems.Single(item => item.ViewModel == settings).IsSelected = true;
            await settings.OpenAsync().WaitAsync(TimeSpan.FromSeconds(12));
            await settings.RefreshCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(12));
            var page = Descendants<TweaksPage>(window).Single();
            var options = (ItemsControl)page.FindName("OptimizationOptions");
            if (options.HasItems || settings.OptimizationGroups.Count == 0)
                throw new InvalidOperationException("States should be ready before the optional cards are rendered.");
            settings.OptimizationExpanded = true;
            var scroll = (ScrollViewer)page.FindName("TweaksScroll");

            async Task Capture(string suffix, FrameworkElement element)
            {
                window.UpdateLayout();
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + element.TranslatePoint(new Point(), scroll).Y - 6);
                await Settle(160);
                window.UpdateLayout();
                var y = element.TranslatePoint(new Point(), scroll).Y;
                if (y > scroll.ViewportHeight - 32 || y + element.ActualHeight <= 0)
                    throw new InvalidOperationException("Target outside the viewport: " + suffix);
                Shot(window, Path.Combine(directory, tag + "-" + suffix + ".png"), scale);
            }

            Border Row(OptimizationSurface surface) => Descendants<Border>(page)
                .First(element => element.DataContext is OptimizationRow row && row.Reading.Definition.Surface == surface);
            await Capture("animation-disabled", (FrameworkElement)page.FindName("AnimationOptions"));
            await Capture("background-package", (FrameworkElement)page.FindName("BackgroundAppsCard"));
            await Capture("enabled", Row(OptimizationSurface.Transparency));
            await Capture("managed", Row(OptimizationSurface.EdgeBackground));
            await Capture("unconfigured", Row(OptimizationSurface.DeliveryOptimization));
            await Capture("unsupported", Row(OptimizationSurface.Start));
            await Capture("hibernation-consequences", Row(OptimizationSurface.Hibernation));

            var confirmation = false;
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(80) };
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<LocalizedDialog>().SingleOrDefault(dialog => dialog.IsVisible) is not { } dialog) return;
                try
                {
                    Shot(dialog, Path.Combine(directory, tag + "-confirmation.png"), scale);
                    confirmation = true;
                }
                finally { dialog.DialogResult = false; }
            };
            timer.Start();
            try { await settings.DisableHibernationCommand.ExecuteAsync(null); }
            finally { timer.Stop(); }
            if (!confirmation || fixture.Writes != 0) throw new InvalidOperationException("Hibernation confirmation did not cancel safely.");

            fixture.Current = fixture.Current with { FileType = 1, HibernateAllowed = false };
            await settings.RefreshCommand.ExecuteAsync(null);
            await Capture("partially-applied", Row(OptimizationSurface.Hibernation));
            fixture.Current = Etapa15PowerFixture.Full;
            var safeFixture = await hibernation.ReadAsync(default);
            var seeded = await hibernation.ChangeAsync(safeFixture, false, true);
            if (!seeded.Success)
                throw new InvalidOperationException("Could not seed a reversible simulated receipt. " + seeded.Message);
            await settings.RefreshCommand.ExecuteAsync(null);
            if (!settings.RestoreHibernationCommand.CanExecute(null)) throw new InvalidOperationException("Restore command unavailable.");
            await Capture("restore-available", Row(OptimizationSurface.Hibernation));

            fixture.AccessLevel = OperationAccess.RequiresElevation;
            await settings.RefreshCommand.ExecuteAsync(null);
            if (!settings.CanElevateForHibernation) throw new InvalidOperationException("Restart affordance unavailable.");
            await Capture("restart-for-elevation", Row(OptimizationSurface.Hibernation));
            await Capture("pending-fixture", Row(OptimizationSurface.WindowsSuggestions));
        }
        finally
        {
            source.Listeners.Remove(bindingLog);
            bindingLog.Flush();
        }
    }

    private sealed class Etapa15PowerFixture : IHibernationPlatform
    {
        internal static HibernationConfiguration Full { get; } = new(true, true, 2, true, true, 1, 0, 1, null);
        internal HibernationConfiguration Current { get; set; } = Full;
        internal OperationAccess AccessLevel { get; set; } = OperationAccess.Available;
        internal int Writes { get; private set; }
        public OperationAccess Access() => AccessLevel;
        public HibernationConfiguration Read() => Current;
        public string UserSid() => "S-1-5-21-15";
        public Task<bool> SetEnabledAsync(bool enabled)
        {
            Writes++;
            Current = enabled ? Full : new(true, false, 0, false, false, 0, 0, 1, null);
            return Task.FromResult(true);
        }
    }

    private sealed class Etapa15SurfaceFixture(Etapa15PowerFixture power) : IOptimizationPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public bool Open(string destination) => throw new InvalidOperationException("Fixture cannot open Windows settings.");
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) =>
            definition.Surface switch
            {
                OptimizationSurface.Transparency => new(OptimizationState.Enabled),
                OptimizationSurface.EdgeBackground => new(OptimizationState.Managed, LocalizationService.Source("Optimization.EdgeMandatory")),
                OptimizationSurface.Start => OptimizationObservation.Unsupported,
                OptimizationSurface.WindowsSuggestions => new(OptimizationState.Pending),
                OptimizationSurface.Hibernation => WindowsOptimizationProbes.DescribeHibernation(power.Current.S4,
                    power.Current.FilePresent, power.Current.FileType, power.Current.FastStartupAvailable, power.Current.HibernateAllowed,
                    power.Current.ConfiguredSize, power.Current.Enabled == 0),
                _ => OptimizationObservation.Unknown,
            };

        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) =>
            Task.FromResult(WindowsOptimizationPlatform.DescribeDelivery("Lan", "DefaultProvider"));
    }
}
