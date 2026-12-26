using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class InitialLanguageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wincore-initial-language-").FullName;
    private string Executable => Path.Combine(_root, "application");
    private string LocalData => Path.Combine(_root, "custom-data");
    private string PortableSettings => Path.Combine(Executable, "settings.json");
    private string LocalSettings => Path.Combine(LocalData, "settings.json");

    [Theory]
    [InlineData(false, LocalizationService.English, "Starting WinCore Manager...")]
    [InlineData(false, LocalizationService.Spanish, "Iniciando WinCore Manager...")]
    [InlineData(true, LocalizationService.Portuguese, "Iniciando o WinCore Manager...")]
    public Task First_confirmation_persists_the_choice_for_the_splash_and_the_next_launch(
        bool portable, string language, string splashStatus) => WpfTestThread.Run(() =>
    {
        const string marker = """{"PortableMode":true}""";
        if (portable) Write(PortableSettings, marker);
        var settings = Open();
        Assert.True(settings.NeedsInitialLanguageSelection);
        Assert.Equal(portable ? Path.Combine(Executable, "Data") : LocalData, settings.DataDirectory);

        var window = new InitialLanguageWindow(settings.TrySaveInitialLanguage);
        var interaction = Exercise(window, () =>
        {
            Assert.False(window.ContinueButton.IsEnabled);
            var radio = language switch
            {
                LocalizationService.English => window.EnglishOption,
                LocalizationService.Spanish => window.SpanishOption,
                _ => window.PortugueseOption,
            };
            radio.IsChecked = true;
            Assert.True(window.ContinueButton.IsEnabled);
            if (portable) Assert.Equal(marker, File.ReadAllText(PortableSettings));
            else Assert.False(File.Exists(LocalSettings));
            PressContinue(window);
        });
        Assert.True(window.ShowDialog());
        interaction.GetAwaiter().GetResult();

        var reopened = Open();
        Assert.False(reopened.NeedsInitialLanguageSelection);
        Assert.Equal(language, reopened.Settings.Language);
        Assert.Equal(!portable, File.Exists(LocalSettings));
        Assert.Equal(portable, File.Exists(PortableSettings));
        Assert.True(reopened.Settings.CheckUpdatesOnStartup);

        var locale = LocalizationService.Current;
        locale.Apply(reopened.Settings.Language);
        var splash = new SplashWindow(AppTheme.Light, locale["Shell.Tagline"], "1.0.0-rc.22", locale["Splash.Services"]);
        Assert.Equal(splashStatus, splash.Status.Text);
        Assert.Equal(locale["Shell.Tagline"], splash.Tagline.Text);
        splash.Close();

        var nextLanguage = language == LocalizationService.English ? LocalizationService.Portuguese : LocalizationService.English;
        Assert.True(locale.Select(reopened, nextLanguage));
        Assert.Equal(nextLanguage, Open().Settings.Language);
        Assert.False(Open().NeedsInitialLanguageSelection);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("es-MX", true, false, false)]
    [InlineData("es-ES", true, false, false)]
    [InlineData("en-GB", false, true, false)]
    [InlineData("pt-PT", false, false, true)]
    [InlineData("fr-FR", false, false, false)]
    public Task The_first_run_preselects_the_windows_language_when_supported(
        string systemLanguage, bool spanish, bool english, bool portuguese) => WpfTestThread.Run(async () =>
    {
        var settings = Open();
        var window = new InitialLanguageWindow(settings.TrySaveInitialLanguage, systemLanguage);
        var interaction = Exercise(window, () =>
        {
            Assert.Equal(spanish, window.SpanishOption.IsChecked);
            Assert.Equal(english, window.EnglishOption.IsChecked);
            Assert.Equal(portuguese, window.PortugueseOption.IsChecked);
            Assert.Equal(spanish || english || portuguese, window.ContinueButton.IsEnabled);
            window.Close();
        });
        await interaction;
    });

    [Theory]
    [InlineData(false, "", "pt-BR")]
    [InlineData(true, "", "pt-BR")]
    [InlineData(false, "\"Language\":\"en-US\",", "en-US")]
    [InlineData(true, "\"Language\":\"EN-us\",", "en-US")]
    [InlineData(true, "\"Language\":\"es-ES\",", "es-ES")]
    public Task Previous_settings_keep_their_locale_and_are_not_rewritten(bool portable, string language, string expected) => WpfTestThread.Run(() =>
    {
        var path = portable ? PortableSettings : LocalSettings;
        var json = "{" + language + "\"PortableMode\":" + (portable ? "true" : "false") +
            ",\"Theme\":\"Dark\",\"CheckUpdatesOnStartup\":false,\"AskBeforeClosing\":false,\"HistoryRetentionDays\":17}";
        Write(path, json);

        var settings = Open();
        var localization = new LocalizationService();
        localization.Apply(settings.Settings.Language);
        Assert.False(settings.NeedsInitialLanguageSelection);
        Assert.Equal(expected, localization.CultureName);
        Assert.Equal("Dark", settings.Settings.Theme);
        Assert.False(settings.Settings.CheckUpdatesOnStartup);
        Assert.False(settings.Settings.AskBeforeClosing);
        Assert.Equal(17, settings.Settings.HistoryRetentionDays);
        Assert.Equal(json, File.ReadAllText(path));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_previous_session_can_be_recognized_without_saved_preferences(bool portable)
    {
        if (portable) Write(PortableSettings, """{"PortableMode":true}""");
        var settings = Open();
        Directory.CreateDirectory(settings.DataDirectory);
        Assert.True(settings.NeedsInitialLanguageSelection);
        Write(settings.HistoryDatabasePath, "existing history");
        Assert.False(Open().NeedsInitialLanguageSelection);
        Assert.Equal("existing history", File.ReadAllText(settings.HistoryDatabasePath));
    }

    [Fact]
    public Task Closing_before_confirmation_leaves_the_decision_for_the_next_launch() => WpfTestThread.Run(() =>
    {
        var window = new InitialLanguageWindow(Open().TrySaveInitialLanguage);
        var interaction = Exercise(window, () => window.EnglishOption.IsChecked = true);
        Assert.False(window.ShowDialog());
        interaction.GetAwaiter().GetResult();
        Assert.False(File.Exists(LocalSettings));
        Assert.True(Open().NeedsInitialLanguageSelection);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_failed_write_keeps_the_dialog_open_and_a_retry_can_save() => WpfTestThread.Run(() =>
    {
        var settings = Open();
        Directory.CreateDirectory(LocalSettings);
        var window = new InitialLanguageWindow(settings.TrySaveInitialLanguage);
        var interaction = Exercise(window, () =>
        {
            window.PortugueseOption.IsChecked = true;
            PressContinue(window);
            Assert.True(window.IsVisible);
            Assert.Equal(Visibility.Visible, window.SaveError.Visibility);
            Assert.True(window.ContinueButton.IsEnabled);
            Assert.Null(settings.Settings.Language);
            Assert.True(settings.NeedsInitialLanguageSelection);
            Assert.Empty(Directory.GetFiles(LocalData, "*.tmp"));
            Directory.Delete(LocalSettings);
            PressContinue(window);
        });
        Assert.True(window.ShowDialog());
        interaction.GetAwaiter().GetResult();
        Assert.Equal(LocalizationService.Portuguese, Open().Settings.Language);
        return Task.CompletedTask;
    });

    [Fact]
    public void An_unreadable_legacy_file_remains_untouched()
    {
        Write(LocalSettings, "{");
        var settings = Open();
        Assert.NotNull(settings.LoadProblem);
        Assert.False(settings.NeedsInitialLanguageSelection);
        Assert.Equal("{", File.ReadAllText(LocalSettings));
    }

    [Fact]
    public void A_second_installed_copy_cannot_overwrite_newly_saved_local_preferences()
    {
        var first = Open();
        var second = new SettingsService(Path.Combine(_root, "other-application"), LocalData);
        Assert.True(first.NeedsInitialLanguageSelection);
        Assert.True(second.NeedsInitialLanguageSelection);
        Assert.True(first.TrySaveInitialLanguage(LocalizationService.English));
        Assert.False(second.TrySaveInitialLanguage(LocalizationService.Portuguese));
        Assert.Null(second.Settings.Language);
        Assert.Equal(LocalizationService.English, Open().Settings.Language);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_profile_is_offered_the_welcome_board_once_per_version(bool portable)
    {
        if (portable) Write(PortableSettings, """{"PortableMode":true}""");
        Assert.True(Open().TrySaveInitialLanguage(LocalizationService.English));

        // Closing before the board shows keeps the offer for the next launch.
        var next = Open();
        Assert.Equal((1, 0), (Offers(next, "1.1.10"), Offers(next, "1.1.10")));
        Assert.Equal(0, Offers(Open(), "1.1.10"));
        Assert.Equal(1, Offers(Open(), "1.2.0"));
        // Two copies can share these settings: the older one does not restart the tour.
        Assert.Equal((0, 0), (Offers(Open(), "1.1.10"), Offers(Open(), "1.2.0")));
        Assert.Equal(LocalizationService.English, Open().Settings.Language);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_profile_saved_by_an_earlier_version_is_offered_the_board_once_and_keeps_its_preferences(bool portable)
    {
        Write(portable ? PortableSettings : LocalSettings,
            "{\"PortableMode\":" + (portable ? "true" : "false") + ",\"Theme\":\"Light\",\"Language\":\"es-ES\",\"WelcomeBoardPending\":false,\"GamingOverlayInGames\":true}");
        Assert.False(Open().NeedsInitialLanguageSelection);
        Assert.Equal((1, 0), (Offers(Open(), "1.1.10"), Offers(Open(), "1.1.10")));
        var saved = Open().Settings;
        Assert.Equal((portable, "Light", "es-ES", true), (saved.PortableMode, saved.Theme, saved.Language, saved.GamingOverlayInGames));
    }

    [Fact]
    public void A_board_that_cannot_be_remembered_stays_closed_and_one_that_failed_to_open_is_offered_again()
    {
        const string damaged = "{ \"Theme\": ";
        Write(LocalSettings, damaged);
        Assert.Equal(0, Offers(Open(), "1.1.10"));
        Assert.Equal(damaged, File.ReadAllText(LocalSettings));

        Write(LocalSettings, """{"Theme":"Light"}""");
        Assert.False(Open().OfferWelcomeBoard(Version("1.1.10"), () => throw new InvalidOperationException()));
        Assert.Equal((1, "Light"), (Offers(Open(), "1.1.10"), Open().Settings.Theme));
    }

    private static UpdateVersion Version(string text) => UpdateVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    private static int Offers(SettingsService settings, string version)
    {
        var shown = 0;
        Assert.Equal(settings.OfferWelcomeBoard(Version(version), () => shown++), shown == 1);
        return shown;
    }

    private SettingsService Open() => new(Executable, LocalData);

    private static void Write(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static Task Exercise(InitialLanguageWindow window, Action action) =>
        window.Dispatcher.InvokeAsync(() =>
        {
            try { action(); }
            finally { if (window.IsVisible) window.Close(); }
        }, DispatcherPriority.ApplicationIdle).Task;

    private static void PressContinue(InitialLanguageWindow window) =>
        window.ContinueButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
