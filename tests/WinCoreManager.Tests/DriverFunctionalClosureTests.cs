using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

[CollectionDefinition(DriverLocalizationCollection.Name, DisableParallelization = true)]
public sealed class DriverLocalizationCollection
{
    public const string Name = "Driver download localization";
}

[Collection(DriverLocalizationCollection.Name)]
public sealed class DriverFunctionalClosureTests : IDisposable
{
    // DownloadText reads the current process-wide culture, while Source always uses pt-BR.
    private readonly string _previousLanguage = LocalizationService.Current.CultureName;

    public DriverFunctionalClosureTests() => LocalizationService.Current.Apply(LocalizationService.Portuguese);

    public void Dispose() => LocalizationService.Current.Apply(_previousLanguage);

    private static readonly InstalledDriver Device = new("device-1", "Adapter", "Maker", "Provider", "1", "oem1.inf", "HW1", true, "Signer");
    private static readonly DriverCandidate Candidate = new(Guid.NewGuid(), 7, "Adapter 2.0.0", "Maker", "Provider",
        "HW1", "2.0.0", null, DriverRebootBehavior.MayRequire);
    private static DriverSearch Scan(params DriverCandidate[] candidates) => new(candidates, false, false, OfficialWindowsUpdate: true);
    private static DriverIdentity Identity(DriverCandidate candidate) => new(candidate.Id, candidate.Revision);

    [Fact]
    public Task First_open_reads_only_inventory_and_a_requested_search_reaches_the_controlled_executor() =>
        WpfTestThread.Run(async () =>
        {
            var root = Directory.CreateTempSubdirectory("wincore-driver-open-");
            using var wua = new ManualResetEventSlim();
            var operations = new InstallationFixture(true, false, true) { WaitForSearch = wua };
            var model = new DriversViewModel(new DriverUpdateService(operations, root.FullName, controlledInstallation: operations));
            var view = new DriversView { DataContext = model.Presentation };
            var window = new Window { Content = view, Width = 1050, Height = 740, ShowInTaskbar = false };
            try
            {
                window.Show();
                model.Open();
                await model.ReadInventoryCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(model.InventoryRead);
                // Abrir a aba não consulta o Windows Update; só o botão o faz.
                Assert.Null(model.SearchUpdatesCommand.ExecutionTask);
                Assert.False(model.IsSearchingUpdates);
                Assert.True(model.Presentation.SearchPending);
                model.Presentation.SearchCommand.Execute(null);
                Assert.True(model.IsSearchingUpdates);
                Assert.Null(model.Search);
                wua.Set();
                await model.SearchUpdatesCommand.ExecutionTask!;
                var completedSearch = model.Search;
                model.Open();
                Assert.Same(completedSearch, model.Search);
                var offer = Assert.Single(model.Presentation.Updates);
                Assert.True(offer.CanSelect);
                offer.IsSelected = true;
                model.ConfirmInstall = plan => Assert.Single(plan.Candidates) == Candidate;
                Assert.True(model.Presentation.InstallCommand.CanExecute(null));
                await model.Presentation.InstallCommand.ExecuteAsync(null);
                Assert.Equal(DriverInstallState.Succeeded, Assert.Single(model.LastInstall!.Items).State);
                Assert.Equal("oem1.inf", Assert.Single(model.LastBackup!.Exported));
                Assert.Equal(Candidate.Version, Assert.Single(model.Installed).Version);
                Assert.Equal(["revalidate", "backup", "restore", "download", "install"], operations.Calls);
            }
            finally
            {
                wua.Set();
                window.Close();
                root.Delete(recursive: true);
            }
        });

    [Fact]
    public void Optional_offers_are_not_bulk_selected_and_disconnected_devices_and_downgrades_have_distinct_reasons()
    {
        var optional = Candidate with { Optional = true };
        var model = new DriversViewModel(new DriverUpdateService(new ReadPlatform(), ""));
        model.Installed = [Device];
        model.InventoryRead = true;
        model.Search = Scan(optional);
        var row = Assert.Single(model.Presentation.Updates);
        Assert.False(model.Presentation.CanSelectAll);
        Assert.NotNull(row.SelectionReason);
        row.IsSelected = true;
        Assert.True(row.IsSelected);
        Assert.Equal("Drivers.SelectionNoDevicePresent",
            DriverUpdateService.EligibilityRestriction(optional, [Device with { Present = false }]));
        Assert.Equal("Drivers.SelectionNoDeviceMatch", DriverUpdateService.EligibilityRestriction(optional, []));
        Assert.Equal("Drivers.SelectionOlder",
            DriverUpdateService.EligibilityRestriction(optional, [Device with { Version = "3.0" }]));
        Assert.Equal("Drivers.SelectionIncompatible",
            DriverUpdateService.EligibilityRestriction(optional with { DeviceClass = "Ports" }, [Device with { DeviceClass = "DiskDrive" }]));
    }

