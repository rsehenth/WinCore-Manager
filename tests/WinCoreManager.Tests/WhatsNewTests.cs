using System.Windows;
using System.Windows.Controls.Primitives;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class WhatsNewTests
{
    [Fact]
    public void Every_release_is_complete_in_the_three_languages_and_the_installed_version_has_its_entry()
    {
        var releases = WhatsNew.Releases();
        Assert.Contains(releases, release => release.Version == GitHubReleases.InstalledVersion.ToString());
        Assert.Equal(releases.Length, releases.Select(release => release.Version).Distinct().Count());
        Assert.All(releases.SelectMany(release => release.Items), item =>
        {
            foreach (var texts in new[] { item.Title, item.Text })
            {
                Assert.Equal(new[] { LocalizationService.English, LocalizationService.Spanish, LocalizationService.Portuguese }.Order(), texts.Keys.Order());
                Assert.DoesNotContain(texts.Values, string.IsNullOrWhiteSpace);
            }
        });
    }

    [Theory]
    [InlineData("1.1.10", "1.2.0", "1.2.0")]
    [InlineData("1.1.9", "1.2.0", "1.2.0 1.1.10")]
    [InlineData("1.1.8", "1.2.0", "1.2.0 1.1.10 1.1.9")]
    [InlineData("1.0.0", "1.2.0", "1.2.0 1.1.10 1.1.9")]
    [InlineData(SettingsService.EarlierVersion, "1.2.0", "1.2.0 1.1.10 1.1.9")]
    [InlineData("1.1.9", "1.1.10", "1.1.10")]
    [InlineData("1.1.10", "1.2.0-rc.1", "1.2.0")]
    [InlineData(null, "1.2.0", "1.2.0")]
    public void Skipped_versions_are_summed_up_to_the_installed_one(string? updatedFrom, string installed, string expected) =>
        Assert.Equal(expected, string.Join(' ', WhatsNew.Since(updatedFrom, Version(installed)).Select(release => release.Version)));

    [Theory]
    [InlineData(LocalizationService.Portuguese)]
    [InlineData(LocalizationService.English)]
    [InlineData(LocalizationService.Spanish)]
    public Task The_window_names_both_versions_and_lists_everything_in_each_language(string language) => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply(language);
        foreach (var from in new[] { "1.1.10", "1.1.9", SettingsService.EarlierVersion, null })
        {
            var window = Open(from);
            var cards = Sections(window).SelectMany(section => section.Cards).ToArray();
            Assert.Equal(WhatsNew.Since(from, Version("1.2.0")).Sum(release => release.Items.Count), cards.Length);
            Assert.All(cards, card => Assert.True(card.Icon is { Width: > 0 }, card.Title));
            Assert.DoesNotContain("WhatsNew.", string.Join('|', Sections(window).Select(section => section.Title).Append(window.Lead.Text).Append(window.VersionLabel.Text)));
            Assert.Equal("1.2.0", window.VersionText.Text);
            // An unknown previous version is left out, never guessed.
            Assert.Equal(from is "1.1.10" or "1.1.9", window.PreviousPanel.IsVisible);
            if (window.PreviousPanel.IsVisible) Assert.Equal(from, window.PreviousText.Text);
            window.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Links_open_the_official_pages_and_a_failure_is_reported() => WpfTestThread.Run(() =>
    {
        var links = new Links();
        var window = Open("1.1.10", links);
        Press(window.SiteButton);
        Assert.False(window.LinkError.IsVisible);
        links.Works = false;
        Press(window.GitHubButton);
        Assert.Equal(["https://wincoremanager.pages.dev/", "https://github.com/rsehenth/WinCore-Manager"], links.Opened);
        Assert.True(window.LinkError.IsVisible);
        Assert.True(window.ContinueButton is { IsDefault: true, IsCancel: true });
        Press(window.ContinueButton);
        Assert.False(window.IsVisible);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_art_moves_only_while_it_can_be_seen(bool allowed) => WpfTestThread.Run(async () =>
    {
        var system = Motion.SystemAllows;
        Motion.SystemAllows = () => allowed;
        try
        {
            var window = Open("1.1.9");
            window.Height = 380;
            await Settle(window);
            Assert.Equal(allowed ? MotionLoopState.Running : MotionLoopState.Stopped, window.FloatState);
            window.Body.ScrollToBottom();
            await Settle(window);
            Assert.NotEqual(MotionLoopState.Running, window.FloatState);
            window.Body.ScrollToTop();
            await Settle(window);
            Assert.Equal(allowed ? MotionLoopState.Running : MotionLoopState.Stopped, window.FloatState);
            window.WindowState = WindowState.Minimized;
            await Settle(window);
            Assert.NotEqual(MotionLoopState.Running, window.FloatState);
            window.Close();
            Assert.Equal(MotionLoopState.Stopped, window.FloatState);
        }
        finally { Motion.SystemAllows = system; }
    });

    [Fact]
    public Task High_contrast_drops_the_art_and_keeps_the_text() => WpfTestThread.Run(() =>
    {
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, true);
        try
        {
            var window = Open("1.1.10");
            Assert.False(window.ArtPanel.IsVisible);
            Assert.True(window.Lead.IsVisible);
            window.Close();
        }
        finally { ThemeResources.Install(Application.Current.Resources, AppTheme.Dark); }
        return Task.CompletedTask;
    });

    private static UpdateVersion Version(string text) => UpdateVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    private static WhatsNewWindow.Section[] Sections(WhatsNewWindow window) => [.. window.Sections.Items.Cast<WhatsNewWindow.Section>()];

    private static WhatsNewWindow Open(string? updatedFrom, IExternalNavigation? links = null)
    {
        var window = new WhatsNewWindow(updatedFrom, Version("1.2.0"), links ?? new Links()) { Opacity = 0, ShowActivated = false };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static async Task Settle(Window window) =>
        await window.Dispatcher.InvokeAsync(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private sealed class Links : IExternalNavigation
    {
        internal List<string> Opened { get; } = [];
        internal bool Works { get; set; } = true;
        public bool OpenWeb(Uri uri) { Opened.Add(uri.AbsoluteUri); return Works; }
        public bool OpenFileLocation(string path) => false;
    }
}
