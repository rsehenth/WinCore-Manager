using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 17: refinement of the shared Loader, row semantics and on-demand materialization.
public sealed class SettingsRefinementTests
{
    [Fact]
    public async Task Load_progress_reports_real_steps_without_a_minimum_duration_or_clock()
    {
        var first = new TaskCompletionSource<bool?>();
        var second = new TaskCompletionSource<bool?>();
        var third = new TaskCompletionSource<bool?>();
        var progress = new SettingsLoadProgress();
        var run = progress.RunAsync(
        [
            ("SettingsPage.Phase.Power", () => first.Task),
            ("SettingsPage.Phase.Folders", () => second.Task),
            ("SettingsPage.Phase.Visual", () => third.Task),
        ], default);

        Assert.True(progress.Running);
        Assert.Equal([false, false, false], progress.StepStates);
        Assert.Equal(0, progress.Percent);

        first.SetResult(true);
        second.SetResult(false);
        await Task.Yield();
        Assert.Equal([true, true, false], progress.StepStates);
        Assert.Equal(66, progress.Percent);
        Assert.Equal(1, progress.Unavailable);
        Assert.True(progress.Partial);

        third.SetResult(true);
        await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(progress.Running);
        Assert.Equal(100, progress.Percent);
        Assert.Equal([true, true, true], progress.StepStates);
        Assert.True(progress.HasRead);
    }

    [Fact]
    public async Task Cancelled_units_never_count_as_completed_steps()
    {
        using var cancel = new CancellationTokenSource();
        var pending = new TaskCompletionSource<bool?>();
        var progress = new SettingsLoadProgress();
        var run = progress.RunAsync([("SettingsPage.Phase.Power", () => pending.Task)], cancel.Token);
        cancel.Cancel();
        pending.SetResult(true);
        await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal([false], progress.StepStates);
        Assert.Equal(0, progress.Percent);
        Assert.False(progress.HasRead);
    }

    [Theory]
    [InlineData("Hibernation", "Direct", "Alteração direta pelo WinCore")]
    [InlineData("EdgeBackground", "Edge", "Abre as configurações do Edge")]
    [InlineData("Search", "Windows", "Abre as Configurações do Windows")]
    public void Rows_say_whether_the_action_writes_or_only_opens_a_native_screen(string id, string kind, string text)
    {
        var definition = OptimizationCatalog.All.Single(item => item.Id == id);
        var row = new OptimizationRow(new(definition, new(OptimizationState.Enabled), CanOpen: true));
        Assert.Equal(kind, row.ActionKind);
        Assert.Equal(text, row.ActionKindText);
        Assert.Equal(kind == "Edge" ? "Abrir no Edge" : "Abrir configurações", row.ActionLabel);
    }

    [Theory]
    [InlineData(OptimizationState.Enabled, "Neutral")]
    [InlineData(OptimizationState.Disabled, "Neutral")]
    [InlineData(OptimizationState.NotConfigured, "Neutral")]
    [InlineData(OptimizationState.Unknown, "Neutral")]
    [InlineData(OptimizationState.Managed, "Locked")]
    [InlineData(OptimizationState.Partial, "Warning")]
    public void Preference_states_are_not_painted_as_good_or_bad(OptimizationState state, string tone)
    {
        var row = new OptimizationRow(new(OptimizationCatalog.All[0], new(state), CanOpen: true));
        Assert.Equal(tone, row.StateTone);
        Assert.False(string.IsNullOrEmpty(row.StateGlyph));
    }

