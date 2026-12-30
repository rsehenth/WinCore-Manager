using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinCoreManager.Tests;

public sealed partial class CleanupTests
{
    [Fact]
    public Task Slow_analysis_shows_loading_and_volume_before_categories_and_prevents_duplicate_refresh() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new SlowCleanupPlatform(state.Disk);
        var page = new WinCoreManager.ViewModels.CleanupViewModel(new CleanupService(platform, state.Tools, new FakeHistoryService()), state.Confirmation);
        var view = new CleanupPage { DataContext = page };
        var window = new Window { Content = view, Width = 840, Height = 420, ShowInTaskbar = false };
        window.Show();
        try
        {
            var loading = Assert.IsType<StackPanel>(view.FindName("CleanupLoading"));
            var task = page.RefreshCommand.ExecuteAsync(null);
            Assert.True(page.IsAnalyzing);
            Assert.Equal(Visibility.Visible, loading.Visibility);
            Assert.False(page.RefreshCommand.CanExecute(null));
            Assert.False(page.EmptyCommand.CanExecute(null));
            for (var i = 0; i < 100 && !page.HasUsage; i++) await Task.Delay(20);
            Assert.True(page.HasUsage);
            Assert.False(task.IsCompleted);
            Assert.Empty(page.Categories);
            view.UpdateLayout();
            var scroll = Assert.IsType<ScrollViewer>(view.FindName("CleanupScroll"));
            loading.BringIntoView();
            view.UpdateLayout();
            var position = loading.TranslatePoint(new Point(0, loading.ActualHeight), scroll);
            Assert.InRange(position.Y, 0, scroll.ActualHeight);
            var bar = Assert.IsType<ProgressBar>(view.FindName("CleanupAnalysisBar"));
            bar.BringIntoView();
            view.UpdateLayout();
            Assert.True(bar.IsIndeterminate);
            // Pós-RC.22: a fase indeterminada da Limpeza é uma barra horizontal, não os três pontos do loader.
            var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.True(marquee.IsVisible);
            Assert.True(bar.ActualHeight >= 8, $"barra cortada: {bar.ActualHeight}");
            Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);
            Assert.Equal(1, platform.Reads);
            platform.Release.Set();
            await task;
            Assert.False(page.IsAnalyzing);
            Assert.Equal(Visibility.Collapsed, loading.Visibility);
            Assert.Equal(MotionLoopState.Stopped, marquee.LoopState);
            Assert.False(marquee.HasAnimatedProperties);
            Assert.NotEmpty(page.Categories);
        }
        finally { platform.Release.Set(); window.Close(); }
    });

    private sealed class SlowCleanupPlatform(WindowsFeaturesFixture.FakeCleanupPlatform inner) : ICleanupPlatform, IDisposable
    {
        public ManualResetEventSlim Release { get; } = new(false);
        public Exception? CatalogError { get; set; }
        public int Reads { get; private set; }
        public WindowsVolume ReadWindowsVolume() { Reads++; return inner.ReadWindowsVolume(); }
        public IReadOnlyList<CleanupCategory> ReadCatalog() { Release.Wait(TimeSpan.FromSeconds(10)); if (CatalogError is not null) throw CatalogError; return inner.ReadCatalog(); }
        public RecycleEstimate? QueryRecycleBin(string root) => inner.QueryRecycleBin(root);
        public WindowsActionResult EmptyRecycleBin(string root, nint owner) => inner.EmptyRecycleBin(root, owner);
        public void Dispose() => Release.Dispose();
    }

    [Fact]
    public Task Cancelled_or_failed_refresh_never_reuses_an_old_selection() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        using var platform = new SlowCleanupPlatform(state.Disk);
        platform.Release.Set();
        var page = new WinCoreManager.ViewModels.CleanupViewModel(new CleanupService(platform, state.Tools, new FakeHistoryService()), state.Confirmation);
        await page.RefreshCommand.ExecuteAsync(null);
        Assert.NotEmpty(page.Categories);
        Assert.Equal(LocalizationService.Source("Cleanup.NothingToSelect"), page.SelectionText);
        platform.Release.Reset();
        var cancelled = page.RefreshCommand.ExecuteAsync(null);
        Assert.Empty(page.Categories);
        page.CancelCommand.Execute(null);
        Assert.True(page.AnalysisProgress!.IsCancelling);
        Assert.False(page.AnalysisProgress.ShowBar);
        platform.Release.Set();
        await cancelled;
        Assert.False(page.IsAnalyzing);
        Assert.Null(page.AnalysisProgress);
        Assert.False(page.EmptyCommand.CanExecute(null));
        Assert.False(page.EmptyNativeCommand.CanExecute(null));
        Assert.Equal(LocalizationService.Source("Cleanup.AnalysisCancelled"), page.Message);
        Assert.Contains("interromp", page.Message, StringComparison.OrdinalIgnoreCase);
        platform.CatalogError = new InvalidOperationException("fixture");
        await page.RefreshCommand.ExecuteAsync(null);
        Assert.False(page.IsAnalyzing);
        Assert.Empty(page.Categories);
        Assert.Contains("analisar", page.Message, StringComparison.OrdinalIgnoreCase);
        platform.CatalogError = null;
        await page.RefreshCommand.ExecuteAsync(null);
        Assert.NotEmpty(page.Categories);
    });

    [Fact]
    public void Scan_counts_more_than_the_preview_and_does_not_count_overlapping_rules_twice()
    {
        using var lab = new TempCleanupLab();
        for (var i = 0; i < 275; i++)
            File.WriteAllBytes(Path.Combine(lab.Root, $"{i}.dmp"), new byte[8192]);

        var cleaner = new CleanupFiles([
            new(CleanupFiles.UserDumps, lab.Root, ".dmp", TimeSpan.Zero, false),
            new(CleanupFiles.UserReports, lab.Root, ".dmp", TimeSpan.Zero, false),
        ], previewLimit: 7);
        var rows = cleaner.Scan(CancellationToken.None).ToArray();
        Assert.Equal(275, rows.Sum(row => row.Items.GetValueOrDefault()));
        Assert.Equal(275 * 8192, rows.Sum(row => row.Bytes.GetValueOrDefault()));
        Assert.Equal(7, rows.Single(row => row.Selectable).FileScan!.Preview.Count);
        Assert.Null(rows.Single(row => row.Id == CleanupFiles.UserReports).Bytes);
    }

    [Fact]
    public void Scan_includes_a_fixture_below_a_long_directory_path()
    {
        using var lab = new TempCleanupLab();
        var nested = Directory.CreateDirectory(Path.Combine(lab.Root, new string('a', 80),
            new string('b', 80), new string('c', 80)));
        Assert.True(nested.FullName.Length > 260);
        var file = Path.Combine(nested.FullName, "fixture.tmp");
        File.WriteAllText(file, "fixture");
        var old = DateTime.UtcNow.AddDays(-8);
        File.SetCreationTimeUtc(file, old);
        File.SetLastWriteTimeUtc(file, old);
        var cleaner = new CleanupFiles([new(CleanupFiles.UserTemp, lab.Root, ".tmp", TimeSpan.FromDays(7), true)]);
        var category = Assert.Single(cleaner.Scan(default));
        Assert.Equal(1, category.Items);
        Assert.Equal(file, Assert.Single(category.FileScan!.Preview));
    }

    private sealed class TempCleanupLab : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("WinCoreCleanupTest-");
        public string Root => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

    [Fact]
    public Task Direct_cleanup_previews_and_only_deletes_authorized_unchanged_files() => WpfTestThread.Run(async () =>
    {
        var scratch = Directory.CreateTempSubdirectory("WinCoreCleanupTest-");
        try
        {
            var temporary = scratch.CreateSubdirectory("temporary");
            var dumps = scratch.CreateSubdirectory("dumps");
            var history = new FakeHistoryService();
            var state = new WindowsFeaturesFixture();
            var service = new CleanupService(state.Disk, state.Tools, history)
            {
                DirectFiles = new([
                    new(CleanupFiles.UserTemp, temporary.FullName, ".tmp", TimeSpan.FromDays(7), false),
                    new(CleanupFiles.UserDumps, dumps.FullName, ".dmp", TimeSpan.Zero, false),
                ]),
            };
            var page = new WinCoreManager.ViewModels.CleanupViewModel(service, state.Confirmation);
            var disposable = Put(temporary, "disposable.tmp");
            var changed = Put(temporary, "changed.tmp");
            var busy = Put(temporary, "busy.tmp");
            var untouched = Put(temporary, "personal.txt");
            var unselected = Put(dumps, "unselected.dmp");
            var recent = Path.Combine(temporary.FullName, "recent.tmp");
            File.WriteAllText(recent, "recent");

            await page.RefreshCommand.ExecuteAsync(null);
            await page.AnalyzeUserTempCommand.ExecuteAsync(null);
            var category = Assert.Single(page.Categories, row => row.Category.Id == CleanupFiles.UserTemp);
            Assert.Equal(3, category.Category.Items);
            Assert.True(category.Category.Bytes >= 8192 * 3);
            Assert.Equal(new[] { busy, changed, disposable }, category.PreviewPaths.Order(StringComparer.Ordinal));
            var view = new CleanupPage { DataContext = page };
            var size = new Size(840, 720);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            var categories = Assert.IsType<ItemsControl>(view.FindName("CleanupCategories"));
            var row = Assert.IsType<ContentPresenter>(categories.ItemContainerGenerator.ContainerFromItem(category));
            var preview = Assert.IsType<Expander>(row.ContentTemplate.FindName("DirectFilePreview", row));
            Assert.Equal(Visibility.Visible, preview.Visibility);
            Assert.False(preview.IsExpanded);
            preview.IsExpanded = true;
            view.UpdateLayout();
            var targets = Assert.Single(Assert.IsType<StackPanel>(preview.Content).Children.OfType<ListBox>());
            Assert.Equal(3, targets.Items.Count);
            Assert.Contains(disposable, targets.Items.Cast<string>());
            var checkbox = Assert.IsType<CheckBox>(row.ContentTemplate.FindName("CategorySelection", row));
            checkbox.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
            Assert.True(category.IsSelected);
            var clean = Assert.IsType<Button>(view.FindName("CleanFilesButton"));
            Assert.True(clean.IsEnabled);
            state.Confirmation.Accepted = false;
            clean.Command.Execute(null);
            await page.EmptyCommand.ExecutionTask!;
            Assert.True(File.Exists(disposable));
            Assert.Empty(history.Records);

            state.Confirmation.Accepted = true;
            await File.AppendAllTextAsync(changed, "changed after scan");
            using (File.OpenRead(busy))
            {
                clean.Command.Execute(null);
                await page.EmptyCommand.ExecutionTask!;
            }
            Assert.False(File.Exists(disposable));
            Assert.All(new[] { changed, busy, untouched, unselected, recent }, path => Assert.True(File.Exists(path), path));
            Assert.Contains("1", page.Message);
            Assert.Contains("2", page.Message);
            Assert.Contains("8,19 KB", page.Message);
            Assert.Equal(HistoryStatus.Failure, Assert.Single(history.Records).Status);
            Assert.Empty(state.Tools.Calls);
        }
        finally { scratch.Delete(recursive: true); }

        static string Put(DirectoryInfo folder, string name)
        {
            var path = Path.Combine(folder.FullName, name);
            File.WriteAllBytes(path, new byte[8192]);
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-8));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-8));
            return path;
        }
    });

    [Fact]
    public Task Partial_results_are_labelled_until_the_analysis_is_complete() => WpfTestThread.Run(async () =>
    {
        var scratch = Directory.CreateTempSubdirectory("WinCoreCleanupTest-");
        try
        {
            var temporary = scratch.CreateSubdirectory("temporary");
            var reports = scratch.CreateSubdirectory("reports");
            var dumps = scratch.CreateSubdirectory("dumps");
            var packages = scratch.CreateSubdirectory("packages");
            Put(reports, "report.wer");
            Put(dumps, "crash.dmp");
            var chain = Path.Combine(Enumerable.Repeat("d", 18).ToArray()); // beyond the depth the analysis reads
            dumps.CreateSubdirectory(chain);
            packages.CreateSubdirectory(chain);
            var state = new WindowsFeaturesFixture();
            var service = new CleanupService(state.Disk, state.Tools, new FakeHistoryService())
            {
                DirectFiles = new([
                    new(CleanupFiles.UserTemp, temporary.FullName, ".tmp", TimeSpan.FromDays(7), false),
                    new(CleanupFiles.UserReports, reports.FullName, ".wer", TimeSpan.Zero, false),
                    new(CleanupFiles.UserDumps, dumps.FullName, ".dmp", TimeSpan.Zero, true),
                    new("WinCore.Npm", packages.FullName, ".bin", TimeSpan.Zero, true),
                ]),
            };
            var page = new WinCoreManager.ViewModels.CleanupViewModel(service, state.Confirmation);
            CleanupRow Row(string id) => Assert.Single(page.Categories, row => row.Category.Id == id);
            var english = CultureInfo.GetCultureInfo("en-US");
            var spanish = CultureInfo.GetCultureInfo("es-ES");

            await page.RefreshCommand.ExecuteAsync(null);
            await page.AnalyzeUserTempCommand.ExecuteAsync(null);

            var partial = Row(CleanupFiles.UserDumps);
            var complete = Row(CleanupFiles.UserReports);
            var unread = Row("WinCore.Npm");
            var size = LocalizationService.Source(CleanupService.FormatBytes(partial.Category.Bytes));
            Assert.Equal("Pelo menos " + size, partial.Size);
            Assert.Equal("Pelo menos 1 item", partial.ItemCount);
            Assert.Equal("Prévia de arquivos (1 de pelo menos 1)", partial.PreviewCaption);
            Assert.True(partial.NeedsAttention);
            Assert.DoesNotContain("Pelo menos", complete.Size + complete.ItemCount + complete.PreviewCaption);
            Assert.Null(unread.Category.Bytes);
            Assert.Equal("Tamanho indisponível", unread.Size);
            Assert.Equal("", unread.ItemCount);
            Assert.StartsWith("Indisponível", unread.Category.Availability);
            Assert.StartsWith("Resultado parcial: pelo menos ", page.EstimateText);
            Assert.Contains("Cleanup.AnalysisPartial", page.AnalysisResult.Keys);
            Assert.StartsWith("Pelo menos ", (string)new CleanupGroupSizeConverter().Convert(new object[] { partial }, typeof(string), null!, english)!);
            Assert.StartsWith("At least ", PresentationText.Translate(partial.Size, english));
            Assert.StartsWith("Al menos ", PresentationText.Translate(partial.Size, spanish));
            Assert.StartsWith("At least 1 item", PresentationText.Translate(partial.ItemCount, english));
            Assert.StartsWith("Partial result: at least ", PresentationText.Translate(page.EstimateText, english));
            Assert.StartsWith("Resultado parcial: al menos ", PresentationText.Translate(page.EstimateText, spanish));

            var texts = RowTexts(page, partial);
            Assert.Contains("Resultado parcial", texts);
            var reason = Assert.Single(texts, text => text.StartsWith("Resultado parcial:", StringComparison.Ordinal));
            Assert.Contains("não puderam ser analisados", reason);

            complete.IsSelected = true;
            Assert.DoesNotContain("elo menos", page.SelectionText + page.SelectedSizeText);
            partial.IsSelected = true;
            Assert.StartsWith("Pelo menos ", page.SelectedSizeText);
            Assert.Contains("pelo menos", page.SelectionText);
            Assert.Contains("at least", PresentationText.Translate(page.SelectionText, english));
            Assert.Contains("al menos", PresentationText.Translate(page.SelectionText, spanish));
            state.Confirmation.Accepted = false;
            await page.EmptyCommand.ExecuteAsync(null);
            var review = Assert.Single(state.Confirmation.Requests).Message;
            Assert.Contains("Pelo menos " + size, review);
            Assert.Contains("de pelo menos 1", review);
            Assert.Contains("não puderam ser analisados", review);

            Directory.Delete(Path.Combine(dumps.FullName, "d"), recursive: true);
            Directory.Delete(Path.Combine(packages.FullName, "d"), recursive: true);
            await page.RefreshCommand.ExecuteAsync(null);
            Assert.StartsWith("Resultado parcial: ", page.EstimateText); // the temporary files are still waiting
            await page.AnalyzeUserTempCommand.ExecuteAsync(null);
            Assert.StartsWith("Potencial identificado ", page.EstimateText);
            Assert.Contains("Cleanup.AnalysisComplete", page.AnalysisResult.Keys);
            Assert.DoesNotContain("elo menos", Row(CleanupFiles.UserDumps).Size + Row(CleanupFiles.UserDumps).ItemCount);
            Assert.Equal("0 B", Row("WinCore.Npm").Size);
        }
        finally { scratch.Delete(recursive: true); }

        static void Put(DirectoryInfo folder, string name) => File.WriteAllBytes(Path.Combine(folder.FullName, name), new byte[8192]);

        static string[] RowTexts(WinCoreManager.ViewModels.CleanupViewModel page, CleanupRow item)
        {
            var view = new CleanupPage { DataContext = page };
            var area = new Size(1100, 900);
            view.Measure(area);
            view.Arrange(new Rect(area));
            view.UpdateLayout();
            var categories = (ItemsControl)view.FindName("CleanupCategories");
            var row = Assert.IsType<ContentPresenter>(categories.ItemContainerGenerator.ContainerFromItem(item));
            var expander = (Expander)row.ContentTemplate.FindName("DirectFilePreview", row);
            expander.IsExpanded = true;
            view.UpdateLayout();
            var found = new List<string>();
            Walk(expander);
            return [.. found];

            void Walk(DependencyObject node)
            {
                if (node is TextBlock { Text.Length: > 0 } block && block.Visibility == Visibility.Visible) found.Add(block.Text);
                for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                    Walk(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
            }
        }
    });

    [Fact]
    public void Item_limit_is_reported_as_the_reason_of_a_partial_category()
    {
        var scan = new CleanupFileScan(new CleanupFiles([]), [], [], [], [], 100_000) { IsPartial = true, ItemLimit = true };
        var row = new CleanupRow(new(CleanupFiles.UserDumps, "n", "d", 2048, "", "", true, "", 100_000) { FileScan = scan });

        Assert.Equal("Pelo menos 100000 itens", row.ItemCount);
        Assert.Contains("100.000 itens", row.PartialReason);
        Assert.Contains("100,000 eligible items", PresentationText.Translate(row.PartialReason, CultureInfo.GetCultureInfo("en-US")));
        Assert.Contains("100.000 elementos", PresentationText.Translate(row.PartialReason, CultureInfo.GetCultureInfo("es-ES")));
    }

    [Fact]
    public async Task Catalogo_dinamico_volume_D_e_estimativa_parcial()
    {
        var state = new WindowsFeaturesFixture();
        var snapshot = await state.Cleanup.ReadAsync();

        Assert.Equal(@"D:\", snapshot.Volume!.Root);
        Assert.Equal(512 * 1024 * 1024, snapshot.Volume.Used);
        Assert.Equal(state.Disk.Catalog.Select(row => row.Id), snapshot.Categories.Select(row => row.Id));
        Assert.Equal(1, snapshot.KnownCount);
        Assert.Equal(2 * 1024 * 1024, snapshot.KnownBytes);
        Assert.Null(snapshot.Categories[1].Bytes);
        Assert.False(snapshot.Categories[1].Selectable);

        await state.CleanupPage.RefreshCommand.ExecuteAsync(null);
        Assert.Contains("D:", state.CleanupPage.VolumeText);
        Assert.Empty(state.CleanupPage.DirectCategories);
        Assert.Single(state.CleanupPage.NativeCategories);
        Assert.Contains("indisponível", state.CleanupPage.EstimateText);
        Assert.All(state.CleanupPage.Categories, row => Assert.False(row.IsSelected));
        Assert.False(state.CleanupPage.EmptyCommand.CanExecute(null));
        state.CleanupPage.Categories[0].IsSelected = true;
        Assert.Equal(StorageSize.Format(2 * 1024 * 1024), state.CleanupPage.Recycle!.Size);
        Assert.True(state.CleanupPage.EmptyNativeCommand.CanExecute(null));
        Assert.False(state.CleanupPage.EmptyCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(null, "Tamanho indisponível")]
    [InlineData(0L, "0 B")]
    [InlineData(1024L, "1,02 KB")]
    [InlineData(1000000L, "1 MB")]
    [InlineData(1000000000L, "1 GB")]
    [InlineData(1099511627776L, "1,1 TB")]
    public void Formata_bytes_e_tamanho_desconhecido(long? bytes, string expected) =>
        Assert.Equal(expected, CleanupService.FormatBytes(bytes));

    [Fact]
    public async Task Estimativa_ausente_e_ferramenta_indisponivel_desabilitam_acoes()
    {
        var state = new WindowsFeaturesFixture();
        state.Tools.Available = false;
        state.Disk.Estimate = null;
        await state.CleanupPage.RefreshCommand.ExecuteAsync(null);
        Assert.Contains("indisponível", state.CleanupPage.EstimateText);
        Assert.False(state.CleanupPage.OpenNativeCommand.CanExecute(null));
        Assert.All(state.CleanupPage.Categories, row => Assert.Equal("Tamanho indisponível", row.Size));
        Assert.Empty(state.Tools.Calls);
        Assert.Empty(state.Disk.Requested);
    }

    [Fact]
    public async Task Ferramenta_abre_com_volume_correto_e_repassa_falha_de_elevacao()
    {
        var state = new WindowsFeaturesFixture();
        var volume = (await state.Cleanup.ReadAsync()).Volume;
        state.Tools.AllowOpen = false;
        Assert.False(state.Cleanup.OpenNative(volume).Success);
        Assert.Equal((WindowsTool.DiskCleanup, @"D:\"), Assert.Single(state.Tools.Calls));
        state.Disk.Volume = state.Disk.Volume with { Identity = "volume trocado" };
        Assert.False(state.Cleanup.OpenNative(volume).Success);
        Assert.Single(state.Tools.Calls);
    }

    [Fact]
    public async Task Recusa_e_confirmacao_se_aplicam_somente_a_lixeira_do_volume_selecionado()
    {
        var history = new FakeHistoryService();
        var state = new WindowsFeaturesFixture(history);
        var snapshot = await state.Cleanup.ReadAsync();
        var selection = snapshot.Categories.First();
        Assert.False((await state.Cleanup.EmptyAsync(snapshot, selection, false, 0)).Success);
        Assert.False((await state.Cleanup.EmptyAsync(snapshot, snapshot.Categories[1], true, 0)).Success);
        Assert.Empty(state.Disk.Requested);

        var result = await state.Cleanup.EmptyAsync(snapshot, selection, true, 0);
        Assert.True(result.Success);
        Assert.Equal(@"D:\", Assert.Single(state.Disk.Requested));
        Assert.Equal(HistoryStatus.Success, Assert.Single(history.Records).Status);
        Assert.Empty(state.Tools.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mudanca_de_destino_ou_de_conteudo_recusa_execucao(bool changeDrive)
    {
        var state = new WindowsFeaturesFixture();
        var snapshot = await state.Cleanup.ReadAsync();
        if (changeDrive) state.Disk.Volume = state.Disk.Volume with { Root = @"E:\" };
        else state.Disk.Estimate = new(2048, 2);
        Assert.False((await state.Cleanup.EmptyAsync(snapshot, snapshot.Categories[0], true, 0)).Success);
        Assert.Empty(state.Disk.Requested);
    }

    [Fact]
    public async Task Volume_sem_letra_e_falha_de_deteccao_impedem_abertura_e_exclusao()
    {
        var state = new WindowsFeaturesFixture();
        state.Disk.Volume = state.Disk.Volume with { Root = @"D:\mount\" };
        await state.CleanupPage.RefreshCommand.ExecuteAsync(null);
        Assert.False(state.CleanupPage.EmptyCommand.CanExecute(null));
        Assert.False(state.CleanupPage.OpenNativeCommand.CanExecute(null));
        Assert.Empty(state.Disk.Requested);
        state.Disk.DiskError = new IOException();
        Assert.Null((await state.Cleanup.ReadAsync()).Volume);
    }

    [Fact]
    public async Task Lixeira_nao_confirmada_nao_gera_sucesso()
    {
        var state = new WindowsFeaturesFixture();
        state.Disk.DoNotActuallyEmpty = true;
        var snapshot = await state.Cleanup.ReadAsync();
        var result = await state.Cleanup.EmptyAsync(snapshot, snapshot.Categories[0], true, 0);
        Assert.False(result.Success);
        Assert.Contains("não pôde ser confirmada", result.Message);
    }

    [Fact]
    public async Task Recusa_no_dialogo_do_aplicativo_nao_chama_o_provedor()
    {
        var state = new WindowsFeaturesFixture();
        await state.CleanupPage.RefreshCommand.ExecuteAsync(null);
        state.CleanupPage.Categories[0].IsSelected = true;
        state.Confirmation.Accepted = false;
        await state.CleanupPage.EmptyNativeCommand.ExecuteAsync(null);
        Assert.Single(state.Confirmation.Requests);
        Assert.Empty(state.Disk.Requested);
    }

    // The bin is already empty by then: only the new analysis of every category is still running.
    [Fact]
    public async Task Analise_depois_de_esvaziar_a_lixeira_pode_ser_cancelada()
    {
        var state = new WindowsFeaturesFixture();
        var page = state.CleanupPage;
        await page.RefreshCommand.ExecuteAsync(null);
        page.Recycle!.IsSelected = true;
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        state.Disk.BeforeCatalog = () => { reading.Set(); release.Wait(TimeSpan.FromSeconds(10)); };

        var run = page.EmptyNativeCommand.ExecuteAsync(null);
        try
        {
            Assert.True(await Task.Run(() => reading.Wait(TimeSpan.FromSeconds(10))));
            Assert.Single(state.Disk.Requested);
            Assert.True(page.CancelCommand.CanExecute(null));
            page.CancelCommand.Execute(null);
        }
        finally { release.Set(); }
        await run;

        Assert.False(page.IsBusy);
        Assert.Contains("Lixeira", page.Message); // The result of the emptying stays on the screen.
        Assert.Equal(new LocalizedMessages("Cleanup.AnalysisCancelled").Render(LocalizationService.SourceCulture), page.AnalysisResult.Render(LocalizationService.SourceCulture));
        Assert.Empty(page.Categories);
    }
}

