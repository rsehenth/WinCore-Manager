using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Tests.Network;

public sealed class Etapa06EDesignTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument View(string name, [CallerFilePath] string file = "") =>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "..", "src", "WinCoreManager", "Views", name));

    private static XElement Named(XDocument view, string name) =>
        view.Descendants().Single(element => (string?)element.Attribute(X + "Name") == name);

    [Fact]
    public void Diagnostics_sections_follow_the_reading_order()
    {
        var view = View("NetworkPage.xaml");
        var order = Named(view, "DiagnosticsAdapterSection").Parent!.Elements()
            .Select(element => (string?)element.Attribute(X + "Name"))
            .OfType<string>()
            .ToArray();
        Assert.Equal(
            ["DiagnosticsAdapterSection", "DiagnosticsConnectivitySection", "DiagnosticsSummarySection",
             "DiagnosticsMonitorSection", "DiagnosticsTracerouteSection", "DiagnosticsTechnicalSection",
             "DiagnosticsExternalSpeedSection", "DiagnosticsHistorySection"], order);
    }

    // Sem rolagem própria, o que passa da altura da janela fica inalcançável.
    [Theory]
    [InlineData("DeviceGrid", "ScannerScroll")]
    [InlineData("DnsResultsGrid", "DnsScroll")]
    [InlineData("DiagnosticsTracerouteGrid", "DiagnosticsScrollViewer")]
    public void Result_tables_live_inside_a_scrollable_page_and_hand_back_the_wheel(string grid, string scroll)
    {
        var table = Named(View("NetworkPage.xaml"), grid);
        Assert.Contains(table.Ancestors(), element => (string?)element.Attribute(X + "Name") == scroll);
        Assert.Equal("OnNestedGridWheel", (string?)table.Attribute("PreviewMouseWheel"));
    }

    [Fact]
    public void Driver_table_shows_state_and_signature_before_secondary_columns()
    {
        var headers = Named(View("HardwarePage.xaml"), "DriverInfoGrid").Descendants()
            .Where(element => element.Name.LocalName is "DataGridTextColumn" or "DataGridTemplateColumn")
            .Select(element => (string)element.Attribute("Header")!)
            .Take(5)
            .ToArray();
        Assert.Equal(
            ["{loc:Loc Drivers.Device}", "{loc:Loc Common.Status}", "{loc:Loc Drivers.Version}",
             "{loc:Loc DriverInfo.Provider}", "{loc:Loc Drivers.Signature}"], headers);
    }

    [Theory]
    [InlineData(28u)]
    [InlineData(10u)]
    public void Driver_state_labels_are_values_without_a_trailing_colon(uint problem)
    {
        var device = new DriverInformationDevice("x", null, null, true, null, problem, null, null, null, null, null, null);
        Assert.False(device.StateText.EndsWith(':'));
    }
}
