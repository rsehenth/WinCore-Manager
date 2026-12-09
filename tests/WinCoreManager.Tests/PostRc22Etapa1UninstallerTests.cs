using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 1 pós-RC.22: o título da página Desinstalador passou a ser "Desinstalador Avançado" / "Advanced Uninstaller",
/// mantendo o nome curto "Desinstalador" / "Uninstaller" no menu lateral. Nenhum aplicativo é desinstalado.
/// </summary>
public sealed class PostRc22Etapa1UninstallerTests
{
    [Theory]
    [InlineData(LocalizationService.Portuguese, "Desinstalador Avançado", "Desinstalador")]
    [InlineData(LocalizationService.English, "Advanced Uninstaller", "Uninstaller")]
    public void Uninstaller_title_is_advanced_while_the_navigation_name_stays_short(
        string language, string expectedTitle, string expectedNavigation)
    {
        LocalizationService.Current.Apply(language);
        try
        {
            // O ViewModel guarda o título no idioma-fonte; a página o traduz no binding, como nas demais páginas.
            var model = Model();
            Assert.Equal("Desinstalador Avançado", model.Title);
            Assert.Equal(expectedTitle, PresentationText.Translate(model.Title, LocalizationService.Current.Culture));
            Assert.Equal(expectedNavigation, LocalizationService.Current["Message.Uninstaller"]);
            Assert.Equal(expectedTitle, LocalizationService.Current.Format("Uninstaller.Title"));
        }
        finally { LocalizationService.Current.Apply(LocalizationService.Portuguese); }
    }

    [Fact]
    public Task Uninstaller_page_renders_the_advanced_title_in_both_languages() => WpfTestThread.Run(async () =>
    {
        var main = StartupPresentationTests.CreateFixtureMain();
        var window = new MainWindow(main) { Width = 1060, Height = 620 };
        PostRc22Etapa1.Hide(window);
        try
        {
            window.Show();
            var nav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Uninstallers));
            Assert.Equal("Desinstalador", nav.Title);
            nav.IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var page = Assert.Single(StartupPresentationTests.Descendants<UninstallersPage>(window));
            var titleStyle = (Style)Application.Current.FindResource("PageTitleText");
            var title = StartupPresentationTests.Descendants<TextBlock>(page).Single(block => block.Style == titleStyle);
            Assert.Equal("Desinstalador Avançado", title.Text);
            // O nome curto do menu lateral não foi alterado pelo novo título.
            Assert.Equal("Desinstalador", nav.Title);
            Assert.Equal("Desinstalador", LocalizationService.Current["UI.Uninstaller"]);

            LocalizationService.Current.Apply(LocalizationService.English);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Equal("Advanced Uninstaller", title.Text);
            Assert.Equal("Desinstalador", nav.Title);
        }
        finally
        {
            window.Close();
            LocalizationService.Current.Apply(LocalizationService.Portuguese);
        }
    });

    [Fact]
    public void Title_resources_exist_in_both_languages_with_parity()
    {
        var directory = Path.Combine(PostRc22Etapa1.SourceRoot(), "Localization");
        var portuguese = Resources(Path.Combine(directory, "Strings.resx"));
        var english = Resources(Path.Combine(directory, "Strings.en-US.resx"));
        Assert.Equal("Desinstalador Avançado", portuguese["Uninstaller.Title"]);
        Assert.Equal("Advanced Uninstaller", english["Uninstaller.Title"]);
        // O menu lateral preserva o nome curto.
        Assert.Equal("Desinstalador", portuguese["Message.Uninstaller"]);
        Assert.Equal("Uninstaller", english["Message.Uninstaller"]);
        // Paridade: o conjunto de chaves continua idêntico nos dois idiomas.
        Assert.Equal(portuguese.Keys.Order(), english.Keys.Order());
    }

    private static UninstallersViewModel Model() => new(
        new FakeProgramInventory(),
        new Services.Uninstaller.UninstallPlanner(),
        new Services.Uninstaller.UninstallBatchRunner(new Services.Uninstaller.UninstallPlanner(),
            new FakeUninstallExecutor(), new FakeHistoryService()),
        new FakeResidueAnalysisService());

    private static Dictionary<string, string> Resources(string path) =>
        System.Xml.Linq.XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => element.Element("value")!.Value);
}
