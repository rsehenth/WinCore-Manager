using WinCoreManager.Services.Functional;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests;

public class PrivacyServiceInventoryTests
{
    [Fact]
    public void Production_privacy_writes_remain_blocked_until_policy_precedence_is_validated()
    {
        var platform = new WindowsPrivacyPlatform();
        foreach (var option in PrivacyService.Options)
        {
            Assert.Equal(OperationAccess.NotHomologated, platform.Access(option));
            Assert.False(platform.CanWrite(option));
            Assert.False(platform.CompareExchange(option, null, WindowsPrivacyPlatform.RestrictedValue(option)));
            Assert.False(platform.CompareExchange(option, WindowsPrivacyPlatform.RestrictedValue(option), null));
        }
    }

    [Fact]
    public void Unvalidated_privacy_setting_does_not_offer_apply_or_undo()
    {
        var reading = new PrivacyReading(PrivacyService.Options[0], PrivacyPolicyState.Unconfigured, false, false)
        { Access = OperationAccess.NotHomologated };
        var setting = new PrivacySetting(reading, false);
        Assert.False(setting.ShowSwitch);
        Assert.False(setting.ShowUndo);
        Assert.False(string.IsNullOrWhiteSpace(setting.UnavailableReason));
    }

    [Fact]
    public async Task Inventory_preserves_distinct_running_and_startup_states_and_unavailable_services()
    {
        var fake = new FakeInventory();
        var rows = await new PrivacyServiceInventory(fake).ReadAsync(CancellationToken.None);
        Assert.Equal(16, rows.Count);
        Assert.Equal(16, fake.Names.Distinct().Count());
        Assert.Contains(rows, x => x.Name == "Spooler" && x.State == ServiceRunState.Stopped && x.StartMode == ServiceStartMode.AutomaticDelayed);
        Assert.Contains(rows, x => x.Name == "WSearch" && x.State == ServiceRunState.Running && x.StartMode == ServiceStartMode.Manual);
        Assert.Contains(rows, x => x.Name == "DiagTrack" && x.StartMode == ServiceStartMode.Disabled);
        Assert.Contains(rows, x => x.Name == "XboxNetApiSvc" && x.State == ServiceRunState.Unavailable);
        Assert.Equal(4, rows.Count(x => x.Name.StartsWith("Xbox") || x.Name.StartsWith("Xbl")));
    }

