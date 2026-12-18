using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using Xunit;

namespace WinCoreManager.Tests;

public sealed partial class AppCenter2Tests
{
    [Fact]
    public void Search_parser_deduplicates_and_rejects_ambiguous_or_truncated_identity()
    {
        var output = new[] { "Nome                 ID                  Versão  Origem", new string('-', 60),
            "App Alpha            Fixture.Alpha       2.0     winget",
            "App Alpha            Fixture.Alpha       2.0     winget",
            "App Clash            Fixture.Clash       1.0     winget",
            "App Clash            Fixture.Clash       2.0     winget",
            "App Beta             Fixture.Be…         1.0     winget",
            "App Wrong            Fixture.Wrong       1.0     msstore" };
        var result = WingetTableParser.ParseAppSearch(string.Join('\n', output), "winget", out var partial);
        Assert.Equal("Fixture.Alpha", Assert.Single(result).Id);
        Assert.True(partial);
    }

    [Theory]
    [InlineData("--override", "winget")]
    [InlineData("Fixture.App --override", "winget")]
    [InlineData("Fixture.App", "private")]
    [InlineData("Fixture.App", "winget\n")]
    public void Invalid_package_identity_cannot_form_a_recovery_target(string id, string source)
    {
        Assert.False(AppPackageIdentity.IsValid(id, source));
        Assert.Null(AppCenterCatalog.PackageByIdentity($"{source}:{id}"));
    }

    [Fact]
    public void Recovery_preserves_source_with_backward_compatible_recommended_id()
    {
        var package = AppCenterCatalog.PackageByIdentity("msstore:ABC123")!;
        Assert.Equal(("ABC123", "msstore"), (package.Id, package.Source));
        Assert.Equal("winget", AppCenterCatalog.PackageByIdentity("Git.Git")?.Source);
        Assert.Null(AppCenterCatalog.PackageByIdentity("ABC123"));
    }

    [Fact]
    public async Task Cache_expires_and_only_returns_same_query_when_offline()
    {
        var source = new Catalog();
        var clock = new Clock();
        var catalog = new AppCatalog(source, clock);
        var search = new AppCatalogQuery("Alpha", "winget", false);
        var first = await catalog.SearchAsync(search, default);
        Assert.Single(first.Packages);
        Assert.Equal(AppCatalogState.Ready, (await catalog.SearchAsync(search, default)).State);
        Assert.Equal(1, source.Calls);
        clock.Now += TimeSpan.FromMinutes(16);
        source.State = AppCatalogState.Offline;
        var stale = await catalog.SearchAsync(search, default);
        Assert.Equal(AppCatalogState.CachedOffline, stale.State);
        Assert.Single(stale.Packages);
        Assert.Empty((await catalog.SearchAsync(search with { Source = "msstore" }, default)).Packages);
        source.State = AppCatalogState.UntrustedSource;
        Assert.Empty((await catalog.SearchAsync(search, default)).Packages);
    }

    [Fact]
    public void Kit_migrates_legacy_and_atomically_renames_and_replaces_exact_keys()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.AppCenter2." + Guid.NewGuid().ToString("N"));
        try
        {
            var state = new FunctionalStateStore(root);
            using (state.Lock()) state.Save("kits", new[] { new { Name = "Legacy", AppIds = new[] { "git" } } });
            var store = new AppKitStore(state);
            Assert.Equal(new AppPackageIdentity("Git.Git", "winget"), Assert.Single(Assert.Single(store.Read()).Packages));
            var identities = new[] { new AppPackageIdentity("Fixture.Alpha", "winget"), new AppPackageIdentity("Fixture.Alpha", "msstore") };
            store.SavePackages("Updated", identities, "Legacy");
            var reloaded = Assert.Single(new AppKitStore(state).Read());
            Assert.Equal("Updated", reloaded.Name);
            Assert.Equal(identities, reloaded.Packages);
            Assert.Throws<InvalidOperationException>(() => store.SavePackages("updated", identities));
            Assert.Empty(store.Delete("Updated"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Catalog : IAppCatalogSource
    {
        public int Calls;
        public AppCatalogState State = AppCatalogState.Ready;
        public Task<AppCatalogResult> QueryAsync(AppCatalogQuery query, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new AppCatalogResult(State, State == AppCatalogState.Ready
                ? [new(new WinGetPackage { Id = "Fixture.Alpha", Source = query.Source, Name = "Alpha" }, new(EssentialState.NotVerified))] : []));
        }
        public Task<AppCatalogDetail> ReadDetailAsync(AppPackageIdentity identity, CancellationToken token) =>
            Task.FromResult(new AppCatalogDetail(null, AppCatalogState.NoResults));
    }
}
