using System.Globalization;
using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class AuditoriaMasterTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo(LocalizationService.English);

    [Fact]
    public void Nested_source_labels_are_translated_inside_composed_messages()
    {
        var label = StartupSource.UserRun.Label();
        var composed = LocalizationService.Source("Message.0IncompleteScan", label);
        var expected = string.Format(English, LocalizationService.Resources.GetString("Message.0IncompleteScan", English)!,
            LocalizationService.Resources.GetString("Message.UserRegistry", English));
        Assert.Equal(expected, PresentationText.Translate(composed, English));

        var confidence = LocalizationService.Source("Message.TheClassificationChangedTo0SinceThePreview", LocalizationService.Source("Message.High"));
        Assert.Equal(string.Format(English, LocalizationService.Resources.GetString("Message.TheClassificationChangedTo0SinceThePreview", English)!,
            LocalizationService.Resources.GetString("Message.High", English)), PresentationText.Translate(confidence, English));
    }

    [Fact]
    public void Path_arguments_stay_verbatim_when_translating()
    {
        var path = @"C:\Dados\" + LocalizationService.Source("Message.UserRegistry");
        var translated = PresentationText.Translate(LocalizationService.Source("Message.0IncompleteScan", path), English);
        Assert.StartsWith(path + ":", translated, StringComparison.Ordinal);
        Assert.NotEqual(LocalizationService.Source("Message.0IncompleteScan", path), translated);
    }

    [Fact]
    public void Windows_app_rows_exclude_non_catalog_system_components_and_use_localized_catalog_names()
    {
        const string guid = "1527c705-839a-4832-9118-54d4bd6a0c89_cw5n1h2txyewy";
        const string broker = "Microsoft.AAD.BrokerPlugin_cw5n1h2txyewy";
        OptionalPackage[] packages =
        [
            new(guid, "1527c705-839a-4832-9118-54d4bd6a0c89_10.0.1.0_neutral__cw5n1h2txyewy", "CN=Microsoft", "10.0.1.0", false, InstallLocation: @"C:\A"),
            new(broker, "Microsoft.AAD.BrokerPlugin_1000.1.0.0_neutral__cw5n1h2txyewy", "CN=Microsoft", "1000.1.0.0", false, InstallLocation: @"C:\B"),
            new(broker, "Microsoft.AAD.BrokerPlugin_1000.1.0.0_neutral_pt-br_cw5n1h2txyewy", "CN=Microsoft", "1000.1.0.0", false, IsMain: false, InstallLocation: @"C:\C"),
            new("Microsoft.BingWeather_8wekyb3d8bbwe", "Microsoft.BingWeather_4.1.0.0_x64__8wekyb3d8bbwe", "CN=Microsoft", "4.1.0.0", true, InstallLocation: @"C:\D"),
        ];
        var reads = new List<string?>();
        var named = OptionalWindowsApps.WithManifestNames(packages, (location, _) =>
        {
            reads.Add(location);
            return location == @"C:\B" ? "Conta corporativa ou de estudante" : location == @"C:\D" ? "Weather from manifest" : null;
        });
        Assert.Empty(reads);
        var row = Assert.Single(OptionalWindowsApps.Describe(named));
        Assert.Equal(packages[3].FullName, row.FullName);
        Assert.Equal(OptionalWindowsApps.Find(row.Family)!.DisplayName, row.Name);
    }

    [Theory]
    [InlineData("AppName", "ms-resource://Pkg/resources/AppName", "ms-resource://Pkg/AppName")]
    [InlineData("LensSDK/Resources/AppStoreName", "ms-resource://Pkg/LensSDK/Resources/AppStoreName", "ms-resource://Pkg/resources/LensSDK/Resources/AppStoreName")]
    [InlineData("/Resources/Name", "ms-resource://Pkg/Resources/Name", null)]
    [InlineData("//Other/resources/Name", "ms-resource://Other/resources/Name", null)]
    public void Manifest_resource_references_map_to_package_resource_uris(string key, string first, string? second)
    {
        var uris = PackagedProgramName.ResourceUris("Pkg", key).ToArray();
        Assert.Equal(first, uris[0]);
        if (second is null) Assert.Single(uris);
        else Assert.Equal(second, uris[1]);
    }

    [Theory]
    [InlineData("Calculadora", "Calculadora")]
    [InlineData("  Fotos  ", "Fotos")]
    [InlineData("ms-resource:AppName", null)]
    [InlineData("@{Pkg?ms-resource://x}", null)]
    [InlineData("Bad\u0007Name", null)]
    [InlineData("", null)]
    public void Manifest_names_are_validated_before_display(string value, string? expected) =>
        Assert.Equal(expected, PackagedProgramName.Clean(value));

    [Fact]
    public void A_literal_manifest_display_name_is_read_from_a_local_package_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.Manifest." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "AppxManifest.xml"), """
                <?xml version="1.0" encoding="utf-8"?>
                <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
                  <Properties><DisplayName>Assistente de Exemplo</DisplayName></Properties>
                </Package>
                """);
            Assert.Equal("Assistente de Exemplo", PackagedProgramName.Read(root, "Contoso.Example_1.0.0.0_x64__abcdefghijklm"));
            Assert.Null(PackagedProgramName.Read(Path.Combine(root, "missing"), "Contoso.Example_1.0.0.0_x64__abcdefghijklm"));
            Assert.Null(PackagedProgramName.Read(null, "x"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
