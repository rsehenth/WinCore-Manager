using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class WidgetTelemetryTests
{
    private static WidgetCard Card(SampleHistory load, SampleHistory? temperature = null) =>
        new(new("Widget.Cpu", "Icon.Cpu", "WidgetCpuBrush", "Widget.Usage", -30, 125), load, temperature);

    private static string Text(TextBlock block) => string.Concat(block.Inlines.OfType<Run>().Select(run => run.Text));

    [Fact]
    public Task Rc22_card_rounds_values_and_names_them_with_unit_and_scale() => WpfTestThread.Run(() =>
    {
        var load = new SampleHistory();
        var temperature = new SampleHistory();
        var now = DateTimeOffset.UtcNow;
        load.Record(24.6, now);
        temperature.Record(46.2, now);
        var card = Card(load, temperature);
        card.Update(LocalizationService.Current, "Fixture CPU");
        Assert.True(card.HasReading);
        Assert.Equal("25%", Text(card.LoadValue));
        Assert.Equal("46 °C", Text(card.TemperatureValue!));
        Assert.Equal("CPU · Utilização · 25 %", AutomationProperties.GetName(card.LoadValue));
        Assert.Equal("CPU · Temperatura · 46 °C", AutomationProperties.GetName(card.TemperatureValue!));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Rc22_card_marks_unavailable_readings_instead_of_inventing_a_value() => WpfTestThread.Run(() =>
    {
        var card = Card(new SampleHistory(), new SampleHistory());
        card.Update(LocalizationService.Current, null);
        Assert.False(card.HasReading);
        Assert.Equal("—", Text(card.LoadValue));
        Assert.Equal("—", Text(card.TemperatureValue!));
        Assert.Contains("Indisponível", AutomationProperties.GetName(card.LoadValue));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Rc22_card_updates_only_when_its_series_changes() => WpfTestThread.Run(() =>
    {
        var load = new SampleHistory();
        var now = DateTimeOffset.UtcNow;
        load.Record(10, now);
        var card = Card(load);
        card.Update(LocalizationService.Current, null);
        var run = card.LoadValue.Inlines.OfType<Run>().First();
        card.Update(LocalizationService.Current, null);
        Assert.Same(run, card.LoadValue.Inlines.OfType<Run>().First());
        Assert.Equal("10", run.Text);
        load.Record(null, null);
        card.Update(LocalizationService.Current, null);
        Assert.Equal("—", run.Text);
        Assert.False(card.HasReading);
        return Task.CompletedTask;
    });
}
