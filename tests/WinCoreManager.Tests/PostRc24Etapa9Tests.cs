using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>RC.25 · Etapa 9: A1 (decimal formatting per culture), M1 (indeterminate elevated result) and B1.</summary>
public sealed class PostRc24Etapa9Tests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Pt = LocalizationService.SourceCulture;

    // ---- A1 ----

    [Theory]
    [InlineData(999)]
    [InlineData(1024)]
    [InlineData(12_340_000)]
    [InlineData(123_450_000)]
    [InlineData(1_500_000_000)]
    [InlineData(476_940_000_000)]
    [InlineData(17_179_869_184)]
    public void A1_source_sizes_and_rates_render_in_english_without_inflation(long bytes)
    {
        Assert.Equal(StorageSize.Format(bytes, En), PresentationText.Translate(StorageSize.Format(bytes, Pt), En));
        Assert.Equal(StorageSize.FormatRate(bytes, En), PresentationText.Translate(StorageSize.FormatRate(bytes, Pt), En));
    }

    [Theory]
    [InlineData(1_048_576, 2_097_152)]
    [InlineData(512_000_000, 1_500_000_000)]
    [InlineData(5_000, 900_000)]
    public void A1_source_pairs_render_in_english(long downloaded, long total) =>
        Assert.Equal(StorageSize.FormatPair(downloaded, total, En).Replace(" / ", " of ", StringComparison.Ordinal),
            PresentationText.Translate(StorageSize.FormatPair(downloaded, total, Pt), En));

    [Theory]
    [InlineData("12.34 MB")]
    [InlineData("123.45 MB")]
    [InlineData("1.5 GB")]
    [InlineData("476.94 GB")]
    [InlineData("12.34 MB/s")]
    public void A1_text_already_in_english_is_never_read_as_thousands(string english) =>
        Assert.Equal(english, PresentationText.Translate(english, En));

    [Fact]
    public void A1_composed_capacity_is_correct_from_source_or_english_numbers()
    {
        var expected = string.Format(En, LocalizationService.Resources.GetString("Message.Capacity0Used1Free2", En)!,
            "476.94 GB", "312.45 GB", "164.49 GB");
        var source = LocalizationService.Source("Message.Capacity0Used1Free2", "476,94 GB", "312,45 GB", "164,49 GB");
        var englishNumbers = LocalizationService.Source("Message.Capacity0Used1Free2", "476.94 GB", "312.45 GB", "164.49 GB");
        Assert.Equal(expected, PresentationText.Translate(source, En));
        Assert.Equal(expected, PresentationText.Translate(englishNumbers, En));
    }

    [Fact]
    public Task A1_producers_keep_the_source_culture_and_follow_a_language_switch() => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        loc.Apply(LocalizationService.English);
        // Cleanup (category, capacity, selection), Uninstaller detail and residue report are produced while EN-US is active.
        var cleanup = CleanupService.FormatBytes(476_940_000_000);
        var detail = new UninstallerItemRow(new InstalledProgram { Name = "Fixture", EstimatedSizeKb = 12_051 }).EstimatedSizeText;
        var report = new ResidueScanReport { Program = new InstalledProgram { Name = "Fixture" }, TotalBytes = 1_500_000_000 }.TotalBytesLabel;
        Assert.Equal(new[] { "476,94 GB", "12,34 MB", "1,5 GB" }, new[] { cleanup, detail, report });
        Assert.Equal(new[] { "476.94 GB", "12.34 MB", "1.5 GB" },
            new[] { cleanup, detail, report }.Select(text => PresentationText.Translate(text, loc.Culture)));

        loc.Apply(LocalizationService.Portuguese);
        Assert.Equal(new[] { "476,94 GB", "12,34 MB", "1,5 GB" },
            new[] { cleanup, detail, report }.Select(text => PresentationText.Translate(text, loc.Culture)));
        return Task.CompletedTask;
    });

    // ---- M1 ----

    private static readonly StartupElevationRequest Request = new(StartupSource.MachineRun32, "MachineRun32:FIXTURE", "Fixture",
        "HKLM Run (32 bits) · Fixture", "fp-1", StartupStatus.Enabled, false, false);

    [Fact]
    public async Task M1_worker_answer_passes_through_unchanged()
    {
        var (server, worker) = await PipePairAsync();
        await using var _ = server;
        await using var __ = worker;
        var other = Request with { Id = "MachineRun32:OTHER" };
        var exchange = ElevatedStartupRunner.ExchangeBatchAsync(server, [Request, other], CancellationToken.None);
        var request = await ReadRequestAsync(worker);
        Assert.Contains("\"id\":\"MachineRun32:FIXTURE\"", request);
        Assert.Contains("\"id\":\"MachineRun32:OTHER\"", request);
        await WriteFrameAsync(worker, """[{"status":0,"message":"ok"},{"status":2,"message":"changed"}]"""u8.ToArray());
        var result = await exchange.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Collection(result, first => Assert.Equal(new(StartupChangeStatus.Applied, "ok"), first),
            second => Assert.Equal(new(StartupChangeStatus.Conflict, "changed"), second));
    }

    [Fact]
    public async Task M1_cancel_before_sending_reaches_the_caller_and_nothing_reaches_the_worker()
    {
        var (server, worker) = await PipePairAsync();
        await using var __ = worker;
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ElevatedStartupRunner.ExchangeBatchAsync(server, [Request], cancelled.Token));
        await server.DisposeAsync();
        Assert.Equal(0, await worker.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("timeout")]
    [InlineData("disconnect")]
    [InlineData("not-json")]
    [InlineData("unknown-status")]
    [InlineData("missing-message")]
    [InlineData("missing-result")]
    [InlineData("invalid-length")]
    public async Task M1_anything_after_the_request_was_sent_is_unconfirmed(string scenario)
    {
        var (server, worker) = await PipePairAsync();
        await using var _ = server;
        await using var __ = worker;
        using var user = new CancellationTokenSource();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(user.Token);
        if (scenario == "timeout") deadline.CancelAfter(TimeSpan.FromMilliseconds(300));
        var exchange = ElevatedStartupRunner.ExchangeBatchAsync(server, [Request], deadline.Token);
        await ReadRequestAsync(worker);

        switch (scenario)
        {
            case "cancel": user.Cancel(); break;
            case "disconnect": await worker.DisposeAsync(); break;
            case "not-json": await WriteFrameAsync(worker, "not json"u8.ToArray()); break;
            case "unknown-status": await WriteFrameAsync(worker, "[{\"status\":99,\"message\":\"x\"}]"u8.ToArray()); break;
            case "missing-message": await WriteFrameAsync(worker, "[{\"status\":0}]"u8.ToArray()); break;
            case "missing-result": await WriteFrameAsync(worker, "[]"u8.ToArray()); break;
            case "invalid-length": await worker.WriteAsync(new byte[4]); await worker.FlushAsync(); break;
        }

        var result = Assert.Single(await exchange.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(StartupChangeStatus.Unconfirmed, result.Status);
        Assert.Equal(LocalizationService.Source("Startup.ElevatedChangeUnconfirmed"), result.Message);
    }

    [Theory]
    [InlineData(StartupChangeStatus.Unconfirmed, 2)]
    [InlineData(StartupChangeStatus.Cancelled, 1)]
    public async Task M1_list_reloads_when_the_result_is_indeterminate_but_not_after_a_cancel_before_sending(
        StartupChangeStatus status, int loads)
    {
        var inventory = new OneEntryInventory();
        var viewModel = new StartupViewModel(inventory, new FixedChanges(new(status, "result")), new Approve(), new NoNavigation());
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.StageChangeCommand.Execute(viewModel.Rows.Single());
        await viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(loads, inventory.Loads);
        Assert.Equal("result", viewModel.Message);
    }

    // ---- B1 ----

    [Fact]
    public Task B1_residue_recovery_reads_the_inventory_once_when_the_uninstaller_was_never_opened() => WpfTestThread.Run(async () =>
    {
        var inventory = new CountingProgramInventory(new InstalledProgram { Name = "Alpha" }, new InstalledProgram { Name = "Beta" });
        var planner = new UninstallPlanner();
        var uninstallers = new UninstallersViewModel(inventory, planner,
            new UninstallBatchRunner(planner, new FakeUninstallExecutor(), new FakeHistoryService()), new FakeResidueAnalysisService());
        Assert.Empty(uninstallers.Rows);

        var programs = await uninstallers.ProgramsForResidueAnalysisAsync();
        Assert.Equal(new[] { "Alpha", "Beta" }, programs.Select(program => program.Name).Order());
        Assert.Equal(1, inventory.Loads);

        await uninstallers.ProgramsForResidueAnalysisAsync();
        Assert.Equal(1, inventory.Loads);
    });

    [Fact]
    public Task B1_history_does_not_request_recovery_while_unavailable() => WpfTestThread.Run(async () =>
    {
        var viewModel = new HistoryViewModel(new FakeHistoryService())
        {
            SelectedRecord = new HistoryRecord
            {
                Timestamp = DateTimeOffset.Now, Type = HistoryType.Uninstall, Target = "Fixture", Details = "", Status = HistoryStatus.Success,
            },
        };
        var requests = 0;
        viewModel.RecoverResiduesRequested = (_, _) => { requests++; return Task.CompletedTask; };

        viewModel.ResidueRecoveryAvailable = false;
        await viewModel.TriggerRecoverResidues(null!);
        Assert.True(viewModel.CanRecoverResidues);
        Assert.Equal(0, requests);

        viewModel.ResidueRecoveryAvailable = true;
        await viewModel.TriggerRecoverResidues(null!);
        Assert.Equal(1, requests);
    });

    // ---- helpers ----

    private static async Task<(NamedPipeServerStream Server, NamedPipeClientStream Worker)> PipePairAsync()
    {
        var name = "WinCoreEtapa9-" + Guid.NewGuid().ToString("N");
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var worker = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(), worker.ConnectAsync()).WaitAsync(TimeSpan.FromSeconds(10));
        return (server, worker);
    }

    private static async Task<string> ReadRequestAsync(Stream worker)
    {
        var header = new byte[4];
        await worker.ReadExactlyAsync(header).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var payload = new byte[BinaryPrimitives.ReadInt32LittleEndian(header)];
        await worker.ReadExactlyAsync(payload).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        return Encoding.UTF8.GetString(payload);
    }

    private static async Task WriteFrameAsync(Stream worker, byte[] payload)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await worker.WriteAsync(header);
        await worker.WriteAsync(payload);
        await worker.FlushAsync();
    }

    private sealed class OneEntryInventory : IStartupInventory
    {
        public int Loads { get; private set; }

        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken)
        {
            Loads++;
            return Task.FromResult(new StartupInventoryResult(
            [
                new("steam", "Steam", "Valve", StartupSource.UserFolder, StartupStatus.Enabled,
                    @"C:\Startup\Steam.lnk", @"C:\Apps\Steam.exe", null, null, Fingerprint: "fixture"),
            ], []));
        }
    }

    private sealed class FixedChanges(StartupChangeResult result) : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) =>
            Task.FromResult(result);
    }

    private sealed class Approve : IStartupConfirmation
    {
        public bool Confirm(string name, bool enable) => true;
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    private sealed class CountingProgramInventory(params InstalledProgram[] programs) : IProgramInventoryService
    {
        public int Loads { get; private set; }

        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default)
        {
            Loads++;
            return Task.FromResult<IReadOnlyList<InstalledProgram>>(programs);
        }
    }
}
