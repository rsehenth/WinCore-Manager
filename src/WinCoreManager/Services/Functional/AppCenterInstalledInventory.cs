using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

internal enum InventoryReadState { Complete, Partial, Unavailable, TimedOut }

internal sealed record AppInventorySource(InventoryReadState State, long DurationMs,
    IReadOnlyDictionary<AppPackageIdentity, EssentialDetection> Matches)
{
    internal bool Complete => State == InventoryReadState.Complete;
}

public sealed partial class WinGetService
{
    private static int s_inventoryRun;

    async Task<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?> IAppWinGet.ReadRecommendedInventoryAsync(
        IReadOnlyList<WinGetPackage> packages, bool catalogAvailable, CancellationToken token)
    {
        var runId = Interlocked.Increment(ref s_inventoryRun);
        var regular = packages.Where(package => !CuratedAppInstallation.IsIdentity(package.Id, package.Source)).ToArray();
        var registry = Task.Run(() => ReadRecommendedRegistry(regular, token), token);
        var store = ReadRecommendedStoreAsync(regular, token);
        var catalog = ReadRecommendedCatalogAsync(regular, catalogAvailable, token);
        await Task.WhenAll(registry, store, catalog).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        var local = await registry.ConfigureAwait(false);
        var msix = await store.ConfigureAwait(false);
        var remote = await catalog.ConfigureAwait(false);
        TraceInventorySource(runId, "registry", local);
        TraceInventorySource(runId, "msix", msix);
        foreach (var (name, source) in remote) TraceInventorySource(runId, name, source);

        Dictionary<AppPackageIdentity, EssentialDetection> results = [];
        foreach (var package in regular)
        {
            var identity = AppPackageIdentity.From(package);
            var winGet = remote[package.Source];
            var result = ConsolidateInventory(identity, local, msix, winGet);
            results.Add(identity, result);
            var evidence = new[] { ("registry", local), ("msix", msix), (package.Source, winGet) }
                .Select(item => (item.Item1, Observation: item.Item2.Matches.GetValueOrDefault(identity)))
                .Where(item => item.Observation?.State == EssentialState.Installed).ToArray();
            var versionConflict = evidence.Select(item => item.Observation!.Version).Where(version => version is not null)
                .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
            Trace.TraceInformation("app-center.inventory run={0} id={1} state={2} evidence={3} versionConflict={4}",
                runId, identity.Key, result.State, string.Join("+", evidence.Select(item => item.Item1)), versionConflict);
        }
        return results;
    }

    internal static EssentialDetection ConsolidateInventory(AppPackageIdentity identity,
        AppInventorySource registry, AppInventorySource store, AppInventorySource winGet)
    {
        var observations = new[] { winGet, store, registry }
            .Select(source => source.Matches.GetValueOrDefault(identity)).ToArray();
        var positives = observations.Where(row => row?.State == EssentialState.Installed).ToArray();
        if (positives.Length != 0)
            return positives.FirstOrDefault(row => row?.Version is not null) ?? positives[0]!;

        // These products have an exact package family. The user package inventory can decide their absence.
        var hasKnownFamily = RecommendedStoreFamily(identity) is not null;
        var complete = identity.Source switch
        {
            "msstore" when hasKnownFamily => store.Complete,
            "msstore" => store.Complete && registry.Complete && winGet.Complete,
            _ => registry.Complete && winGet.Complete && (!hasKnownFamily || store.Complete),
        };
        return new(complete && observations.All(row => row?.State != EssentialState.NotVerified)
            ? EssentialState.NotInstalled : EssentialState.NotVerified);
    }

    private static void TraceInventorySource(int runId, string name, AppInventorySource source) =>
        Trace.TraceInformation("app-center.inventory run={0} source={1} status={2} ms={3} confirmed={4} ambiguous={5}",
            runId, name, source.State, source.DurationMs,
            string.Join(",", source.Matches.Where(row => row.Value.State == EssentialState.Installed).Select(row => row.Key.Key)),
            string.Join(",", source.Matches.Where(row => row.Value.State == EssentialState.NotVerified).Select(row => row.Key.Key)));

    internal static bool HasRecommendedRegistration(WinGetPackage package, IReadOnlySet<string> registrations,
        IReadOnlySet<string> productNames) =>
        package.Source == "winget" && (productNames.Contains(package.Name) ||
            package.Id == "Brave.Brave" && registrations.Contains("BraveSoftware Brave-Browser"));

    internal static string NormalizedRegistrationName(string display)
    {
        var annotation = display.LastIndexOf(" (", StringComparison.Ordinal);
        return annotation > 0 && display.EndsWith(')') ? display[..annotation] : display;
    }