    [Fact]
    public void Exact_plan_declines_stale_revision_and_exposes_conservative_impact()
    {
        var scan = Scan(Candidate, Candidate with { Revision = 8 });
        var plan = DriverUpdateService.PrepareExact(scan, [Identity(Candidate)], [Device]);
        Assert.Equal(7, Assert.Single(plan.Candidates).Revision);
        Assert.Equal("oem1.inf", Assert.Single(plan.BackupEligibleInf));
        Assert.True(plan.ImpactVerified);
        Assert.True(plan.ExecutorEnabled);
        Assert.False(DriverUpdateService.PrepareExact(scan with { Partial = true }, [Identity(Candidate)], [Device]).ExecutorEnabled);
        Assert.Throws<ArgumentException>(() => DriverUpdateService.PrepareExact(scan, [new(Candidate.Id, 9)], [Device]));
        Assert.Throws<ArgumentException>(() => DriverUpdateService.PrepareExact(scan, [Identity(Candidate), new(Candidate.Id, 8)], [Device]));
        Assert.False(DriverUpdateService.PrepareExact(scan with { Partial = true }, [Identity(Candidate)], [Device]).ImpactVerified);
        Assert.False(DriverUpdateService.PrepareExact(scan with { OfficialWindowsUpdate = false }, [Identity(Candidate)], [Device]).ImpactVerified);
        Assert.False(DriverUpdateService.PrepareExact(scan, [Identity(Candidate)], []).ImpactVerified);
        Assert.False(DriverUpdateService.PrepareExact(scan, [Identity(Candidate)], [Device with { Present = false }]).ExecutorEnabled);
        Assert.False(DriverUpdateService.PrepareExact(Scan(Candidate with { OfferedForInstallation = false }),
            [Identity(Candidate)], [Device]).ExecutorEnabled);
    }

    [Fact]
    public void A_present_device_without_an_installed_driver_keeps_its_offer_selectable()
    {
        // Port of drivers.py _devices_for: the eligibility basis is the PRESENT device list, not only
        // devices that already carry a driver (Win32_PnPSignedDriver misses driver-less devices).
        var presentOnly = new InstalledDriver("USB\\VID_0E8D&PID_0003", "MediaTek USB Port", "", "", "", "", "",
            null, null, true, "USB\\VID_0E8D&PID_0003\nUSB\\CLASS_FF");
        var offer = Candidate with { HardwareId = "usb\\vid_0e8d&pid_0003" };
        Assert.True(DriverUpdateService.Matches(offer, presentOnly));
        Assert.True(DriverUpdateService.IsEligible(offer, [presentOnly]));
        Assert.False(DriverUpdateService.IsEligible(offer, [presentOnly with { Present = false }]));
        Assert.False(DriverUpdateService.IsEligible(offer, []));
        Assert.True(DriverUpdateService.IsEligible(Candidate, [Device])); // dispositivo com driver continua elegível
    }

    [Fact]
    public void A_restricted_offer_keeps_its_exact_reason_and_is_never_eligible()
    {
        var restricted = Candidate with { OfferedForInstallation = false, Restriction = DriverInstallDetail.UnattendedUnsupported };
        Assert.False(restricted.OfferedForInstallation);
        Assert.False(DriverUpdateService.IsEligible(restricted, [Device]));
        Assert.True(DriverUpdateService.IsEligible(Candidate with { Restriction = null }, [Device]));
    }

