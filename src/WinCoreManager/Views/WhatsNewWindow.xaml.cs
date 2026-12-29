using System.Windows;
using System.Windows.Media;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Views;

/// <summary>News of the installed version. The content comes from <see cref="WhatsNew"/>; this window only lays it out.</summary>
internal partial class WhatsNewWindow : Window
{
    private const double NarrowWidth = 700;

    internal sealed record Card(string Title, string Text, ImageSource Icon, string Version, Visibility VersionVisibility);
    internal sealed record Section(string Title, int Columns, Card[] Cards);

    private readonly IExternalNavigation _external;
    private readonly MotionGate _motion;
    private readonly MotionLoop _float = new();
    private readonly Section[] _sections;
    private bool? _narrow;

    /// <param name="updatedFrom">Version the update replaced, <see cref="SettingsService.EarlierVersion"/>, or null without an update.</param>
    internal WhatsNewWindow(string? updatedFrom, UpdateVersion installed, IExternalNavigation external)
    {
        InitializeComponent();
        _external = external;
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);

        var text = LocalizationService.Current;
        var releases = WhatsNew.Since(updatedFrom, installed);
        var previous = UpdateVersion.TryParse(updatedFrom, out var parsed) ? parsed : null;
        PreviousPanel.Visibility = previous is null ? Visibility.Collapsed : Visibility.Visible;
        PreviousText.Text = previous?.ToString();
        VersionLabel.Text = text[updatedFrom is null ? "WhatsNew.InstalledVersion" : "WhatsNew.NewVersion"];
        VersionText.Text = installed.ToString();
        // Changes older than the first recorded version are not listed, so the summary says where it starts.
        var oldest = WhatsNew.Releases()[^1].Number;
        Lead.Text = updatedFrom is null ? text["WhatsNew.LeadCurrent"]
            : previous?.CompareTo(oldest) >= 0 ? text.Format("WhatsNew.LeadSince", previous)
            : text.Format("WhatsNew.LeadFrom", oldest);

        var tag = releases.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        _sections = [.. releases.SelectMany(release => release.Items, (release, item) => (release.Version, Item: item))
            .GroupBy(entry => entry.Item.Category).OrderBy(group => group.Key)
            .Select(group => new Section(text[$"WhatsNew.Category.{group.Key}"], Math.Min(group.Count(), 2),
                [.. group.Select(entry => new Card(entry.Item.Title[text.CultureName], entry.Item.Text[text.CultureName],
                    WelcomeBoardWindow.Picture($"Visual/{entry.Item.Icon}.png"), entry.Version, tag))]))];

        ArtBack.Source = WelcomeBoardWindow.Picture("Visual/news-back.png");
        Art.Source = WelcomeBoardWindow.Picture("Visual/news-hero.png");
        ArtFront.Source = WelcomeBoardWindow.Picture("Visual/news-front.png");
        _motion = new MotionGate(Art, SyncFloat);
        Body.SizeChanged += (_, e) => Arrange(e.NewSize.Width < NarrowWidth);
        Body.ScrollChanged += (_, _) =>
        {
            // Only a page that does not fit takes focus, so the keyboard can scroll it.
            Body.Focusable = Body.ScrollableHeight > 0;
            // The art scrolls with the text: stop it once it is out of sight.
            Motion.SetSuspended(Banner, Body.VerticalOffset >= Banner.ActualHeight + Banner.TranslatePoint(new(0, Body.VerticalOffset), Body).Y);
        };
        ContentRendered += (_, _) => ContinueButton.Focus();
        Closed += (_, _) => _float.Stop();
    }

    internal MotionLoopState FloatState => _float.State;

    internal static void Open(Window? owner, string? updatedFrom)
    {
        var news = new WhatsNewWindow(updatedFrom, GitHubReleases.InstalledVersion, new WindowsExternalNavigation()) { Owner = owner };
        if (owner is null) news.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        news.ShowDialog();
    }

    /// <summary>Narrow windows use one column of cards and smaller art.</summary>
    private void Arrange(bool narrow)
    {
        if (_narrow == narrow) return;
        _narrow = narrow;
        ArtPanel.Width = ArtPanel.Height = narrow ? 124 : 212;
        Sections.ItemsSource = narrow ? _sections.Select(section => section with { Columns = 1 }).ToArray() : _sections;
    }

    private void SyncFloat()
    {
        if (!_motion.Eligible) _float.Stop();
        else if (!_motion.Allowed) _float.Pause();
        else _float.Run(() => [WelcomeBoardWindow.Drift(Float, -4, 4, 2.8), WelcomeBoardWindow.Drift(FloatFront, 6, -6, 2.2)]);
    }

    private void OpenSite(object sender, RoutedEventArgs e) => OpenWeb(WindowsExternalNavigation.OfficialSite);

    private void OpenGitHub(object sender, RoutedEventArgs e) => OpenWeb(new($"https://github.com/{GitHubReleases.OfficialRepository}"));

    private void OpenWeb(Uri page)
    {
        var opened = _external.OpenWeb(page);
        LinkError.Text = opened ? "" : LocalizationService.Current["Message.CouldNotOpenTheDefaultBrowser"];
        LinkError.Visibility = opened ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CloseNews(object sender, RoutedEventArgs e) => Close();
}
