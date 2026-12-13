using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 02 do ciclo Stable 1.0.0: aviso ao lado de Corrigir, na Manutenção, e MarkText na
// Central de Apps. O aviso não pode alterar a confirmação nem a reinicialização do Explorer;
// o MarkText precisa entrar pelo catálogo existente, sem downloader próprio e sem versão fixa.
public sealed class StableEtapa02Tests
{
    private const string PortugueseWarning =
        "Aviso: utilize o botão Corrigir apenas se estiver com problemas na barra de tarefas.";
    private const string EnglishWarning =
        "Warning: use the Fix button only if you are experiencing taskbar issues.";
    private const string PortugueseDescription =
        "Editor Markdown gratuito e de código aberto, com visualização em tempo real e interface minimalista, " +
        "ideal para documentos, anotações e textos formatados.";
    private const string EnglishDescription =
        "Free and open-source Markdown editor with real-time preview and a minimalist interface, " +
        "ideal for documents, notes, and formatted text.";
    private const string LogoResource = "pack://application:,,,/WinCoreManager;component/Assets/AppLogos/marktext.png";

    [Theory]
    [InlineData("pt-BR", PortugueseWarning, "Corrigir")]
    [InlineData("en-US", EnglishWarning, "Fix")]
    public Task Explorer_warning_is_localized_right_next_to_the_fix_button(string language, string warning, string action) =>
        WpfTestThread.Run(() =>
        {
            try
            {
                LocalizationService.Current.Apply(language);
                var page = new MaintenancePage();
                var window = Show(page, 1100);
                try
                {
                    var card = Assert.IsType<Border>(page.FindName("ExplorerRestartCard"));
                    var button = Assert.IsType<Button>(page.FindName("RestartExplorerButton"));
                    var warningRow = Assert.IsType<Grid>(page.FindName("ExplorerRestartWarning"));
                    var warningText = Assert.IsType<TextBlock>(page.FindName("ExplorerRestartWarningText"));

                    Assert.Equal(action, button.Content);
                    Assert.Equal(warning, warningText.Text);
                    Assert.Equal(TextWrapping.Wrap, warningText.TextWrapping);
                    Assert.True(warningText.IsVisible && warningText.ActualWidth > 0 && warningText.ActualHeight > 0);

                    // O cartão continua com um único botão e uma única imagem: o aviso é só geometria e texto.
                    Assert.Single(Descendants<Button>(card));
                    Assert.Single(Descendants<Image>(card));

                    // Aviso imediatamente à direita do botão, na mesma linha do cartão.
                    var buttonRight = button.TranslatePoint(new Point(button.ActualWidth, 0), card).X;
                    var warningLeft = warningRow.TranslatePoint(new Point(0, 0), card).X;
                    Assert.True(warningLeft >= buttonRight, $"{warningLeft} < {buttonRight}");

                    // Comportamento, confirmação e acessibilidade do botão preservados.
                    var command = BindingOperations.GetBinding(button, Button.CommandProperty);
                    Assert.NotNull(command);
                    Assert.Equal("RestartExplorerCommand", command!.Path.Path);
                    Assert.True(button.Focusable && button.IsTabStop);
                    Assert.Equal(LocalizationService.Current["Maintenance.Native.Explorer.Title"],
                        AutomationProperties.GetName(button));
                }
                finally { window.Close(); }
            }
            finally { LocalizationService.Current.Apply("pt-BR"); }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public Task Explorer_warning_wraps_inside_the_card_without_raising_its_height(AppTheme theme) =>
        WpfTestThread.Run(() =>
        {
            try
            {
                ThemeResources.Install(Application.Current.Resources, theme);
                foreach (var width in new[] { 1100d, 700d })
                {
                    var page = new MaintenancePage();
                    var window = Show(page, width);
                    try
                    {
                        var card = Assert.IsType<Border>(page.FindName("ExplorerRestartCard"));
                        var warningRow = Assert.IsType<Grid>(page.FindName("ExplorerRestartWarning"));
                        var warningText = Assert.IsType<TextBlock>(page.FindName("ExplorerRestartWarningText"));
                        var icon = Assert.Single(Descendants<System.Windows.Shapes.Path>(card));

                        Assert.True(warningText.IsVisible);
                        Assert.Equal(TextWrapping.Wrap, warningText.TextWrapping);
                        // Sem estouro horizontal: o texto quebra dentro do espaço disponível do cartão.
                        var textRight = warningText.TranslatePoint(new Point(warningText.ActualWidth, 0), card).X;
                        Assert.True(textRight <= card.ActualWidth + 0.5, $"{textRight} > {card.ActualWidth}");

                        // Ícone discreto na tonalidade âmbar do tema, com contraste nos dois modos.
                        Assert.Equal(((SolidColorBrush)Application.Current.FindResource("WarningBrush")).Color,
                            Assert.IsType<SolidColorBrush>(icon.Stroke).Color);
                        Assert.Same(Application.Current.FindResource("Icon.Warning"), icon.Data);

                        // Até duas linhas da legenda: não aumenta a altura do cartão de forma perceptível.
                        Assert.True(warningRow.ActualHeight <= 2 * warningText.FontSize * 1.7,
                            $"{warningRow.ActualHeight} com fonte {warningText.FontSize}");
                    }
                    finally { window.Close(); }
                }
            }
            finally { ThemeResources.Install(Application.Current.Resources, AppTheme.Dark); }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("pt-BR", PortugueseDescription)]
    [InlineData("en-US", EnglishDescription)]
    public void MarkText_description_is_the_approved_text_in_each_language(string language, string expected) =>
        Assert.Equal(expected, LocalizationService.Resources.GetString("Essentials.App.marktext",
            CultureInfo.GetCultureInfo(language)));

    [Fact]
    public void MarkText_is_registered_once_in_productivity_with_the_confirmed_winget_identity()
    {
        var app = Assert.Single(EssentialAppCatalog.Apps, entry => entry.Id == "marktext");
        Assert.Equal("MarkText", app.Name);
        Assert.Equal(AppCategory.Productivity, app.Category);
        Assert.Equal(AppOrigin.GitHub, app.Origin);
        Assert.Equal(AppNote.Optional, app.Note);
        Assert.Equal("Jocs", app.Publisher);
        Assert.Equal("https://github.com/marktext/marktext", app.Page.AbsoluteUri);
        Assert.True(EssentialNavigation.IsApprovedPage(app.Page));
        Assert.Single(EssentialAppCatalog.Apps, entry => entry.ProductName == "MarkText");
        Assert.Single(EssentialAppCatalog.Apps, entry => entry.Page.Host.Equals("github.com", StringComparison.Ordinal) &&
            entry.Page.AbsolutePath.Equals("/marktext/marktext", StringComparison.Ordinal));

        var package = AppCenterCatalog.PackageFor("marktext");
        Assert.NotNull(package);
        Assert.Equal("MarkText.MarkText", package!.Id);
        Assert.Equal("winget", package.Source);
        Assert.Equal("MarkText", package.Name);
        Assert.Equal("marktext", AppCenterCatalog.RecommendedKey(package.Id, package.Source));
        Assert.Equal("marktext", AppCenterCatalog.SelectionKey(AppPackageIdentity.From(package)));
        Assert.Equal("MarkText.MarkText", AppCenterCatalog.ReceiptTarget(package));
        var selection = AppCenterCatalog.PackageForSelection("marktext");
        Assert.Equal(("MarkText.MarkText", "winget"), (selection!.Id, selection.Source));
        Assert.Equal(["marktext"], AppCenterCatalog.ValidateKit(["marktext"]));
        Assert.Equal(new AppPackageIdentity("MarkText.MarkText", "winget"),
            Assert.Single(AppCenterCatalog.ConvertLegacyKit(["marktext"])));
    }

    [Fact]
    public void MarkText_reuses_the_shared_winget_pipeline_without_its_own_downloader()
    {
        var package = AppCenterCatalog.PackageFor("marktext")!;
        // Sem identidade curada e sem versão fixa: a instalação segue o WinGet comum da Central.
        Assert.False(CuratedAppInstallation.IsIdentity(package.Id, package.Source));
        Assert.True(string.IsNullOrEmpty(package.AvailableVersion));
        Assert.False(new AppCenter(new UnusedWinGet(), new UnusedHistory()).CanInstallWithoutWinGet(package));
        // Não é cadastrado como aplicativo de instalação manual.
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false));
        Assert.True(Assert.Single(model.Results, row => row.App.Id == "marktext").CanInstall);
    }

    [Fact]
    public void MarkText_installation_detection_uses_the_shared_registry_and_winget_inventory()
    {
        var package = AppCenterCatalog.PackageFor("marktext")!;
        var identity = AppPackageIdentity.From(package);
        Assert.True(WinGetService.HasRecommendedRegistration(package,
            new HashSet<string>(["MarkText"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["MarkText"], StringComparer.OrdinalIgnoreCase)));

        // O registro do instalador só sugere o nome: a confirmação vem do inventário WinGet, como nos demais apps.
        var registry = WinGetService.MatchRecommendedRegistrations([package],
            [new("MarkText", "MarkText", "Jocs", "0.24.0", true)]);
        Assert.Equal(new(EssentialState.NotVerified), registry[identity]);

        var installed = new Dictionary<AppPackageIdentity, EssentialDetection>
        {
            [identity] = new(EssentialState.Installed, "0.24.0"),
        };
        var empty = new Dictionary<AppPackageIdentity, EssentialDetection>();
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "0.24.0"), WinGetService.ConsolidateInventory(identity,
            new(InventoryReadState.Complete, 1, empty), new(InventoryReadState.Complete, 1, empty),
            new(InventoryReadState.Complete, 1, installed)));
        Assert.Equal(EssentialState.NotInstalled, WinGetService.ConsolidateInventory(identity,
            new(InventoryReadState.Complete, 1, empty), new(InventoryReadState.Complete, 1, empty),
            new(InventoryReadState.Complete, 1, empty)).State);
        Assert.Equal(EssentialState.Installed, WinGetService.ConsolidateInventory(identity,
            new(InventoryReadState.Partial, 1, installed), new(InventoryReadState.Partial, 1, empty),
            new(InventoryReadState.Partial, 1, empty)).State);
    }

