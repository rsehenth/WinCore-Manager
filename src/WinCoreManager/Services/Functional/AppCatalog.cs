using System.IO;
using System.Text.Json.Serialization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Functional;

public sealed record AppPackageIdentity(string Id, string Source)
{
    [JsonIgnore] public string Key => $"{Source}:{Id}";

    internal static bool IsValid(string? id, string? source) => id is { Length: > 0 and <= 128 } &&
        source is not null && (CuratedAppInstallation.IsIdentity(id, source) ||
            WinGetTrust.IsAllowedSource(source) && WingetTableParser.IsActionableId(id));

    internal static AppPackageIdentity From(WinGetPackage package) => new(package.Id, package.Source);

    internal static AppPackageIdentity? Parse(string? key)
    {
        var delimiter = key?.IndexOf(':') ?? -1;
        if (delimiter <= 0) return null;
        var source = key![..delimiter];
        var id = key[(delimiter + 1)..];
        return IsValid(id, source) ? new(id, source) : null;
    }

    internal WinGetPackage AsPackage() => new() { Name = Id, Id = Id, Source = Source };
}

internal sealed record AppCatalogQuery(string Text, string Source, bool Exact)
{
    internal bool IsValid => Text.Length is > 0 and <= 128 &&
        !Text.StartsWith('-') && !Text.Any(ch => char.IsControl(ch) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format) &&
        WinGetTrust.IsAllowedSource(Source) && (Exact ? AppPackageIdentity.IsValid(Text, Source) : Text.Length >= 2);
}

internal enum AppCatalogState
{
    Loading, Ready, NoResults, Offline, CachedOffline, UntrustedSource, WinGetUnavailable, WinGetUserContextUnavailable,
    TimedOut, Failed, InvalidQuery
}

internal sealed record AppCatalogEntry(WinGetPackage Package, EssentialDetection Detection, string? Publisher = null);
internal sealed record AppCatalogResult(AppCatalogState State, IReadOnlyList<AppCatalogEntry> Packages, bool HasMore = false, bool Partial = false);
internal sealed record AppCatalogDetail(string? Publisher, AppCatalogState State, string? AvailableVersion = null);

internal interface IAppCatalogSource
{
    Task<AppCatalogResult> QueryAsync(AppCatalogQuery query, CancellationToken token);
    Task<AppCatalogDetail> ReadDetailAsync(AppPackageIdentity identity, CancellationToken token);
}

internal sealed class AppCatalog(IAppCatalogSource source, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<AppCatalogQuery, (DateTimeOffset At, AppCatalogResult Result)> _searches = new();
    private readonly Dictionary<AppPackageIdentity, (DateTimeOffset At, AppCatalogDetail Detail)> _details = new();
    private long _inventoryGeneration;
    private long _cachedGeneration;

    internal void InvalidateInventory() => Interlocked.Increment(ref _inventoryGeneration);

    internal async Task<AppCatalogResult> SearchAsync(AppCatalogQuery query, CancellationToken token, bool refresh = false)
    {
        query = query with { Text = query.Text.Trim() };
        if (!query.IsValid) return new(AppCatalogState.InvalidQuery, []);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var generation = Volatile.Read(ref _inventoryGeneration);
            if (generation != _cachedGeneration)
            {
                _searches.Clear();
                _cachedGeneration = generation;
            }

            var now = _clock.GetUtcNow();
            var hasCached = _searches.TryGetValue(query, out var cached);
            if (!refresh && hasCached && now - cached.At < TimeSpan.FromMinutes(15))
                return cached.Result;

            AppCatalogResult result;
            try { result = await source.QueryAsync(query, token).ConfigureAwait(false); }
            catch (Exception ex) when (IsQueryException(ex)) { result = new(AppCatalogState.Failed, []); }
            token.ThrowIfCancellationRequested();
            if (result.State is AppCatalogState.Ready or AppCatalogState.NoResults)
            {
                if (_searches.Count >= 32 && !hasCached)
                    _searches.Remove(_searches.MinBy(entry => entry.Value.At).Key);
                _searches[query] = (_clock.GetUtcNow(), result);
            }
            else if (result.State is AppCatalogState.Offline or AppCatalogState.TimedOut && hasCached &&
                cached.Result.Packages.Count > 0 && now - cached.At < TimeSpan.FromDays(1))
            {
                return cached.Result with
                {
                    State = AppCatalogState.CachedOffline,
                    Packages = cached.Result.Packages.Select(item => item with { Detection = new(EssentialState.NotVerified) }).ToArray()
                };
            }
            return result;
        }
        finally { _gate.Release(); }
    }

    internal async Task<AppCatalogDetail> ReadDetailAsync(AppPackageIdentity identity, CancellationToken token)
    {
        if (!AppPackageIdentity.IsValid(identity.Id, identity.Source)) return new(null, AppCatalogState.InvalidQuery);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var hasCached = _details.TryGetValue(identity, out var cached);
            if (hasCached && _clock.GetUtcNow() - cached.At < TimeSpan.FromMinutes(15)) return cached.Detail;
            AppCatalogDetail detail;
            try { detail = await source.ReadDetailAsync(identity, token).ConfigureAwait(false); }
            catch (Exception ex) when (IsQueryException(ex)) { detail = new(null, AppCatalogState.Failed); }
            token.ThrowIfCancellationRequested();
            if (detail.State == AppCatalogState.Ready)
            {
                if (_details.Count >= 100 && !hasCached)
                    _details.Remove(_details.MinBy(entry => entry.Value.At).Key);
                _details[identity] = (_clock.GetUtcNow(), detail);
            }
            return detail;
        }
        finally { _gate.Release(); }
    }

    private static bool IsQueryException(Exception ex) => ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception;
}