    [Fact]
    public Task Every_setting_is_its_own_card_grouped_by_action_without_counters() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var fixture = new WindowsFeaturesFixture();
        var model = fixture.TweaksPage;
        var definitions = OptimizationCatalog.All.Where(item => item.Surface != OptimizationSurface.Animation).ToArray();
        var rows = definitions.Select(item => new OptimizationRow(new(item, new(OptimizationState.Enabled), CanOpen: true))).ToArray();
        model.HasOptimization = true;
        model.OptimizationRows = rows;
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 1280, Height = 820, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        try
        {
            window.Show();
            window.UpdateLayout();
            var options = Assert.IsType<ItemsControl>(page.FindName("OptimizationOptions"));
            Assert.Equal(rows.Length, options.Items.Count);
            foreach (var key in new[] { "SettingsPage.Kind.Windows", "SettingsPage.Kind.Edge", "SettingsPage.Kind.Direct" })
                Assert.Contains(Descendants<TextBlock>(options), text => text.Text == LocalizationService.Current[key]);
            LocalizationService.Current.Apply("en-US");
            window.UpdateLayout();
            foreach (var key in new[] { "SettingsPage.Kind.Windows", "SettingsPage.Kind.Edge", "SettingsPage.Kind.Direct" })
                Assert.Contains(Descendants<TextBlock>(options), text => text.Text == LocalizationService.Current[key]);
            LocalizationService.Current.Apply("pt-BR");
            window.UpdateLayout();
            // Groups remain visible; the only expanders are the per-row consequences.
            var expanders = Descendants<Expander>(options).ToArray();
            Assert.Equal(rows.Length, expanders.Length);
            Assert.All(expanders, expander => Assert.Equal(LocalizationService.Current["SettingsPage.Consequences"], expander.Header));
            Assert.Contains(Descendants<TextBlock>(options), text => text.Text == rows[0].Name);

            // Consequences stay out of the tree until the per-row expander opens.
            var consequences = Descendants<TextBlock>(options).Where(text => text.Text == rows[0].Consequences).ToArray();
            Assert.Empty(consequences);
            expanders[0].IsExpanded = true;
            window.UpdateLayout();
            Assert.Contains(Descendants<TextBlock>(options), text => text.Text == rows[0].Consequences);
            await Task.Yield();
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Light)]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    [InlineData("en-US", AppTheme.Dark)]
    public Task Action_groups_preserve_all_rows_in_each_theme_and_language(string culture, AppTheme theme) => WpfTestThread.Run(() =>
    {
        var originalTheme = ThemeResources.Current;
        var fixture = new WindowsFeaturesFixture();
        var model = fixture.TweaksPage;
        model.HasOptimization = true;
        model.OptimizationRows = OptimizationCatalog.All.Where(item => item.Surface != OptimizationSurface.Animation)
            .Select(item => new OptimizationRow(new(item, new(OptimizationState.Enabled), CanOpen: true))).ToArray();
        LocalizationService.Current.Apply(culture);
        ThemeResources.Install(Application.Current.Resources, theme);
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 840, Height = 600, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        try
        {
            window.Show();
            window.UpdateLayout();
            var options = Assert.IsType<ItemsControl>(page.FindName("OptimizationOptions"));
            var groups = Assert.IsAssignableFrom<System.Collections.IEnumerable>(options.Items.Groups)
                .Cast<System.Windows.Data.CollectionViewGroup>().ToArray();
            Assert.Equal(3, groups.Length);
            Assert.Equal(model.OptimizationRows.Count, groups.Sum(group => group.ItemCount));
            Assert.Equal(model.OptimizationRows.OrderBy(row => row.Name), groups.SelectMany(group => group.Items.Cast<OptimizationRow>()).OrderBy(row => row.Name));
            foreach (var key in new[] { "SettingsPage.Kind.Windows", "SettingsPage.Kind.Edge", "SettingsPage.Kind.Direct" })
                Assert.Contains(Descendants<TextBlock>(options), text => text.Text == LocalizationService.Current[key]);
            Assert.Empty(fixture.System.Writes);
        }
        finally
        {
            window.Close();
            ThemeResources.Install(Application.Current.Resources, originalTheme);
            LocalizationService.Current.Apply("pt-BR");
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tweaks_page_has_no_mode_selector_and_lists_every_setting_at_once() => WpfTestThread.Run(() =>
    {
        var fixture = new WindowsFeaturesFixture();
        var model = fixture.TweaksPage;
        model.HasOptimization = true;
        model.ConfigureSession();
        model.OptimizationRows = OptimizationCatalog.All.Where(item => item.Surface != OptimizationSurface.Animation)
            .Select(definition => new OptimizationRow(new(definition, new(OptimizationState.Enabled), CanOpen: true))).ToArray();
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        try
        {
            window.Show();
            window.UpdateLayout();
            var toolbar = Assert.Single(Descendants<SettingsPageToolbar>(page));
            Assert.Empty(Descendants<RadioButton>(toolbar));
            Assert.Contains(Descendants<Button>(toolbar), button => Equals(button.Content, LocalizationService.Current["UI.Refresh"]));
            var options = Assert.IsType<ItemsControl>(page.FindName("OptimizationOptions"));
            Assert.Equal(model.OptimizationRows.Count, options.Items.Count);
            Assert.DoesNotContain(Descendants<Expander>(options), item => item.Name == "GroupExpander");
            Assert.Empty(fixture.System.Writes);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Loader_shows_the_real_percent_and_hides_when_the_work_ends() => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply("en-US");
        var progress = new SettingsLoadProgress();
        var view = new SettingsPageLoader { DataContext = progress };
        var window = new Window { Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = view };
        try
        {
            window.Show();
            progress.Running = true;
            progress.Percent = 44;
            progress.StepStates = [true, true, false, false];
            window.UpdateLayout();
            Assert.True(view.IsVisible);
            Assert.Contains(Descendants<TextBlock>(view), text => text.Text == "44%");
            Assert.Equal(4, Descendants<Border>(view).Count(border => border.Width == 26 && border.Height == 6));
            progress.Running = false;
            window.UpdateLayout();
            Assert.False(view.IsVisible);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    private static int Count(DependencyObject root)
    {
        var total = 1;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) total += Count(VisualTreeHelper.GetChild(root, i));
        return total;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
