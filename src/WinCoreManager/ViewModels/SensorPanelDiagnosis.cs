using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Windows.Threading;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.ViewModels;

/// <summary>Lends a diagnosis the sensor session that the panel, the widget and the process monitor already share.</summary>
internal sealed class SensorPanelDiagnosis(SensorPanelViewModel panel, Dispatcher dispatcher) : IDiagnosticSensors
{
    public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
    {
        var samples = Channel.CreateUnbounded<SensorSnapshot>();
        var subscription = await dispatcher.InvokeAsync(() => panel.SubscribeDiagnosis(sample => samples.Writer.TryWrite(sample)));
        try
        {
            await foreach (var sample in samples.Reader.ReadAllAsync(token).ConfigureAwait(false)) yield return sample;
        }
        finally { await dispatcher.InvokeAsync(subscription.Dispose); }
    }
}
