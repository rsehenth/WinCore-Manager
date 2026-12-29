using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace VisualHarness;

// Uso: VisualHarness --out <pasta> [--size 1160x760] [--scale 1.0] [--tag nome] [--theme Dark|Light] [--pages 0,1,..] [--wait 2500]
internal static partial class Program
{
    private static readonly Dictionary<string, string> Args = new();

    [STAThread]
    private static int Main(string[] argv)
    {
        // Flags sem valor (ex.: --rc3, --background-fixture) coexistem com pares chave valor.
        for (var i = 0; i < argv.Length; i++)
        {
            var key = argv[i].TrimStart('-');
            if (i + 1 < argv.Length && !argv[i + 1].StartsWith('-'))
            {
                Args[key] = argv[i + 1];
                i++;
            }
            else
            {
                Args[key] = "";
            }
        }
        if (Args.TryGetValue("overlay-seed", out var preset)) return OverlayLab.Seed(preset, Args["out"]);
        if (Args.TryGetValue("diagnose", out var diagnosis)) return DiagnosisLab.Run(diagnosis, Args["out"], Args.GetValueOrDefault("language", "pt-BR"),
            Args.TryGetValue("cancel-after", out var after) ? double.Parse(after, System.Globalization.CultureInfo.InvariantCulture) : null, int.Parse(Args.GetValueOrDefault("runs", "1")));
        if (Args.TryGetValue("fixmypc", out var fix))
        {
            Args["out"] = Path.GetFullPath(Args["out"]);
            if (fix is "catalog" or "scenarios" or "simulate") return FixMyPcLab.RunOffline(fix, Args["out"], Args.GetValueOrDefault("language", "pt-BR"));
        }
        if (Args.TryGetValue("overlay-lab", out var lab)) return OverlayLab.Run(lab, Args["out"], Args.ContainsKey("overhead"));
        if (Args.TryGetValue("maintenance-emit", out var rate)) return EmitMaintenanceOutput(int.Parse(rate), int.Parse(Args["seconds"]));
        if (Args.ContainsKey("update-lab")) return RunUpdateLab();
        if (Args.TryGetValue("disk-benchmark", out var count))
            return MeasureDiskScan(int.Parse(count), Args["out"]);
        if (Args.TryGetValue("host-readonly", out var drive))
            return MeasureCandidateHost(drive, Args["out"]);
        if (Args.ContainsKey("telemetry-readonly") || Args.ContainsKey("cpu-temperature-readonly"))
            return ProbeTelemetry(Args["out"], Args.ContainsKey("cpu-temperature-readonly"));
        if (Args.ContainsKey("appcenter-readonly")) return ProbeAppCatalog(Args["out"]).GetAwaiter().GetResult();
        if (Args.ContainsKey("uninstall-readonly")) return ProbeUninstallValidation(Args["out"]);
        if (Args.ContainsKey("appcenter-curated")) return ProbeCuratedAppCenter(Args["out"]);
        if (Args.ContainsKey("rc20-sensors-readonly")) return ProbeRc20Sensors(Args["out"]);
        if (Args.ContainsKey("rc20-temp-probe")) return ProbeUserTemp(Args["out"]);
        if (Args.ContainsKey("rc20-hardware-readonly"))
            return ProbeRc20HardwareAsync(Args["out"]).GetAwaiter().GetResult();
        if (Args.ContainsKey("rc21-tweaks-readonly"))
            return MeasureRc21TweaksHostAsync(Args["out"]).GetAwaiter().GetResult();
        if (Args.ContainsKey("rc22-etapa15-readonly"))
            return ReadEtapa15HostAsync(Args["out"]).GetAwaiter().GetResult();
        if (Args.ContainsKey("rc22-etapa16-readonly"))
            return ReadEtapa16HostAsync(Args["out"]).GetAwaiter().GetResult();
        if (Args.ContainsKey("appcenter-2") || Args.ContainsKey("rc20-applogos") || Args.ContainsKey("rc22-updates-progress") ||
            Args.ContainsKey("stable-1.0.1") || Args.ContainsKey("stable-etapa05") || Args.ContainsKey("etapa04-dns") ||
            Args.ContainsKey("etapa05e-diagnostics") || Args.ContainsKey("etapa06e-design") || Args.ContainsKey("etapa07a") ||
            Args.ContainsKey("etapa07b") || Args.ContainsKey("v111") || Args.ContainsKey("etapa04b") || Args.ContainsKey("etapa02") || Args.ContainsKey("etapa02-116") || Args.ContainsKey("etapa03-04") || Args.ContainsKey("gaming-boost") || Args.ContainsKey("gaming-boost-profile") || Args.ContainsKey("etapa04a") || Args.ContainsKey("network-redesign") || Args.ContainsKey("maintenance-perf") || Args.ContainsKey("maintenance-capture") || Args.ContainsKey("etapa04-apps") || Args.ContainsKey("v119") || Args.ContainsKey("welcome") || Args.ContainsKey("layout"))
            Args["out"] = Path.GetFullPath(Args["out"]);
        if (Args.ContainsKey("rc22-etapa16b-capture") || Args.ContainsKey("rc22-etapa16b-profile"))
        {
            var evidence = Path.GetFullPath(Args["out"]);
            Directory.CreateDirectory(evidence);
            DiagnosticTrace.ConfigureCrashDirectory(evidence);
            App.FatalDialog = message => File.WriteAllText(Path.Combine(evidence, "fatal-dialog.txt"), message);
        }
        var app = new App(services =>
        {
            if (!Args.ContainsKey("functional-nebula") && !Args.ContainsKey("fixmypc"))
                services.AddSingleton<IWinGetService, FixtureWinGet>();
            if (Args.ContainsKey("rc3"))
            {
                services.AddSingleton(_ => new DiskHealthService(_ => Args.ContainsKey("disks-empty")
                    ? new DiskHealthReport(ReadingState.NoReading, []) : Rc3Disks(), TimeProvider.System));
                services.AddSingleton<IResidueQuarantineService>(sp => new ResidueQuarantineService(
                    Path.Combine(Args["out"], "isolated-quarantine"), sp.GetRequiredService<IResidueRegistryReader>(),
                    sp.GetRequiredService<IResidueRegistryWriter>(), sp.GetRequiredService<ResiduePathRules>()));
            }
            if (!Args.ContainsKey("startup-readonly") && !Args.ContainsKey("functional-nebula") && !Args.ContainsKey("fixmypc")) services.AddSingleton<IStartupInventory, FixtureStartup>();
            services.AddSingleton(_ => new WinGetInterruptionStore(Path.Combine(Args["out"], "isolated-receipts"), () => null));
            services.AddSingleton<ISettingsService>(_ =>
            {
                var settings = new SettingsService(Path.Combine(Args["out"], "isolated-settings"), Path.Combine(Args["out"], "isolated-local"));
                if (!Args.ContainsKey("welcome-offer")) settings.Settings.WelcomeBoardVersion = "999.0.0";
                return settings;
            });
            services.AddSingleton<IWindowsStartupRegistration, InMemoryVisualStartupRegistration>();
            if (!Args.ContainsKey("programs-readonly") && !Args.ContainsKey("fixmypc")) services.AddSingleton<IProgramInventoryService, FixturePrograms>();
            if (Args.ContainsKey("background-fixture"))
            {
                services.AddSingleton<IBackgroundAppsPlatform, FixtureBackgroundApps>();
                services.AddSingleton<IProgramInventoryService, FixtureBackgroundPrograms>();
                services.AddSingleton<IStartupInventory, FixtureBackgroundStartup>();
            }
            if (Args.ContainsKey("rc21-tweaks-profile") || Args.ContainsKey("rc21-tweaks-capture"))
                ConfigureRc21Tweaks(services);
            if (Args.ContainsKey("rc22-etapa15-capture"))
                ConfigureEtapa15Capture(services);
            if (Args.ContainsKey("rc22-etapa16-capture") || Args.ContainsKey("rc22-etapa16-profile"))
                ConfigureEtapa16(services);
            if (Args.ContainsKey("rc22-etapa16b-capture") || Args.ContainsKey("rc22-etapa16b-profile"))
                ConfigureEtapa16B(services);
            if (Args.ContainsKey("tweaks-removal-capture")) ConfigureTweaksRemoval(services);
            if (Args.ContainsKey("windows-settings")) ConfigureWindowsSettingsFixtures(services);
            if (Args.ContainsKey("appcenter-2") || Args.ContainsKey("rc20-applogos") || Args.ContainsKey("rc21-appcenter") ||
                Args.ContainsKey("rc22-appcenter") || Args.ContainsKey("stable-1.0.1") || Args.ContainsKey("etapa04-apps")) ConfigureAppCenter2Capture(services);
            if (Args.ContainsKey("nebula") || Args.ContainsKey("rc20-cleanup")) ConfigureNebula(services);
            if (Args.ContainsKey("rc22-cleanup") || Args.ContainsKey("etapa02") || Args.ContainsKey("etapa02-116")) ConfigureRc22Cleanup(services);
            if (Args.ContainsKey("advanced-nebula")) ConfigureAdvancedCapture(services);
            if (Args.ContainsKey("readme")) ConfigureReadmeCapture(services);
            if (Args.ContainsKey("rc20-concurrency") || Args.ContainsKey("rc22-shutdown"))
                ConfigureRc20Concurrency(services);
            if (Args.ContainsKey("rc22-widget") || Args.ContainsKey("rc22-process-monitor"))
                services.AddSingleton<ISensorScheduler, WidgetCaptureSensors>();
            if (Args.ContainsKey("maintenance-capture")) ConfigureMaintenanceCapture(services);
            if (Args.ContainsKey("rc20-uninstaller") || Args.ContainsKey("rc22-etapa19c")) ConfigureRc20Uninstaller(services);
            if (Args.ContainsKey("post-rc24-etapa3")) ConfigurePostRc24Etapa3(services);
            if (Args.ContainsKey("rc27-ownership")) services.AddSingleton<IResidueQuarantineService>(_ => new InMemoryCaptureQuarantine());
            if (Args.ContainsKey("post-rc26-etapa14")) ConfigurePostRc26Etapa14(services);
            if (Args.ContainsKey("rc20-hardware")) ConfigureRc20Hardware(services);
            if (Args.ContainsKey("rc20-sensors")) ConfigureRc20Sensors(services);
            if (Args.ContainsKey("rc22-disk-health")) ConfigureRc22DiskHealth(services);
            if (Args.ContainsKey("rc22-disk-profile")) services.AddSingleton<IDiskHealthProbe>(DiskProbe);
            if (Args.ContainsKey("rc22-updates-progress") || Args.ContainsKey("etapa03b"))
            {
                services.AddSingleton<UpdateProgressFixture>();
                services.AddSingleton<IWinGetService>(sp => sp.GetRequiredService<UpdateProgressFixture>());
            }
            if (Args.ContainsKey("activation-fixture"))
            {
                services.AddSingleton<IWindowsActivationService, FixtureActivation>();
            }
            if (Args.ContainsKey("etapa04-dns")) ConfigureEtapa04Dns(services);
            if (Args.ContainsKey("etapa05e-diagnostics")) ConfigureEtapa05EDiagnostics(services);
            if (Args.ContainsKey("etapa06e-design") || Args.ContainsKey("etapa07a")) ConfigureEtapa06EDesign(services);
            if (Args.ContainsKey("etapa07b")) ConfigureEtapa07B(services);
            if (Args.ContainsKey("network-redesign")) ConfigureEtapa06EDesign(services);
            if (Args.ContainsKey("v111")) ConfigureV111(services);
            if (Args.ContainsKey("maintenance-perf")) ConfigureMaintenancePerf(services);
            if (Args.ContainsKey("etapa04b")) ConfigureEtapa04B(services);
            if (Args.ContainsKey("gaming-boost")) ConfigureGamingBoost(services);
            if (Args.ContainsKey("v119") || Args.ContainsKey("whats-new")) ConfigureV119(services);
            if (Args.ContainsKey("v1110")) ConfigureV1110(services);
            if (Args.ContainsKey("layout")) ConfigureLayoutCapture(services);
            if (Args.GetValueOrDefault("fixmypc") == "page") ConfigureFixMyPcPage(services);
        });
        if (Args.GetValueOrDefault("welcome-offer") == "minimized")
            EventManager.RegisterClassHandler(typeof(MainWindow), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => ((MainWindow)sender).WindowState = WindowState.Minimized));
        app.InitializeComponent();
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
        {
            var exit = 0;
            try { await RunAsync(app); }
            catch (Exception ex)
            {
                exit = 1;
                File.WriteAllText(Path.Combine(Args["out"], "harness-error.txt"), ex.ToString());
            }
            finally { app.ShutdownApplication(exit); }
        }));
        return app.Run();
    }

    private static async Task RunAsync(App app)
    {
        var outDir = Args["out"];
        Directory.CreateDirectory(outDir);
        var size = Args.GetValueOrDefault("size", "1160x760").Split('x');
        var scale = double.Parse(Args.GetValueOrDefault("scale", "1"), System.Globalization.CultureInfo.InvariantCulture);
        var tag = Args.GetValueOrDefault("tag", "shot");
        var wait = int.Parse(Args.GetValueOrDefault("wait", "2500"));
        if (Args.ContainsKey("etapa07a") || Args.ContainsKey("etapa07b") || Args.ContainsKey("v111") || Args.ContainsKey("network-redesign"))
        {
            var startup = System.Diagnostics.Stopwatch.StartNew();
            while (app.MainWindow is not MainWindow && startup.Elapsed < TimeSpan.FromSeconds(20))
                await Task.Delay(50);
        }
        var window = app.MainWindow as MainWindow
            ?? throw new InvalidOperationException("The application did not open its main window.");
        var vm = (MainViewModel)window.DataContext;

        if (Args.ContainsKey("welcome-offer"))
        {
            await CaptureWelcomeOfferAsync(window, (SettingsService)App.Services.GetRequiredService<ISettingsService>(), outDir, scale);
            return;
        }
        if (Args.ContainsKey("fixmypc"))
        {
            await (Args["fixmypc"] switch
            {
                "page" => CaptureFixMyPcPageAsync(window, vm, outDir, scale),
                "open" => FixMyPcLab.MeasurePageAsync(window, outDir, path => Shot((FrameworkElement)window.Content, path, scale)),
                _ => FixMyPcLab.RunRealAsync(window, Args),
            });
            return;
        }
        if (Args.ContainsKey("v1110"))
        {
            await CaptureV1110Async(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("v119"))
        {
            await CaptureV119Async(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("whats-new"))
        {
            await CaptureWhatsNewAsync(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("welcome"))
        {
            await CaptureWelcomeAsync(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("icon-audit"))
        {
            await RunIconAuditAsync(window, vm, outDir);
            return;
        }

        if (Args.TryGetValue("theme", out var theme))
        {
            ApplyTheme(theme);
        }
        if (Args.TryGetValue("language", out var language))
        {
            vm.Settings.SelectedLanguageOption = vm.Settings.Languages.Single(option => option.Code == language);
        }

        window.MinWidth = 0; window.MinHeight = 0;
        window.Width = double.Parse(size[0]); window.Height = double.Parse(size[1]);
        await Settle(300);

        if (Args.ContainsKey("layout"))
        {
            await CaptureLayoutAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("expanded-chart-check"))
        {
            await CaptureExpandedChartsAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa02"))
        {
            await CaptureEtapa02Async(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa02-116"))
        {
            await CaptureEtapa02V116Async(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa03-04"))
        {
            await CaptureEtapa0304Async(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa04a"))
        {
            await CaptureEtapa04ABellAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa04b"))
        {
            await CaptureEtapa04BAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa04-dns"))
        {
            await CaptureEtapa04DnsAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("network-redesign"))
        {
            await CaptureNetworkRedesignAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("maintenance-perf"))
        {
            await RunMaintenancePerfAsync(window, vm, outDir, tag);
            return;
        }

        if (Args.ContainsKey("v111"))
        {
            await CaptureV111Async(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa07b"))
        {
            await CaptureEtapa07BAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa07a"))
        {
            await CaptureEtapa07AAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa06e-design"))
        {
            await CaptureEtapa06EDesignAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("etapa05e-diagnostics"))
        {
            await CaptureEtapa05EDiagnosticsAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("stable-etapa05"))
        {
            await CaptureStableEtapa05Async(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("stable-1.0.1"))
        {
            await CaptureStableEtapa03Etapa04Async(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc27-ownership"))
        {
            await CaptureRc27Ownership(window, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("residue-audit"))
        {
            await CaptureResidueAudit(window, outDir, tag, scale, Args.ContainsKey("full-flow"), Args.ContainsKey("perf"));
            return;
        }

        if (Args.ContainsKey("post-rc26-etapa14"))
        {
            await CapturePostRc26Etapa14Async(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("post-rc22-etapa3"))
        {
            await CapturePostRc22Etapa3Async(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-etapa19c"))
        {
            await CaptureEtapa19CAsync(window, vm, outDir, scale);
            return;
        }

        if (Args.ContainsKey("post-rc23-etapa2"))
        {
            CapturePostRc23Etapa2(outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-startup-update"))
        {
            await CaptureRc22StartupUpdateAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-widget"))
        {
            await CaptureRc22WidgetAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-process-monitor") || Args.ContainsKey("rc22-process-profile"))
        {
            await CaptureRc22ProcessMonitorAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-updates-progress"))
        {
            await CaptureRc22UpdateProgressAsync(window, vm, outDir, tag, scale, Args.ContainsKey("profile"));
            return;
        }

        if (Args.ContainsKey("etapa03b"))
        {
            await CaptureEtapa03BAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-disk-profile"))
        {
            await ProfileRc22DiskHealthAsync(vm, outDir, tag);
            return;
        }

        if (Args.ContainsKey("rc22-disk-health"))
        {
            await CaptureRc22DiskHealthAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-cleanup"))
        {
            await CaptureRc22CleanupAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc21-maintenance"))
        {
            await CaptureRc21MaintenanceAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc21-tweaks-profile"))
        {
            await ProfileRc21TweaksAsync(window, vm, outDir);
            return;
        }
        if (Args.ContainsKey("rc22-etapa15-capture"))
        {
            await CaptureEtapa15Async(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("windows-settings"))
        {
            if (Args.ContainsKey("perf")) await MeasureWindowsSettingsAsync(vm, outDir);
            else await CaptureWindowsSettingsAsync(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("tweaks-removal-capture"))
        {
            await CaptureTweaksRemovalAsync(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("rc22-etapa16-capture"))
        {
            await CaptureEtapa16Async(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("rc22-etapa16-profile"))
        {
            await ProfileEtapa16Async(window, vm, outDir);
            return;
        }
        if (Args.ContainsKey("rc22-etapa16b-capture"))
        {
            await CaptureEtapa16BAsync(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("rc22-etapa16b-profile"))
        {
            await ProfileEtapa16BAsync(window, vm, outDir);
            return;
        }
        if (Args.ContainsKey("rc21-tweaks-capture"))
        {
            await CaptureRc21TweaksAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc21-updater"))
        {
            await CaptureRc21UpdaterAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-appcenter"))
        {
            await CaptureRc22AppCenterAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc21-appcenter"))
        {
            await CaptureRc21AppCenterAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("gaming-boost"))
        {
            await CaptureGamingBoostAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("gaming-boost-profile"))
        {
            await ProfileGamingBoostAsync(vm, outDir);
            return;
        }

        if (Args.ContainsKey("etapa04-apps"))
        {
            await CaptureEtapa04AppsAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc20-applogos"))
        {
            await CaptureRc20AppLogosAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc22-shutdown"))
        {
            await CaptureRc22ShutdownAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc20-concurrency"))
        {
            await CaptureRc20ConcurrencyAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("maintenance-capture"))
        {
            await CaptureMaintenanceAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc20-uninstaller"))
        {
            await CaptureRc20UninstallerAsync(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("post-rc24-etapa3"))
        {
            await CapturePostRc24Etapa3Async(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc20-hardware"))
        {
            await CaptureRc20HardwareAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc20-sensors"))
        {
            await CaptureRc20SensorsAsync(window, vm, outDir, tag, scale);
            return;
        }

        if (Args.ContainsKey("rc20-benchux"))
        {
            await CaptureRc20BenchmarkUxAsync(window, vm, outDir, tag, scale);
            return;
        }

        var items = vm.NavItems.Append(vm.AboutNavItem).ToList();
        if (Args.ContainsKey("gpu-probe"))
        {
            await GpuProbe(outDir);
            return;
        }
        if (Args.ContainsKey("bench-real"))
        {
            await RunRealBenchmark(window, vm, outDir);
            return;
        }
        if (Args.ContainsKey("benchmark"))
        {
            await CaptureBenchmark(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("readme"))
        {
            await CaptureReadme(window, vm, outDir, scale);
            return;
        }
        if (Args.ContainsKey("appcenter-2"))
        {
            await CaptureAppCenter2(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("advanced-nebula"))
        {
            await CaptureAdvanced(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("functional-nebula"))
        {
            await CaptureFunctional(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("nebula"))
        {
            await CaptureNebula(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("telemetry-ui"))
        {
            await CaptureTelemetry(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("rc3"))
        {
            await CaptureRc3(window, vm, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("disk-space"))
        {
            items.Single(item => item.ViewModel is CleanupViewModel).IsSelected = true;
            if (Args.TryGetValue("disk-real", out var folder))
                await CaptureRealDiskSpace(window, folder, outDir, tag, scale);
            else if (Args.ContainsKey("rc20-disk-space"))
                await CaptureRc20DiskSpace(window, outDir, tag, scale);
            else
                await CaptureDiskSpace(window, outDir, tag, scale);
            return;
        }
        if (Args.ContainsKey("background-fixture") || Args.ContainsKey("background-readonly") || Args.ContainsKey("background-probe"))
        {
            await CaptureBackgroundApps(window, vm, outDir, tag, scale);
            return;
        }
        var only = Args.TryGetValue("pages", out var p) ? p.Split(',').Select(int.Parse).ToHashSet() : null;
        for (var i = 0; i < items.Count; i++)
        {
            if (only is not null && !only.Contains(i)) continue;
            items[i].IsSelected = true;
            await Settle(i == 7 ? Math.Max(wait, 6000) : wait);
            if (items[i].ViewModel is SettingsViewModel)
            {
                if (vm.Settings.SelfUpdate.CheckCommand.ExecutionTask is { } check) await check;
                if (Args.ContainsKey("update-settings"))
                {
                    var page = Descendant<WinCoreManager.Views.SettingsPage>(window);
                    var channel = (FrameworkElement)page.FindName("UpdateChannelPicker")!;
                    for (var parent = VisualTreeHelper.GetParent(channel); parent is not null; parent = VisualTreeHelper.GetParent(parent))
                    {
                        if (parent is System.Windows.Controls.Border { DataContext: SelfUpdateViewModel } card)
                        {
                            if (Args["update-settings"] == "available")
                                await PreviewPrereleaseAsync(card, outDir);
                            card.BringIntoView();
                            break;
                        }
                    }
                }
                await Settle(200);
            }
            if (items[i].ViewModel is EssentialsViewModel && vm.Essentials.RefreshCommand.ExecutionTask is { } detection)
            {
                await detection;
                await Settle(100);
                File.WriteAllLines(Path.Combine(outDir, "essentials-readonly.tsv"), vm.Essentials.Results
                    .Select(card => $"{card.App.Id}\t{card.Detection.State}\t{card.Detection.Version}"));
            }
            if (items[i].ViewModel is StartupViewModel && Args.ContainsKey("startup-readonly"))
            {
                if (vm.Startup.RefreshCommand.ExecutionTask is { } scan) await scan;
                await Settle(1500);
                var names = new[] { "Discord", "Steam", "Docker Desktop", "Lightshot", "IDMan", "SecurityHealth" };
                File.WriteAllLines(Path.Combine(outDir, "startup-readonly.tsv"), vm.Startup.Rows
                    .Where(row => names.Contains(row.Name, StringComparer.OrdinalIgnoreCase))
                    .Select(row => $"{row.Name}\t{row.Entry.Source}\t{row.Entry.Status}\t{row.Entry.CanChange}\t{row.Entry.FilePath is not null}"));
            }
            if (items[i].ViewModel is UninstallersViewModel && Args.ContainsKey("programs-readonly"))
            {
                if (vm.Uninstallers.LoadCommand.ExecutionTask is { } load) await load;
                await Settle(1500);
            }
            if (items[i].ViewModel is CleanupViewModel && vm.Cleanup.RefreshCommand.ExecutionTask is { } cleanup)
            {
                await cleanup;
                await Settle(100);
            }
            Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-{i:00}-{Slug(items[i].Title)}.png"), scale);
        }

        if (Args.ContainsKey("dialogs"))
        {
            // Dados SIMULADOS (identificados como tal) apenas para a inspeção visual; nada é executado.
            var request = new WinCoreManager.Models.MaintenanceConfirmationRequest
            {
                Title = "CHKDSK /scan",
                Description = Args.GetValueOrDefault("language") == "en-US" ? "Sample: scan a fixed NTFS drive." : "Exemplo: verificar uma unidade NTFS fixa.",
                CommandText = "chkdsk.exe /scan",
                Effects = Args.GetValueOrDefault("language") == "en-US" ? "Sample dialog for visual validation." : "Diálogo de exemplo para validação visual.",
                TypicalDuration = Args.GetValueOrDefault("language") == "en-US" ? "5 to 20 minutes" : "5 a 20 minutos",
                RequiresElevation = true,
                DriveSelection = true,
                DriveLetters = new[] { "C:", "D:" },
            };
            var dialog = new WinCoreManager.Views.MaintenanceConfirmDialog(request) { Owner = window, Width = 620 };
            dialog.Show();
            await Settle(1200);
            Shot((FrameworkElement)dialog.Content, Path.Combine(outDir, $"{tag}-dialogo-manutencao.png"), scale);
            if (Args.ContainsKey("screen")) PrintWindow(dialog, Path.Combine(outDir, $"{tag}-dialogo-manutencao-janela.png"));
            dialog.Close();
        }

        if (Args.ContainsKey("screen"))
        {
            items[0].IsSelected = true;
            await Settle(1500);
            PrintWindow(window, Path.Combine(outDir, $"{tag}-janela-real.png"));
        }

        if (Args.ContainsKey("sensors"))
        {
            vm.OpenSensors();
            await Settle(8000);
            Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-sensors.png"), scale);
        }
    }

    // Aplica o tema via ThemeService quando existir (reflexão: o baseline roda antes do serviço existir).
    private static void ApplyTheme(string theme)
    {
        var type = typeof(MainWindow).Assembly.GetType("WinCoreManager.Services.ThemeService");
        if (type is null) return;
        var svc = App.Services.GetService(type) ?? throw new InvalidOperationException("ThemeService não registrado");
        var enumType = typeof(MainWindow).Assembly.GetType("WinCoreManager.Models.AppTheme")!;
        type.GetMethod("Apply")!.Invoke(svc, new[] { Enum.Parse(enumType, theme, true) });
        if (Args.ContainsKey("high-contrast"))
        {
            // Visualiza a paleta de Alto Contraste (Tokens.HighContrast) sem alterar o tema do sistema.
            var resources = typeof(MainWindow).Assembly.GetType("WinCoreManager.Services.ThemeResources")!;
            resources.GetMethod("Install")!.Invoke(null, new object[] { System.Windows.Application.Current.Resources, Enum.Parse(enumType, theme, true), true });
        }
    }

    private static async Task Settle(int ms)
    {
        await Task.Delay(ms);
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private sealed class FixtureActivation : IWindowsActivationService
    {
        public Task<WindowsActivationSnapshot> ReadAsync(CancellationToken token = default) =>
            Task.FromResult(new WindowsActivationSnapshot(new("Windows 11 Pro", "Professional", "25H2", "26200.1234"),
                Enum.Parse<WindowsActivationState>(Args["activation-fixture"], ignoreCase: true)));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    private struct RECT { public int Left, Top, Right, Bottom; }

    // Captura a janela real, com a barra de título nativa (DWM), via PrintWindow.
    private static void PrintWindow(Window window, string path)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        GetWindowRect(hwnd, out var r);
        using var bmp = new System.Drawing.Bitmap(r.Right - r.Left, r.Bottom - r.Top);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(hwnd, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static string Slug(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');

    private static void Shot(FrameworkElement el, string path, double scale, Brush? backdrop = null)
    {
        el.UpdateLayout();
        var w = Math.Max(1, (int)Math.Ceiling(el.ActualWidth * scale));
        var h = Math.Max(1, (int)Math.Ceiling(el.ActualHeight * scale));
        var rtb = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(backdrop ?? (Brush)Application.Current.FindResource("WindowBgBrush"), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            var area = new Rect(0, 0, el.ActualWidth, el.ActualHeight);
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, ViewportUnits = BrushMappingMode.Absolute, Viewport = area }, null, area);
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private sealed class FixtureWinGet : IWinGetService
    {
        public string ExecutablePath => @"C:\WindowsApps\winget.exe";
        public WinGetAvailability LastDetection => new() { IsInstalled = true, Version = "1.12.0", ExecutablePath = ExecutablePath };
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastDetection);
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(new WinGetScanResult { Packages = Args.ContainsKey("nebula") ? NebulaPackages() : [] });
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FixtureStartup : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(
            [
                new("fixture-run", "Atlas Notes", "Atlas Labs", StartupSource.UserRun, StartupStatus.Enabled,
                    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"C:\Program Files\Atlas Notes\Atlas.exe", null, null),
                new("fixture-task", "Orchard Sync", "Orchard", StartupSource.ScheduledTask, StartupStatus.Disabled,
                    @"\Orchard\Sync", null, null, null),
            ], []));
    }

    private sealed class FixturePrograms : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(
            [
                new() { Name = "Atlas Notes", Publisher = "Atlas Labs", DisplayVersion = "2.5.1", InstallDate = new DateTime(2026, 11, 23),
                    Kind = ProgramKind.Executable, UninstallString = @"C:\AuditFixtures\NonExistentAtlasUninstaller.exe" },
                new() { Name = "Orchard Sync", Publisher = "Orchard", DisplayVersion = "3.0.0", InstallDate = new DateTime(2026, 2, 18),
                    Kind = ProgramKind.Executable, UninstallString = @"C:\AuditFixtures\NonExistentOrchardUninstaller.exe" },
            ]);
    }
}
