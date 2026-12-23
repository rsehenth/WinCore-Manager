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
        SizeChanged += (_, _) => Arrange(ActualWidth < 760);
        Preview.SizeChanged += (_, _) => PlacePreview();
    }

    private OverlayEditorViewModel? Editor => DataContext as OverlayEditorViewModel;

    // A narrow window stacks the preview over the settings instead of squeezing both.
    private void Arrange(bool narrow)
    {
        Grid.SetColumn(Options, narrow ? 0 : 1);
        Grid.SetRow(Options, narrow ? 1 : 0);
        SideColumn.Width = narrow ? new(0) : new(1, GridUnitType.Star);
        TopRow.Height = narrow ? new(160) : new(1, GridUnitType.Star);
        BottomRow.Height = narrow ? new(1, GridUnitType.Star) : new(0);
        PreviewBox.Height = narrow ? 154 : 340;
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e) => PlaceSoon();

    private void PlaceSoon() => Dispatcher.BeginInvoke(PlacePreview, DispatcherPriority.Loaded);

    // The preview sits where the overlay would, on a screen the size of the stage; a large one is shrunk to fit.
    private void PlacePreview()
    {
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
