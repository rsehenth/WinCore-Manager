using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

public class SettingsServiceTests
{
    [Fact]
    public void Ativar_portatil_preserva_configuracao_local_e_desativar_retorna_ao_banco_local()
    {
        var root = new TestSettings().DataDirectory;
        var executableDirectory = Path.Combine(root, "portable");
        var localDirectory = Path.Combine(root, "local");
        var settings = new SettingsService(executableDirectory, localDirectory);
        settings.Settings.HistoryRetentionDays = 30;
        settings.Save();

        settings.Settings.PortableMode = true;
        settings.Settings.HistoryRetentionDays = 7;
        settings.Save();
        Assert.Contains("30", File.ReadAllText(Path.Combine(localDirectory, "settings.json")));

        var portable = new SettingsService(executableDirectory, localDirectory);
        Assert.True(portable.Settings.PortableMode);
        Assert.Equal(Path.Combine(executableDirectory, "Data", "history.db"), portable.HistoryDatabasePath);
        Assert.Equal(7, portable.Settings.HistoryRetentionDays);

        portable.Settings.PortableMode = false;
        portable.Save();

        var local = new SettingsService(executableDirectory, localDirectory);
        Assert.False(local.Settings.PortableMode);
        Assert.Equal(Path.Combine(localDirectory, "history.db"), local.HistoryDatabasePath);
        Assert.Equal(7, local.Settings.HistoryRetentionDays);
    }

