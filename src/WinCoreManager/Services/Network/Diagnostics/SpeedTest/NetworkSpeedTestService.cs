using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics.SpeedTest;

internal sealed class NetworkSpeedTestService
{
    private readonly INetworkOperationGate _gate;
    private readonly CloudflareSpeedTestEngine _cloudflare;
    private readonly LibreSpeedEngine _libreSpeed;

    internal NetworkSpeedTestService(INetworkOperationGate gate, CloudflareSpeedTestEngine cloudflare,
        LibreSpeedEngine libreSpeed)
    {
        _gate = gate;
        _cloudflare = cloudflare;
        _libreSpeed = libreSpeed;
    }

    public async Task<SpeedTestResult> RunAsync(SpeedTestProvider provider, IProgress<SpeedTestProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(provider))
        {
            return new SpeedTestResult
            {
                Provider = provider,
                Status = SpeedTestStatus.Failed,
                Reason = "InvalidProvider",
                At = DateTimeOffset.Now,
            };
        }
        var lease = _gate.TryAcquire(DiagnosticOperations.SpeedTest);
        if (lease is null)
        {
            return new SpeedTestResult
            {
                Provider = provider,
                Status = SpeedTestStatus.Busy,
                Reason = "NetworkOperationBusy",
                At = DateTimeOffset.Now,
            };
        }
        try
        {
            return provider == SpeedTestProvider.Cloudflare
                ? await _cloudflare.RunAsync(progress, cancellationToken).ConfigureAwait(false)
                : await _libreSpeed.RunAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lease.Dispose();
        }
    }
}
