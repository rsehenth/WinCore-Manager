using System.Globalization;
using System.Resources;
using System.Windows.Data;
using System.Windows.Markup;

namespace NebulaFeatures;

/// <summary>
/// Mesmos nomes de <c>{loc:Loc}</c> e <c>{loc:Localized}</c> do aplicativo: na integração, só o xmlns:loc muda.
/// Aqui o texto é resolvido na carga da tela (o harness recria as telas ao trocar de idioma).
/// </summary>
public static class Text
{
    private static readonly ResourceManager Resources = new("NebulaFeatures.Strings", typeof(Text).Assembly);

    public static CultureInfo Culture { get; set; } = CultureInfo.GetCultureInfo("pt-BR");

    public static bool English => Culture.Name == "en-US";

    public static string Get(string key) => Resources.GetString(key, Culture) ?? "!" + key + "!";

    public static string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);

    /// <summary>Texto de dado sintético (nomes de ajustes, descrições): no aplicativo virá do provedor.</summary>
    public static string Of(string portuguese, string english) => English ? english : portuguese;
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Text.Get(key);
}

public sealed class LocalizedExtension(string path) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(path) { Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
