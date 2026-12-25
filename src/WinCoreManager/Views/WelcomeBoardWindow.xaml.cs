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

    /// <param name="Art">Theme key suffix of the hero art; null shows the application logo.</param>
    private sealed record Slide(string Key, string? Art, string Symbol, int Points = 3);

    private static readonly Slide[] Slides =
    [
        new("Intro", null, "Icon.Home"),
        new("Safety", "safety", "Icon.Shield"),
        new("Updates", "updates", "Icon.Download"),
        new("Maintenance", "maintenance", "Icon.Wrench"),
        new("Uninstaller", "uninstall", "Icon.Trash"),
        new("Monitor", "monitor", "Icon.Chart"),
        new("Gaming", "gaming", "Icon.Bolt", 4),
        new("Settings", "settings", "Icon.Settings"),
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
        if (slide.Art is null)
            Art.Source = new BitmapImage(new Uri("pack://application:,,,/WinCoreManager;component/Assets/logo.png"));
        else
            Art.SetResourceReference(Image.SourceProperty, $"WelcomeArt.{slide.Art}");
        Symbol.SetResourceReference(Path.DataProperty, slide.Symbol);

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

    /// <summary>Narrow windows stack the art above the text.</summary>
    private void Arrange(double width)
    {
        var narrow = width < NarrowWidth;
        ArtColumn.Width = narrow ? new GridLength(0) : new GridLength(300);
        Grid.SetColumnSpan(ArtPanel, narrow ? 2 : 1);
        Grid.SetColumn(TextPanel, narrow ? 0 : 1);
        Grid.SetRow(TextPanel, narrow ? 1 : 0);
        Grid.SetColumnSpan(TextPanel, narrow ? 2 : 1);
        TextPanel.Margin = narrow ? new Thickness(0, 18, 0, 0) : new Thickness(28, 0, 0, 0);
        ArtPanel.Height = narrow ? 170 : 300;
        Grid.SetRow(Indicator, narrow ? 0 : 1);
        Grid.SetColumn(Indicator, narrow ? 0 : 1);
        Grid.SetColumnSpan(Indicator, narrow ? 4 : 1);
        Indicator.Margin = narrow ? new Thickness(0, 0, 0, 10) : new Thickness(8, 0, 8, 0);
    }

    private void SyncFloat()
    {
        if (!_motion.Eligible) _float.Stop();
        else if (!_motion.Allowed) _float.Pause();
        else _float.Run(() => [(Float, TranslateTransform.YProperty, new DoubleAnimation(-4, 4, TimeSpan.FromSeconds(2.6))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        })]);
    }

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
