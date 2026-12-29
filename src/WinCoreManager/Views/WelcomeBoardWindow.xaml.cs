using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

/// <summary>Welcome tour. It only presents text and art: it never starts an operation or changes a setting.</summary>
internal partial class WelcomeBoardWindow : Window
{
    private const double NarrowWidth = 700;

    /// <param name="Art">Scene name in Assets/Visual; the intro scene floats the application logo as its hero.</param>
    private sealed record Slide(string Key, string Art, int Points = 3);

    private static readonly Slide[] Slides =
    [
        new("Intro", "intro"),
        new("Safety", "safety"),
        new("Updates", "updates"),
        new("Maintenance", "maintenance"),
        new("FixMyPc", "fixmypc"),
        new("Uninstaller", "uninstall"),
        new("Monitor", "monitor"),
        new("Gaming", "gaming", 4),
        new("Settings", "settings"),
    ];

    private readonly MotionGate _motion;
    private readonly MotionLoop _float = new();

    public WelcomeBoardWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        foreach (var _ in Slides) Dots.Children.Add(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(3, 0, 3, 0) });
        _motion = new MotionGate(Art, SyncFloat);
        Body.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        // Only a page that does not fit takes focus, so the keyboard can scroll it.
        Body.ScrollChanged += (_, _) => Body.Focusable = Body.ScrollableHeight > 0;
        ContentRendered += (_, _) => NextButton.Focus();
        Closed += (_, _) => _float.Stop();
        Show(0);
    }

    internal static int Count => Slides.Length;
    internal int Index { get; private set; }
    internal MotionLoopState FloatState => _float.State;

    internal static void Open(Window? owner)
    {
        var board = new WelcomeBoardWindow { Owner = owner };
        if (owner is null) board.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        board.ShowDialog();
    }

    private void Show(int index)
    {
        Index = index;
        var slide = Slides[index];
        var text = LocalizationService.Current;
        Heading.Text = text[$"Welcome.{slide.Key}.Title"];
        Lead.Text = text[$"Welcome.{slide.Key}.Lead"];
        Points.ItemsSource = Enumerable.Range(1, slide.Points).Select(point => text[$"Welcome.{slide.Key}.Point{point}"]).ToArray();
        var intro = slide.Art == "intro";
        // FixMyPC reuses the art of its own page, where the lens is the layer in front.
        var fixMyPc = slide.Art == "fixmypc";
        var scene = fixMyPc ? "fixmypc" : $"welcome-{slide.Art}";
        ArtBack.Source = Picture($"Visual/{scene}-back.png");
        Art.Source = Picture(intro ? "logo.png" : $"Visual/{scene}-{(fixMyPc ? "front" : "hero")}.png");
        // The logo sits above the pedestal of its scene; the other heroes already fill the shared frame.
        Art.Margin = intro ? new Thickness(83, 56, 83, 110) : default;
        ArtFront.Source = Picture($"Visual/{scene}-{(fixMyPc ? "hero" : "front")}.png");

        var last = index == Slides.Length - 1;
        BackButton.IsEnabled = index > 0;
        NextButton.Content = text[last ? "Welcome.Finish" : "Welcome.Next"];
        // Nothing left to skip on the last screen; the space stays so the footer does not jump.
        SkipButton.Visibility = last ? Visibility.Hidden : Visibility.Visible;
        for (var i = 0; i < Dots.Children.Count; i++)
            ((Ellipse)Dots.Children[i]).SetResourceReference(Shape.FillProperty,
                i == index ? "AccentTextBrush" : "BorderControlBrush");
        StepText.Text = text.Format("Welcome.Step", index + 1, Slides.Length);
        AutomationProperties.SetName(StepText, $"{StepText.Text}: {Heading.Text}");
        UIElementAutomationPeer.FromElement(StepText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        Body.ScrollToTop();
    }

    // Loaded per screen and not kept in a resource dictionary, so closing the board releases the art.
    internal static BitmapImage Picture(string name) =>
        new(new Uri($"pack://application:,,,/WinCoreManager;component/Assets/{name}"));

    /// <summary>Narrow windows stack the art above the text.</summary>
    private void Arrange(double width)
    {
        var narrow = width < NarrowWidth;
        Grid.SetColumnSpan(ArtPanel, narrow ? 2 : 1);
        ArtPanel.Width = narrow ? double.NaN : 300;
        ArtPanel.Height = narrow ? 190 : 300;
        ArtPanel.Margin = narrow ? new Thickness(0, 0, 0, 18) : new Thickness(0, 0, 28, 0);
        Grid.SetColumn(TextPanel, narrow ? 0 : 1);
        Grid.SetRow(TextPanel, narrow ? 1 : 0);
        Grid.SetColumnSpan(TextPanel, narrow ? 2 : 1);
        Grid.SetRow(Indicator, narrow ? 0 : 1);
        Grid.SetColumn(Indicator, narrow ? 0 : 1);
        Grid.SetColumnSpan(Indicator, narrow ? 4 : 1);
        Indicator.Margin = narrow ? new Thickness(0, 0, 0, 10) : new Thickness(8, 0, 8, 0);
    }

    private void SyncFloat()
    {
        if (!_motion.Eligible) _float.Stop();
        else if (!_motion.Allowed) _float.Pause();
        else _float.Run(() => [Drift(Float, -4, 4, 2.8), Drift(FloatFront, 6, -6, 2.2)]);
    }

    internal static (IAnimatable, DependencyProperty, AnimationTimeline) Drift(
        TranslateTransform layer, double from, double to, double seconds) =>
        (layer, TranslateTransform.YProperty, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });

    private void Move(int step)
    {
        var target = Math.Clamp(Index + step, 0, Slides.Length - 1);
        if (target == Index) return;
        Show(target);
        // A focused button that became disabled would leave the keyboard nowhere.
        if (!BackButton.IsEnabled && BackButton.IsKeyboardFocused) NextButton.Focus();
        if (Motion.SystemAllows())
            Page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                FillBehavior = FillBehavior.Stop,
            });
    }

    private void GoNext(object sender, RoutedEventArgs e)
    {
        if (Index == Slides.Length - 1) Close();
        else Move(1);
    }

    private void GoBack(object sender, RoutedEventArgs e) => Move(-1);

    private void CloseBoard(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        base.OnPreviewKeyDown(e);
    }
}
