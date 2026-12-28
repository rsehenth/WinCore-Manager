using System.IO;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    /// <summary>Fictitious providers for the Windows settings module: nothing reads or writes this PC's settings.</summary>
    private static void ConfigureWindowsSettingsFixtures(IServiceCollection services)
    {
        var directory = Path.GetFullPath(Path.Combine(Args["out"], "fixtures"));
        services.AddSingleton<ITweakPlatform, SettingsTweaks>();
        services.AddSingleton<ITweakJournal>(_ => new WindowsTweakJournal(Path.Combine(directory, "tweaks")));
        services.AddSingleton<IWindowsTools, SettingsTools>();
        services.AddSingleton<IRestorePointReader, SettingsRestorePoints>();
        services.AddSingleton<IBackgroundAppsJournal>(_ => new WindowsBackgroundAppsJournal(Path.Combine(directory, "apps")));
        services.AddSingleton<IBackgroundAppsPlatform, FixtureBackgroundApps>();
        services.AddSingleton<Etapa15PowerFixture>();
        services.AddSingleton<IHibernationPlatform>(sp => sp.GetRequiredService<Etapa15PowerFixture>());
        services.AddSingleton<IOptimizationPlatform, Etapa15SurfaceFixture>();
        services.AddSingleton(sp => new HibernationService(sp.GetRequiredService<IHibernationPlatform>(),
            new FunctionalStateStore(Path.Combine(directory, "power")), sp.GetRequiredService<IHistoryService>()));
        services.AddSingleton<IMenuShowDelayPlatform, SettingsMenuDelay>();
        services.AddSingleton<IMenuShowDelayStore>(_ => new WindowsMenuShowDelayStore(Path.Combine(directory, "menu")));
        services.AddSingleton<IPrintScreenSnippingPlatform, SettingsPrintScreen>();
        services.AddSingleton<IPrintScreenSnippingStore>(_ => new WindowsPrintScreenSnippingStore(Path.Combine(directory, "printscreen")));
        services.AddSingleton(sp =>
        {
            var model = new PrivacyViewModel(new PrivacyService(new SettingsPrivacy(),
                new FunctionalStateStore(Path.Combine(directory, "privacy-user")),
                new FunctionalStateStore(Path.Combine(directory, "privacy"))),
                readProtection: _ => Task.FromResult(SettingsProtections),
                history: sp.GetRequiredService<IHistoryService>(),
                services: new PrivacyServiceInventory(new SettingsServices(),
                    new FunctionalStateStore(Path.Combine(directory, "services"))))
                .WithControls(new PrivacyControlsService(new SettingsPrivacyControls(),
                    sp.GetRequiredService<OptimizationService>(), shareEnvironment: true));
            model.ConfigureSession();
            return model;
        });
    }

    private static readonly IReadOnlyList<ProtectionReading> SettingsProtections =
    [
        new("defender", ProtectionState.Enabled, "Windows Security Center"),
        new("firewall-domain", ProtectionState.Enabled, "Windows Firewall"),
        new("firewall-private", ProtectionState.Enabled, "Windows Firewall"),
        new("firewall-public", ProtectionState.Disabled, "Windows Firewall"),
        new("smartscreen", ProtectionState.Unknown, "Registry"),
        new("uac", ProtectionState.Enabled, "Registry"),
        new("memory-integrity", ProtectionState.Disabled, "Win32_DeviceGuard"),
    ];

    private sealed class SettingsTweaks : ITweakPlatform
    {
        private static readonly Guid Plan = Guid.Parse("af0f945a-eda2-434b-bf64-b12962295ddb");
        private static readonly Guid Performance = Guid.Parse("2af01b48-c580-475b-9db5-52759dd05ce5");
        public Guid ReadActivePlan() => Plan;
        public bool HasBattery() => true;
        public void Write(TweakAddress address, TweakValue before, TweakValue value) => throw new NotSupportedException();

        public TweakReading Read(TweakAddress address)
        {
            if (address.Setting == TweakSetting.ActivePlan)
                return new(address, TweakService.Label(address.Setting), TweakValue.ForPlan(Plan),
                    [new(TweakValue.ForPlan(Plan), Demo("Balanced", "Equilibrado")),
                     new(TweakValue.ForPlan(Performance), Demo("High performance", "Alto desempenho"))]);
            if (!address.IsTimeout)
                return new(address, TweakService.Label(address.Setting),
                    TweakService.ToggleChoices[address.Setting is TweakSetting.FileExtensions or TweakSetting.PointerShadow ? 0 : 1].Value,
                    [.. TweakService.ToggleChoices]);
            // 17 minutes is a value set outside WinCore, to show how a custom value looks.
            var current = address.Setting == TweakSetting.MonitorAc ? 17u : 15u;
            return new(address, TweakService.Label(address.Setting), new(current * 60),
                [.. new uint[] { 5, 10, 15, 30 }.Append(current).Distinct().Order().Select(minutes => new TweakChoice(new(minutes * 60), $"{minutes} min"))]);
        }
    }

    private sealed class SettingsTools : IWindowsTools
    {
        public bool IsAvailable(WindowsTool tool) => true;
        public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null) => throw new NotSupportedException();
    }

    private sealed class SettingsRestorePoints : IRestorePointReader
    {
        public bool DisabledByPolicy() => false;
        public IReadOnlyList<RawRestorePoint> Read(CancellationToken token = default) => [new("20261123153000.000000-180", "WinCore Manager")];
    }

    private sealed class SettingsMenuDelay : IMenuShowDelayPlatform
    {
        private int _value = 400;
        public string CurrentUserSid() => "S-1-5-21-15";
        public MenuDelayObservation Read() => new(MenuDelayObservation.Classify(_value), true, MenuDelayRegistryKind.String,
            _value.ToString(System.Globalization.CultureInfo.InvariantCulture), _value);
        public void Apply(int milliseconds) => _value = milliseconds;
        public void Restore(MenuDelayBackup backup) => _value = 400;
    }

    private sealed class SettingsPrintScreen : IPrintScreenSnippingPlatform
    {
        private bool _enabled = true;
        public string CurrentUserSid() => "S-1-5-21-15";
        public PrintScreenSnippingObservation Read() => WindowsPrintScreenSnippingPlatform.Classify(26100, true,
            PrintScreenRegistryKind.DWord, _enabled ? 1 : 0);
        public void Apply(bool enabled) => _enabled = enabled;
        public void Restore(PrintScreenSnippingBackup backup) => _enabled = true;
    }

    private sealed class SettingsPrivacy : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => true;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public bool MdmConfigured(PrivacyOption option) => option.Id == "optional-diagnostics";
        public int? Read(PrivacyOption option) => null;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => false;
    }

    private sealed class SettingsPrivacyControls : IPrivacyControlsPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PrivacyControlReading>>(PrivacyControls.Catalog.Select((control, index) =>
                new PrivacyControlReading(control, (index % 5) switch
                {
                    0 => PrivacySignal.On, 1 => PrivacySignal.Off, 2 => PrivacySignal.NotConfigured,
                    3 => PrivacySignal.Managed, _ => PrivacySignal.Unknown,
                })).ToArray());
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) =>
            new(control, PrivacySignal.Unsupported);
        public bool Open(string uri) => false;
    }

    private sealed class SettingsServices : IServiceInventoryPlatform
    {
        // name -> (start type, running): DiagTrack is disabled for the next start and still running.
        private static readonly Dictionary<string, (uint Start, bool Running)> Catalog = new()
        {
            ["DiagTrack"] = (4, true), ["dmwappushservice"] = (3, false), ["RetailDemo"] = (3, false),
            ["MapsBroker"] = (2, false), ["RemoteRegistry"] = (4, false), ["WerSvc"] = (3, false), ["Spooler"] = (2, true),
            ["SysMain"] = (2, true), ["WSearch"] = (2, true), ["XboxGipSvc"] = (3, false), ["XblAuthManager"] = (3, true),
            ["XblGameSave"] = (3, false), ["XboxNetApiSvc"] = (3, false), ["lfsvc"] = (3, true), ["PhoneSvc"] = (3, false),
        };

        public ServiceReading Read(string name) => !Catalog.TryGetValue(name, out var service)
            ? new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown)
            : new(name, service.Running ? ServiceRunState.Running : ServiceRunState.Stopped,
                service.Start switch { 2 => ServiceStartMode.Automatic, 3 => ServiceStartMode.Manual, _ => ServiceStartMode.Disabled });
        public ServiceSnapshot? Query(string name) => Catalog.TryGetValue(name, out var service)
            ? new(0x20, @"%SystemRoot%\System32\svchost.exe -k netsvcs -p", service.Start, false, false) : null;
        public OperationAccess ChangeAccess(string name) => OperationAccess.Available;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public bool? LocalServicePolicy(string name) => false;
    }
}
