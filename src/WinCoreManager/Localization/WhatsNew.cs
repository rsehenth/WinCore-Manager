using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Localization;

/// <summary>Sections of the news, in the order they are shown.</summary>
internal enum WhatsNewCategory { New, Performance, Improvement, Fix }

/// <param name="Icon">PNG name in Assets/Visual, without the extension.</param>
/// <param name="Title">Text by culture name.</param>
internal sealed record WhatsNewItem(WhatsNewCategory Category, string Icon,
    IReadOnlyDictionary<string, string> Title, IReadOnlyDictionary<string, string> Text);

internal sealed record WhatsNewRelease(string Version, IReadOnlyList<WhatsNewItem> Items)
{
    [JsonIgnore]
    public UpdateVersion Number { get; } = UpdateVersion.TryParse(Version, out var number) ? number : throw new JsonException(Version);
}

/// <summary>News of each version, embedded in the app. A new version only adds its entry to WhatsNew.json.</summary>
internal static class WhatsNew
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Newest first. Read when a window opens, not kept in memory.</summary>
    internal static WhatsNewRelease[] Releases()
    {
        using var stream = typeof(WhatsNew).Assembly.GetManifestResourceStream("WinCoreManager.WhatsNew.json")!;
        return [.. JsonSerializer.Deserialize<WhatsNewRelease[]>(stream, Options)!.OrderByDescending(release => release.Number)];
    }

    /// <summary>
    /// What the installed version brought: everything after <paramref name="updatedFrom"/>, all that is recorded when that version is
    /// unknown, or only the newest entry in a profile that was never updated. A release candidate shows the news of its final version.
    /// </summary>
    internal static WhatsNewRelease[] Since(string? updatedFrom, UpdateVersion installed)
    {
        var known = Releases().Where(release => release.Number.CompareTo(Final(installed)) <= 0);
        if (updatedFrom is null) return [.. known.Take(1)];
        return [.. UpdateVersion.TryParse(updatedFrom, out var previous)
            ? known.Where(release => release.Number.CompareTo(Final(previous)) > 0) : known];
    }

    private static UpdateVersion Final(UpdateVersion version) => version with { Prerelease = "" };
}
