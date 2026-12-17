using System.IO;
using System.Windows;
using System.Windows.Media;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

/// <summary>Skins Full Black e Full White: paletas chapadas, sem arte 3D.</summary>
public sealed class FullSkinTests
{
    private static ResourceDictionary Tokens(AppTheme theme) =>
        new() { Source = new Uri($"pack://application:,,,/WinCoreManager;component/Themes/Tokens.{theme}.xaml") };

    private static Color Of(ResourceDictionary tokens, string key) => ((SolidColorBrush)tokens[key]).Color;

    [Theory]
    [InlineData(AppTheme.FullBlack, AppTheme.Dark)]
    [InlineData(AppTheme.FullWhite, AppTheme.Light)]
    public Task A_skin_tem_todas_as_chaves_da_skin_base(AppTheme skin, AppTheme basis) => WpfTestThread.Run(() =>
    {
        var tokens = Tokens(skin);
        var missing = Tokens(basis).Keys.Cast<object>().Where(key => !tokens.Contains(key) && key is string).ToArray();
        Assert.Empty(missing);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(AppTheme.FullBlack, "#FF000000")]
    [InlineData(AppTheme.FullWhite, "#FFFFFFFF")]
    public Task As_superficies_sao_de_uma_cor_so(AppTheme skin, string expected) => WpfTestThread.Run(() =>
    {
        var tokens = Tokens(skin);
        foreach (var key in new[] { "WindowBgBrush", "SidebarBgBrush", "CardBgBrush", "PageGradientBrush", "SidebarGradientBrush", "CardGradientBrush", "HeroBrush" })
            Assert.Equal(expected, Of(tokens, key).ToString());
        Assert.False((bool)tokens["RichVisuals"]);
        Assert.Equal(Visibility.Collapsed, tokens["DecorativeArtVisibility"]);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(AppTheme.FullBlack)]
    [InlineData(AppTheme.FullWhite)]
    public Task Texto_e_temperaturas_tem_contraste_AA(AppTheme skin) => WpfTestThread.Run(() =>
    {
        var tokens = Tokens(skin);
        (string Text, string Background)[] pairs =
        [
            ("TextPrimaryBrush", "WindowBgBrush"), ("TextSecondaryBrush", "CardBgBrush"), ("TextMutedBrush", "CardBgBrush"),
            ("OnAccentBrush", "AccentBrush"), ("OnPrimaryBrush", "PrimaryGradientBrush"), ("AccentTextBrush", "WindowBgBrush"),
            ("OnHeroBrush", "HeroBrush"), ("SuccessBrush", "CardBgBrush"), ("WarningBrush", "CardBgBrush"), ("DangerTextBrush", "CardBgBrush"),
            ("ThermalColdTextBrush", "InsetBgBrush"), ("ThermalNormalTextBrush", "InsetBgBrush"),
            ("ThermalWarmTextBrush", "InsetBgBrush"), ("ThermalHotTextBrush", "InsetBgBrush"),
        ];
        var failures = pairs.Select(pair => (pair, Ratio: Contrast(Of(tokens, pair.Text), Of(tokens, pair.Background))))
            .Where(result => result.Ratio < 4.5).Select(result => $"{skin}: {result.pair.Text} em {result.pair.Background} = {result.Ratio:0.00}:1");
        Assert.Empty(failures);
        return Task.CompletedTask;
    });

    private static double Contrast(Color a, Color b)
    {
        static double Channel(byte value) { var c = value / 255d; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        static double Luminance(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    [Theory]
    [InlineData(AppTheme.Dark, AppTheme.Light)]
    [InlineData(AppTheme.Light, AppTheme.Dark)]
    [InlineData(AppTheme.FullBlack, AppTheme.FullWhite)]
    [InlineData(AppTheme.FullWhite, AppTheme.FullBlack)]
    public void O_botao_sol_lua_alterna_dentro_da_mesma_familia(AppTheme current, AppTheme expected) =>
        Assert.Equal(expected, current.Counterpart());

    [Theory]
    [InlineData(AppTheme.Dark, true)]
    [InlineData(AppTheme.FullBlack, true)]
    [InlineData(AppTheme.Light, false)]
    [InlineData(AppTheme.FullWhite, false)]
    public void Barra_de_titulo_e_icones_sabem_se_a_skin_e_escura(AppTheme skin, bool dark) => Assert.Equal(dark, skin.IsDark());

    [Theory]
    [InlineData("FullBlack", AppTheme.FullBlack)]
    [InlineData("fullwhite", AppTheme.FullWhite)]
    public void A_escolha_salva_volta_ao_abrir(string saved, AppTheme expected) => Assert.Equal(expected, ThemeService.Parse(saved));

    [Fact]
    public Task Configuracoes_oferece_as_quatro_skins() => WpfTestThread.Run(() =>
    {
        var settings = new SettingsService(Directory.CreateTempSubdirectory("wincore-skins-").FullName,
            Directory.CreateTempSubdirectory("wincore-skins-local-").FullName);
        var vm = new ViewModels.SettingsViewModel(settings, new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet());
        Assert.Equal(Enum.GetValues<AppTheme>(), vm.ThemeOptions.Select(option => option.Theme));
        return Task.CompletedTask;
    });
}
