using System.Windows;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

/// <summary>What Advanced Diagnostics does and does not do. It only presents text: closing it starts nothing.</summary>
internal partial class FixMyPcIntroWindow : Window
{
    internal sealed record Point(string Symbol, string Text);

    private readonly MotionGate _motion;
    private readonly MotionLoop _float = new();

    internal FixMyPcIntroWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        MaxHeight = workArea.Height;

        var text = LocalizationService.Current;
        Points.ItemsSource = new[] { ("diagnosis", "Reads"), ("info", "Limits"), ("shield", "Consent"), ("network", "Online"), ("locked", "Privacy") }
            .Select(point => new Point(point.Item1, text["FixMyPc.Page.Intro." + point.Item2])).ToArray();
        ArtBack.Source = WelcomeBoardWindow.Picture("Visual/fixmypc-back.png");
        Art.Source = WelcomeBoardWindow.Picture("Visual/fixmypc-front.png");
        ArtFront.Source = WelcomeBoardWindow.Picture("Visual/fixmypc-hero.png");
        _motion = new MotionGate(Art, SyncFloat);
        // Only a page that does not fit takes focus, so the keyboard can scroll it.
        Body.ScrollChanged += (_, _) => Body.Focusable = Body.ScrollableHeight > 0;
        ContentRendered += (_, _) => ContinueButton.Focus();
        Closed += (_, _) => _float.Stop();
    }

    internal static void Open(Window? owner, Action? shown = null)
    {
        var intro = new FixMyPcIntroWindow { Owner = owner };
        if (owner is null) intro.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        intro.ContentRendered += (_, _) => shown?.Invoke();
        intro.ShowDialog();
    }

    private void SyncFloat()
    {
        if (!_motion.Eligible) _float.Stop();
        else if (!_motion.Allowed) _float.Pause();
        else _float.Run(() => [WelcomeBoardWindow.Drift(Float, -4, 4, 2.8), WelcomeBoardWindow.Drift(FloatFront, 6, -6, 2.2)]);
    }

    private void CloseIntro(object sender, RoutedEventArgs e) => Close();
}
