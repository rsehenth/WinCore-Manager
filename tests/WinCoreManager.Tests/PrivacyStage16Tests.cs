using System.Globalization;
using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class PrivacyStage16Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.Privacy16." + Guid.NewGuid().ToString("N"));
    private static PrivacyControl Control(string id) => PrivacyControls.Catalog.Single(control => control.Id == id);
    private static PrivacyOption Policy(string id) => PrivacyService.Options.Single(option => option.Id == id);

    [Fact]
    public void Catalog_contains_the_17_requested_controls_once_and_tips_are_restore_only()
    {
        Assert.Equal(17, PrivacyControls.Catalog.Count - 2);
        Assert.Equal(PrivacyControls.Catalog.Count, PrivacyControls.Catalog.Select(control => control.Id).Distinct().Count());
        Assert.All(PrivacyService.Options, option => Assert.Contains(PrivacyControls.Catalog, control => control.Id == option.Id));
        Assert.True(Policy("windows-tips").RestoreOnly);
        Assert.Equal(OptimizationCatalog.DeliveryOptimization.Settings(26100), PrivacyControls.Destination(PrivacyDestination.Delivery, 26100));
        Assert.Equal("ms-settings:privacy-general", PrivacyControls.Destination(PrivacyDestination.General, 19045));
        Assert.Equal("ms-settings:privacy", PrivacyControls.Destination(PrivacyDestination.General, 26100));
        Assert.DoesNotContain(PrivacyService.Options, option => option.Id is "recall" or "clipboard-history" or "delivery-optimization"
            or "location" or "microphone" or "camera" or "notifications" or "web-search" or "activity-history");
    }

    [Theory]
    [InlineData(16298, true, true, false)]
    [InlineData(16299, true, true, true)]
    [InlineData(26100, true, false, false)]
    [InlineData(26100, false, true, false)]
    public void Cloud_policy_requires_documented_client_edition_and_build(int build, bool client, bool adminSku, bool expected) =>
        Assert.Equal(expected, WindowsPrivacyPlatform.SupportsPolicy(Policy("cloud-search"), new(build, client, adminSku, true)));

    [Fact]
    public async Task Legacy_inking_receipt_remains_restorable_on_a_build_that_cannot_apply_a_new_policy()
    {
        const string id = "writing-personalization";
        var option = Policy(id);
        var fixture = new RegistryFixture { Build = 14393 };
        Assert.True(WindowsPrivacyPlatform.SupportsPolicy(option, new(fixture.Build, true, true, true)));
        Assert.False(WindowsPrivacyPlatform.CanApplyOnBuild(option, fixture.Build));
        var service = Service(fixture);
        Assert.False((await service.ReadAsync(default)).Single(row => row.Option.Id == id).CanApply);
        Assert.Equal(PrivacyChangeStatus.Unavailable, await service.ChangeAsync(id, false, Accept, default));
        var store = new FunctionalStateStore(Path.Combine(_root, "machine"));
        using (store.Lock()) store.Save(id, new { Version = 1, Id = id, Before = (int?)null, After = 0 });
        fixture.Values[id] = 0;
        Assert.True((await service.ReadAsync(default)).Single(row => row.Option.Id == id).CanUndo);
        Assert.Equal(PrivacyChangeStatus.Undone, await service.ChangeAsync(id, true, Accept, default));
        Assert.Equal(1, fixture.Writes);
    }

    [Theory]
    [InlineData(22631, 6000, false)]
    [InlineData(26100, 3914, false)]
    [InlineData(26100, 3915, true)]
    [InlineData(26200, 0, true)]
    public void Recall_build_only_permits_a_probe(int build, int revision, bool expected) =>
        Assert.Equal(expected, PrivacyControls.Compatible(Control("recall"), new(build, true, true, true, revision)));

    [Theory]
    [InlineData(19045, 3995, true)]
    [InlineData(19045, 3996, false)]
    [InlineData(22631, 3085, false)]
    [InlineData(26100, 3915, false)]
    public void Activity_sync_guidance_accounts_for_servicing(int build, int revision, bool expected) =>
        Assert.Equal(expected, WindowsPrivacyControls.HasLegacyActivitySync(new(build, true, true, true, revision)));

    [Theory]
    [InlineData(null, false, null, null, "Unknown", "RecallComponentUnknown", "RecallConsentUnknown")]
    [InlineData(3, false, null, null, "Unavailable", "RecallComponentAbsent", "RecallConsentUnknown")]
    [InlineData(2, false, null, null, "Partial", "RecallComponentDisabled", "RecallConsentUnknown")]
    [InlineData(1, false, null, null, "Partial", "RecallComponentEnabled", "RecallConsentUnknown")]
    [InlineData(1, true, null, 1, "Managed", "RecallComponentEnabled", "RecallSavingForbidden")]
    [InlineData(1, true, 1, 0, "Managed", "RecallComponentEnabled", "RecallSavingPermitted")]
    [InlineData(1, true, 0, null, "Managed", "RecallComponentEnabled", "RecallDisallowed")]
    public void Recall_distinguishes_component_from_policy_and_consent(int? component, bool managed, int? enable, int? save,
        string expected, string componentText, string policyText)
    {
        var result = WindowsPrivacyControls.DescribeRecall(Control("recall"), component, managed, enable, save);
        Assert.Equal(expected, result.State.ToString());
        Assert.Equal(componentText, result.DetailKey);
        Assert.Equal(policyText, result.AdditionalDetailKey);
    }

    [Theory]
    [InlineData(19045)]
    [InlineData(26100)]
    public async Task Native_actions_validate_session_and_capability_without_enumerating_apps_or_content(int build)
    {
        var platform = new NativeFixture();
        platform.Current = platform.Current with { Build = build };
        var service = new PrivacyControlsService(platform, new OptimizationService(platform));
        Assert.True(service.Open(Control("camera"), PrivacyDestination.Camera));
        Assert.False(service.Open(Control("camera"), PrivacyDestination.Microphone));
        Assert.True(service.Open(Control("notifications"), PrivacyDestination.AppNotifications));
        Assert.False(service.Open(Control("notifications"), PrivacyDestination.Notifications));
        Assert.True(service.Open(Control("windows-tips"), PrivacyDestination.Notifications));
        Assert.Equal(["ms-settings:privacy-webcam", "ms-settings:privacy-notifications", "ms-settings:notifications"], platform.Opened);
        platform.Current = platform.Current with { DesktopMatches = false };
        Assert.False(service.Open(Control("location"), PrivacyDestination.Location));
        Assert.False(service.Open(Control("windows-tips"), PrivacyDestination.Notifications));
        platform.Current = platform.Current with { Build = 26100 };
        Assert.Equal(PrivacySignal.Unavailable, (await service.ReadDetailAsync(Control("recall"), default)).State);
        Assert.Equal(0, platform.RecallCalls);
        platform.Current = platform.Current with { DesktopMatches = true, Build = 22631 };
        Assert.Equal(PrivacySignal.Unsupported, (await service.ReadDetailAsync(Control("recall"), default)).State);
        Assert.Equal(0, platform.RecallCalls);
    }

    [Fact]
    public async Task Delivery_probe_is_explicit_shared_and_cancelable()
    {
        var platform = new NativeFixture();
        var service = new PrivacyControlsService(platform, new OptimizationService(platform));
        await service.ReadAsync(default);
        Assert.Equal(0, platform.DeliveryCalls);
        using var cancellation = new CancellationTokenSource();
        var pending = service.ReadDetailAsync(Control("delivery-optimization"), cancellation.Token);
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, platform.DeliveryCalls);
        Assert.Equal(0, platform.Active);
    }

    [Fact]
    public async Task Restriction_restores_original_absence_and_will_not_use_a_different_user_receipt()
    {
        var policy = new RegistryFixture();
        var service = Service(policy);
        const string id = "cloud-search";
        Assert.True((await service.ReadAsync(default)).Single(row => row.Option.Id == id).CanApply);
        Assert.Equal(PrivacyChangeStatus.Applied, await service.ChangeAsync(id, false, Accept, default));
        Assert.Equal(0, policy.Values[id]);
        Assert.Contains(policy.Owner, File.ReadAllText(Path.Combine(_root, "machine", id + ".json")), StringComparison.Ordinal);
        policy.Owner = "S-1-5-21-17";
        Assert.False((await service.ReadAsync(default)).Single(row => row.Option.Id == id).CanUndo);
        Assert.Equal(PrivacyChangeStatus.Conflict, await service.ChangeAsync(id, true, Accept, default));
        policy.Owner = "S-1-5-21-16";
        Assert.Equal(PrivacyChangeStatus.Undone, await service.ChangeAsync(id, true, Accept, default));
        Assert.False(policy.Values.ContainsKey(id));
        Assert.False(File.Exists(Path.Combine(_root, "machine", id + ".json")));
    }

    [Fact]
    public async Task Unknown_kind_access_denied_and_existing_values_are_preserved()
    {
        var policy = new RegistryFixture();
        var service = Service(policy);
        const string id = "cloud-search";
        policy.Values[id] = "0";
        Assert.Equal(PrivacyPolicyState.Unavailable, (await service.ReadAsync(default)).Single(row => row.Option.Id == id).State);
        Assert.Equal(PrivacyChangeStatus.Failed, await service.ChangeAsync(id, false, Accept, default));
        Assert.Equal("0", policy.Values[id]);
        policy.Values[id] = 1;
        Assert.Equal(PrivacyChangeStatus.Conflict, await service.ChangeAsync(id, false, Accept, default));
        Assert.Equal(1, policy.Values[id]);
        policy.AccessState = OperationAccess.WrongUser;
        policy.Reads = 0;
        Assert.All(await service.ReadAsync(default), row => Assert.False(row.CanApply || row.CanUndo));
        Assert.Equal(0, policy.Reads);
        policy.AccessState = OperationAccess.RequiresElevation;
        Assert.Equal(PrivacyChangeStatus.Unavailable, await service.ChangeAsync(id, false, Accept, default));
        Assert.Equal(PrivacyChangeStatus.Cancelled, await service.ChangeAsync(id, false, (_, _) => false, default));
        Assert.Equal(0, policy.Writes);
    }

    [Fact]
    public async Task Partial_write_and_later_policy_keep_the_original_receipt()
    {
        var policy = new RegistryFixture { InterruptAfterWrite = true };
        var service = Service(policy);
        const string id = "cloud-search";
        Assert.Equal(PrivacyChangeStatus.Unconfirmed, await service.ChangeAsync(id, false, Accept, default));
        var receipt = Path.Combine(_root, "machine", id + ".json");
        Assert.True(File.Exists(receipt));
        policy.InterruptAfterWrite = false;
        policy.Mdm = id;
        Assert.Equal(PrivacyChangeStatus.Unavailable, await service.ChangeAsync(id, true, Accept, default));
        policy.Mdm = null;
        policy.Values[id] = 1;
        Assert.Equal(PrivacyChangeStatus.Conflict, await service.ChangeAsync(id, true, Accept, default));
        Assert.True(File.Exists(receipt));
        Assert.Equal(1, policy.Values[id]);
    }

    [Fact]
    public async Task Competing_user_diagnostics_policy_blocks_device_write_and_keeps_its_origin()
    {
        var policy = new RegistryFixture { Competing = "optional-diagnostics" };
        var service = Service(policy);
        var reading = (await service.ReadAsync(default)).Single(row => row.Option.Id == "optional-diagnostics");
        Assert.Equal(PrivacyPolicyState.ConfiguredExternally, reading.State);
        Assert.Equal(PrivacyOrigin.Policy, reading.Origin);
        Assert.False(reading.CanApply);
        Assert.Equal(PrivacyChangeStatus.Unavailable, await service.ChangeAsync(reading.Option.Id, false, Accept, default));
        Assert.Equal(0, policy.Writes);
    }

    [Fact]
    public async Task Existing_version_one_tips_receipt_can_restore_but_cannot_create_a_duplicate()
    {
        var policy = new RegistryFixture();
        var service = Service(policy);
        var store = new FunctionalStateStore(Path.Combine(_root, "machine"));
        const string id = "windows-tips";
        using (store.Lock()) store.Save(id, new { Version = 1, Id = id, Before = (int?)null, After = 1 });
        policy.Values[id] = 1;
        Assert.Equal(PrivacyChangeStatus.Undone, await service.ChangeAsync(id, true, Accept, default));
        Assert.Equal(PrivacyChangeStatus.Unavailable, await service.ChangeAsync(id, false, Accept, default));
        Assert.Equal(1, policy.Writes);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Every_control_and_native_destination_has_localized_text(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var resources = LocalizationService.Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        foreach (var control in PrivacyControls.Catalog)
        {
            foreach (var field in new[] { "Name", "Description", "Impact" })
                Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy16.{field}.{control.Id}")));
            foreach (var destination in control.Destinations)
                Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy16.Native.{destination}")));
        }
    }

    private PrivacyService Service(RegistryFixture fixture) => new(fixture, new FunctionalStateStore(Path.Combine(_root, "user")),
        new FunctionalStateStore(Path.Combine(_root, "machine")));

    private static bool Accept(PrivacyOption option, bool undo) => true;

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class RegistryFixture : IPrivacyPlatform
    {
        internal readonly Dictionary<string, object> Values = new(StringComparer.Ordinal);
        internal string Owner = "S-1-5-21-16";
        internal int Build = 26100;
        internal OperationAccess AccessState = OperationAccess.Available;
        internal string? Mdm;
        internal string? Competing;
        internal int Reads;
        internal int Writes;
        internal bool InterruptAfterWrite;
        public string UserSid() => Owner;
        public bool SupportsNewPolicy(PrivacyOption option) => WindowsPrivacyPlatform.CanApplyOnBuild(option, Build);
        public OperationAccess Access(PrivacyOption option) => AccessState;
        public bool CanWrite(PrivacyOption option) => AccessState == OperationAccess.Available;
        public bool MdmConfigured(PrivacyOption option) => Mdm == option.Id;
        public bool CompetingPolicy(PrivacyOption option) => Competing == option.Id;
        public int? Read(PrivacyOption option)
        {
            Reads++;
            return Values.GetValueOrDefault(option.Id) switch
            {
                null => null,
                int value => value,
                _ => throw new InvalidDataException("Expected DWORD."),
            };
        }
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired)
        {
            if (Read(option) != expected) return false;
            Writes++;
            if (desired is { } value) Values[option.Id] = value;
            else Values.Remove(option.Id);
            if (InterruptAfterWrite) throw new UnauthorizedAccessException();
            return true;
        }
    }

    private sealed class NativeFixture : IPrivacyControlsPlatform, IOptimizationPlatform
    {
        internal OptimizationEnvironment Current = new(26100, true, true, true, 3915);
        internal readonly List<string> Opened = [];
        internal int RecallCalls;
        internal int DeliveryCalls;
        internal int Active;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public OptimizationEnvironment Environment() => Current;
        public bool Open(string uri) { Opened.Add(uri); return true; }
        public Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PrivacyControlReading>>([]);
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token)
        { RecallCalls++; return new(control, PrivacySignal.Partial); }
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public async Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token)
        {
            DeliveryCalls++;
            Active++;
            Started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Active--; }
            return OptimizationObservation.Unavailable;
        }
    }
}
