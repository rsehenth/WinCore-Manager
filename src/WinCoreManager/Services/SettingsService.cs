using System.IO;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Services;

public interface ISettingsService
{
    AppSettings Settings { get; }

    /// <summary>Diretório onde histórico e configurações vivem nesta sessão (resolvido na inicialização).</summary>
    string DataDirectory { get; }

    string HistoryDatabasePath { get; }

    void Save();
}

public sealed class SettingsService : ISettingsService
{
    private const string SettingsFileName = "settings.json";
    /// <summary>Welcome board state of a profile created by this app and not greeted yet.</summary>
    internal const string NewProfile = "new";
    /// <summary>Update source of a profile whose previous version was not recorded: 1.1.8 or older.</summary>
    internal const string EarlierVersion = "earlier";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _portableSettingsPath;
    private readonly string _localSettingsPath;
    private readonly IOException? _portableLoadError;
    private readonly IOException? _localLoadError;
    // The file holds only the portable marker or Setup's administrator choice: the first run still has to happen.
    private readonly bool _seedOnly;
    private bool _hasUserSettings;
    private bool _portableMarkerActive;
    public bool IsInstalled { get; }

    public SettingsService() : this(AppContext.BaseDirectory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager"))
    {
    }

    internal SettingsService(string executableDirectory, string localDataDirectory)
    {
        // Modo portátil: settings.json junto ao executável.
        IsInstalled = SetupInstallation.IsInstalled(executableDirectory);
        localDataDirectory = SetupInstallation.UserDataDirectory(executableDirectory, localDataDirectory);
        _portableSettingsPath = Path.Combine(executableDirectory, SettingsFileName);
        _localSettingsPath = Path.Combine(localDataDirectory, SettingsFileName);
        var portableSettings = IsInstalled ? null : Load(_portableSettingsPath, defaultPortableMode: true, out _portableLoadError, out _seedOnly);
        var portable = portableSettings?.PortableMode == true;
        _portableMarkerActive = portable;
        var saved = portable ? portableSettings : Load(_localSettingsPath, defaultPortableMode: false, out _localLoadError, out _seedOnly);
        _hasUserSettings = saved is not null && !_seedOnly;
        Settings = saved ?? new AppSettings();
        Settings.PortableMode = portable;
        DataDirectory = portable ? Path.Combine(executableDirectory, "Data") : localDataDirectory;
        HistoryDatabasePath = Path.Combine(DataDirectory, "history.db");
        if (NeedsInitialLanguageSelection) Settings.WelcomeBoardVersion = NewProfile;
    }

    public AppSettings Settings { get; }

    public string DataDirectory { get; }

    public string HistoryDatabasePath { get; }

    internal string? LoadProblem => (_portableLoadError ?? _localLoadError)?.Message;

    // A distribuição portátil inclui somente o marcador. Histórico e cache identificam uso
    // anterior mesmo se uma versão antiga nunca chegou a gravar preferências.
    internal bool NeedsInitialLanguageSelection => !_hasUserSettings && LoadProblem is null &&
        !File.Exists(HistoryDatabasePath) && !Directory.Exists(Path.Combine(DataDirectory, "IconCache"));

    internal bool TrySaveInitialLanguage(string language)
    {
        if (!NeedsInitialLanguageSelection || !LocalizationService.IsSupported(language))
            return false;

        var previous = Settings.Language;
        Settings.Language = language;
        try
        {
            // Cópias instaladas em diretórios diferentes podem compartilhar as preferências locais.
            // Permita substituir apenas o marcador portátil ou a escolha do instalador, protegidos pela instância dessa cópia.
            SaveAtomically(_portableMarkerActive ? _portableSettingsPath : _localSettingsPath, overwrite: _seedOnly);
            _hasUserSettings = true;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Settings.Language = previous;
            DiagnosticTrace.Operation("startup.language", error, "language preference was not saved");
            return false;
        }
    }

    /// <summary>
    /// Shows one board at most: the welcome board once in a new profile, or the news once after an update. The version is saved before
    /// the board shows, so closing it never brings it back. Without a saved version it stays closed: it would return at every start.
    /// </summary>
    internal bool OfferOpeningBoard(UpdateVersion version, UpdateVersion? updatedFrom, Action welcome, Action whatsNew)
    {
        var (handled, source) = (Settings.WelcomeBoardVersion, Settings.UpdatedFromVersion);
        var previous = UpdateVersion.TryParse(handled, out var parsed) ? parsed : null;
        // Two copies can share these settings: the older one repeats nothing.
        if (previous?.CompareTo(version) >= 0) return false;
        var fresh = handled == NewProfile;
        Settings.WelcomeBoardVersion = version.ToString();
        if (!fresh) Settings.UpdatedFromVersion = (previous ?? updatedFrom)?.ToString() ?? EarlierVersion;
        try { Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            (Settings.WelcomeBoardVersion, Settings.UpdatedFromVersion) = (handled, source);
            DiagnosticTrace.Operation("startup.opening-board", error, "board not offered: its state was not saved");
            return false;
        }
        try { (fresh ? welcome : whatsNew)(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // It never reached the screen: the next start offers it again.
            DiagnosticTrace.Operation("startup.opening-board", error, "board not shown");
            (Settings.WelcomeBoardVersion, Settings.UpdatedFromVersion) = (handled, source);
            try { Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return false;
        }
        return true;
    }

    /// <summary>
    /// Shows the introduction of Advanced Diagnostics once per profile. <paramref name="open"/> calls back when the window is on the screen,
    /// and only then it counts as shown: a window that failed before that is offered again.
    /// </summary>
    internal bool OfferDiagnosticsIntro(Action<Action> open)
    {
        if (Settings.DiagnosticsIntroShown) return false;
        try
        {
            open(() =>
            {
                Settings.DiagnosticsIntroShown = true;
                try { Save(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // It stays closed in this session and returns in the next one.
                    DiagnosticTrace.Operation("fixmypc.intro", error, "introduction state was not saved");
                }
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("fixmypc.intro", error, "introduction not shown");
        }
        return Settings.DiagnosticsIntroShown;
    }

    /// <summary>
    /// The choice made on the final page of Setup. A profile that never opened the app receives only this value, so its first run
    /// still asks for the language.
    /// </summary>
    internal void EnableAdministratorStartup(string account)
    {
        if (!Settings.AdministratorStartupAccounts.Add(account)) return;
        if (_hasUserSettings) Save();
        else SaveAtomically(_localSettingsPath, new { Settings.AdministratorStartupAccounts });
    }

    public void Save()
    {
        if (IsInstalled) Settings.PortableMode = false;
        if (_portableLoadError is not null)
        {
            throw _portableLoadError;
        }
        if (!Settings.PortableMode)
        {
            if (_localLoadError is not null)
            {
                throw _localLoadError;
            }
            if (_portableMarkerActive)
            {
                _ = Load(_localSettingsPath, defaultPortableMode: false, out var targetError, out _);
                if (targetError is not null) throw targetError;
            }
        }

        var targetPath = Settings.PortableMode ? _portableSettingsPath : _localSettingsPath;
        SaveAtomically(targetPath);
        if (!Settings.PortableMode && _portableMarkerActive)
        {
            // Disable this copy's portable marker after local preferences are safely written.
            SaveAtomically(_portableSettingsPath);
        }

        _portableMarkerActive = Settings.PortableMode;
        _hasUserSettings = true;
    }

    private void SaveAtomically(string path, object? content = null, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, content ?? Settings, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep the original save error if the temporary file could not be cleaned up.
            }
        }
    }

    private static AppSettings? Load(string path, bool defaultPortableMode, out IOException? loadError, out bool seedOnly)
    {
        loadError = null;
        seedOnly = false;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var loaded = new AppSettings { PortableMode = defaultPortableMode };
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (root.TryGetProperty(nameof(AppSettings.PortableMode), out var mode)
                && mode.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.PortableMode = mode.GetBoolean();
            }
            seedOnly = root.GetPropertyCount() == 1 && (defaultPortableMode
                ? mode.ValueKind == JsonValueKind.True : root.TryGetProperty(nameof(AppSettings.AdministratorStartupAccounts), out _));

            if (root.TryGetProperty(nameof(AppSettings.HistoryRetentionDays), out var retention)
                && retention.ValueKind == JsonValueKind.Number && retention.TryGetInt32(out var days))
            {
                loaded.HistoryRetentionDays = Math.Clamp(days, 0, 3650);
            }
            if (root.TryGetProperty(nameof(AppSettings.WinGetInactivitySeconds), out var inactivity)
                && inactivity.ValueKind == JsonValueKind.Number && inactivity.TryGetInt32(out var seconds))
            {
                loaded.WinGetInactivitySeconds = Math.Clamp(seconds, 1, 600);
            }
            loaded.Theme = ReadString(root, nameof(AppSettings.Theme));
            // The skin removed in 1.2.0. Dark is the closest one, and an unknown name would fall back to Light.
            if (string.Equals(loaded.Theme?.Trim(), "FullBlack", StringComparison.OrdinalIgnoreCase)) loaded.Theme = nameof(AppTheme.Dark);
            loaded.Language = ReadString(root, nameof(AppSettings.Language));
            loaded.OfficialRepositoryUrl = ReadString(root, nameof(AppSettings.OfficialRepositoryUrl));
            loaded.UpdateChannel = ReadString(root, nameof(AppSettings.UpdateChannel));
            loaded.TweaksMode = ReadMode(root, nameof(AppSettings.TweaksMode));
            if (root.TryGetProperty(nameof(AppSettings.CheckUpdatesOnStartup), out var checkOnStartup)
                && checkOnStartup.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.CheckUpdatesOnStartup = checkOnStartup.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.AskBeforeClosing), out var askBeforeClosing)
                && askBeforeClosing.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.AskBeforeClosing = askBeforeClosing.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.StartWithWindows), out var startWithWindows)
                && startWithWindows.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.StartWithWindows = startWithWindows.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.GamingOverlayInGames), out var overlayInGames)
                && overlayInGames.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.GamingOverlayInGames = overlayInGames.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.GamingOverlayMeasure), out var overlayMeasure)
                && overlayMeasure.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.GamingOverlayMeasure = overlayMeasure.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.StartupSoundEnabled), out var startupSound)
                && startupSound.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.StartupSoundEnabled = startupSound.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.TaskCompletionSoundEnabled), out var completionSound)
                && completionSound.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.TaskCompletionSoundEnabled = completionSound.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.WindowsNotificationsEnabled), out var windowsNotifications)
                && windowsNotifications.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.WindowsNotificationsEnabled = windowsNotifications.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.ShowUpdateFailureReview), out var failureReview)
                && failureReview.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                loaded.ShowUpdateFailureReview = failureReview.GetBoolean();
            }
            if (root.TryGetProperty(nameof(AppSettings.UpdatesListRatio), out var ratio)
                && ratio.ValueKind == JsonValueKind.Number && ratio.TryGetDouble(out var weight)
                && double.IsFinite(weight) && weight > 0 && weight < 1)
            {
                loaded.UpdatesListRatio = weight;
            }
            if (root.TryGetProperty(nameof(AppSettings.HardwareFullList), out var fullList) &&
                fullList.ValueKind is JsonValueKind.True or JsonValueKind.False)
                loaded.HardwareFullList = fullList.GetBoolean();
            if (root.TryGetProperty(nameof(AppSettings.AdministratorStartupAccounts), out var accounts) &&
                accounts.ValueKind == JsonValueKind.Array)
            {
                foreach (var account in accounts.EnumerateArray())
                    if (account.ValueKind == JsonValueKind.String && account.GetString() is { } key &&
                        AdministratorStartupPreference.IsAccountKey(key))
                        loaded.AdministratorStartupAccounts.Add(key);
            }
            if (root.TryGetProperty(nameof(AppSettings.SidebarCollapsed), out var sidebarCollapsed) &&
                sidebarCollapsed.ValueKind is JsonValueKind.True or JsonValueKind.False)
                loaded.SidebarCollapsed = sidebarCollapsed.GetBoolean();
            if (root.TryGetProperty(nameof(AppSettings.DiagnosticsIntroShown), out var introShown) &&
                introShown.ValueKind is JsonValueKind.True or JsonValueKind.False)
                loaded.DiagnosticsIntroShown = introShown.GetBoolean();
            // Only 1.1.9 wrote WelcomeBoardPending, so the key tells which version saved the file.
            loaded.WelcomeBoardVersion = ReadString(root, nameof(AppSettings.WelcomeBoardVersion)) ??
                (root.TryGetProperty("WelcomeBoardPending", out _) ? "1.1.9" : null);
            loaded.UpdatedFromVersion = ReadString(root, nameof(AppSettings.UpdatedFromVersion));
            loaded.WidgetLayout = ReadString(root, nameof(AppSettings.WidgetLayout));
            loaded.WidgetColor = ReadString(root, nameof(AppSettings.WidgetColor));
            loaded.WidgetItems = ReadInt(root, nameof(AppSettings.WidgetItems)) ?? loaded.WidgetItems;
            loaded.WidgetSize = ReadInt(root, nameof(AppSettings.WidgetSize)) ?? loaded.WidgetSize;
            if (ReadInt(root, nameof(AppSettings.WidgetOpacity)) is >= AppSettings.MinimumWidgetOpacity and <= 100 and var opacity)
                loaded.WidgetOpacity = opacity;
            if (root.TryGetProperty(nameof(AppSettings.WidgetAlwaysOnTop), out var topmost) &&
                topmost.ValueKind is JsonValueKind.True or JsonValueKind.False)
                loaded.WidgetAlwaysOnTop = topmost.GetBoolean();
            if (ReadInt(root, nameof(AppSettings.WidgetX)) is { } x &&
                ReadInt(root, nameof(AppSettings.WidgetY)) is { } y)
            {
                loaded.WidgetX = x;
                loaded.WidgetY = y;
            }
            ReadHidden(root, nameof(AppSettings.HiddenUpdates), loaded.HiddenUpdates, withVersion: false);
            ReadHidden(root, nameof(AppSettings.IgnoredUpdateVersions), loaded.IgnoredUpdateVersions, withVersion: true);
            return loaded;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            loadError = new IOException(LocalizationService.Source("Message.SettingsReadProblem", path), ex);
            return new AppSettings { PortableMode = defaultPortableMode, HistoryRetentionDays = 0 };
        }
    }

    private static void ReadHidden(JsonElement root, string property, List<HiddenUpdate> target, bool withVersion)
    {
        if (!root.TryGetProperty(property, out var hidden) || hidden.ValueKind != JsonValueKind.Array) return;
        var keys = new HashSet<(string Source, string Id)>();
        foreach (var entry in hidden.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            var id = ReadString(entry, nameof(HiddenUpdate.Id));
            var source = ReadString(entry, nameof(HiddenUpdate.Source));
            var version = withVersion ? ReadString(entry, nameof(HiddenUpdate.Version)) : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(source) ||
                withVersion && string.IsNullOrWhiteSpace(version) || !keys.Add((source, id)))
                continue;
            var name = ReadString(entry, nameof(HiddenUpdate.Name));
            target.Add(new(string.IsNullOrWhiteSpace(name) ? id : name, id, source, version));
        }
    }

    private static string? ReadString(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? ReadMode(JsonElement root, string key) =>
        ReadString(root, key) is ("Basic" or "Advanced") and var mode ? mode : null;

    private static int? ReadInt(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : null;
}
