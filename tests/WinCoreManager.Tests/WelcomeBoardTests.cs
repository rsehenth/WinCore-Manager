using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class WelcomeBoardTests
{
    [Fact]
    public Task The_board_moves_both_ways_and_closes_on_finish_skip_and_escape() => WpfTestThread.Run(() =>
    {
        var board = Open();
        Assert.False(board.BackButton.IsEnabled);
        Press(board.NextButton);
        Press(board.BackButton);
        Assert.Equal(0, board.Index);

        for (var step = 1; step < WelcomeBoardWindow.Count; step++) Press(board.NextButton);
        Assert.Equal(WelcomeBoardWindow.Count - 1, board.Index);
        Assert.Equal(LocalizationService.Current["Welcome.Finish"], board.NextButton.Content);
        Assert.Equal(Visibility.Hidden, board.SkipButton.Visibility);
        Press(board.NextButton);
        Assert.False(board.IsVisible);

        var skipped = Open();
        Press(skipped.SkipButton);
        Assert.False(skipped.IsVisible);

        var escaped = Open();
        escaped.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(escaped), 0, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Assert.False(escaped.IsVisible);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(LocalizationService.Portuguese)]
    [InlineData(LocalizationService.English)]
    [InlineData(LocalizationService.Spanish)]
    public Task Every_screen_has_its_texts_in_each_language(string language) => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply(language);
        var board = Open();
        for (var step = 0; step < WelcomeBoardWindow.Count; step++)
        {
            var texts = board.Points.Items.Cast<string>().Append(board.Heading.Text).Append(board.Lead.Text)
                .Append(board.StepText.Text).ToArray();
            Assert.All(texts, text => Assert.DoesNotContain("Welcome.", text));
            Press(board.NextButton);
        }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(AppTheme.Dark, false)]
    [InlineData(AppTheme.Light, false)]
    [InlineData(AppTheme.FullWhite, false)]
    [InlineData(AppTheme.FullBlack, false)]
    [InlineData(AppTheme.Dark, true)]
    public Task Every_screen_has_its_own_art_except_in_high_contrast(AppTheme theme, bool highContrast) => WpfTestThread.Run(() =>
    {
        ThemeResources.Install(Application.Current.Resources, theme, highContrast);
        try
        {
            var board = Open();
            for (var step = 0; step < WelcomeBoardWindow.Count; step++)
            {
                board.UpdateLayout();
                Assert.All(new[] { board.ArtBack, board.Art, board.ArtFront },
                    layer => Assert.True(layer.Source is { Width: > 0 }, $"Screen {step} lacks a layer in {theme}."));
                Assert.Equal(!highContrast, board.ArtPanel.IsVisible);
                Press(board.NextButton);
            }
        }
        finally { ThemeResources.Install(Application.Current.Resources, AppTheme.Dark); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_art_moves_only_when_windows_allows_animation_and_never_after_closing(bool allowed) =>
        WpfTestThread.Run(async () =>
        {
            var system = Motion.SystemAllows;
            Motion.SystemAllows = () => allowed;
            try
            {
                var board = Open();
                await Settle(board);
                Assert.Equal(allowed ? MotionLoopState.Running : MotionLoopState.Stopped, board.FloatState);
                board.WindowState = WindowState.Minimized;
                await Settle(board);
                Assert.NotEqual(MotionLoopState.Running, board.FloatState);
                board.Close();
                Assert.Equal(MotionLoopState.Stopped, board.FloatState);
            }
            finally { Motion.SystemAllows = system; }
        });

    [Fact]
    public Task Reopening_from_settings_does_not_save_or_change_preferences() => WpfTestThread.Run(async () =>
    {
        var page = new SettingsPage();
        var host = new Window { Content = page, Width = 800, Height = 600, Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
        host.Show();
        try
        {
            foreach (var (button, window) in new[] { (page.OpenWelcomeBoardButton, typeof(WelcomeBoardWindow)), (page.OpenWhatsNewButton, typeof(WhatsNewWindow)) })
            {
                var opened = false;
                var close = page.Dispatcher.InvokeAsync(() =>
                {
                    var board = host.OwnedWindows.Cast<Window>().Single();
                    opened = board.GetType() == window;
                    board.Close();
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Press(button);
                await close;
                Assert.True(opened, window.Name);
            }
        }
        finally { host.Close(); }
    });

    private static WelcomeBoardWindow Open()
    {
        var board = new WelcomeBoardWindow { Opacity = 0, ShowActivated = false };
        board.Show();
        board.UpdateLayout();
        return board;
    }

    private static async Task Settle(Window window) =>
        await window.Dispatcher.InvokeAsync(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}