    [Fact]
    public async Task Offline_and_non_machine_services_cannot_access_the_native_installer()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var service = new DriverUpdateService(new WindowsDriverPlatform(false), root);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallAsync(null!, _ => throw new Xunit.Sdk.XunitException("Unexpected confirmation"), CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => new WindowsDriverPlatform(online: false).InstallOfficial(Guid.NewGuid(), Candidate,
            () => throw new Xunit.Sdk.XunitException("Unexpected impact review"),
            () => throw new Xunit.Sdk.XunitException("Unexpected protection preparation"),
            () => throw new Xunit.Sdk.XunitException("Unexpected native checkpoint"), null, CancellationToken.None));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Changed_impact_and_declined_confirmation_never_execute_or_create_history()
    {
        using var fixture = new Fixture();
        var plan = fixture.Plan;
        var calls = 0;
        Assert.Null(fixture.Run(plan, [Device with { Version = "3" }], _ => { calls++; return true; }));
        Assert.Null(fixture.Run(plan, [Device], _ => { calls++; return false; }));
        Assert.Equal(1, calls);
        Assert.Empty(fixture.Executor.Read());
    }

    [Fact]
    public void Reboot_and_cancel_leave_remaining_updates_unstarted_and_survive_reopen()
    {
        using var fixture = new Fixture();
        var other = Candidate with { Id = Guid.NewGuid() };
        var plan = DriverUpdateService.PrepareExact(Scan(Candidate, other), [Identity(Candidate), Identity(other)], [Device]);
        using var cancellation = new CancellationTokenSource();
        var report = fixture.Run(plan, [Device], _ => true, (execution, candidate, checkpoint, _) =>
        {
            checkpoint();
            cancellation.Cancel();
            return new(Identity(candidate), candidate.Title, DriverInstallState.Succeeded, 2, 0, true);
        }, cancellation.Token)!;
        Assert.Collection(report.Items,
            first => { Assert.Equal(DriverInstallState.Succeeded, first.State); Assert.True(first.RestartRequired); },
            second => Assert.Equal(DriverInstallState.NotStarted, second.State));
        Assert.Equal(report.OperationId, Assert.Single(fixture.Reopen().Read()).OperationId);
    }