    [Fact]
    public Task MarkText_logo_is_the_owner_art_embedded_once_in_the_asset_pipeline() => WpfTestThread.Run(async () =>
    {
        var uri = new Uri(LogoResource);
        using var stream = Application.GetResourceStream(uri)!.Stream;
        using var data = new MemoryStream();
        await stream.CopyToAsync(data);
        var file = Path.Combine(BenchmarkScoringTests.RepoRoot(), "src", "WinCoreManager", "Assets", "AppLogos", "marktext.png");
        Assert.Equal(File.ReadAllBytes(file), data.ToArray());

        using var decoded = new MemoryStream(data.ToArray());
        var frame = new PngBitmapDecoder(decoded, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(256, frame.PixelWidth);
        Assert.Equal(256, frame.PixelHeight);
        var pixelsFrame = frame.Format == PixelFormats.Bgra32 ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        pixelsFrame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        var alpha = Enumerable.Range(0, frame.PixelWidth * frame.PixelHeight).Select(index => pixels[index * 4 + 3]).ToArray();
        Assert.True(alpha.Any(value => value == 0) && alpha.Any(value => value == 255), "transparência preservada");
        Assert.True(new FileInfo(file).Length < 200 * 1024);

        var art = Assert.IsType<BitmapImage>(EssentialApp.BundledArt("marktext"));
        Assert.Equal(uri, art.UriSource);
        Assert.Equal(128, art.PixelWidth);
        Assert.Same(art, await new EssentialsViewModel(new EssentialNavigation(_ => false)).LoadAppIconAsync("marktext", default));

        // Uma única declaração no dicionário de arte e nenhum caminho absoluto em tempo de execução.
        var iconsPath = Path.Combine(BenchmarkScoringTests.RepoRoot(), "src", "WinCoreManager", "Themes", "Icons.xaml");
        var icons = XDocument.Load(iconsPath);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var declaration = Assert.Single(icons.Descendants(),
            element => (string?)element.Attribute(x + "Key") == "Art.app.marktext");
        Assert.Equal(LogoResource, (string?)declaration.Attribute("UriSource"));
        Assert.DoesNotContain(@"C:\Users", File.ReadAllText(iconsPath), StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public Task MarkText_is_found_once_by_search_and_updates_the_catalog_counters() => WpfTestThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory("WinCore.Etapa02.").FullName;
        try
        {
            var model = AppHubModel(root);
            var hub = model.AppHub!;
            foreach (var query in new[] { "MarkText", "marktext", "MARKTEXT" })
            {
                hub.SearchText = query;
                var row = Assert.Single(hub.SearchRows);
                Assert.Equal("marktext", row.Key);
                Assert.Equal("MarkText", row.Name);
                Assert.False(row.ManualOnly);
                Assert.Equal("MarkText.MarkText · winget", row.IdentityText);
            }

            hub.SearchText = "";
            Assert.Equal(75, hub.CatalogCards.Count);
            Assert.Single(hub.CatalogCards, card => card.Key == "marktext");
            Assert.Equal(75, Assert.Single(hub.Categories, category => category.Value == AppCategory.All).Count);
            Assert.Equal(4, Assert.Single(hub.Categories, category => category.Value == AppCategory.Productivity).Count);
            Assert.Contains("75", hub.Subtitle);
            Assert.Equal(75, model.Results.Count);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        return Task.CompletedTask;
    });

    private static EssentialsViewModel AppHubModel(string root) =>
        new(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(new UnusedWinGet(), new UnusedHistory()), new AppKitStore(new FunctionalStateStore(root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(root, "icons"))));

    private static Window Show(FrameworkElement page, double width)
    {
        var window = new Window
        {
            Content = page, Width = width, Height = 900, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
        };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class UnusedWinGet : IAppWinGet
    {
        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) =>
            Task.FromResult(new EssentialDetection(EssentialState.NotVerified));

        public Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token) =>
            throw new InvalidOperationException("A etapa 02 não instala o MarkText nos testes.");
    }

    private sealed class UnusedHistory : IHistoryService
    {
        public Task AddAsync(HistoryRecord record) => throw new InvalidOperationException("Sem histórico nos testes da etapa 02.");
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => throw new InvalidOperationException("Sem histórico nos testes da etapa 02.");
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => throw new InvalidOperationException("Sem histórico nos testes da etapa 02.");
        public Task<int> ClearAsync() => throw new InvalidOperationException("Sem histórico nos testes da etapa 02.");
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new InvalidOperationException("Sem histórico nos testes da etapa 02.");
    }
}
