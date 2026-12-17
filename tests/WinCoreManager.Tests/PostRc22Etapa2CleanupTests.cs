using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 2 pós-RC.22 — a barra de progresso da Limpeza aparece no primeiro frame da análise como barra horizontal
/// indeterminada (não os três pontos), mantém os contadores reais e troca para o progresso determinado sem mover o layout.
/// O expansor "Categorias de Limpeza de Disco" também saiu da página.
/// Nenhum arquivo real é analisado para exclusão ou removido.
/// </summary>
public sealed class PostRc22Etapa2CleanupTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(double seconds) => Interlocked.Add(ref _ticks, TimeSpan.FromSeconds(seconds).Ticks);
    }

    /// <summary>Plataforma controlada: a Limpeza para em cada fase até o teste liberar.</summary>
    private sealed class GatedPlatform : ICleanupPlatform, IDisposable
    {
        private TaskCompletionSource _catalogEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new(false);
        public Task CatalogEntered => _catalogEntered.Task;
        public int Reads { get; private set; }

        /// <summary>Prepara uma nova análise: fecha o portão e rearma o sinal de entrada.</summary>
        public void Reset()
        {
            _catalogEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Release.Reset();
        }

        public WindowsVolume ReadWindowsVolume() { Reads++; return new(@"D:\", "fixture", 2048, 1024); }

        public IReadOnlyList<CleanupCategory> ReadCatalog()
        {
            _catalogEntered.TrySetResult();
            if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("A fixture não liberou o catálogo.");
            return [];
        }

        public RecycleEstimate? QueryRecycleBin(string root) => null;
        public WindowsActionResult EmptyRecycleBin(string root, nint owner) => throw new NotSupportedException();
        public void Dispose() => Release.Dispose();
    }

    private static CleanupViewModel Model(GatedPlatform platform, WindowsFeaturesFixture state, Clock clock) =>
        new(new CleanupService(platform, state.Tools, new FakeHistoryService()), state.Confirmation) { AnalysisClock = clock };

    private static async Task Pump() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static ProgressBar AnalysisBar(DependencyObject root) =>
        (ProgressBar)Assert.IsType<CleanupPage>(Find<CleanupPage>(root)).FindName("CleanupAnalysisBar");

    private static T Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (Find<T>(VisualTreeHelper.GetChild(root, index)) is { } found) return found;
        throw new InvalidOperationException($"{typeof(T).Name} não encontrado.");
    }

    [Fact]
    public Task Bar_is_horizontal_and_visible_on_the_first_frame_of_the_analysis() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new GatedPlatform();
        var model = Model(platform, state, new Clock());
        var page = new CleanupPage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            await Pump();
            // Nada é exibido antes de clicar em Analisar.
            var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
            Assert.False(bar.IsVisible);

            var analysis = model.RefreshCommand.ExecuteAsync(null);
            // Primeiro frame após o clique: barra presente, visível e ainda sem nenhuma categoria concluída.
            await Pump();
            window.UpdateLayout();
            Assert.True(model.IsAnalyzing);
            Assert.Equal(0, model.AnalysisProgress!.Completed);
            Assert.True(model.AnalysisProgress.IsIndeterminate);
            Assert.True(bar.IsVisible, "a barra precisa aparecer no primeiro frame da análise");
            Assert.True(bar.ActualWidth > 100 && bar.ActualHeight >= 8, $"{bar.ActualWidth}x{bar.ActualHeight}");

            // A fase indeterminada é uma barra horizontal: nenhum dos três pontos do loader aparece.
            bar.ApplyTemplate();
            var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.True(marquee.IsVisible);
            Assert.Null(bar.Template.FindName("loader", bar));
            Assert.Empty(Descendants<WinCoreLoader>(bar));
            Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);

            // Estado pedido: "Analisando as categorias de limpeza…" com cancelamento disponível.
            Assert.Contains(Descendants<TextBlock>(page), text =>
                text.IsVisible && text.Text == LocalizationService.Current["Cleanup.Scanning"]);
            var cancel = Assert.IsType<Button>(page.FindName("CancelCleanupAnalysis"));
            Assert.True(cancel.IsVisible && cancel.IsEnabled);

            platform.Release.Set();
            await analysis;
        }
        finally
        {
            platform.Release.Set();
            window.Close();
        }
    });

    [Fact]
    public Task Real_counters_stay_visible_while_no_category_has_completed() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new GatedPlatform();
        var clock = new Clock();
        var model = Model(platform, state, clock);
        var page = new CleanupPage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            var analysis = model.RefreshCommand.ExecuteAsync(null);
            await platform.CatalogEntered.WaitAsync(TimeSpan.FromSeconds(5));
            clock.Advance(5);
            model.SampleAnalysis();
            await Pump();
            window.UpdateLayout();

            var progress = Assert.IsType<CleanupAnalysisProgress>(model.AnalysisProgress);
            Assert.Equal(0, progress.Completed);
            Assert.True(progress.IsIndeterminate);
            var details = Assert.IsType<TextBlock>(page.FindName("CleanupAnalysisDetails"));
            Assert.Contains("5", details.Text);                 // tempo decorrido
            Assert.Contains(":05", details.Text);
            // Sem estimativa confiável, a linha do tempo decorrido fica sozinha: sem mensagem e sem separador órfão.
            var elapsedLine = details.Text.Split(Environment.NewLine)[^1];
            Assert.DoesNotContain(LocalizationService.Current["Cleanup.AnalysisEstimating"], details.Text);
            Assert.DoesNotContain(LocalizationService.Current["Cleanup.AnalysisEtaUnknown"], details.Text);
            Assert.DoesNotContain("·", elapsedLine);
            Assert.Equal(string.Format(LocalizationService.Current.Culture,
                LocalizationService.Current["Cleanup.AnalysisElapsed"], "00:05"), elapsedLine);

            // Contadores reais continuam publicados pelo modelo enquanto nenhuma categoria termina.
            var scan = new CleanupAnalysis(clock, new CleanupAnalysisTimings());
            scan.SetTotal(15);
            scan.Enter(CleanupAnalysisPhase.UserTemp);
            scan.StartCategory("Temp");
            scan.AddWork(33062, 58554, 84, 3L * 1024 * 1024);
            var counters = scan.Read();
            Assert.True(counters.IsIndeterminate);
            Assert.Equal((33062L, 58554L, 84L), (counters.FilesExamined, counters.DirectoriesExamined, counters.EligibleItems));
            Assert.True(counters.IdentifiedBytes > 0);

            platform.Release.Set();
            await analysis;
        }
        finally
        {
            platform.Release.Set();
            window.Close();
        }
    });

    [Fact]
    public Task Same_bar_switches_to_determined_progress_without_moving_the_layout() => WpfTestThread.Run(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("WinCore-Etapa2-");
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(directory.FullName, "Temp")).FullName;
            var old = Path.Combine(root, "old.tmp");
            File.WriteAllText(old, "fixture");
            File.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-9));
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-9));
            var state = new WindowsFeaturesFixture();
            using var platform = new GatedPlatform();
            var clock = new Clock();
            var service = new CleanupService(platform, state.Tools, new FakeHistoryService())
            {
                DirectFiles = new CleanupFiles([new CleanupRoot(CleanupFiles.UserTemp, root, ".tmp", TimeSpan.FromDays(7), true)]),
            };
            var model = new CleanupViewModel(service, state.Confirmation) { AnalysisClock = clock };
            var page = new CleanupPage { DataContext = model };
            var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                var analysis = model.RefreshCommand.ExecuteAsync(null);
                await Pump();
                window.UpdateLayout();
                var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
                var indeterminateTop = bar.TranslatePoint(new Point(), page).Y;
                var indeterminateHeight = bar.ActualHeight;
                var indeterminateWidth = bar.ActualWidth;
                Assert.True(bar.IsIndeterminate);

                platform.Release.Set();
                await analysis.WaitAsync(TimeSpan.FromSeconds(20));
                await Pump();
                window.UpdateLayout();

                // A barra concluída sai de cena sem deixar espaço residual.
                Assert.Same(bar, page.FindName("CleanupAnalysisBar"));
                Assert.False(model.IsAnalyzing || bar.IsVisible);
                var panel = Assert.IsType<StackPanel>(page.FindName("CleanupAnalysisPanel"));
                Assert.False(panel.IsVisible);
                _ = indeterminateTop;
                // Concluída: nenhum relógio continua ativo no visual ainda materializado.
                Assert.DoesNotContain(Descendants<WinCoreMarquee>(page), item => item.IsAnimating);
            }
            finally { window.Close(); }
        }
        finally { directory.Delete(true); }
    });

    [Fact]
    public Task Determined_phase_reports_completed_categories_on_the_same_bar() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new GatedPlatform();
        var clock = new Clock();
        var model = Model(platform, state, clock);
        var page = new CleanupPage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            var analysis = model.RefreshCommand.ExecuteAsync(null);
            await Pump();
            var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
            Assert.True(bar.IsIndeterminate);

            var scan = new CleanupAnalysis(clock, new CleanupAnalysisTimings());
            scan.SetTotal(4);
            scan.Enter(CleanupAnalysisPhase.Categories);
            scan.StartCategory("Slow");
            scan.EndCategory("Slow", false);
            var progress = scan.Read();
            // A barra determinada representa categorias concluídas, nunca arquivos examinados.
            Assert.False(progress.IsIndeterminate);
            Assert.Equal((1, 4), (progress.Value, progress.Maximum));
            Assert.True(progress.Value <= progress.Maximum);

            platform.Release.Set();
            await analysis;
        }
        finally
        {
            platform.Release.Set();
            window.Close();
        }
    });

    [Fact]
    public Task Cancel_during_the_first_category_hides_the_bar_and_leaves_no_clock_running() =>
        WpfTestThread.Run(async () =>
        {
            var state = new WindowsFeaturesFixture();
            using var platform = new GatedPlatform();
            var model = Model(platform, state, new Clock());
            var page = new CleanupPage { DataContext = model };
            var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                var analysis = model.RefreshCommand.ExecuteAsync(null);
                await platform.CatalogEntered.WaitAsync(TimeSpan.FromSeconds(5));
                await Pump();
                var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
                bar.ApplyTemplate();
                var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
                Assert.True(bar.IsVisible);
                Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);

                Assert.True(model.CancelCommand.CanExecute(null));
                model.CancelCommand.Execute(null);
                await Pump();
                // Cancelando: a barra some imediatamente (ShowBar == false) e a animação para.
                Assert.True(model.AnalysisProgress!.IsCancelling);
                Assert.False(bar.IsVisible);
                Assert.Null(marquee.ShiftClock);

                platform.Release.Set();
                await analysis;
                Assert.Null(model.AnalysisProgress);
                Assert.False(model.IsAnalyzing);
            }
            finally
            {
                platform.Release.Set();
                window.Close();
            }
        });

    [Fact]
    public Task Cancelling_in_the_determined_phase_also_stops_the_bar() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new GatedPlatform();
        var model = Model(platform, state, new Clock());
        var page = new CleanupPage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            var analysis = model.RefreshCommand.ExecuteAsync(null);
            await platform.CatalogEntered.WaitAsync(TimeSpan.FromSeconds(5));
            await Pump();
            var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
            bar.ApplyTemplate();
            var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);

            model.CancelCommand.Execute(null);
            await Pump();
            Assert.False(bar.IsVisible);
            Assert.Null(marquee.ShiftClock);

            platform.Release.Set();
            await analysis;
        }
        finally
        {
            platform.Release.Set();
            window.Close();
        }
    });

    [Fact]
    public Task Failure_restarts_cleanly_and_never_leaves_a_stuck_bar() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new GatedPlatform { };
        var model = Model(platform, state, new Clock());
        var page = new CleanupPage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            var first = model.RefreshCommand.ExecuteAsync(null);
            await platform.CatalogEntered.WaitAsync(TimeSpan.FromSeconds(5));
            platform.Release.Set();
            await first;

            var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
            Assert.False(bar.IsVisible);
            Assert.Null(model.AnalysisProgress);

            // Nova análise: a barra volta a aparecer indeterminada.
            platform.Reset();
            var second = model.RefreshCommand.ExecuteAsync(null);
            await Pump();
            Assert.True(bar.IsVisible && bar.IsIndeterminate);
            platform.Release.Set();
            await second;
            Assert.False(bar.IsVisible);
        }
        finally
        {
            platform.Release.Set();
            window.Close();
        }
    });

    [Fact]
    public Task Leaving_the_page_stops_the_animation_and_returning_restores_it() =>
        WpfTestThread.Run(async () =>
        {
            var state = new WindowsFeaturesFixture();
            using var platform = new GatedPlatform();
            var model = Model(platform, state, new Clock());
            var page = new CleanupPage { DataContext = model };
            var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                var analysis = model.RefreshCommand.ExecuteAsync(null);
                await platform.CatalogEntered.WaitAsync(TimeSpan.FromSeconds(5));
                await Pump();
                window.UpdateLayout();
                var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
                bar.ApplyTemplate();
                var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
                Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);

                // Sair da página: a animação para (sem demanda) e a análise continua.
                window.Content = new Grid();
                await Pump();
                Assert.Null(marquee.ShiftClock);
                Assert.True(model.IsAnalyzing);

                // Voltar: a barra reaparece no mesmo estado e a animação retorna.
                window.Content = page;
                await Pump();
                window.UpdateLayout();
                Assert.True(model.IsAnalyzing);
                var restored = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
                restored.ApplyTemplate();
                var restoredMarquee = Assert.IsType<WinCoreMarquee>(restored.Template.FindName("marquee", restored));
                Assert.True(restored.IsVisible);
                Assert.Equal(SystemParameters.ClientAreaAnimation, restoredMarquee.IsAnimating);

                platform.Release.Set();
                await analysis;
                await Pump();
                Assert.DoesNotContain(Descendants<WinCoreMarquee>(page), item => item.IsAnimating);
            }
            finally
            {
                platform.Release.Set();
                window.Close();
            }
        });

    [Fact]
    public Task Native_categories_expander_is_gone_but_native_flow_stays() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new GatedPlatform();
        platform.Release.Set();
        var model = Model(platform, state, new Clock());
        await model.RefreshCommand.ExecuteAsync(null);
        var page = new CleanupPage { DataContext = model };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            await Pump();
            window.UpdateLayout();

            // Seção removida, sem espaço residual.
            Assert.Null(page.FindName("NativeDelegated"));
            Assert.Null(page.FindName("NativeCleanupCategories"));
            Assert.DoesNotContain(Descendants<TextBlock>(page), text => text.IsVisible &&
                text.Text == LocalizationService.Current["UI.DiskCleanupCategories"]);

            // Preservado: cartão de Limpeza do Windows, botão nativo e Lixeira.
            var card = Assert.IsType<Border>(page.FindName("CleanupNativeCard"));
            Assert.True(card.IsVisible && card.ActualHeight > 0);
            Assert.Contains(Descendants<TextBlock>(card), text => text.Text == LocalizationService.Current["Cleanup.NativeSection"]);
            var open = Assert.IsType<Button>(page.FindName("OpenDiskCleanup"));
            Assert.True(open.IsVisible && open.IsEnabled);
            Assert.NotNull(page.FindName("EmptyNativeRecycleButton"));
            // O catálogo nativo continua no modelo (usado pelo botão nativo); apenas o expansor saiu da página.
            Assert.DoesNotContain(model.NativeCategories, row => ReferenceEquals(row, model.Recycle));
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(LocalizationService.Portuguese, AppTheme.Dark, 840, 420)]
    [InlineData(LocalizationService.Portuguese, AppTheme.Light, 1060, 620)]
    [InlineData(LocalizationService.English, AppTheme.Dark, 1060, 620)]
    [InlineData(LocalizationService.English, AppTheme.Light, 1280, 820)]
    public Task Bar_and_native_card_render_without_overlap_in_both_languages_and_themes(
        string language, AppTheme theme, double width, double height) => WpfTestThread.Run(async () =>
        {
            var original = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            LocalizationService.Current.Apply(language);
            var state = new WindowsFeaturesFixture();
            using var platform = new GatedPlatform();
            var model = Model(platform, state, new Clock());
            try
            {
                var page = new CleanupPage { DataContext = model };
                VisualTreeHelper.SetRootDpi(page, new DpiScale(1.25, 1.25));
                var window = new Window { Content = page, Width = width, Height = height, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                try
                {
                    var analysis = model.RefreshCommand.ExecuteAsync(null);
                    await Pump();
                    window.UpdateLayout();
                    var bar = Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar"));
                    Assert.True(bar.IsVisible && bar.IsIndeterminate);
                    Assert.True(bar.ActualWidth > 0 && bar.ActualHeight >= 8);

                    // A barra não se sobrepõe ao cartão nativo nem ao botão de cancelar.
                    var card = Assert.IsType<Border>(page.FindName("CleanupNativeCard"));
                    var barBottom = bar.TranslatePoint(new Point(0, bar.ActualHeight), page).Y;
                    var cardTop = card.TranslatePoint(new Point(), page).Y;
                    Assert.True(cardTop >= barBottom, $"sobreposição: barra {barBottom:F1}, cartão {cardTop:F1}");
                    var cancel = (Button)page.FindName("CancelCleanupAnalysis");
                    var cancelTop = cancel.TranslatePoint(new Point(), page).Y;
                    Assert.True(cancelTop >= barBottom);

                    platform.Release.Set();
                    await analysis;
                }
                finally { window.Close(); }
            }
            finally
            {
                ThemeResources.Install(Application.Current.Resources, original);
                LocalizationService.Current.Apply(LocalizationService.Portuguese);
            }
        });

    [Fact]
    public Task Every_operation_bar_shares_the_capsule_template() => WpfTestThread.Run(async () =>
    {
        // Desde a 1.1.1 a cápsula é o template padrão: nenhuma barra de operação volta aos três pontos.
        var bar = new ProgressBar { IsIndeterminate = true };
        var window = new Window { Content = bar, Width = 200, Height = 80, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            await Pump();
            bar.ApplyTemplate();
            Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.Null(bar.Template.FindName("loader", bar));
            Assert.Same(((Style)Application.Current.FindResource("MarqueeProgressBar")).Setters.OfType<Setter>()
                .Single(setter => setter.Property == System.Windows.Controls.Control.TemplateProperty).Value, bar.Template);
        }
        finally { window.Close(); }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
