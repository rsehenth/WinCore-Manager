using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

public sealed partial class WinGetService
{
    private sealed record RecommendedRegistry(
        Dictionary<string, string?> Exact, HashSet<string> Registrations, HashSet<string> ProductNames);

    async Task<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?> IAppWinGet.ReadRecommendedInventoryAsync(
        IReadOnlyList<WinGetPackage> packages, bool catalogAvailable, CancellationToken token)
    {
        var regular = packages.Where(package => !CuratedAppInstallation.IsIdentity(package.Id, package.Source)).ToArray();
        var registry = Task.Run(() => ReadRecommendedRegistry(regular, token), token);
        var store = ReadRecommendedStoreAsync(token);
        var catalog = ReadRecommendedCatalogAsync(regular, catalogAvailable, token);
        await Task.WhenAll(registry, store, catalog).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        var local = await registry.ConfigureAwait(false);
        var msix = await store.ConfigureAwait(false);
        var remote = await catalog.ConfigureAwait(false);
        Dictionary<AppPackageIdentity, EssentialDetection> results = [];
        using var fallback = CancellationTokenSource.CreateLinkedTokenSource(token);
        fallback.CancelAfter(TimeSpan.FromSeconds(6));
        var candidates = regular.Select(package => (Package: package,
            HasRegistration: HasRecommendedRegistration(package, local.Registrations, local.ProductNames)));
        foreach (var (package, hasRegistration) in candidates.OrderByDescending(candidate => candidate.HasRegistration))
        {
            token.ThrowIfCancellationRequested();
            var identity = AppPackageIdentity.From(package);
            var native = MatchLocal(identity, local.Exact, msix);
            var catalogState = remote.GetValueOrDefault(identity);
            var detection = native ?? catalogState;
            if (native is null && catalogState is not null &&
                (catalogState.State == EssentialState.NotVerified ||
                 catalogState.State == EssentialState.NotInstalled && (hasRegistration || package.Source == "msstore")))
            {
                // A scoped listing can miss a correlation that an exact query can resolve.
                detection = new(EssentialState.NotVerified);
                if (!fallback.IsCancellationRequested)
                {
                    try { detection = await DetectCatalogAppAsync(package, fallback.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                }
            }
            results[identity] = detection ?? new(EssentialState.NotVerified);
        }
        token.ThrowIfCancellationRequested();
        return results;
    }

    internal static bool HasRecommendedRegistration(WinGetPackage package, IReadOnlySet<string> registrations,
        IReadOnlySet<string> productNames) =>
        package.Source == "winget" && (productNames.Contains(package.Name) ||
            package.Id == "Brave.Brave" && registrations.Contains("BraveSoftware Brave-Browser"));

    internal static string NormalizedRegistrationName(string display)
    {
        var annotation = display.LastIndexOf(" (", StringComparison.Ordinal);
        return annotation > 0 && display.EndsWith(')') ? display[..annotation] : display;
    }

    private static RecommendedRegistry ReadRecommendedRegistry(WinGetPackage[] packages, CancellationToken token)
    {
        var ids = packages.Where(package => package.Source == "winget").Select(package => package.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var versions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var registrations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var views = Environment.Is64BitOperatingSystem
            ? new[] { RegistryView.Registry64, RegistryView.Registry32 } : [RegistryView.Default];
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in views)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    using var entry = uninstall.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is not string display || string.IsNullOrWhiteSpace(display) ||
                        entry.GetValue("SystemComponent") is 1) continue;
                    registrations.Add(name);
                    names.Add(display.Trim());
                    names.Add(NormalizedRegistrationName(display.Trim()));
                    if (!ids.Contains(name) || entry.GetValue("WindowsInstaller") is 1) continue;
                    var version = entry.GetValue("DisplayVersion") as string;
                    if (!versions.TryAdd(name, version) && versions[name] != version) versions[name] = null;
                }
            }
            catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException) { }
        }

        foreach (var id in ids)
            if (EdgeRegistrationVersion(id) is { } version) versions[id] = version;
        return new(versions, registrations, names);
    }

    private sealed record StoreRegistration(string Family, string Version);

    private static async Task<IReadOnlyDictionary<string, string?>> ReadRecommendedStoreAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var start = OfficialAppx.CreateStartInfo(OfficialAppx.LoadAppx + """

            $rows = @(foreach ($app in Get-CurrentPackages) {
                if (-not $app.IsPartiallyStaged -and $app.Status -eq 'Ok') {
                    @{ Family = [string]$app.PackageFamilyName; Version = [string]$app.Version }
                }
            })
            ConvertTo-Json -InputObject $rows -Compress
            """);
        var run = await ProcessRunner.RunAsync(start, cancellationToken: deadline.Token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        Dictionary<string, string?> families = new(StringComparer.OrdinalIgnoreCase);
        if (run is not { HasExitCode: true, ExitCode: 0, OutputIncomplete: false, StartFailed: false, Cancelled: false, Interrupted: false })
            return families;
        try
        {
            foreach (var item in JsonSerializer.Deserialize<StoreRegistration[]>(string.Join("", run.Output)) ?? [])
                if (!families.TryAdd(item.Family, item.Version) && families[item.Family] != item.Version)
                    families[item.Family] = null;
        }
        catch (JsonException) { }
        return families;
    }

    internal static EssentialDetection? MatchLocal(AppPackageIdentity identity, IReadOnlyDictionary<string, string?> registry,
        IReadOnlyDictionary<string, string?> store)
    {
        // Product IDs from the Store are mapped only to their known package family.
        var family = (identity.Source, identity.Id) switch
        {
            ("msstore", "9NKSQGP7F2NH") => "5319275A.WhatsAppDesktop_cv1g1gvanyjgm",
            ("msstore", "9MV0B5HZVK9Z") => "Microsoft.GamingApp_8wekyb3d8bbwe",
            _ => null,
        };
        if (family is not null && store.TryGetValue(family, out var installedPackage)) return new(EssentialState.Installed, installedPackage);
        return identity.Source == "winget" && registry.TryGetValue(identity.Id, out var installedProgram)
            ? new(EssentialState.Installed, installedProgram) : null;
    }

    private async Task<Dictionary<AppPackageIdentity, EssentialDetection>> ReadRecommendedCatalogAsync(
        WinGetPackage[] packages, bool available, CancellationToken token)
    {
        Dictionary<AppPackageIdentity, EssentialDetection> results = [];
        if (!available) return results;
        // WinGet shares source locks. One listing per source keeps both the number of calls and contention bounded.
        foreach (var source in packages.GroupBy(package => package.Source))
        {
            var (run, state) = await ReadAppCatalogAsync(source.Key, token, "list").ConfigureAwait(false);
            if (state is not (AppCatalogState.Ready or AppCatalogState.NoResults)) continue;
            var complete = state == AppCatalogState.NoResults && run is { OutputIncomplete: false };
            var inventory = state == AppCatalogState.Ready && run is { OutputIncomplete: false }
                ? WingetTableParser.ParseAppInventory(string.Join('\n', run.Output), source.Key, out complete) : null;
            foreach (var package in source)
            {
                var identity = AppPackageIdentity.From(package);
                results[identity] = inventory?.GetValueOrDefault(package.Id)
                    ?? new(complete ? EssentialState.NotInstalled : EssentialState.NotVerified);
            }
        }
        return results;
    }
}
