// Traceroute hop decision concepts adapted from NETworkManager (GPL-3.0, commit 7ce8a82032ee9106399d9c899d0a8113f9b332f0).
// See distribution/Licencas/NOTICE-NETworkManager.md. Original C# implementation without UI, geolocation or reverse lookups.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics;

internal sealed class TracerouteDiagnosticOptions
{
    public int MaxHops { get; init; } = 30;
    public int ProbesPerHop { get; init; } = 3;
    public int TimeoutMs { get; init; } = 1000;
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(60);
}

internal interface ITracerouteProbe
{
    Task<TracerouteProbeReply> ProbeAsync(IPAddress destination, int ttl, int timeoutMs,
        CancellationToken cancellationToken);
}

internal interface ITracerouteTargetResolver
{
    Task<IPAddress?> ResolveAsync(string target, CancellationToken cancellationToken);
}

internal sealed class SystemTracerouteTargetResolver : ITracerouteTargetResolver
{
    public async Task<IPAddress?> ResolveAsync(string target, CancellationToken cancellationToken)
    {
        if (target.Length is 0 or > 253 || target.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            return null;
        if (IPAddress.TryParse(target, out var parsed))
            return parsed.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6 ? parsed : null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var addresses = await System.Net.Dns.GetHostAddressesAsync(target, timeout.Token).ConfigureAwait(false);
            return addresses.FirstOrDefault(address => !IPAddress.IsLoopback(address) &&
                address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is SocketException or IOException or ArgumentException)
        {
            return null;
        }
    }
}

internal sealed class SystemTracerouteProbe : ITracerouteProbe
{
    private static readonly byte[] Payload = new byte[32];

    public async Task<TracerouteProbeReply> ProbeAsync(IPAddress destination, int ttl, int timeoutMs,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var ping = new Ping();
        try
        {
            var options = new PingOptions(ttl, dontFragment: true);
            var started = Stopwatch.GetTimestamp();
            var reply = await ping.SendPingAsync(destination, TimeSpan.FromMilliseconds(timeoutMs), Payload, options,
                cancellationToken).ConfigureAwait(false);
            var elapsed = Stopwatch.GetElapsedTime(started);
            var status = MapStatus(reply.Status);
            var address = reply.Address;
            var approximate = status == TracerouteHopStatus.TtlExpired &&
                address is not null && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any) &&
                elapsed.TotalMilliseconds > 0 && elapsed.TotalMilliseconds <= timeoutMs;
            return new TracerouteProbeReply(status, address?.ToString(),
                status == TracerouteHopStatus.Reply ? reply.RoundtripTime :
                    approximate ? elapsed.TotalMilliseconds : null)
            {
                IsLatencyApproximate = approximate,
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is PingException or InvalidOperationException or SocketException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new TracerouteProbeReply(TracerouteHopStatus.Error, null, null);
        }
    }

    internal static TracerouteHopStatus MapStatus(IPStatus status) => status switch
    {
        IPStatus.Success => TracerouteHopStatus.Reply,
        IPStatus.TtlExpired => TracerouteHopStatus.TtlExpired,
        IPStatus.TimedOut => TracerouteHopStatus.Timeout,
        IPStatus.DestinationUnreachable or IPStatus.DestinationHostUnreachable or
            IPStatus.DestinationNetworkUnreachable or IPStatus.DestinationPortUnreachable or
            IPStatus.DestinationProtocolUnreachable or IPStatus.PacketTooBig or IPStatus.BadDestination =>
            TracerouteHopStatus.Unreachable,
        _ => TracerouteHopStatus.Error,
    };
}

internal sealed class TracerouteEngine
{
    private readonly INetworkOperationGate _gate;
    private readonly ITracerouteProbe _probe;
    private readonly ITracerouteTargetResolver _resolver;
    private readonly IDiagnosticClock _clock;

    internal TracerouteEngine(INetworkOperationGate gate, ITracerouteProbe probe, ITracerouteTargetResolver resolver,
        IDiagnosticClock? clock = null)
    {
        _gate = gate;
        _probe = probe;
        _resolver = resolver;
        _clock = clock ?? SystemDiagnosticClock.Instance;
    }

