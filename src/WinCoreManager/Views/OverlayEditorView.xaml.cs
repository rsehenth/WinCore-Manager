using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class OverlayEditorView : UserControl
{
    public OverlayEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is OverlayEditorViewModel old) { old.PropertyChanged -= OnEditorChanged; old.SetActive(false); }
            if (e.NewValue is OverlayEditorViewModel editor) { editor.PropertyChanged += OnEditorChanged; editor.SetActive(IsVisible); }
            PlaceSoon();
        };
        IsVisibleChanged += (_, _) => { Editor?.SetActive(IsVisible); PlaceSoon(); };
        Stage.SizeChanged += (_, _) => PlacePreview();
        SizeChanged += (_, _) => Rearrange();
        Looks.SizeChanged += (_, _) => SizePreview();
        Preview.SizeChanged += (_, _) => PlacePreview();
    }

    private OverlayEditorViewModel? Editor => DataContext as OverlayEditorViewModel;

    private bool Scrolls => ActualWidth < 680 || ActualHeight < 560;

    // A narrow window stacks the preview over the settings; when the height is not enough either, the whole tab scrolls.
    private void Rearrange()
    {
        var narrow = ActualWidth < 680;
        Root.Height = Scrolls ? double.NaN : ActualHeight;
        TopRow.Height = Scrolls ? GridLength.Auto : new(1, GridUnitType.Star);
        Gallery.MaxHeight = Scrolls ? 420 : double.PositiveInfinity;
        Grid.SetColumn(Options, narrow ? 0 : 1);
        Grid.SetRow(Options, narrow ? 1 : 0);
        SideColumn.Width = narrow ? new(0) : new(330);
        BottomRow.Height = narrow ? GridLength.Auto : new(0);
        SizePreview();
    }

    // A screen has the proportion of a screen; it never takes more than the room left for the gallery allows.
    private void SizePreview()
    {
        // While the tab scrolls, the column has no height of its own to divide.
        var room = Scrolls ? 280 : Math.Max(150, Looks.ActualHeight * 0.48);
        if (Looks.ActualWidth > 0) PreviewBox.Height = Math.Clamp(Looks.ActualWidth * 9 / 16, 140, room);
    }

    private void OnAnchor(object sender, RoutedEventArgs e)
    {
        if (Editor is { } editor && sender is RadioButton { Tag: string index }) editor.AnchorIndex = int.Parse(index, System.Globalization.CultureInfo.InvariantCulture);
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e) => PlaceSoon();

    // The dots follow the chosen position; a dragged overlay checks none of them.
    private void MarkAnchor()
    {
        if (Editor is not { } editor || Stage.Parent is not Grid scene) return;
        foreach (var dot in scene.Children.OfType<RadioButton>()) dot.IsChecked = (string)dot.Tag == ((int)editor.Settings.Anchor).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private void PlaceSoon() => Dispatcher.BeginInvoke(PlacePreview, DispatcherPriority.Loaded);

    // The preview sits where the overlay would, on a screen the size of the stage; a large one is shrunk to fit.
    private void PlacePreview()
    {
        MarkAnchor();
        if (Editor is not { } editor || Stage.ActualWidth <= 0 || Preview.DesiredSize.Width <= 0) return;
        var settings = editor.Settings;
        var natural = Preview.RenderSize;
        if (natural.Width <= 0 || natural.Height <= 0) return;
        var scale = Math.Min(settings.Scale, Math.Min((Stage.ActualWidth - 16) / natural.Width, (Stage.ActualHeight - 16) / natural.Height));
        Preview.RenderTransform = new ScaleTransform(scale, scale);
        var width = (int)Math.Ceiling(natural.Width * scale);
        var height = (int)Math.Ceiling(natural.Height * scale);
        var at = OverlayController.Place(settings with { Margin = Math.Min(settings.Margin, 24) },
            new ScreenArea(0, 0, (int)Stage.ActualWidth, (int)Stage.ActualHeight), width, height, 1);
        Canvas.SetLeft(Preview, at.X);
        Canvas.SetTop(Preview, at.Y);
    }

    private void OnSwatch(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OverlayColorRow row, DataContext: string color }) row.Value = color;
    }

    private void OnColorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Tab keeps moving the focus, so the box never traps the keyboard.
        if (key is Key.Tab or Key.Escape or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        var modifiers = Keyboard.Modifiers;
        var parts = new List<string>(5);
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        Editor?.SetHotkey(string.Join('+', parts));
        e.Handled = true;
    }
}