    [Fact]
    public void Marcador_portatil_bloqueado_preserva_modo_e_arquivo_original()
    {
        var root = new TestSettings().DataDirectory;
        Directory.CreateDirectory(root);
        var marker = Path.Combine(root, "settings.json");
        const string original = "{\"PortableMode\":true,\"HistoryRetentionDays\":23}";
        File.WriteAllText(marker, original);
        SettingsService settings;
        using (File.Open(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            settings = new SettingsService(root, Path.Combine(root, "local"));
            Assert.True(settings.Settings.PortableMode);
            Assert.Equal(Path.Combine(root, "Data"), settings.DataDirectory);
            Assert.Equal(0, settings.Settings.HistoryRetentionDays);
        }

        Assert.Throws<IOException>(() => settings.Save());
        Assert.Equal(original, File.ReadAllText(marker));
        Assert.Equal(23, new SettingsService(root, Path.Combine(root, "local")).Settings.HistoryRetentionDays);
    }

    [Fact]
    public void CampoInvalidoPreservaOutrasPreferencias()
    {
        var root = new TestSettings().DataDirectory;
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "settings.json"), """{"PortableMode":true,"HistoryRetentionDays":[],"Language":"en-US","Theme":"Light"}""");
        var settings = new SettingsService(root, Path.Combine(root, "local"));
        Assert.True(settings.Settings.PortableMode);
        Assert.Equal(365, settings.Settings.HistoryRetentionDays);
        Assert.Equal("en-US", settings.Settings.Language);
        Assert.Equal("Light", settings.Settings.Theme);
    }

    [Fact]
    public void The_removed_Full_Black_skin_becomes_Dark_and_every_other_preference_stays()
    {
        var root = new TestSettings().DataDirectory;
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "settings.json"),
            """{"PortableMode":true,"Theme":"FullBlack","Language":"es-ES","HistoryRetentionDays":17,"CheckUpdatesOnStartup":false,"GamingOverlayInGames":true,"WelcomeBoardVersion":"1.1.10"}""");
        SettingsService Open() => new(root, Path.Combine(root, "local"));
        var settings = Open();
        Assert.Equal(AppTheme.Dark, ThemeService.Parse(settings.Settings.Theme));
        settings.Save();
        var saved = Open().Settings;
        Assert.Equal(("Dark", "es-ES", 17, false, true, "1.1.10"),
            (saved.Theme, saved.Language, saved.HistoryRetentionDays, saved.CheckUpdatesOnStartup, saved.GamingOverlayInGames, saved.WelcomeBoardVersion));
    }

    [Fact]
    public void Marcador_portatil_legado_sem_propriedade_continua_ativando_modo_portatil()
    {
        var root = new TestSettings().DataDirectory;
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "settings.json"), "{}");

        var settings = new SettingsService(root, Path.Combine(root, "local"));

        Assert.True(settings.Settings.PortableMode);
        Assert.Equal(Path.Combine(root, "Data", "history.db"), settings.HistoryDatabasePath);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    public void JsonIlegivelPreservaMarcadorModoEConteudo(string original)
    {
        var root = new TestSettings().DataDirectory;
        var local = Path.Combine(root, "local");
        Directory.CreateDirectory(local);
        var marker = Path.Combine(root, "settings.json");
        File.WriteAllText(marker, original);
        File.WriteAllText(Path.Combine(local, "settings.json"), """{"Language":"en-US"}""");

        var settings = new SettingsService(root, local);
        Assert.True(settings.Settings.PortableMode);
        Assert.Equal(Path.Combine(root, "Data"), settings.DataDirectory);
        Assert.Equal(0, settings.Settings.HistoryRetentionDays);
        Assert.Contains(marker, settings.LoadProblem);
        Assert.Throws<IOException>(settings.Save);
        Assert.Equal(original, File.ReadAllText(marker));
    }

    [Fact]
    public void WindowsNotifications_default_enabled_and_persists_roundtrip()
    {
        var root = new TestSettings().DataDirectory;
        var executableDirectory = Path.Combine(root, "app");
        var localDirectory = Path.Combine(root, "local");
        Directory.CreateDirectory(localDirectory);
        File.WriteAllText(Path.Combine(localDirectory, "settings.json"), """{"Language":"en-US"}""");

        // Legacy settings file without the new key defaults to enabled.
        var initial = new SettingsService(executableDirectory, localDirectory);
        Assert.True(initial.Settings.WindowsNotificationsEnabled);
        Assert.True(initial.Settings.ShowUpdateFailureReview);

        initial.Settings.WindowsNotificationsEnabled = false;
        initial.Settings.ShowUpdateFailureReview = false;
        initial.Save();

        var reloaded = new SettingsService(executableDirectory, localDirectory);
        Assert.False(reloaded.Settings.WindowsNotificationsEnabled);
        Assert.False(reloaded.Settings.ShowUpdateFailureReview);

        reloaded.Settings.WindowsNotificationsEnabled = true;
        reloaded.Save();

        var reEnabled = new SettingsService(executableDirectory, localDirectory);
        Assert.True(reEnabled.Settings.WindowsNotificationsEnabled);
    }

    /// <summary>The file is read property by property, so a preference that nobody reads back is lost at the next start.</summary>
    [Fact]
    public void Every_preference_survives_a_restart()
    {
        var root = new TestSettings().DataDirectory;
        var service = new SettingsService(root, Path.Combine(root, "local"));
        var changed = service.Settings;
        changed.PortableMode = true;
        changed.WinGetInactivitySeconds = 45;
        changed.HistoryRetentionDays = 30;
        changed.OfficialRepositoryUrl = "https://example.test/repository";
        changed.UpdateChannel = "Beta";
        changed.CheckUpdatesOnStartup = changed.AskBeforeClosing = false;
        changed.StartWithWindows = true;
        changed.GamingOverlayInGames = changed.GamingOverlayMeasure = true;
        changed.StartupSoundEnabled = changed.TaskCompletionSoundEnabled = false;
        changed.WindowsNotificationsEnabled = changed.ShowUpdateFailureReview = false;
        changed.AdministratorStartupAccounts.Add(new string('A', 64));
        changed.Theme = "Light";
        changed.Language = "en-US";
        changed.HiddenUpdates.Add(new("App", "Fixture.App", "winget"));
        changed.IgnoredUpdateVersions.Add(new("App", "Fixture.App", "winget", "1.2"));
        changed.UpdatesListRatio = 0.4;
        changed.HardwareFullList = changed.SidebarCollapsed = true;
        (changed.WelcomeBoardVersion, changed.UpdatedFromVersion) = ("1.1.10", "1.1.9");
        changed.DiagnosticsIntroShown = true;
        changed.TweaksMode = "Advanced";
        (changed.WidgetLayout, changed.WidgetColor, changed.WidgetItems, changed.WidgetSize) = ("Orbit", "Teal", 21, 120);
        changed.WidgetOpacity = 70;
        changed.WidgetAlwaysOnTop = true;
        (changed.WidgetX, changed.WidgetY) = (12, 34);

        // A new preference has to be added above, which is what makes this test notice that it is not read.
        var defaults = JsonSerializer.SerializeToElement(new AppSettings());
        var expected = JsonSerializer.SerializeToElement(changed);
        Assert.DoesNotContain(expected.EnumerateObject(), item => item.Value.GetRawText() == defaults.GetProperty(item.Name).GetRawText());
        service.Save();

        Assert.Equal(expected.GetRawText(), JsonSerializer.Serialize(new SettingsService(root, Path.Combine(root, "local")).Settings));
    }
}
