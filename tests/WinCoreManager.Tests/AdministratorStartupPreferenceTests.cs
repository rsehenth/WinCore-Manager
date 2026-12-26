using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class AdministratorRestartTests : IDisposable
{
    private static readonly string Account = AdministratorStartupPreference.AccountKey("S-1-5-21-10-20-30-1001");
    private static readonly string Other = AdministratorStartupPreference.AccountKey("S-1-5-21-10-20-30-1002");
    private readonly string _root = Directory.CreateTempSubdirectory("wincore-administrator-preference-").FullName;

    [Fact]
    public void Only_an_unelevated_manual_start_for_the_enrolled_account_can_request_elevation()
    {
        var settings = new AppSettings();
        Assert.False(Request([], false, Account));
        settings.AdministratorStartupAccounts.Add(Account);
        Assert.True(Request([], false, Account));
        Assert.True(Request([SetupInstallation.FinishArgument], false, Account)); // opened from the final page of Setup
        Assert.False(Request([SetupInstallation.FinishArgument], true, Account));
        Assert.False(Request([SetupInstallation.AdministratorArgument], false, Account));
        Assert.False(Request([], true, Account));
        Assert.False(Request([], false, Other));
        Assert.False(Request([], false, null));

        Assert.False(Request([SingleInstanceChannel.WindowsStartupArgument], false, Account));
        Assert.False(Request([UpdateReadiness.Option, "pipe", "job", "1.0.0-rc.26"], false, Account));
        Assert.False(Request([UpdateReadiness.ResumePreviousOption], false, Account));
        Assert.False(Request(["--updated-from", "1.0.0-rc.26"], false, Account));
        Assert.False(Request(["--verify-wincore-package", "1.0.0-rc.27"], false, Account));
        Assert.False(Request([AdministratorHandoff.Option], false, Account));
        Assert.False(Request([AdministratorHandoff.StartupOption], false, Account));
        Assert.False(Request(["--future-protocol", "value"], false, Account));

        bool Request(string[] args, bool elevated, string? key) =>
            AdministratorStartupPreference.ShouldRequest(args, elevated, settings, key);
    }

    [Fact]
    public void Automatic_handoff_accepts_only_a_single_process_and_token()
    {
        const string token = "1480fd41ee93420fbf9970420c6568e7";
        var option = AdministratorHandoff.StartupOption;
        var request = Assert.IsType<AdministratorHandoff>(AdministratorHandoff.Parse([option, "123", token]));
        Assert.True(request.IsStartup);
        Assert.Equal(AdministratorPage.Dashboard, request.Page);
        Assert.Equal(123, request.ParentPid);
        Assert.Null(AdministratorHandoff.Parse([option, "123", token, "Drivers"]));
        Assert.Null(AdministratorHandoff.Parse([option, "-1", token]));
        Assert.Null(AdministratorHandoff.Parse([option, "123", new string('0', 32)]));
        Assert.Null(AdministratorHandoff.Parse([option, "123", @"C:\program.exe"]));
        Assert.Null(AdministratorHandoff.Parse([option, "123"]));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[true,null,12,{},\"S-1-5-21-1\",\"foo\"]")]
    public void Invalid_or_unbound_preferences_leave_elevation_off_without_discarding_other_settings(string value)
    {
        var localData = Directory.CreateDirectory(Path.Combine(_root, "local")).FullName;
        File.WriteAllText(Path.Combine(localData, "settings.json"),
            $$"""{"Theme":"Dark","SidebarCollapsed":true,"AdministratorStartupAccounts":{{value}}}""");
        var service = new SettingsService(Path.Combine(_root, "portable"), localData);
        Assert.Empty(service.Settings.AdministratorStartupAccounts);
        Assert.True(service.Settings.SidebarCollapsed);
        Assert.Equal("Dark", service.Settings.Theme);
        Assert.Null(service.LoadProblem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Preference_round_trips_in_both_storage_modes_and_a_second_account_can_opt_out_independently(bool portable)
    {
        var application = Directory.CreateDirectory(Path.Combine(_root, "portable")).FullName;
        var localData = Path.Combine(_root, "local");
        if (portable) File.WriteAllText(Path.Combine(application, "settings.json"), """{"PortableMode":true}""");
        SettingsService Open() => new(application, localData);

        var first = Open();
        Assert.False(AdministratorStartupPreference.IsEnabled(first.Settings, Account));
        first.Settings.AdministratorStartupAccounts.Add(Account);
        first.Save();
        var second = Open();
        Assert.True(AdministratorStartupPreference.IsEnabled(second.Settings, Account));
        Assert.False(AdministratorStartupPreference.IsEnabled(second.Settings, Other));
        second.Settings.AdministratorStartupAccounts.Add(Other);
        second.Save();

        var later = Open();
        later.Settings.AdministratorStartupAccounts.Remove(Other);
        later.Settings.SidebarCollapsed = true;
        later.Save();
        var saved = Open().Settings;
        Assert.Equal(portable, saved.PortableMode);
        Assert.True(saved.SidebarCollapsed);
        Assert.True(AdministratorStartupPreference.IsEnabled(saved, Account));
        Assert.False(AdministratorStartupPreference.IsEnabled(saved, Other));
    }

    [Fact]
    public void Setup_saves_the_choice_without_skipping_the_first_run_or_touching_other_preferences()
    {
        var application = Directory.CreateDirectory(Path.Combine(_root, "installed")).FullName;
        File.WriteAllText(Path.Combine(application, SetupInstallation.Marker), "");
        var file = Path.Combine(_root, "profile", "Installed", "settings.json");
        SettingsService Open() => new(application, Path.Combine(_root, "profile"));
        var probe = AdministratorProtection.Probe;
        try
        {
            AdministratorProtection.Probe = () => false;
            // Another account would answer the prompt, or the app is running: nothing is written.
            Assert.Equal("Administrator.DifferentAccountNotice", SetupFinisher.EnableAdministratorStartup(Open(), true, false, Account));
            Assert.Equal("Administrator.SetupNotSaved", SetupFinisher.EnableAdministratorStartup(Open(), false, true, Account));
            AdministratorProtection.Probe = () => true;
            Assert.Equal("Administrator.DifferentAccountNotice", SetupFinisher.EnableAdministratorStartup(Open(), true, true, Account));
            Assert.False(File.Exists(file));
            AdministratorProtection.Probe = () => false;

            Assert.Null(SetupFinisher.EnableAdministratorStartup(Open(), true, true, Account));
            var first = Open();
            Assert.True(first.NeedsInitialLanguageSelection);
            Assert.True(AdministratorStartupPreference.IsEnabled(first.Settings, Account));
            Assert.True(first.TrySaveInitialLanguage(LocalizationService.Spanish));

            first.Settings.Theme = "Light";
            first.Settings.AdministratorStartupAccounts.Clear(); // turned off in Settings
            first.Save();
            Assert.Null(SetupFinisher.EnableAdministratorStartup(Open(), true, true, Account));
            var saved = Open().Settings;
            Assert.Equal(("Light", LocalizationService.Spanish, Account), (saved.Theme, saved.Language, Assert.Single(saved.AdministratorStartupAccounts)));

            File.WriteAllText(file, "{ damaged");
            Assert.Equal("Administrator.SetupNotSaved", SetupFinisher.EnableAdministratorStartup(Open(), true, true, Account));
            Assert.Equal("{ damaged", File.ReadAllText(file));
        }
        finally { AdministratorProtection.Probe = probe; }
    }

    [Fact]
    public void Administrator_protection_turns_the_preference_off_once_and_never_back_on()
    {
        var account = AdministratorStartupPreference.CurrentAccountKey()!;
        var application = Directory.CreateDirectory(Path.Combine(_root, "protection")).FullName;
        var localData = Path.Combine(_root, "protection-local");
        var store = new SettingsService(application, localData);
        store.Settings.AdministratorStartupAccounts.Add(account);
        store.Settings.AdministratorStartupAccounts.Add(Other);
        store.Save();
        var probe = AdministratorProtection.Probe;
        var notice = App.SingleInstanceNoticeDialog;
        var notices = new List<string>();
        try
        {
            AdministratorProtection.Probe = () => true;
            App.SingleInstanceNoticeDialog = notices.Add;
            var enrolled = new SettingsViewModel(new SettingsService(application, localData), new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet());
            Assert.True(enrolled.IsAdministratorProtectionActive);
            Assert.True(enrolled.CanSetAlwaysRunAsAdministrator);

            App.StopAdministratorStartup(new SettingsService(application, localData));
            var saved = new SettingsService(application, localData).Settings;
            Assert.False(AdministratorStartupPreference.IsEnabled(saved, account));
            Assert.True(AdministratorStartupPreference.IsEnabled(saved, Other));
            Assert.Equal(LocalizationService.Current["Administrator.ProtectionStartupNotice"], Assert.Single(notices));
            Assert.False(AdministratorStartupPreference.ShouldRequest([], false, saved, account));

            var settings = new SettingsViewModel(new SettingsService(application, localData), new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet());
            Assert.False(settings.CanSetAlwaysRunAsAdministrator);
            Assert.False(settings.TrySetAlwaysRunAsAdministrator(true));
            Assert.False(settings.AlwaysRunAsAdministrator);

            AdministratorProtection.Probe = () => false;
            var unprotected = new SettingsViewModel(new SettingsService(application, localData), new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet());
            Assert.False(unprotected.IsAdministratorProtectionActive);
            Assert.True(unprotected.CanSetAlwaysRunAsAdministrator);
        }
        finally
        {
            AdministratorProtection.Probe = probe;
            App.SingleInstanceNoticeDialog = notice;
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}

public sealed partial class StartupPresentationTests
{
    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, "Sempre iniciar como administrador",
        "Solicitar privilégios administrativos automaticamente ao abrir o WinCore Manager. A inicialização com o Windows continua em modo padrão.",
        "Sempre iniciar o WinCore Manager como administrador.")]
    [InlineData("en-US", AppTheme.Light, "Always run as administrator",
        "Automatically request administrative privileges when opening WinCore Manager. Starting with Windows stays in standard mode.",
        "Always start WinCore Manager as administrator.")]
    public Task Administrator_opt_in_is_localized_explicit_and_independent_of_windows_startup(
        string language, AppTheme theme, string label, string description, string rememberLabel) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        var shell = new ScreenFixture().CreateMain();
        var model = shell.Settings;
        var window = SidebarWindow(shell);
        try
        {
            shell.NavItems.Single(item => item.ViewModel == model).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var page = Assert.Single(Descendants<SettingsPage>(window));
            var toggle = Assert.IsType<CheckBox>(page.FindName("AlwaysRunAsAdministratorToggle"));
            Assert.Equal(label, toggle.Content);
            Assert.Equal(description, AutomationProperties.GetHelpText(toggle));
            Assert.False(toggle.IsChecked);
            var control = Assert.IsAssignableFrom<IToggleProvider>(
                new CheckBoxAutomationPeer(toggle).GetPattern(PatternInterface.Toggle));
            control.Toggle();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(model.AlwaysRunAsAdministrator);
            Assert.False(model.StartWithWindows);
            control.Toggle();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(model.AlwaysRunAsAdministrator);
        }
        finally { window.Close(); }

        var dialog = LocalizedDialog.CreateAdministratorConfirmation(null, offerPreference: true);
        var remember = Assert.IsType<CheckBox>(dialog.FindName("RememberAdministratorOption"));
        Assert.Equal(rememberLabel, Assert.IsType<TextBlock>(remember.Content).Text);
        Assert.NotEmpty(AutomationProperties.GetHelpText(remember));
        Assert.False(dialog.RememberAdministratorStartup);
        Assert.True(Assert.IsType<Button>(dialog.FindName("CancelButton")).IsDefault);
        remember.IsChecked = true;
        Assert.True(dialog.RememberAdministratorStartup);
        Assert.False(model.AlwaysRunAsAdministrator);
        dialog.Close();

        var optedIn = LocalizedDialog.CreateAdministratorConfirmation(null, offerPreference: false);
        Assert.Equal(Visibility.Collapsed, Assert.IsType<StackPanel>(optedIn.FindName("AdministratorStartupOption")).Visibility);
        Assert.False(optedIn.RememberAdministratorStartup);
        optedIn.Close();
    });
}