    [Fact]
    public async Task Inventory_honors_cancellation_before_accessing_the_provider()
    {
        var fake = new FakeInventory();
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PrivacyServiceInventory(fake).ReadAsync(source.Token));
        Assert.Empty(fake.Names);
    }

    [Fact]
    public void Privacy_reading_does_not_claim_a_policy_proves_effective_behavior()
    {
        var setting = new PrivacySetting(new PrivacyReading(new PrivacyOption("advertising-id", true, 14393), PrivacyPolicyState.Restricted, false, true), false);
        Assert.Contains("desconhecido", setting.Observed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Privacy_readings_keep_management_evidence_separate_from_local_preference_and_policy()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WinCore-privacy-read-" + Guid.NewGuid().ToString("N"));
        var platform = new AuthorityFixture();
        var service = new PrivacyService(platform, new FunctionalStateStore(root), new FunctionalStateStore(root));

        var rows = await service.ReadAsync(CancellationToken.None);

        Assert.Equal(7, rows.Count);
        Assert.All(rows, row => Assert.Equal(ManagementAuthority.Organization, row.Authority));
        Assert.All(rows, row => Assert.Equal(PrivacyPolicyState.Unconfigured, row.State));
        Assert.Equal(PrivacyPreference.FeedbackDaily, rows.Single(row => row.Option.Id == "feedback-requests").Preference);
        Assert.All(rows.Where(row => row.Option.Id != "feedback-requests"), row => Assert.Equal(PrivacyPreference.Unknown, row.Preference));
    }

    [Fact]
    public void Filters_do_not_treat_stopped_as_disabled()
    {
        var manual = new ServiceReading("WSearch", ServiceRunState.Stopped, ServiceStartMode.Manual);
        var disabled = new ServiceReading("DiagTrack", ServiceRunState.Running, ServiceStartMode.Disabled);
        Assert.True(PrivacyPresentation.MatchesFilter(manual, 2));
        Assert.False(PrivacyPresentation.MatchesFilter(manual, 3));
        Assert.True(PrivacyPresentation.MatchesFilter(disabled, 1));
        Assert.True(PrivacyPresentation.MatchesFilter(disabled, 3));
        Assert.False(PrivacyPresentation.MatchesFilter(disabled, 4));
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Every_service_has_translated_name_and_description(string language)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
        var resources = WinCoreManager.Localization.LocalizationService.Resources.GetResourceSet(culture, true, false);
        Assert.NotNull(resources);
        foreach (var name in PrivacyServiceInventory.Catalog)
        {
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.Service.{name}.Name")));
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.Service.{name}.Description")));
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.Service.{name}.ReadOnlyReason")));
        }
        foreach (ServiceRunState state in Enum.GetValues<ServiceRunState>())
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.ServiceState.{state}")));
        foreach (ServiceStartMode mode in Enum.GetValues<ServiceStartMode>())
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.ServiceStart.{mode}")));
        foreach (PrivacyPreference preference in Enum.GetValues<PrivacyPreference>())
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.Preference.{preference}")));
        foreach (ManagementAuthority authority in Enum.GetValues<ManagementAuthority>())
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"Privacy.Management.{authority}")));
    }

    [Theory]
    [InlineData(0, 2, 0, false, 0, false, 0)]
    [InlineData(0, 3, 0, false, 0, false, 1)]
    [InlineData(0, 2, 0, true, 0, false, 1)]
    [InlineData(0, 2, 0, false, 0, true, 1)]
    [InlineData(5, 0, 0, false, 0, false, 2)]
    [InlineData(0, 2, -1, false, 0, false, 2)]
    [InlineData(0, 2, 1, false, 0, false, 2)]
    [InlineData(0, 2, 0, false, -1, false, 2)]
    public void Management_authority_requires_all_probes(int domainResult, int join, int aadResult, bool aad, int mdmResult, bool mdm, int expected)
        => Assert.Equal((ManagementAuthority)expected, new ManagementEvidence(domainResult, join, aadResult, aad, mdmResult, mdm).Authority);

    [Fact]
    public void Feedback_preference_does_not_turn_absent_or_partial_configuration_into_never()
    {
        Assert.Equal(PrivacyPreference.FeedbackAutomatic, WindowsPrivacyPlatform.InterpretFeedbackPreference(null, null));
        Assert.Equal(PrivacyPreference.FeedbackNever, WindowsPrivacyPlatform.InterpretFeedbackPreference(0, 0));
        Assert.Equal(PrivacyPreference.FeedbackOther, WindowsPrivacyPlatform.InterpretFeedbackPreference(null, 0));
        Assert.Equal(PrivacyPreference.FeedbackOther, WindowsPrivacyPlatform.InterpretFeedbackPreference(1, 0));
    }

    [Theory]
    [InlineData(100000000L, null, PrivacyPreference.FeedbackAlways)]
    [InlineData(864000000000L, 1, PrivacyPreference.FeedbackDaily)]
    [InlineData(6048000000000L, 1, PrivacyPreference.FeedbackWeekly)]
    [InlineData(864000000000L, null, PrivacyPreference.FeedbackOther)]
    [InlineData(6048000000000L, 0, PrivacyPreference.FeedbackOther)]
    [InlineData(-1L, 1, PrivacyPreference.FeedbackOther)]
    public void Feedback_preference_only_interprets_documented_combinations(long period, int? count, PrivacyPreference expected)
        => Assert.Equal(expected, WindowsPrivacyPlatform.InterpretFeedbackPreference(period, count));

    private sealed class FakeInventory : IServiceInventoryPlatform
    {
        public List<string> Names { get; } = [];
        public ServiceReading Read(string name)
        {
            Names.Add(name);
            return name switch
            {
                "Spooler" => new(name, ServiceRunState.Stopped, ServiceStartMode.AutomaticDelayed),
                "WSearch" => new(name, ServiceRunState.Running, ServiceStartMode.Manual),
                "DiagTrack" => new(name, ServiceRunState.Stopped, ServiceStartMode.Disabled),
                _ => new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown),
            };
        }
    }

    private sealed class AuthorityFixture : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => false;
        public int? Read(PrivacyOption option) => null;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => false;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Organization;
        public PrivacyPreference ReadPreference(PrivacyOption option) => option.Id == "feedback-requests"
            ? PrivacyPreference.FeedbackDaily : PrivacyPreference.Unknown;
    }
}
