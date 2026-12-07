using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager.Localization;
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
    public Task Collapsed_categories_do_not_materialize_rows_until_expanded() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var fixture = new WindowsFeaturesFixture();
        var model = fixture.TweaksPage;
        var definitions = OptimizationCatalog.All.Where(item => item.Category == "Appearance").ToArray();
        var rows = definitions.Select(item => new OptimizationRow(new(item, new(OptimizationState.Enabled), CanOpen: true))).ToArray();
        model.HasOptimization = true;
        model.OptimizationGroups = [new OptimizationGroup("Interface e personalização", rows)];
        model.OptimizationExpanded = true;
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 1280, Height = 820, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        try
        {
            window.Show();
            window.UpdateLayout();
            var options = Assert.IsType<ItemsControl>(page.FindName("OptimizationOptions"));
            var category = Assert.Single(Descendants<Expander>(options));
            Assert.False(category.IsExpanded);
            Assert.DoesNotContain(Descendants<TextBlock>(options), text => text.Text == rows[0].Name);
            var collapsedElements = Count(options);

            category.IsExpanded = true;
            window.UpdateLayout();
            Assert.Contains(Descendants<TextBlock>(options), text => text.Text == rows[0].Name);
            Assert.True(Count(options) > collapsedElements);

            // Consequences live inside a nested collapsed Expander and stay out of the tree until it opens.
            var consequences = Descendants<TextBlock>(options).Where(text => text.Text == rows[0].Consequences).ToArray();
            Assert.Empty(consequences);
            var nested = Descendants<Expander>(options).First(item => !ReferenceEquals(item, category));
            nested.IsExpanded = true;
            window.UpdateLayout();
            Assert.Contains(Descendants<TextBlock>(options), text => text.Text == rows[0].Consequences);

            category.IsExpanded = false;
            window.UpdateLayout();
            await Task.Yield();
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Mode_selector_exposes_advanced_categories_without_materializing_hidden_rows() => WpfTestThread.Run(() =>
    {
        var fixture = new WindowsFeaturesFixture();
        var model = fixture.TweaksPage;
        model.HasOptimization = true;
        model.ConfigureSession(new TestSettings());
        model.OptimizationGroups = OptimizationCatalog.All.GroupBy(definition => definition.Category)
            .Select(group => new OptimizationGroup(group.Key, group.Select(definition =>
                new OptimizationRow(new(definition, new(OptimizationState.Enabled), CanOpen: true))).ToArray())).ToArray();
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        try
        {
            window.Show();
            window.UpdateLayout();
            var basic = Descendants<RadioButton>(page).Single(control => control.Name == "BasicMode");
            var advanced = Descendants<RadioButton>(page).Single(control => control.Name == "AdvancedMode");
            var expansion = Assert.IsType<Expander>(page.FindName("OptimizationExpansion"));
            Assert.True(basic.IsChecked);
            Assert.False(expansion.IsVisible);
            advanced.SetCurrentValue(RadioButton.IsCheckedProperty, true);
            window.UpdateLayout();
            Assert.True(model.Page.Advanced);
            Assert.True(expansion.IsVisible && expansion.IsExpanded);
            var options = Assert.IsType<ItemsControl>(page.FindName("OptimizationOptions"));
            Assert.Equal(model.OptimizationGroups.Count, options.Items.Count);
            foreach (var category in Descendants<Expander>(options).Where(item => item.Name == "GroupExpander").ToArray())
            {
                category.IsExpanded = true;
                window.UpdateLayout();
                foreach (var row in Assert.IsType<OptimizationGroup>(category.DataContext).Rows)
                    Assert.Contains(Descendants<TextBlock>(category), text => text.Text == row.Name);
                category.IsExpanded = false;
            }
            basic.SetCurrentValue(RadioButton.IsCheckedProperty, true);
            window.UpdateLayout();
            Assert.False(expansion.IsVisible);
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