    public async Task<TracerouteResult> RunAsync(string targetText, TracerouteDiagnosticOptions? options = null,
        IProgress<TracerouteProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var target = (targetText ?? string.Empty).Trim();
        options ??= new TracerouteDiagnosticOptions();
        var maxHops = Math.Clamp(options.MaxHops, 1, 30);
        var probesPerHop = Math.Clamp(options.ProbesPerHop, 1, 5);
        var timeoutMs = Math.Clamp(options.TimeoutMs, 100, 3000);
        var maxDuration = options.MaxDuration <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(60)
            : options.MaxDuration > TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : options.MaxDuration;

        var lease = _gate.TryAcquire(DiagnosticOperations.Traceroute);
        if (lease is null)
        {
            return new TracerouteResult
            {
                TargetText = target,
                Status = TracerouteResultStatus.Busy,
                Reason = "NetworkOperationBusy",
                At = _clock.UtcNow,
            };
        }

        var hops = new List<TracerouteHopResult>();
        var status = TracerouteResultStatus.MaxHopsReached;
        string? reason = null;
        string? resolvedAddress = null;
        var startedAt = _clock.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (target.Length is 0 or > 253 ||
                target.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            {
                return new TracerouteResult
                {
                    TargetText = target,
                    Status = TracerouteResultStatus.ResolutionFailed,
                    Reason = "InvalidTarget",
                    At = startedAt,
                    Elapsed = stopwatch.Elapsed,
                };
            }
            var destination = await _resolver.ResolveAsync(target, cancellationToken).ConfigureAwait(false);
            if (destination is null)
            {
                return new TracerouteResult
                {
                    TargetText = target,
                    Status = TracerouteResultStatus.ResolutionFailed,
                    Reason = "TargetResolutionFailed",
                    At = startedAt,
                    Elapsed = stopwatch.Elapsed,
                };
            }
            resolvedAddress = destination.ToString();

            progress?.Report(new TracerouteProgress(0, maxHops, null, status));
            for (var hopNumber = 1; hopNumber <= maxHops; hopNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_clock.UtcNow - startedAt >= maxDuration)
                {
                    status = TracerouteResultStatus.TimeLimit;
                    reason = "TimeLimit";
                    break;
                }

                var probes = new List<TracerouteProbeReply>(probesPerHop);
                var timedOut = false;
                for (var probeIndex = 0; probeIndex < probesPerHop; probeIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (_clock.UtcNow - startedAt >= maxDuration)
                    {
                        timedOut = true;
                        break;
                    }
                    TracerouteProbeReply reply;
                    try
                    {
                        reply = await _probe.ProbeAsync(destination, hopNumber, timeoutMs, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        reply = new TracerouteProbeReply(TracerouteHopStatus.Error, null, null);
                    }
                    probes.Add(reply);
                }
                if (timedOut)
                {
                    status = TracerouteResultStatus.TimeLimit;
                    reason = "TimeLimit";
                    break;
                }

                var replyProbe = probes.FirstOrDefault(probe => probe.Status == TracerouteHopStatus.Reply);
                var ttlProbe = probes.FirstOrDefault(probe => probe.Status == TracerouteHopStatus.TtlExpired);
                var unreachableProbe = probes.FirstOrDefault(probe => probe.Status == TracerouteHopStatus.Unreachable);
                var errorProbe = probes.FirstOrDefault(probe => probe.Status == TracerouteHopStatus.Error);
                var hopStatus = replyProbe is not null
                    ? TracerouteHopStatus.Reply
                    : ttlProbe is not null
                        ? TracerouteHopStatus.TtlExpired
                        : unreachableProbe is not null
                            ? TracerouteHopStatus.Unreachable
                            : errorProbe is not null
                                ? TracerouteHopStatus.Error
                                : TracerouteHopStatus.Timeout;
                var chosen = replyProbe ?? ttlProbe ?? unreachableProbe;
                var timedReply = chosen is { Address: not null } &&
                    hopStatus is TracerouteHopStatus.Reply or TracerouteHopStatus.TtlExpired
                    ? probes.Where(probe => probe.Status == hopStatus && probe.Address == chosen.Address &&
                            probe.LatencyMs is { } value && double.IsFinite(value) &&
                            (hopStatus == TracerouteHopStatus.Reply ? value >= 0 : value > 0))
                        .MinBy(probe => probe.LatencyMs)
                    : null;
                var hop = new TracerouteHopResult
                {
                    Hop = hopNumber,
                    Address = chosen?.Address,
                    LatencyMs = timedReply?.LatencyMs,
                    IsLatencyApproximate = timedReply?.IsLatencyApproximate == true,
                    Status = hopStatus,
                    Probes = probes.ToArray(),
                };
                hops.Add(hop);
                progress?.Report(new TracerouteProgress(hopNumber, maxHops, hop, status));

                if (replyProbe is not null)
                {
                    status = TracerouteResultStatus.DestinationReached;
                    break;
                }
                if (hopStatus == TracerouteHopStatus.Unreachable)
                {
                    status = TracerouteResultStatus.Unreachable;
                    reason = "DestinationUnreachable";
                    break;
                }
                if (hopNumber == maxHops)
                {
                    status = TracerouteResultStatus.MaxHopsReached;
                    reason = "MaxHopsReached";
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = TracerouteResultStatus.Cancelled;
            reason = "UserCancelled";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.traceroute", ex, "traceroute failed");
            status = TracerouteResultStatus.Failed;
            reason = "UnexpectedError";
        }
        finally
        {
            stopwatch.Stop();
            lease.Dispose();
        }

        var result = new TracerouteResult
        {
            TargetText = target,
            ResolvedAddress = resolvedAddress,
            Status = status,
            Reason = reason,
            At = startedAt,
            Hops = hops.ToArray(),
            Elapsed = stopwatch.Elapsed,
            InterfaceAttributionLimited = true,
        };
        progress?.Report(new TracerouteProgress(hops.Count, maxHops, null, status));
        return result;
    }
}
