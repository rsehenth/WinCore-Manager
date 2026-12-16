using System.Net;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Diagnostics;

namespace WinCoreManager.Tests.Network.Diagnostics;

internal sealed class FakeDiagnosticClock : IDiagnosticClock
{
    public DateTimeOffset UtcNow { get; private set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public int Delays { get; private set; }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (delay > TimeSpan.Zero) UtcNow += delay;
        Delays++;
        return Task.CompletedTask;
    }

    public void Advance(TimeSpan amount) => UtcNow += amount;
}

internal sealed class FakeAdapterDetailProvider : INetworkAdapterDetailProvider
{
    public Func<AdapterInfo, AdapterDetailInfo> Handler { get; set; } = adapter =>
        new AdapterDetailInfo { Adapter = adapter };
    public int Calls { get; private set; }

    public Task<AdapterDetailInfo> ReadAsync(AdapterInfo adapter, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        return Task.FromResult(Handler(adapter));
    }
}

internal sealed class FakeExternalHttpsProbe : IExternalHttpsProbe
{
    public Func<Uri, CancellationToken, Task<ExternalHttpsProbeResult>> Handler { get; set; } =
        (_, _) => Task.FromResult(new ExternalHttpsProbeResult(false, 5, "NetworkError"));
    public int Calls { get; private set; }

    public Task<ExternalHttpsProbeResult> ProbeAsync(Uri uri, CancellationToken cancellationToken)
    {
        Calls++;
        return Handler(uri, cancellationToken);
    }
}

internal sealed class FakeDnsResolutionProbe : IDnsResolutionProbe
{
    public Func<string, CancellationToken, Task<DnsResolutionProbeResult>> Handler { get; set; } =
        (_, _) => Task.FromResult(new DnsResolutionProbeResult(false, [], 3, "ResolutionFailed"));
    public int Calls { get; private set; }

    public Task<DnsResolutionProbeResult> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        Calls++;
        return Handler(host, cancellationToken);
    }
}

internal sealed class FakeTracerouteProbe : ITracerouteProbe
{
    public Func<IPAddress, int, int, CancellationToken, Task<TracerouteProbeReply>> Handler { get; set; } =
        (_, _, _, _) => Task.FromResult(new TracerouteProbeReply(TracerouteHopStatus.Timeout, null, null));
    public int Calls { get; private set; }

    public Task<TracerouteProbeReply> ProbeAsync(IPAddress destination, int ttl, int timeoutMs,
        CancellationToken cancellationToken)
    {
        Calls++;
        return Handler(destination, ttl, timeoutMs, cancellationToken);
    }
}

internal sealed class FakeTracerouteResolver : ITracerouteTargetResolver
{
    public IPAddress? Result { get; set; } = IPAddress.Parse("203.0.113.10");
    public int Calls { get; private set; }

    public Task<IPAddress?> ResolveAsync(string target, CancellationToken cancellationToken)
    {
        Calls++;
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Result);
    }
}
