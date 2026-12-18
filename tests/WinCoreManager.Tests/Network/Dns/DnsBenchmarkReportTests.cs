using System.IO;
using System.Text.Json;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Dns;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed partial class DnsViewModelAndHistoryTests
{
    [Fact]
    public async Task Explicit_export_is_versioned_atomic_and_uses_the_data_directory()
    {
        var folder = Directory.CreateTempSubdirectory("wincore-dns-report-");
        try
        {
            var store = new DnsBenchmarkReportStore(folder.FullName);
            var plan = DnsPlanningAndRankingTests.Planner().CreatePlan(new(DnsBenchmarkMode.Custom,
                IncludeCurrent: false, Custom: [DnsPlanningAndRankingTests.Endpoints(1)])).Plan!;
            var result = new DnsBenchmarkResult(plan, DnsBenchmarkState.Cancelled, TimeSpan.Zero, [], [],
                new(plan.PlannedQueries, 0, 0, 0, 0, plan.PlannedQueries, 0), "UserCancelled");
            using var stop = new CancellationTokenSource();
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(result, stop.Token));
            Assert.Empty(folder.EnumerateFileSystemInfos());

            var paths = await Task.WhenAll(store.SaveAsync(result), store.SaveAsync(result));
            Assert.NotEqual(paths[0], paths[1]);
            Assert.Equal(Path.Combine(folder.FullName, "dns-benchmark-exports"), Path.GetDirectoryName(paths[0]));
            Assert.Equal(2, Directory.GetFiles(store.DirectoryPath).Length);

            using var stream = File.OpenRead(paths[0]);
            using var json = await JsonDocument.ParseAsync(stream);
            Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
            Assert.Equal("cancelled", json.RootElement.GetProperty("result").GetProperty("state").GetString());
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Delete();
            foreach (var directory in folder.EnumerateDirectories())
                directory.Delete();
            folder.Delete();
        }
    }
}
