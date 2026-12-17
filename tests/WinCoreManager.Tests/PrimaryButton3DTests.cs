using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinCoreManager.Tests;

/// <summary>Botão primário: relevo só em Claro e Escuro; plano em Full Black, Full White e Alto Contraste.</summary>
public sealed class PrimaryButton3DTests
{
    private const string Base = "pack://application:,,,/WinCoreManager;component/Themes/";

    private static ResourceDictionary Load(string palette)
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"{Base}Tokens.{palette}.xaml") });
        resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Base + "Controls.xaml") });
        return resources;
    }

    [Theory]
    [InlineData("Light", true)]
    [InlineData("Dark", true)]
    [InlineData("FullBlack", false)]
    [InlineData("FullWhite", false)]
    [InlineData("HighContrast", false)]
    public Task O_acabamento_acompanha_o_tema(string palette, bool relief) => WpfTestThread.Run(() =>
    {
        var resources = Load(palette);
        var button = new Button { Resources = resources, Style = (Style)resources["PrimaryButton"], Content = "Analisar espaço" };
        button.Measure(new Size(300, 100));
        button.Arrange(new Rect(0, 0, 300, 100));
        button.UpdateLayout();
        var template = button.Template;
        Assert.Same(resources["PrimaryButtonTemplate"], template);

        foreach (var name in new[] { "depth", "gloss", "hoverRim", "pressLayer", "stateLayer", "face" })
            Assert.NotNull(template.FindName(name, button));
        foreach (var key in new[] { "PrimaryButtonGlossBrush", "PrimaryButtonBevelBrush", "PrimaryButtonDepthBrush", "PrimaryButtonHoverRimBrush" })
            Assert.Equal(relief, resources[key] is not SolidColorBrush { Color.A: 0 });
        Assert.Equal(relief ? 1d : 0d, ((TranslateTransform)resources["PrimaryButtonPressTransform"]).Y);
        if (palette == "HighContrast")
            Assert.Equal(SystemColors.HighlightColor, ((SolidColorBrush)((Border)template.FindName("root", button)).Background).Color);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public Task O_texto_tem_contraste_AA_em_todo_o_gradiente(string palette) => WpfTestThread.Run(() =>
    {
        foreach (var stop in ((LinearGradientBrush)Load(palette)["PrimaryGradientBrush"]).GradientStops)
        {
            static double Channel(byte value) { var c = value / 255d; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
            var luminance = .2126 * Channel(stop.Color.R) + .7152 * Channel(stop.Color.G) + .0722 * Channel(stop.Color.B);
            Assert.True(1.05 / (luminance + .05) >= 4.5, $"{palette}: branco sobre {stop.Color}");
        }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("AppButton")]
    [InlineData("GhostButton")]
    [InlineData("DangerButton")]
    [InlineData("DangerOutlineButton")]
    [InlineData("WarningButton")]
    [InlineData("WarningOutlineButton")]
    public Task Os_demais_botoes_mantem_o_template_padrao(string key) => WpfTestThread.Run(() =>
    {
        var resources = Load("Light");
        var button = new Button { Resources = resources, Style = (Style)resources[key] };
        button.Measure(new Size(300, 100));
        Assert.Same(resources["AppButtonTemplate"], button.Template);
        return Task.CompletedTask;
    });
}
