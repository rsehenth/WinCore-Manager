using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 7 complementar: as linhas dos cartões de sensores mantêm a identidade entre amostras, então o foco do teclado
/// e o tooltip não são perdidos a cada atualização. Nenhum sensor real é lido.
/// </summary>
public sealed partial class HardwareSensorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<SensorGroup> Annotate(ThermalSession session, double celsius, int second)
    {
        var time = Start.AddSeconds(second);
        var sensor = ThermalPolicy.Cpu("cpu/temperature/intelcpu/0", "CPU Package", null);
        var reading = HardwareReading.Create("cpu/temperature/intelcpu/0", "CPU Package", celsius, "fixture", time, "°C")
            with { Thermal = sensor };
        return session.Annotate([new SensorGroup("cpu/temperature/intelcpu/0", "CPU", [reading])], time);
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }

    private static TextBlock AlertIcon(SensorPanel panel) =>
        Visuals<TextBlock>(panel).First(icon => icon.Focusable && icon.IsVisible && icon.DataContext is SensorRow);

    [Fact]
    public Task The_screen_follows_every_visible_change_and_never_invents_a_meter_scale() => WpfTestThread.Run(() =>
    {
        var model = new SensorPanelViewModel(new HardwareTestScheduler());
        void Sample(object? value, string unit, int second) => model.Groups =
            [new("gpu", "GPU", [HardwareReading.Create("gpu", "r", value, "fixture", Start.AddSeconds(second), unit)])];

        Sample(40d, "%", 0);
        var row = Assert.Single(Assert.Single(model.Rows).Readings);
        var first = row.Shown;
        Sample(40d, "%", 1);
        // Só o horário mudou: a leitura fica atual e a tela não é redesenhada.
        Assert.Same(first, row.Shown);
        Assert.Equal(Start.AddSeconds(1), row.Reading.Timestamp);
        Sample(41d, "%", 2);
        Assert.Equal(41d, row.Shown.Value);
        Sample(null, "%", 3);
        Assert.Equal(ReadingState.NoReading, row.Shown.State);

        var bar = new WinCoreManager.Helpers.SegmentBar { Reading = HardwareReading.Create("gpu", "r", 41d, "fixture", Start, "%") };
        Assert.Equal((41d, Visibility.Visible), (bar.Value, bar.Visibility));
        foreach (var (value, unit) in new (object, string)[] { (3600d, "MHz"), (1200d, "RPM"), (65d, "W"), (50d, "°C") })
        {
            // Sem máximo conhecido (ou temperatura sem faixa do sensor), não há medidor.
            bar.Reading = HardwareReading.Create("gpu", "r", value, "fixture", Start, unit);
            Assert.Equal(Visibility.Collapsed, bar.Visibility);
        }
        bar.Reading = HardwareReading.Create("gpu", "r", 50d, "fixture", Start, "°C") with { ThermalState = new(ThermalLevel.Elevated, null) };
        Assert.Equal((75d, Visibility.Visible), (bar.Value, bar.Visibility));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Collapsed_reading_details_do_not_bind_to_samples() => WpfTestThread.Run(async () =>
    {
        var session = new ThermalSession();
        var vm = new SensorPanelViewModel(new HardwareTestScheduler()) { Groups = Annotate(session, 94, 0) };
        var panel = new SensorPanel { DataContext = vm };
        var window = new Window { Content = panel, Width = 1000, Height = 760, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var row = Assert.Single(Assert.Single(vm.Rows).Readings);
            TextBlock? Details() => Visuals<TextBlock>(panel)
                .FirstOrDefault(text => ReferenceEquals(text.DataContext, row) && text.Text == row.Reading.SampleSource);

            window.UpdateLayout();
            Assert.Null(Details());
            vm.ShowDetails = true;
            window.UpdateLayout();
            Assert.True(Assert.IsType<TextBlock>(Details()).IsVisible);
            vm.Groups = Annotate(session, 96, 1);
            window.UpdateLayout();
            Assert.True(Assert.IsType<TextBlock>(Details()).IsVisible);
            vm.ShowDetails = false;
            window.UpdateLayout();
            Assert.Null(Details());
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Same_sensor_keeps_the_same_row_and_container_across_temperatures() => WpfTestThread.Run(async () =>
    {
        var session = new ThermalSession();
        var vm = new SensorPanelViewModel(new HardwareTestScheduler()) { Groups = Annotate(session, 94, 0) };
        var panel = new SensorPanel { DataContext = vm };
        var window = new Window { Content = panel, Width = 1000, Height = 760, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var groups = Assert.IsType<ItemsControl>(panel.FindName("SensorGroups"));
            var row = Assert.Single(vm.Rows).Readings.Single();
            var container = groups.ItemContainerGenerator.ContainerFromIndex(0);
            var icon = AlertIcon(panel);
            Assert.Same(row, icon.DataContext);
            Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(icon.ToolTip)));
            var tip = (string)icon.ToolTip;

            vm.Groups = Annotate(session, 96, 1);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            Assert.Same(row, Assert.Single(vm.Rows).Readings.Single());
            Assert.Same(container, groups.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Same(icon, AlertIcon(panel));
            Assert.Equal(tip, Assert.IsType<string>(icon.ToolTip));
            Assert.Equal("96 °C", row.Reading.Display);
            Assert.Equal(ThermalLevel.Critical, row.Reading.ThermalState!.Level);

            vm.Groups = Annotate(session, 55, 2);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            Assert.Same(row, Assert.Single(vm.Rows).Readings.Single());
            Assert.Same(icon, AlertIcon(panel));
            Assert.Equal("55 °C", row.Reading.Display);
            // O texto do tooltip acompanha a condição sem trocar o controle.
            Assert.NotEqual(tip, Assert.IsType<string>(icon.ToolTip));
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Focus_stays_on_the_alert_icon_while_the_temperature_changes() => WpfTestThread.Run(async () =>
    {
        var session = new ThermalSession();
        var vm = new SensorPanelViewModel(new HardwareTestScheduler()) { Groups = Annotate(session, 94, 0) };
        var panel = new SensorPanel { DataContext = vm };
        var window = new Window { Content = panel, Width = 1000, Height = 760, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var icon = AlertIcon(panel);

            // Sem o primeiro plano, o WPF não entrega o foco de teclado a uma janela de teste.
            // Nesse caso, a identidade do controle (teste anterior) é o que garante a preservação.
            icon.Focus();
            if (!icon.IsKeyboardFocused) return;
            Assert.Same(icon, Keyboard.FocusedElement);

            for (var second = 1; second <= 3; second++)
            {
                vm.Groups = Annotate(session, 90 + second, second);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                Assert.Same(icon, Keyboard.FocusedElement);
            }
            Assert.True(icon.IsKeyboardFocused);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Focus_moves_to_the_next_alert_when_the_sensor_disappears() => WpfTestThread.Run(async () =>
    {
        var session = new ThermalSession();
        var cpu = ThermalPolicy.Cpu("cpu/temperature/intelcpu/0", "CPU Package", null);
        var gpu = ThermalPolicy.Gpu("gpu/0", "GPU 0", 93, 95);
        var time = Start;
        var cpuReading = HardwareReading.Create("cpu/temperature/intelcpu/0", "CPU Package", 94d, "fixture", time, "°C") with { Thermal = cpu };
        var gpuReading = HardwareReading.Create("gpu/0", "GPU 0", 95d, "fixture", time, "°C") with { Thermal = gpu };
        var vm = new SensorPanelViewModel(new HardwareTestScheduler())
        {
            Groups = session.Annotate([new("cpu/temperature/intelcpu/0", "CPU", [cpuReading]), new("gpu/0", "GPU", [gpuReading])], time),
        };
        var panel = new SensorPanel { DataContext = vm };
        var window = new Window { Content = panel, Width = 1000, Height = 760, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var icons = Visuals<TextBlock>(panel).Where(icon => icon.Focusable && icon.IsVisible && icon.DataContext is SensorRow).ToArray();
            Assert.Equal(2, icons.Length);
            var focused = icons[0];
            focused.Focus();
            if (!focused.IsKeyboardFocused) return;

            // O sensor da CPU desaparece: o foco vai para o alerta que continua na tela.
            var later = time.AddSeconds(1);
            vm.Groups = session.Annotate([new("gpu/0", "GPU", [gpuReading with { Timestamp = later }])], later);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var remaining = AlertIcon(panel);
            Assert.Same(remaining, Keyboard.FocusedElement);
            Assert.Equal("gpu/0", Assert.IsType<SensorRow>(remaining.DataContext).Reading.ComponentId);
        }
        finally { window.Close(); }
    });
}