    private static AppInventorySource ReadRecommendedRegistry(WinGetPackage[] packages, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        List<AppInventoryRegistration> registrations = [];
        var completed = 0;
        var views = Environment.Is64BitOperatingSystem
            ? new[] { RegistryView.Registry64, RegistryView.Registry32 } : [RegistryView.Default];
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in views)
        {
            token.ThrowIfCancellationRequested();
            var failed = false;
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var key in uninstall?.GetSubKeyNames() ?? [])
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var entry = uninstall!.OpenSubKey(key);
                        if (entry is null) { failed = true; continue; }
                        if (entry.GetValue("DisplayName") is not string display || string.IsNullOrWhiteSpace(display) ||
                            entry.GetValue("SystemComponent") is 1 || entry.GetValue("ParentKeyName") is string) continue;
                        var version = entry.GetValue("DisplayVersion") as string;
                        var publisher = entry.GetValue("Publisher") as string;
                        var isMsi = entry.GetValue("WindowsInstaller") is 1;
                        var hasUninstall = entry.GetValue("UninstallString", null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                                is string { Length: > 0 }
                            || entry.GetValue("QuietUninstallString", null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                                is string { Length: > 0 };
                        bool? installed = isMsi ? ReadRegistryMsiRegistration(key, hive) : hasUninstall ? true : null;
                        registrations.Add(new(key, display.Trim(), publisher?.Trim(), version?.Trim(), installed));
                    }
                    catch (Exception ex) when (RegistryInventoryFailure(ex))
                    {
                        failed = true;
                        Trace.TraceWarning("app-center.inventory registry {0}/{1} value error=0x{2:X8}", hive, view, ex.HResult);
                    }
                }
            }
            catch (Exception ex) when (RegistryInventoryFailure(ex))
            {
                failed = true;
                Trace.TraceWarning("app-center.inventory registry {0}/{1} view error=0x{2:X8}", hive, view, ex.HResult);
            }
            if (!failed) completed++;
        }

        var matches = MatchRecommendedRegistrations(packages, registrations);
        foreach (var package in packages)
            if (package.Source == "winget" && EdgeRegistrationVersion(package.Id) is { } version)
                matches[AppPackageIdentity.From(package)] = new(EssentialState.Installed, version);
        var state = completed == 2 * views.Length ? InventoryReadState.Complete
            : completed != 0 || registrations.Count != 0 ? InventoryReadState.Partial : InventoryReadState.Unavailable;
        return new(state, clock.ElapsedMilliseconds, matches);
    }

    private static bool RegistryInventoryFailure(Exception ex) =>
        ex is SecurityException or IOException or UnauthorizedAccessException;

    private static bool? ReadRegistryMsiRegistration(string key, RegistryHive hive)
    {
        if (!Guid.TryParseExact(key, "B", out var code)) return null;
        if (hive == RegistryHive.LocalMachine) return WindowsMsiInventory.IsProductInstalled(code, WindowsMsiInventory.Machine);
        var managed = WindowsMsiInventory.IsProductInstalled(code, WindowsMsiInventory.ManagedUser);
        var unmanaged = WindowsMsiInventory.IsProductInstalled(code, WindowsMsiInventory.UnmanagedUser);
        if (managed == true || unmanaged == true) return true;
        return managed == false && unmanaged == false ? false : null;
    }

    private sealed record StoreRegistration(string Family, string Version, bool Installed);
    private const string StoreInventoryEnd = "WinCore.AppxInventory.End";

    private static async Task<AppInventorySource> ReadRecommendedStoreAsync(WinGetPackage[] packages, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var start = OfficialAppx.CreateStartInfo(OfficialAppx.LoadAppx + """

            foreach ($app in Get-CurrentPackages) {
                @{ Family = [string]$app.PackageFamilyName; Version = [string]$app.Version
                   Installed = (-not $app.IsPartiallyStaged -and $app.Status -eq 'Ok') } | ConvertTo-Json -Compress
            }
            'WinCore.AppxInventory.End'
            """);
        Dictionary<AppPackageIdentity, EssentialDetection> matches = [];
        try
        {
            var run = await ProcessRunner.RunAsync(start, cancellationToken: deadline.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var inventory = ReadStoreInventory(run, packages, deadline.IsCancellationRequested, clock.ElapsedMilliseconds);
            if (!inventory.Complete)
                Trace.TraceWarning("app-center.inventory msix status={0} exit=0x{1:X8} incomplete={2}",
                    inventory.State, run.ExitCode, run.OutputIncomplete);
            return inventory;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(InventoryReadState.TimedOut, clock.ElapsedMilliseconds, matches);
        }
    }

    internal static AppInventorySource ReadStoreInventory(ProcessRunResult run,
        IEnumerable<WinGetPackage> packages, bool timedOut, long durationMs)
    {
        List<StoreRegistration> rows = [];
        var ended = false;
        var malformed = false;
        foreach (var line in run.Output.Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            if (ended) { malformed = true; break; }
            if (line == StoreInventoryEnd) { ended = true; continue; }
            try
            {
                if (JsonSerializer.Deserialize<StoreRegistration>(line) is { Family.Length: > 0 } row) rows.Add(row);
                else malformed = true;
            }
            catch (JsonException) { malformed = true; }
        }
        Dictionary<AppPackageIdentity, EssentialDetection> matches = [];
        var families = rows.ToLookup(row => row.Family, StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            var identity = AppPackageIdentity.From(package);
            if (RecommendedStoreFamily(identity) is not { } family || !families.Contains(family)) continue;
            var installed = families[family].Where(row => row.Installed).ToArray();
            matches.Add(identity, installed.Length > 0
                ? InstalledVersions(installed.Select(row => row.Version)) : new(EssentialState.NotVerified));
        }
        var complete = ended && !malformed && run is
            { HasExitCode: true, ExitCode: 0, OutputIncomplete: false, StartFailed: false, Cancelled: false, Interrupted: false };
        var state = timedOut ? InventoryReadState.TimedOut : complete ? InventoryReadState.Complete :
            run.StartFailed || rows.Count == 0 ? InventoryReadState.Unavailable : InventoryReadState.Partial;
        return new(state, durationMs, matches);
    }

    private async Task<Dictionary<string, AppInventorySource>> ReadRecommendedCatalogAsync(
        WinGetPackage[] packages, bool available, CancellationToken token)
    {
        Dictionary<string, AppInventorySource> results = [];
        // WinGet shares source locks. List the trusted sources sequentially using the existing supervisor.
        foreach (var source in packages.GroupBy(package => package.Source))
        {
            var clock = Stopwatch.StartNew();
            if (!available)
            {
                results.Add(source.Key, new(InventoryReadState.Unavailable, 0,
                    new Dictionary<AppPackageIdentity, EssentialDetection>()));
                continue;
            }

            var (run, state) = await ReadAppCatalogAsync(source.Key, token, "list").ConfigureAwait(false);
            var inventory = ReadCatalogInventory(run, state, source.Key, source, clock.ElapsedMilliseconds);
            results.Add(source.Key, inventory);
            if (!inventory.Complete)
                Trace.TraceWarning("app-center.inventory source={0} status={1} exit=0x{2:X8} incomplete={3}",
                    source.Key, state, run?.ExitCode, run?.OutputIncomplete);
        }
        return results;
    }

    internal static AppInventorySource ReadCatalogInventory(ProcessRunResult? run, AppCatalogState state, string source,
        IEnumerable<WinGetPackage> packages, long durationMs)
    {
        var complete = false;
        IReadOnlyDictionary<string, EssentialDetection>? rows = null;
        if (run is { StartFailed: false } && state is not (AppCatalogState.UntrustedSource or
            AppCatalogState.WinGetUnavailable or AppCatalogState.WinGetUserContextUnavailable))
        {
            var output = string.Join('\n', run.Output);
            rows = WingetTableParser.ParseAppInventory(output, source, out var parsedComplete);
            var explicitEmpty = output.Trim() is
                "No installed package found matching input criteria." or
                "Nenhum pacote instalado foi encontrado que corresponda aos critérios de entrada." or
                "No se encontró ningún paquete instalado que coincida con los criterios de entrada.";
            complete = !run.OutputIncomplete && (state == AppCatalogState.Ready && (parsedComplete || explicitEmpty) ||
                state == AppCatalogState.NoResults && rows is null);
        }
        Dictionary<AppPackageIdentity, EssentialDetection> matches = [];
        if (rows is not null)
        {
            foreach (var package in packages)
            {
                var identity = AppPackageIdentity.From(package);
                if (rows.TryGetValue(package.Id, out var exact)) matches.Add(identity, exact);
                else if (RecommendedWinGetAlias(identity) is { } alias && rows.TryGetValue(alias, out var alternative))
                    matches.Add(identity, alternative);
            }
        }
        var status = complete ? InventoryReadState.Complete : state == AppCatalogState.TimedOut ? InventoryReadState.TimedOut
            : rows is not null || state == AppCatalogState.Ready ? InventoryReadState.Partial : InventoryReadState.Unavailable;
        return new(status, durationMs, matches);
    }
}
