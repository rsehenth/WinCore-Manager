using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Localization;

namespace WinCoreManager.Models;

public sealed class AppSettings
{
    internal const int DefaultWidgetOpacity = 90;
    internal const int MinimumWidgetOpacity = 55;
    public int WinGetInactivitySeconds { get; set; } = 120;

    public bool PortableMode { get; set; }

    public int HistoryRetentionDays { get; set; } = 365;

    public string? OfficialRepositoryUrl { get; set; }

    public string? UpdateChannel { get; set; }

    // Keep the persisted key so installations that already opted out stay opted out.
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool AskBeforeClosing { get; set; } = true;
    public bool StartWithWindows { get; set; }

    // Gaming Boost: both off until the user turns the overlay on; measuring may ask for administrator permission.
    public bool GamingOverlayInGames { get; set; }
    public bool GamingOverlayMeasure { get; set; }

    // Efeitos sonoros; ausentes em configurações antigas, onde valem como habilitados.
    public bool StartupSoundEnabled { get; set; } = true;
    public bool TaskCompletionSoundEnabled { get; set; } = true;

    // Operational notifications delivered via Windows tray; enabled by default.
    public bool WindowsNotificationsEnabled { get; set; } = true;

    // Opens the failure review after a batch; absent in settings saved before 1.1.7, where it counts as enabled.
    public bool ShowUpdateFailureReview { get; set; } = true;

    // A portable settings file can be shared by several Windows accounts.
    public HashSet<string> AdministratorStartupAccounts { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Skin escolhida ("Dark" ou "Light"). Texto, não enum: um valor inválido no arquivo não pode descartar as outras preferências.</summary>
    public string? Theme { get; set; }

    [JsonConverter(typeof(LanguageSettingConverter))]
    public string? Language { get; set; }

    public List<HiddenUpdate> HiddenUpdates { get; set; } = [];

    // Separate list: a version before 1.1.9 would read these entries as permanently hidden apps.
    public List<HiddenUpdate> IgnoredUpdateVersions { get; set; } = [];
    public double? UpdatesListRatio { get; set; }
    public bool HardwareFullList { get; set; }
    /// <summary>Menu lateral recolhido. Ausente em configurações antigas: expandido, o padrão.</summary>
    public bool SidebarCollapsed { get; set; }
    /// <summary>Last version that had its opening board handled, <see cref="Services.SettingsService.NewProfile"/> before the welcome board, or absent in a profile saved before 1.1.10.</summary>
    public string? WelcomeBoardVersion { get; set; }
    /// <summary>What the last update replaced, so Settings reopens the same news. Absent in a profile that was never updated.</summary>
    public string? UpdatedFromVersion { get; set; }
    /// <summary>The introduction of Advanced Diagnostics reached the screen once in this profile.</summary>
    public bool DiagnosticsIntroShown { get; set; }
    public string? TweaksMode { get; set; }
    // Names, not enum values: an unknown one must not discard the other preferences. WidgetLook reads them.
    public string? WidgetLayout { get; set; }
    public string? WidgetColor { get; set; }
    public int WidgetItems { get; set; } = (int)Models.WidgetItems.All;
    public int WidgetSize { get; set; } = 100;
    public int WidgetOpacity { get; set; } = DefaultWidgetOpacity;
    public bool WidgetAlwaysOnTop { get; set; }
    public int? WidgetX { get; set; }
    public int? WidgetY { get; set; }
}

/// <param name="Version">Null hides every update of the package; a value hides only that offered version.</param>
public sealed record HiddenUpdate(string Name, string Id, string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Version = null)
{
    [JsonIgnore]
    public string Scope => Version is null ? LocalizationService.Source("UpdatesList.ScopeAll")
        : LocalizationService.Source("UpdatesList.ScopeVersion", Version);
}

internal sealed class LanguageSettingConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
