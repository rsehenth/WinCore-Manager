using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed class DnsAllProvidersTests
{
    private static DnsCandidate Candidate(string name, string? provider, string address,
        DnsFiltering filtering = DnsFiltering.Unfiltered, DnsProtocol protocol = DnsProtocol.Udp,
        AddressFamily family = AddressFamily.InterNetwork, string? doh = null, string? dot = null,
        DnsCandidateSource source = DnsCandidateSource.Catalog, int? port = null)
    {
        var resolvedPort = port ?? (protocol == DnsProtocol.Dot ? 853 : protocol == DnsProtocol.Doh ? 443 : 53);
        return new DnsCandidate($"{protocol}|{address}|{resolvedPort}|{doh ?? dot}", name, provider, filtering, true,
            protocol, family, address, resolvedPort, doh, dot, source);
    }

    private static DnsCandidateResult Measured(DnsCandidate candidate, double ms = 10, int samples = 10, int losses = 0,
        DnsDiagnosis nxDomain = DnsDiagnosis.Passed, DnsDiagnosis unexpected = DnsDiagnosis.Passed,
        IReadOnlyDictionary<DnsCategory, DnsStatistics>? byCategory = null)
    {
        var attempts = new List<DnsAttemptResult>();
        var categories = new[] { DnsCategory.Cached, DnsCategory.UncachedApproximation, DnsCategory.DotCom };
        for (var index = 0; index < samples; index++)
        {
            var category = categories[index % categories.Length];
            var failed = index < losses;
            attempts.Add(new DnsAttemptResult(category,
                failed ? DnsAttemptStatus.Timeout : DnsAttemptStatus.Success,
                failed ? null : 0, true, false, failed ? null : ms + index));
        }
        var statistics = DnsRanking.Statistics(attempts);
        var categoryStats = attempts.GroupBy(attempt => attempt.Category)
            .ToDictionary(group => group.Key, group => DnsRanking.Statistics(group));
        if (byCategory is not null)
            categoryStats = byCategory.ToDictionary(pair => pair.Key, pair => pair.Value);
        return new DnsCandidateResult(candidate, DnsCandidateState.Measured, statistics, categoryStats,
            DnsDiagnosis.Passed, nxDomain, unexpected, DnsDiagnosis.Passed,
            new DnsConnectionTimings(null, null, 0, null, null),
            new DnsPhaseCounts(samples, samples, samples, losses, 0, 0, 0), attempts);
    }

    private static DnsCandidateResult State(DnsCandidate candidate, DnsCandidateState state, int samples = 10)
    {
        var empty = DnsRanking.Statistics([]);
        return new DnsCandidateResult(candidate, state, empty, new Dictionary<DnsCategory, DnsStatistics>(),
            DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.Inconclusive,
            new DnsConnectionTimings(null, null, 0, null, null),
            new DnsPhaseCounts(samples, 0, 0, 0, 0, samples, 0), []);
    }

    private static DnsBenchmarkPlan Plan(IReadOnlyList<DnsCandidate> candidates, int samples = 10) =>
        new(DnsBenchmarkMode.Quick, 3, null, candidates.ToArray(), samples, samples, 12,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), candidates.Count * 16);

    private static DnsBenchmarkResult BuildResult(IReadOnlyList<DnsCandidate> candidates,
        IReadOnlyList<DnsCandidateResult> results, int samples = 10)
    {
        var plan = Plan(candidates, samples);
        return new DnsBenchmarkResult(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1), results,
            DnsRanking.Build(results, samples), new DnsPhaseCounts(0, 0, 0, 0, 0, 0, 0), null);
    }

    private static DnsBenchmarkResult BuildResult(DnsBenchmarkPlan plan, IReadOnlyList<DnsCandidateResult> results) =>
        new(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1), results,
            DnsRanking.Build(results, plan.SamplesPerCandidate),
            new DnsPhaseCounts(0, 0, 0, 0, 0, 0, 0), null);

    private static (DnsCandidate Preferred, DnsCandidate Alternate) CloudflareIpv4()
    {
        var preferred = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "1.1.1.1");
        var alternate = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "1.0.0.1");
        return (preferred, alternate);
    }

    private static (DnsCandidate Preferred, DnsCandidate Alternate) Quad9Ipv4()
    {
        var preferred = Candidate("Quad9 Secure", "Quad9", "9.9.9.9", DnsFiltering.Security);
        var alternate = Candidate("Quad9 Secure", "Quad9", "149.112.112.112", DnsFiltering.Security);
        return (preferred, alternate);
    }

    [Fact]
    public void Candidate_classification_uses_the_same_eligibility_criteria_as_ranking()
    {
        var good = Candidate("Good", "Good", "192.0.2.1");
        Assert.Equal(DnsCandidateAssessmentKind.Eligible, DnsCandidateClassification.Assess(Measured(good), 10).Kind);

        var lowReliability = DnsCandidateClassification.Assess(Measured(good, losses: 2), 10);
        Assert.Equal(DnsCandidateAssessmentKind.LowReliability, lowReliability.Kind);
        Assert.Equal("Network.Dns.AllProviders.Reason.LowReliability", lowReliability.DetailKey);

        Assert.Equal(DnsCandidateAssessmentKind.InsufficientValidSamples,
            DnsCandidateClassification.Assess(Measured(good, samples: 6), 10).Kind);
        Assert.Equal(DnsCandidateAssessmentKind.InsufficientCompleted,
            DnsCandidateClassification.Assess(Measured(good, samples: 8), 10).Kind);
        Assert.Equal(DnsCandidateAssessmentKind.NxDomainFailed,
            DnsCandidateClassification.Assess(Measured(good, nxDomain: DnsDiagnosis.Failed), 10).Kind);
        Assert.Equal(DnsCandidateAssessmentKind.UnexpectedAnswersFailed,
            DnsCandidateClassification.Assess(Measured(good, unexpected: DnsDiagnosis.Failed), 10).Kind);

        var missingCategory = Measured(good);
        var byCategory = missingCategory.ByCategory.ToDictionary(pair => pair.Key, pair => pair.Value);
        byCategory[DnsCategory.UncachedApproximation] = DnsRanking.Statistics([]);
        Assert.Equal(DnsCandidateAssessmentKind.MissingCategoryMeasurements,
            DnsCandidateClassification.Assess(Measured(good, byCategory: byCategory), 10).Kind);

        Assert.Equal(DnsCandidateAssessmentKind.Pending,
            DnsCandidateClassification.Assess(State(good, DnsCandidateState.Pending), 10).Kind);
        Assert.Equal(DnsCandidateAssessmentKind.FailFast,
            DnsCandidateClassification.Assess(State(good, DnsCandidateState.FailFast), 10).Kind);
        Assert.Equal(DnsCandidateAssessmentKind.LocalIpv6Unavailable,
            DnsCandidateClassification.Assess(State(good, DnsCandidateState.LocalIpv6Unavailable), 10).Kind);
        var control = Candidate("Control", null, "192.0.2.9", source: DnsCandidateSource.Control);
        Assert.Equal(DnsCandidateAssessmentKind.ControlOnly,
            DnsCandidateClassification.Assess(State(control, DnsCandidateState.ControlOnly), 10).Kind);

        foreach (var result in new[]
                 {
                     Measured(good), Measured(good, losses: 2), Measured(good, samples: 6), Measured(good, samples: 8),
                     State(good, DnsCandidateState.Pending), State(good, DnsCandidateState.FailFast),
                     State(good, DnsCandidateState.LocalIpv6Unavailable), State(control, DnsCandidateState.ControlOnly),
                 })
        {
            Assert.Equal(DnsRanking.Eligible(result, 10),
                DnsCandidateClassification.Assess(result, 10).IsEligible);
        }
    }

    [Fact]
    public void Modal_lists_all_recommended_pairs_beyond_five_and_sorts_within_comparable_groups()
    {
        var catalog = new DnsCatalog();
        var planner = new DnsBenchmarkPlanner(catalog, new NetworkAdapterCatalogService(new FakeAdapterProvider()));
        var plan = planner.CreatePlan(new DnsBenchmarkRequest(DnsBenchmarkMode.Quick, IncludeCurrent: false,
            Protocols: [DnsProtocol.Udp])).Plan!;
        var results = plan.Candidates.Select((candidate, index) => Measured(candidate, 5 + index % 11)).ToArray();
        var result = BuildResult(plan, results);
        var vm = new DnsAllProvidersViewModel(result);

        vm.FamilyFilterIndex = 1;
        vm.RecommendationFilterIndex = 1;
        Assert.True(vm.ProviderRows.Count > 5);
        Assert.All(vm.ProviderRows, row => Assert.True(row.IsRecommended));
        Assert.Contains(vm.ProviderRows, row => row.ProviderName == "Cloudflare" &&
            row.PreferredAddress == "1.1.1.1" && row.AlternateAddress == "1.0.0.1");

        vm.RecommendationFilterIndex = 0;
        vm.SortBy("Median");
        var groups = vm.ProviderRows
            .Select(row => (Protocol: row.Protocol, row.Family, row.Filtering, row.MedianMs))
            .ToArray();
        for (var index = 1; index < groups.Length; index++)
        {
            var previous = groups[index - 1];
            var current = groups[index];
            Assert.True(GroupOrder(previous.Protocol, previous.Family, previous.Filtering) <=
                        GroupOrder(current.Protocol, current.Family, current.Filtering));
            if (previous.Protocol == current.Protocol && previous.Family == current.Family &&
                previous.Filtering == current.Filtering)
                Assert.True(previous.MedianMs <= current.MedianMs);
        }
    }

    [Fact]
    public void Modal_shows_ineligible_candidates_reasons_unmeasured_alternates_and_encrypted_endpoints()
    {
        var (cloudflarePreferred, cloudflareAlternate) = CloudflareIpv4();
        var (quad9Preferred, quad9Alternate) = Quad9Ipv4();
        var doh = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "104.16.249.249", protocol: DnsProtocol.Doh,
            doh: "https://cloudflare-dns.com/dns-query");
        var custom = Candidate("Custom DNS", null, "192.0.2.53", filtering: DnsFiltering.Unfiltered,
            source: DnsCandidateSource.Custom);
        var candidates = new[] { cloudflarePreferred, cloudflareAlternate, quad9Preferred, quad9Alternate, doh, custom };
        var results = new[]
        {
            Measured(cloudflarePreferred, 12),
            Measured(doh, 15),
            Measured(custom, 40),
            Measured(cloudflareAlternate, 14),
            Measured(quad9Preferred, 18),
            Measured(quad9Alternate, 20, losses: 2),
        };
        var result = BuildResult(candidates, results);
        var vm = new DnsAllProvidersViewModel(result);

        var cloudflare = Assert.Single(vm.ProviderRows, row => row.Protocol == DnsProtocol.Udp &&
            row.ProviderName == "Cloudflare" && row.Family == AddressFamily.InterNetwork);
        Assert.True(cloudflare.IsRecommended);
        Assert.Equal("1.1.1.1", cloudflare.PreferredAddress);
        Assert.Equal("1.0.0.1", cloudflare.AlternateAddress);

        var quad9 = Assert.Single(vm.ProviderRows, row => row.ProviderName == "Quad9");
        Assert.False(quad9.IsRecommended);
        Assert.Contains(LocalizationService.Current["Network.Dns.AllProviders.Reason.LowReliability"]
            .Split('(')[0].Trim(), quad9.StatusText);
        Assert.Contains(LocalizationService.Current["Network.Dns.AllProviders.Reason.AlternateNotEligible"]
            .Split(':')[0].Trim(), quad9.StatusText);

        var dohRow = Assert.Single(vm.ProviderRows, row => row.Protocol == DnsProtocol.Doh);
        Assert.Null(dohRow.PreferredAddress);
        Assert.Equal(LocalizationService.Current["Network.Dns.AllProviders.NotApplicableDoh"], dohRow.PreferredDisplay);
        Assert.False(dohRow.HasPreferredAddress);
        Assert.Contains(LocalizationService.Current["Network.Dns.AllProviders.Reason.EncryptedProtocol"],
            dohRow.StatusText);
        var dohMeasurement = Assert.Single(vm.MeasurementRows, row => row.Protocol == DnsProtocol.Doh);
        Assert.Equal("104.16.249.249:443", dohMeasurement.AddressText);
        Assert.Equal("https://cloudflare-dns.com/dns-query", dohMeasurement.EndpointText);
        Assert.True(dohMeasurement.IsEncrypted);
        Assert.Null(dohMeasurement.CopyAddress);
        // A measurement is technically eligible; only a pair is recommended for manual Windows configuration.
        var loc = LocalizationService.Current;
        var cloudflareMeasurement = Assert.Single(vm.MeasurementRows, row => row.Protocol == DnsProtocol.Udp &&
            row.AddressText == "1.1.1.1");
        Assert.True(cloudflareMeasurement.IsRecommended);
        Assert.Equal(loc["Network.Dns.AllProviders.InRecommendedPair"], cloudflareMeasurement.StatusText);
        Assert.StartsWith(loc["Network.Dns.AllProviders.Eligible"], cloudflareMeasurement.StatusText);
        Assert.DoesNotContain(loc["Network.Dns.AllProviders.Recommended"], cloudflareMeasurement.StatusText);
        Assert.StartsWith(loc["Network.Dns.AllProviders.Recommended"], cloudflare.StatusText);

        var customRow = Assert.Single(vm.ProviderRows, row => row.ProviderName == "Custom DNS");
        Assert.False(customRow.IsRecommended);
        Assert.Contains(LocalizationService.Current["Network.Dns.AllProviders.Reason.NoOfficialPair"],
            customRow.StatusText);
        Assert.Equal(LocalizationService.Current["Network.Dns.AllProviders.NotMeasured"], customRow.AlternateDisplay);
        Assert.False(customRow.HasAlternateAddress);
    }

    [Fact]
    public void Modal_marks_an_unmeasured_alternate_explicitly()
    {
        var preferred = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "1.1.1.1");
        var result = BuildResult([preferred], [Measured(preferred)]);
        var vm = new DnsAllProvidersViewModel(result);
        var row = Assert.Single(vm.ProviderRows);
        Assert.Equal("1.1.1.1", row.PreferredAddress);
        Assert.Null(row.AlternateAddress);
        Assert.Equal(LocalizationService.Current["Network.Dns.AllProviders.NotMeasured"], row.AlternateDisplay);
        Assert.False(row.HasAlternateAddress);
        Assert.False(row.IsRecommended);
        Assert.Contains(LocalizationService.Current["Network.Dns.AllProviders.Reason.AlternateNotMeasured"], row.StatusText);
    }

    [Fact]
    public void Modal_filters_by_family_policy_recommendation_and_search_and_copies_exact_address()
    {
        var (cfPreferred, cfAlternate) = CloudflareIpv4();
        var cf6Preferred = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "2606:4700:4700::1111",
            family: AddressFamily.InterNetworkV6);
        var cf6Alternate = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "2606:4700:4700::1001",
            family: AddressFamily.InterNetworkV6);
        var (q9Preferred, q9Alternate) = Quad9Ipv4();
        var candidates = new[] { cfPreferred, cfAlternate, cf6Preferred, cf6Alternate, q9Preferred, q9Alternate };
        var results = new[]
        {
            Measured(cfPreferred, 10), Measured(cfAlternate, 11),
            Measured(cf6Preferred, 30), Measured(cf6Alternate, 31),
            Measured(q9Preferred, 20), Measured(q9Alternate, 21, losses: 2),
        };
        var copied = new List<string>();
        var vm = new DnsAllProvidersViewModel(BuildResult(candidates, results), address =>
        {
            copied.Add(address);
            return true;
        });

        vm.FamilyFilterIndex = 1;
        Assert.All(vm.ProviderRows, row => Assert.Equal(AddressFamily.InterNetwork, row.Family));
        Assert.Equal(2, vm.ProviderRows.Count);
        vm.FilteringFilterIndex = 2;
        Assert.Single(vm.ProviderRows);
        Assert.Equal("Quad9", vm.ProviderRows[0].ProviderName);
        vm.FilteringFilterIndex = 0;
        vm.RecommendationFilterIndex = 1;
        Assert.Single(vm.ProviderRows);
        Assert.Equal("Cloudflare", vm.ProviderRows[0].ProviderName);
        vm.SearchQuery = "9.9.9.9";
        Assert.Empty(vm.ProviderRows);
        vm.RecommendationFilterIndex = 0;
        vm.SearchQuery = "9.9.9.9";
        Assert.Single(vm.ProviderRows);
        Assert.Equal("Quad9", vm.ProviderRows[0].ProviderName);

        vm.SearchQuery = string.Empty;
        vm.CopyAddressCommand.Execute("1.1.1.1");
        Assert.Equal(["1.1.1.1"], copied);
        Assert.Equal(LocalizationService.Current["Network.Copied"], vm.FeedbackText);
        vm.CopyAddressCommand.Execute("1.0.0.1");
        Assert.Equal(["1.1.1.1", "1.0.0.1"], copied);
        Assert.All(copied, value => Assert.DoesNotContain(":", value));
    }

    [Fact]
    public async Task Open_all_providers_reuses_existing_results_without_running_a_benchmark()
    {
        var directory = Directory.CreateTempSubdirectory("wincore-dns-modal-vm-");
        try
        {
            var adapters = new NetworkAdapterCatalogService(new FakeAdapterProvider
            {
                Items = [NetworkTestData.Adapter()],
            });
            var catalog = new DnsCatalog();
            var planner = new DnsBenchmarkPlanner(catalog, adapters);
            var gate = new NetworkOperationGate();
            var sockets = new NetworkSocketGate(4);
            var factory = new ThrowingTransportFactory();
            var engine = new DnsBenchmarkEngine(gate, sockets, factory, new FakeNetworkChangeWatcher());
            var history = new DnsBenchmarkHistoryStore(Path.Combine(directory.FullName, "history.json"));
            var reports = new DnsBenchmarkReportStore(directory.FullName);
            var vm = new DnsBenchmarkViewModel(catalog, planner, engine, adapters, gate, history, reports);
            var opened = 0;
            vm.ShowAllProviders = () => opened++;

            Assert.False(vm.CanOpenAllProviders);
            vm.OpenAllProvidersCommand.Execute(null);
            Assert.Equal(0, opened);

            var preferred = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "1.1.1.1");
            var result = BuildResult([preferred], [Measured(preferred)]);
            vm.LoadHistoryRun(DnsHistoryRun.FromResult(result, "Ethernet"));
            Assert.True(vm.CanOpenAllProviders);
            vm.OpenAllProvidersCommand.Execute(null);
            Assert.Equal(1, opened);
            Assert.Equal(0, factory.Opens);
            await Task.CompletedTask;
        }
        finally
        {
            try { directory.Delete(recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public Task Modal_window_regression_filters_copy_themes_languages_and_keyboard_controls() => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.CultureName;
        using var fixture = new WinCoreManager.Tests.DnsPresentationTests.WpfDnsFixture();
        var (cfPreferred, cfAlternate) = CloudflareIpv4();
        var (q9Preferred, q9Alternate) = Quad9Ipv4();
        var doh = Candidate("Cloudflare 1.1.1.1", "Cloudflare", "104.16.249.249", protocol: DnsProtocol.Doh,
            doh: "https://cloudflare-dns.com/dns-query");
        var candidates = new[] { cfPreferred, cfAlternate, q9Preferred, q9Alternate, doh };
        var results = new[]
        {
            Measured(cfPreferred, 10), Measured(cfAlternate, 11),
            Measured(q9Preferred, 18), Measured(q9Alternate, 20, losses: 2),
            Measured(doh, 15),
        };
        fixture.Dns.LoadHistoryRun(DnsHistoryRun.FromResult(BuildResult(candidates, results), "Ethernet"));
        var copied = new List<string>();
        fixture.Dns.CopyText = text => { copied.Add(text); return true; };

        var errors = new List<string>();
        var listener = new ListeningTrace(errors);
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        var window = new DnsAllProvidersWindow(fixture.Dns, null)
        {
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            var providers = Assert.IsType<DataGrid>(window.FindName("ProvidersGrid"));
            var measurements = Assert.IsType<DataGrid>(window.FindName("MeasurementsGrid"));
            Assert.True(providers.EnableRowVirtualization && providers.CanUserResizeColumns);
            Assert.True(measurements.EnableRowVirtualization && measurements.CanUserResizeColumns);
            Assert.NotEmpty(providers.Items);
            Assert.NotEmpty(measurements.Items);
            var headers = Descendants<DataGridColumnHeader>(providers).Where(header => header.Content is string).ToArray();
            Assert.NotEmpty(headers);
            Assert.All(headers, header => Assert.Equal(header.Content, header.ToolTip));
            Assert.Equal(loc["Network.Dns.AllProviders.Tab.Providers"], ((TabItem)((TabControl)window.FindName("ProviderTabs")).Items[0]).Header);
            Assert.Equal(loc["Network.Dns.AllProviders.Title"], window.Title);

            var vm = Assert.IsType<DnsAllProvidersViewModel>(window.DataContext);
            var search = Assert.IsType<SearchField>(window.FindName("ProviderSearch"));
            search.Query = "9.9.9.9";
            window.UpdateLayout();
            Assert.Equal("9.9.9.9", vm.SearchQuery);
            Assert.Single(vm.ProviderRows);
            search.Query = string.Empty;
            window.UpdateLayout();

            var onlyRecommended = Assert.IsType<RadioButton>(window.FindName("OnlyRecommendedRadio"));
            onlyRecommended.IsChecked = true;
            window.UpdateLayout();
            Assert.All(vm.ProviderRows, row => Assert.True(row.IsRecommended));
            Assert.IsType<RadioButton>(window.FindName("AllEvaluatedRadio")).IsChecked = true;
            window.UpdateLayout();

            var copyButton = Descendants<Button>(window).First(button =>
                button.CommandParameter is string address && address == "1.1.1.1");
            Assert.NotNull(copyButton.Command);
            Assert.True(copyButton.Command!.CanExecute(copyButton.CommandParameter));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(copyButton)));
            copyButton.Command.Execute(copyButton.CommandParameter);
            Assert.Equal(["1.1.1.1"], copied);

            var family = Assert.IsType<ComboBox>(window.FindName("FamilyFilter"));
            family.SelectedIndex = 1;
            window.UpdateLayout();
            Assert.All(vm.ProviderRows, row => Assert.Equal(AddressFamily.InterNetwork, row.Family));
            family.SelectedIndex = 0;
            window.UpdateLayout();

            foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish })
            {
                loc.Apply(language);
                foreach (var (theme, highContrast) in new[]
                         {
                             (AppTheme.Light, false), (AppTheme.Dark, false), (AppTheme.Light, true),
                         })
                {
                    ThemeResources.Install(Application.Current.Resources, theme, highContrast: highContrast);
                    window.UpdateLayout();
                    Assert.Equal(loc["Network.Dns.AllProviders.Title"], window.Title);
                    Assert.Contains(loc["Network.Dns.AllProviders.ProvidersNote"],
                        Descendants<TextBlock>(window).Select(text => text.Text));
                }
            }
            Assert.DoesNotContain(errors, error => error.Contains("BindingExpression path error", StringComparison.Ordinal));
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Off;
            window.Close();
            loc.Apply(previous);
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
        return Task.CompletedTask;
    });

    private static int GroupOrder(DnsProtocol protocol, AddressFamily family, DnsFiltering filtering) =>
        ((int)protocol * 100) + ((family == AddressFamily.InterNetwork ? 0 : 1) * 10) + (int)filtering;

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class ThrowingTransportFactory : IDnsTransportFactory
    {
        public int Opens { get; private set; }
        public IDnsTransport Open(DnsCandidate candidate)
        {
            Opens++;
            throw new InvalidOperationException("No benchmark transport should be opened.");
        }
    }

    private sealed class ListeningTrace(List<string> messages) : TraceListener
    {
        public override void Write(string? message)
        {
            if (!string.IsNullOrEmpty(message)) lock (messages) messages.Add(message);
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) lock (messages) messages.Add(message);
        }
    }
}