    [Fact]
    public void Interruption_is_persisted_and_exact_WUA_history_resolves_without_duplicates()
    {
        using var fixture = new Fixture();
        Assert.Throws<InvalidOperationException>(() => fixture.Run(fixture.Plan, [Device], _ => true,
            (_, _, checkpoint, _) => { checkpoint(); throw new InvalidOperationException("Lost native result"); }));
        var attempt = Assert.Single(fixture.Reopen().Read());
        Assert.Equal(DriverInstallState.Installing, Assert.Single(attempt.Items).State);
        var related = new DriverHistoryEntry(Candidate.Id, Candidate.Revision, Candidate.Title, DateTime.UtcNow, 1, 2, 0,
            DriverInstallExecutor.ClientId(attempt.OperationId), OfficialWindowsUpdate: true);
        var unrelated = related with { ClientApplicationId = "AutomaticUpdates" };
        var wrongRevision = related with { Revision = Candidate.Revision + 1 };
        var merged = DriverInstallExecutor.MergeHistory([related, unrelated, wrongRevision, related], [attempt]);
        Assert.Equal(3, merged.Count);
        Assert.Contains(merged, row => row.ExecutionState == DriverInstallState.Partial &&
            row.Detail == DriverInstallDetail.VersionUnconfirmed && row.Revision == Candidate.Revision);
        Assert.Contains(merged, row => row == unrelated);
        Assert.Contains(merged, row => row == wrongRevision);
        Assert.Single(DriverInstallExecutor.MergeHistory([related with { Operation = 2 },
            related with { OfficialWindowsUpdate = false }, related with { Date = attempt.StartedAt.AddMinutes(-5) }], [attempt]),
            row => row.ExecutionState == DriverInstallState.Installing);

        var blocked = fixture.Run(fixture.Plan, [Device], _ => true)!;
        Assert.Equal(Guid.Empty, blocked.OperationId);
        Assert.Equal(DriverInstallDetail.PreviousAttemptUnresolved, Assert.Single(blocked.Items).Detail);
        var next = fixture.Executor.Run(fixture.Plan, [Device], _ => true,
            (_, candidate, _, _) => DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.RestartPending),
            () => [related], CancellationToken.None)!;
        Assert.NotEqual(Guid.Empty, next.OperationId);
        Assert.Equal(DriverInstallState.Partial, Assert.Single(fixture.Reopen().Read()
            .Single(row => row.OperationId == attempt.OperationId).Items).State);
    }

    [Fact]
    public async Task Driver_refresh_failure_clears_previous_inventory_plan_and_last_search()
    {
        var platform = new ReadPlatform();
        var model = new ViewModels.DriversViewModel(new DriverUpdateService(platform, ""));
        await model.Presentation.ReadInventoryCommand.ExecuteAsync(null);
        await model.Presentation.SearchCommand.ExecuteAsync(null);
        Assert.Single(model.Presentation.Updates).IsSelected = true;
        model.Presentation.PrepareCommand.Execute(null);
        Assert.NotNull(model.Plan);
        Assert.NotNull(model.LastSearchAt);

        platform.Fail = true;
        await model.Presentation.ReadInventoryCommand.ExecuteAsync(null);
        Assert.Empty(model.Installed);
        Assert.False(model.InventoryRead);
        Assert.Null(model.Plan);
        Assert.False(model.Presentation.PrepareCommand.CanExecute(null));
        await model.Presentation.SearchCommand.ExecuteAsync(null);
        Assert.Null(model.LastSearchAt);
        Assert.Equal("SearchFailed", model.Error);
    }

    [Fact]
    public void Native_trust_failure_is_not_projected_as_an_install_success()
    {
        const int trustFailure = unchecked((int)0x800B0109);
        Assert.Equal(DriverInstallState.TrustRejected, WindowsDriverPlatform.ClassifyResult(4, trustFailure));
        Assert.Equal(DriverInstallState.TrustRejected, WindowsDriverPlatform.ClassifyResult(2, trustFailure));
        Assert.Equal(DriverInstallState.Cancelled, WindowsDriverPlatform.ClassifyResult(5, 0));
        Assert.Equal(DriverInstallState.Partial, WindowsDriverPlatform.ClassifyResult(3, 0));
        Assert.Equal(DriverInstallState.Indeterminate, WindowsDriverPlatform.ClassifyResult(1, 0));
    }

    [Theory]
    [InlineData(true, false, true, DriverInstallState.Succeeded, null)]
    [InlineData(false, true, true, DriverInstallState.Partial, DriverInstallDetail.VerificationAfterRestart)]
    [InlineData(false, false, true, DriverInstallState.Partial, DriverInstallDetail.VersionUnconfirmed)]
    [InlineData(false, false, false, DriverInstallState.Rejected, DriverInstallDetail.BackupFailed)]
    public async Task Selected_install_runs_the_real_coordinator_with_controlled_Windows_operations(bool applied,
        bool reboot, bool exportWorks, DriverInstallState expected, DriverInstallDetail? detail)
    {
        var root = Directory.CreateTempSubdirectory("wincore-driver-install-");
        try
        {
            var operations = new InstallationFixture(applied, reboot, exportWorks);
            var service = new DriverUpdateService(operations, root.FullName, controlledInstallation: operations);
            var inventory = await service.InventoryAsync(default);
            var scan = await service.SearchAsync(default);
            var plan = DriverUpdateService.PrepareExact(scan, [Identity(Candidate)], inventory);
            Assert.Null(await service.InstallAsync(plan, _ => false, default));
            Assert.Empty(operations.Calls);
            DriverBackup? backup = null;
            var confirmations = 0;
            var progress = new ProgressSink();
            var attempt = await service.InstallAsync(plan, selection =>
            {
                confirmations++;
                Assert.Equal(Identity(Candidate), Identity(Assert.Single(selection.Candidates)));
                return true;
            }, default, progress, value => backup = value);
            Assert.Equal(1, confirmations);
            Assert.NotNull(attempt);
            Assert.NotNull(backup);
            var item = Assert.Single(attempt.Items);
            Assert.Equal(expected, item.State);
            Assert.Equal(detail, item.Detail);
            Assert.Equal(exportWorks ? new[] { "revalidate", "backup", "restore", "download", "install" }
                : new[] { "revalidate", "backup" }, operations.Calls.ToArray());
            var entry = Assert.Single((await service.ReadHistorySnapshotAsync(default)).Entries);
            Assert.Equal(expected, entry.ExecutionState);
            Assert.Equal(exportWorks ? reboot : (bool?)null, entry.RestartRequired);
            if (exportWorks)
            {
                Assert.True(entry.RestoreRequested);
                Assert.Equal("oem1.inf", Assert.Single(backup.Exported));
                Assert.Contains(progress.Values, value => value is { Phase: DriverInstallPhase.Installing, Percentage: 65 });
                Assert.Contains(progress.Values, value => value.Phase == DriverInstallPhase.Verifying);
            }
            else Assert.Equal("oem1.inf", Assert.Single(backup.Failed));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task Standard_UI_passes_only_confirmed_versions_to_the_administrator_handoff()
    {
        var operations = new InstallationFixture(false, false, true) { Access = OperationAccess.RequiresElevation };
        var model = new ViewModels.DriversViewModel(new DriverUpdateService(
            operations, "", controlledInstallation: operations));
        var handoffs = new List<DriverIdentity>();
        model.Presentation.RequestAdministratorInstall = selection =>
        {
            handoffs.AddRange(selection);
            return Task.CompletedTask;
        };
        model.ConfirmInstall = _ => false;
        await model.Presentation.ReadInventoryCommand.ExecuteAsync(null);
        await model.Presentation.SearchCommand.ExecuteAsync(null);
        Assert.Single(model.Presentation.Updates).IsSelected = true;
        Assert.True(model.Presentation.InstallCommand.CanExecute(null));
        await model.Presentation.InstallCommand.ExecuteAsync(null);
        Assert.Empty(handoffs);
        model.ConfirmInstall = _ => true;
        await model.Presentation.InstallCommand.ExecuteAsync(null);
        Assert.Equal(Identity(Candidate), Assert.Single(handoffs));
        Assert.Empty(operations.Calls);
    }

    [Fact]
    public async Task An_offer_for_a_disconnected_device_shows_the_reason_and_no_download()
    {
        var platform = new DownloadPlatform();
        var model = new DriversViewModel(new DriverUpdateService(platform, ""));
        model.Installed = [Device with { Present = false }];
        model.InventoryRead = true;
        model.Search = Scan(Candidate);
        var row = Assert.Single(model.Presentation.Updates);
        // Instalação e download exigem o dispositivo presente: baixar para o cache sem
        // possibilidade de instalação não é ofertado; o motivo fica explícito na linha.
        Assert.False(row.Eligible);
        Assert.False(row.CanSelect);
        Assert.Equal(LocalizationService.Source("Drivers.SelectionNoDevicePresent"), row.SelectionReason);
        Assert.False(model.Presentation.InstallCommand.CanExecute(null));
        Assert.False(row.ShowDownloadAction);
        Assert.False(row.CanDownloadNow);
        Assert.Null(row.DownloadText);
        Assert.False(model.Presentation.DownloadCommand.CanExecute(row));

        await model.Presentation.DownloadCommand.ExecuteAsync(row);

        Assert.Empty(platform.Requests); // o provedor nunca é chamado
        Assert.Null(row.DownloadText);
        Assert.Null(model.Error);
        Assert.Null(model.Plan);
        Assert.Null(model.LastInstall);
    }

    [Fact]
    public async Task A_present_eligible_device_downloads_and_reports_the_cached_state()
    {
        var platform = new DownloadPlatform();
        var model = new DriversViewModel(new DriverUpdateService(platform, ""));
        model.Installed = [Device];
        model.InventoryRead = true;
        model.Search = Scan(Candidate);
        var row = Assert.Single(model.Presentation.Updates);
        Assert.True(row.Eligible);
        Assert.True(row.CanSelect);
        Assert.True(row.ShowDownloadAction);
        Assert.True(row.CanDownloadNow);

        await model.Presentation.DownloadCommand.ExecuteAsync(row);

        Assert.Equal([Candidate], platform.Requests);
        Assert.Equal(LocalizationService.Source("Drivers.DownloadCached"), row.DownloadText);
        Assert.False(row.CanDownloadNow);
    }

    [Fact]
    public void Download_progress_shows_indeterminate_until_a_real_percentage_arrives()
    {
        var model = new DriversViewModel(new DriverUpdateService(new DownloadPlatform(), ""));
        Assert.True(model.Presentation.IsWorkIndeterminate);

        // 0% da API do Windows Update não é progresso confiável: permanece indeterminado.
        model.InstallProgress = new(Candidate.Title, DriverInstallPhase.Downloading, 0);
        Assert.True(model.Presentation.IsWorkIndeterminate);
        Assert.Equal(0, model.Presentation.WorkPercentage);
        Assert.DoesNotContain("0%", model.Presentation.WorkText, StringComparison.Ordinal);

        model.InstallProgress = new(Candidate.Title, DriverInstallPhase.Downloading, 40);
        Assert.False(model.Presentation.IsWorkIndeterminate);
        Assert.Equal(40, model.Presentation.WorkPercentage);
        Assert.Contains("40", model.Presentation.WorkText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_download_reports_the_windows_error_code_on_the_row()
    {
        var platform = new DownloadPlatform { Outcome = DriverDownloadOutcome.Failed };
        var model = new DriversViewModel(new DriverUpdateService(platform, ""));
        model.Installed = [Device];
        model.InventoryRead = true;
        model.Search = Scan(Candidate);
        var row = Assert.Single(model.Presentation.Updates);

        await model.Presentation.DownloadCommand.ExecuteAsync(row);

        Assert.Equal("DownloadFailed", model.Error);
        // O estado final carrega o código do Windows (HRESULT), sem mensagem genérica solta.
        Assert.Equal(LocalizationService.Current.Format("Drivers.DownloadFailedCode",
            LocalizationService.Source("Drivers.DownloadFailed"), "80244018"), row.DownloadText);
        Assert.True(row.CanDownloadNow);
    }

    [Theory]
    [InlineData(DriverDownloadOutcome.Failed, "DownloadFailed")]
    [InlineData(DriverDownloadOutcome.PolicyBlocked, "ManagedPolicy")]
    [InlineData(DriverDownloadOutcome.IdentityMismatch, null)]
    [InlineData(DriverDownloadOutcome.NotApplicable, null)]
    [InlineData(DriverDownloadOutcome.AccessDenied, null)]
    [InlineData(DriverDownloadOutcome.EulaRequired, null)]
    public async Task Download_outcomes_are_reported_on_the_row_and_in_the_banner(DriverDownloadOutcome outcome, string? error)
    {
        var platform = new DownloadPlatform { Outcome = outcome };
        var model = new DriversViewModel(new DriverUpdateService(platform, ""));
        model.Installed = [Device];
        model.InventoryRead = true;
        model.Search = Scan(Candidate);
        var row = Assert.Single(model.Presentation.Updates);

        await model.Presentation.DownloadCommand.ExecuteAsync(row);

        Assert.Equal(error, model.Error);
        // A falha traz o código do Windows (HRESULT) na própria linha; os demais, o estado.
        Assert.Equal(outcome is DriverDownloadOutcome.Failed
            ? LocalizationService.Current.Format("Drivers.DownloadFailedCode",
                LocalizationService.Source("Drivers.DownloadFailed"), "80244018")
            : LocalizationService.Source(DownloadKey(outcome)), row.DownloadText);
        // Só falha e cancelamento podem ser tentados novamente.
        Assert.Equal(outcome is DriverDownloadOutcome.Failed, row.CanDownloadNow);
    }

    [Fact]
    public async Task A_cancelled_download_reports_cancellation_and_stays_retryable()
    {
        var platform = new DownloadPlatform { Gate = new ManualResetEventSlim(false) };
        var model = new DriversViewModel(new DriverUpdateService(platform, ""));
        model.Installed = [Device];
        model.InventoryRead = true;
        model.Search = Scan(Candidate);
        var row = Assert.Single(model.Presentation.Updates);
        var download = model.Presentation.DownloadCommand.ExecuteAsync(row);
        Assert.True(platform.Gate!.Wait(TimeSpan.FromSeconds(5)));
        model.Presentation.CancelCommand.Execute(null);
        await download.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("DriverCancelled", model.Error);
        Assert.Equal(LocalizationService.Source(DownloadKey(DriverDownloadOutcome.Cancelled)), row.DownloadText);
        Assert.True(row.CanDownloadNow);
        Assert.True(row.CanSelect); // dispositivo presente: a seleção de instalação permanece disponível
    }

    [Fact]
    public async Task Cancellation_keeps_the_download_busy_until_the_provider_finishes()
    {
        using var started = new ManualResetEventSlim();
        using var abortRequested = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var platform = new DownloadPlatform { Gate = started, AbortRequested = abortRequested, FinishAbort = finish };
        var service = new DriverUpdateService(platform, "");
        var download = service.DownloadAsync(Candidate, cancellation.Token);

        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            cancellation.Cancel();
            Assert.True(abortRequested.Wait(TimeSpan.FromSeconds(5)));
            Assert.NotSame(download, await Task.WhenAny(download, Task.Delay(250)));
        }
        finally
        {
            cancellation.Cancel();
            finish.Set();
            await download.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(DriverDownloadOutcome.Cancelled, (await download).Outcome);
    }

    [Fact]
    public void Download_rules_follow_the_offer_not_the_device_presence()
    {
        Assert.True(DriverUpdateService.IsDownloadable(Candidate));
        // Restrições exclusivas de instalação não impedem o download; as da própria oferta impedem.
        Assert.True(DriverUpdateService.IsDownloadable(Candidate with { Restriction = DriverInstallDetail.UnattendedUnsupported }));
        Assert.False(DriverUpdateService.IsDownloadable(Candidate with { Restriction = DriverInstallDetail.NotApplicable }));
        Assert.False(DriverUpdateService.IsDownloadable(Candidate with { HardwareId = "" }));
        Assert.False(DriverUpdateService.IsDownloadable(Candidate with { SignatureVerified = false }));
        Assert.False(DriverUpdateService.IsDownloadable(Candidate with { Id = Guid.Empty }));
    }

    [Fact]
    public async Task Download_without_native_capability_or_offline_stays_unavailable()
    {
        var model = new DriversViewModel(new DriverUpdateService(new ReadPlatform(), ""));
        model.InventoryRead = true;
        model.Search = Scan(Candidate);
        var row = Assert.Single(model.Presentation.Updates);
        Assert.False(row.ShowDownloadAction);
        Assert.Null(row.DownloadText);
        Assert.False(model.Presentation.DownloadCommand.CanExecute(row));
        await model.Presentation.DownloadCommand.ExecuteAsync(row);
        Assert.Null(row.DownloadText);
        Assert.Null(model.Error);

        var offline = await new DriverUpdateService(new WindowsDriverPlatform(false), "")
            .DownloadAsync(Candidate, CancellationToken.None);
        Assert.Equal(DriverDownloadOutcome.NotApplicable, offline.Outcome);
    }

    [Fact]
    public async Task Download_in_a_standard_session_explains_the_access_requirement_without_calling_the_provider()
    {
        var platform = new DownloadPlatform { DownloadAccess = OperationAccess.RequiresElevation };
        var service = new DriverUpdateService(platform, "");
        var model = new DriversViewModel(service) { Search = Scan(Candidate) };
        model.Installed = [Device];
        model.InventoryRead = true;
        var row = Assert.Single(model.Presentation.Updates);

        Assert.True(row.ShowDownloadAction);
        Assert.False(row.CanDownloadNow);
        Assert.Equal(LocalizationService.Source("Drivers.DownloadAccessDenied"), row.DownloadText);
        Assert.Equal(DriverDownloadOutcome.AccessDenied, (await service.DownloadAsync(Candidate, CancellationToken.None)).Outcome);
        Assert.Empty(platform.Requests);
    }

    private static string DownloadKey(DriverDownloadOutcome outcome) => outcome switch
    {
        DriverDownloadOutcome.Succeeded => "Drivers.DownloadCached",
        DriverDownloadOutcome.Failed => "Drivers.DownloadFailed",
        DriverDownloadOutcome.Cancelled => "Drivers.DownloadCancelled",
        DriverDownloadOutcome.IdentityMismatch => "Drivers.DownloadChanged",
        DriverDownloadOutcome.NotApplicable => "Drivers.DownloadRestricted",
        DriverDownloadOutcome.PolicyBlocked => "Drivers.DownloadPolicy",
        DriverDownloadOutcome.AccessDenied => "Drivers.DownloadAccessDenied",
        DriverDownloadOutcome.EulaRequired => "Drivers.DownloadEulaRequired",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    private sealed class ProgressSink : IProgress<DriverInstallProgress>
    {
        internal List<DriverInstallProgress> Values { get; } = [];
        public void Report(DriverInstallProgress value) => Values.Add(value);
    }

    private sealed class InstallationFixture(bool applied, bool reboot, bool exportWorks) : IDriverPlatform, IDriverInstallation
    {
        internal List<string> Calls { get; } = [];
        internal ManualResetEventSlim? WaitForSearch { get; init; }
        private bool _installed;
        public OperationAccess Access { get; init; } = OperationAccess.Available;
        public bool CanExport => true;
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) =>
            [_installed && applied ? Device with { Version = Candidate.Version!, Inf = "oem2.inf" } : Device];
        public DriverSearch Search(CancellationToken token)
        {
            WaitForSearch?.Wait(token);
            return Scan(Candidate);
        }
        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token)
        {
            Calls.Add("backup");
            if (exportWorks) File.WriteAllText(Path.Combine(directory, inf), "fixture");
            return Task.FromResult(exportWorks);
        }
        public bool PrepareRecovery(CancellationToken token)
        {
            Calls.Add("restore");
            return true;
        }
        public DriverInstallItem InstallOfficial(Guid operation, DriverCandidate candidate, Func<bool> sameImpact,
            Func<DriverInstallDetail?> prepareProtection, Action checkpoint, IProgress<DriverInstallProgress>? progress,
            CancellationToken token)
        {
            Assert.NotEqual(Guid.Empty, operation);
            Assert.Equal(Candidate, candidate);
            Calls.Add("revalidate");
            Assert.True(sameImpact());
            if (prepareProtection() is { } rejected)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, rejected);
            Calls.Add("download");
            Assert.True(sameImpact());
            checkpoint();
            Calls.Add("install");
            progress?.Report(new(candidate.Title, DriverInstallPhase.Installing, 65));
            _installed = true;
            return new(Identity(candidate), candidate.Title, DriverInstallState.Succeeded, 2, 0, reboot);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("wincore-driver-closure-").FullName;
        internal DriverInstallExecutor Executor => Reopen();
        internal DriverInstallExecutor Reopen() => new(new FunctionalStateStore(_root));
        internal DriverInstallPlan Plan => DriverUpdateService.PrepareExact(Scan(Candidate), [Identity(Candidate)], [Device]);

        internal DriverInstallAttempt? Run(DriverInstallPlan plan, IReadOnlyList<InstalledDriver> inventory,
            Func<DriverInstallPlan, bool> confirm, DriverInstallStep? execute = null, CancellationToken token = default) =>
            Executor.Run(plan, inventory, confirm, execute ??
                ((_, _, _, _) => throw new Xunit.Sdk.XunitException("Unexpected native execution")), () => [], token);

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class DownloadPlatform : IDriverPlatform, IDriverDownload
    {
        internal DriverDownloadOutcome Outcome { get; init; } = DriverDownloadOutcome.Succeeded;
        internal ManualResetEventSlim? Gate { get; init; }
        internal ManualResetEventSlim? AbortRequested { get; init; }
        internal ManualResetEventSlim? FinishAbort { get; init; }
        internal List<DriverCandidate> Requests { get; } = [];
        public bool CanExport => true;
        public OperationAccess DownloadAccess { get; init; } = OperationAccess.Available;
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) => [Device];
        public DriverSearch Search(CancellationToken token) => Scan(Candidate);
        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token) => Task.FromResult(false);

        public DriverDownloadResult DownloadOfficial(DriverCandidate candidate, IProgress<DriverInstallProgress>? progress,
            CancellationToken token)
        {
            Requests.Add(candidate);
            progress?.Report(new(candidate.Title, DriverInstallPhase.Downloading, 40));
            if (Gate is { } gate)
            {
                gate.Set();
                while (!token.IsCancellationRequested) Thread.Sleep(10);
                AbortRequested?.Set();
                FinishAbort?.Wait(TimeSpan.FromSeconds(10));
                token.ThrowIfCancellationRequested();
            }
            return new(candidate.Id, candidate.Revision, candidate.Title, Outcome,
                Outcome is DriverDownloadOutcome.Failed ? unchecked((int)0x80244018) : 0);
        }
    }

    private sealed class ReadPlatform : IDriverPlatform
    {
        public bool CanExport => true;
        internal bool Fail { get; set; }
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) => Fail ? throw new IOException() : [Device];
        public DriverSearch Search(CancellationToken token) => Fail ? throw new IOException() : Scan(Candidate);
        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token) => throw new NotSupportedException();
    }
}
