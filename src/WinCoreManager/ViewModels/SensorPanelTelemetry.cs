using System.ComponentModel;
using System.Windows.Threading;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.ViewModels;

/// <summary>
/// Telemetria do benchmark sobre a sessão de sensores já existente (Painel/Sensores): mesmas fontes, mesmo SensorHost quando
/// disponível, nenhuma segunda sessão de LibreHardwareMonitor. A leitura consolidada é publicada como objeto imutável e pode
/// ser lida de qualquer thread (o guarda do teste de estresse roda fora da interface).
/// </summary>
internal sealed class SensorPanelTelemetry : IBenchmarkTelemetry
{
    private readonly SensorPanelViewModel _panel;
    private readonly Dispatcher _dispatcher;
    private TelemetrySample? _latest;

    public SensorPanelTelemetry(SensorPanelViewModel panel, Dispatcher dispatcher)
    {
        _panel = panel;
        _dispatcher = dispatcher;
        panel.PropertyChanged += OnChanged;
        if (panel.SnapshotAt is { } at)
            Volatile.Write(ref _latest, BenchmarkTelemetry.FromGroups(at, panel.Groups));
    }

    public TelemetrySample? Latest => Volatile.Read(ref _latest);

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SensorPanelViewModel.Groups) || _panel.SnapshotAt is not { } at) return;
        Volatile.Write(ref _latest, BenchmarkTelemetry.FromGroups(at, _panel.Groups));
    }

    public IDisposable Hold()
    {
        var inner = _dispatcher.CheckAccess() ? _panel.HoldMonitoring() : _dispatcher.Invoke(_panel.HoldMonitoring);
        return new Release(() =>
        {
            if (_dispatcher.CheckAccess()) inner.Dispose();
            else _dispatcher.BeginInvoke(inner.Dispose);
        });
    }

    private sealed class Release(Action action) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) action(); }
    }
}
