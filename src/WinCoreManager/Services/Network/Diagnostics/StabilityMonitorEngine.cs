// Bounded monitoring and interruption-grouping concepts adapted from WirePeep (MIT, commit 61ae14391151ca9f209223e62c98fae3df5482b8)
// and latency concepts from NETworkManager (GPL-3.0, commit 7ce8a82032ee9106399d9c899d0a8113f9b332f0).
// See distribution/licenses/NOTICE-WirePeep.md and NOTICE-NETworkManager.md.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Services.Network.Diagnostics;

internal sealed class StabilityMonitorOptions
{
    public const int MaxTargets = 3;
    public const int MaxSamples = 1000;

    public MonitoringMode Mode { get; init; } = MonitoringMode.Quick;
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);
    public int TimeoutMs { get; init; } = 1000;
    public IReadOnlyList<IPAddress> Targets { get; init; } = [];
    public int InterruptionThreshold { get; init; } = 2;

    public static StabilityMonitorOptions ForMode(MonitoringMode mode, AdapterInfo adapter)
    {
        var duration = mode switch
        {
            MonitoringMode.Complete => TimeSpan.FromSeconds(60),
            MonitoringMode.Extended => TimeSpan.FromMinutes(5),
            _ => TimeSpan.FromSeconds(30),
        };
        return new StabilityMonitorOptions
        {
            Mode = mode,
            Duration = duration,
            Interval = TimeSpan.FromSeconds(1),
            TimeoutMs = 1000,
            Targets = BuildTargets(adapter),
            InterruptionThreshold = 2,
        };
    }

    internal static IReadOnlyList<IPAddress> BuildTargets(AdapterInfo adapter)
    {
        var targets = new List<IPAddress>(MaxTargets);
        void Add(IPAddress address)
        {
            if (targets.Count >= MaxTargets) return;
            if (targets.Any(existing => existing.AddressFamily == address.AddressFamily &&
                    existing.GetAddressBytes().AsSpan().SequenceEqual(address.GetAddressBytes())))
                return;
            targets.Add(address);
        }

        var hasIpv4 = adapter.Ipv4Addresses.Any(address => address.Address.AddressFamily == AddressFamily.InterNetwork);
        var hasGlobalIpv6 = adapter.Ipv6Addresses.Any(address =>
            address.Address.AddressFamily == AddressFamily.InterNetworkV6 && !address.Address.IsIPv6LinkLocal);
        if (hasIpv4) Add(IPAddress.Parse("1.1.1.1"));
        else if (hasGlobalIpv6) Add(IPAddress.Parse("2606:4700:4700::1111"));
        foreach (var gateway in adapter.Gateways)
        {
            if (gateway is not null && !IPAddress.IsLoopback(gateway) && !gateway.Equals(IPAddress.Any) &&
                !gateway.Equals(IPAddress.IPv6Any))
                Add(gateway);
        }
        return targets;
    }
}

internal sealed class StabilityMonitorEngine
{
    private readonly INetworkOperationGate _gate;
    private readonly IHostPingProbe _ping;
    private readonly INetworkChangeWatcher _watcher;
    private readonly NetworkSocketGate _sockets;
    private readonly IDiagnosticClock _clock;

    internal StabilityMonitorEngine(
        INetworkOperationGate gate,
        IHostPingProbe ping,
        INetworkChangeWatcher watcher,
        NetworkSocketGate sockets,
        IDiagnosticClock? clock = null)
    {
        _gate = gate;
        _ping = ping;
        _watcher = watcher;
        _sockets = sockets;
        _clock = clock ?? SystemDiagnosticClock.Instance;
    }

    public async Task<StabilityMonitorResult> RunAsync(AdapterInfo adapter, StabilityMonitorOptions options,
        IProgress<StabilityMonitorProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(options);
        var duration = options.Duration <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(30)
            : options.Duration > TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : options.Duration;
        var interval = options.Interval <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(1)
            : options.Interval > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : options.Interval;
        if (interval < TimeSpan.FromMilliseconds(1)) interval = TimeSpan.FromMilliseconds(1);
        var timeoutMs = Math.Clamp(options.TimeoutMs, 100, 5000);
        var threshold = Math.Clamp(options.InterruptionThreshold, 1, 10);
        var targets = options.Targets
            .Where(target => target is not null)
            .Distinct(IPAddressComparer.ByBytes)
            .Take(StabilityMonitorOptions.MaxTargets)
            .ToArray();
        if (targets.Length == 0) targets = StabilityMonitorOptions.BuildTargets(adapter).ToArray();
        var primary = targets.FirstOrDefault();

        if (targets.Length == 0)
        {
            return new StabilityMonitorResult
            {
                Mode = options.Mode,
                Status = StabilityMonitorStatus.Failed,
                Reason = "NoTargets",
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                At = _clock.UtcNow,
                PlannedDuration = duration,
                InterfaceAttributionLimited = true,
            };
        }

        var lease = _gate.TryAcquire(DiagnosticOperations.Monitor);
        if (lease is null)
        {
            return new StabilityMonitorResult
            {
                Mode = options.Mode,
                Status = StabilityMonitorStatus.Busy,
                Reason = "NetworkOperationBusy",
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                At = _clock.UtcNow,
                PlannedDuration = duration,
                Targets = targets.Select(target => target.ToString()).ToArray(),
                PrimaryTarget = primary?.ToString(),
            };
        }

        var samples = new List<StabilitySample>();
        var state = StabilityMonitorStatus.Completed;
        string? reason = null;
        var startedAt = _clock.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var networkChanged = 0;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = linked.Token;
        var handler = new EventHandler((_, _) =>
        {
            Interlocked.Exchange(ref networkChanged, 1);
            try { linked.Cancel(); }
            catch (ObjectDisposedException) { }
        });

        StabilityMonitorResult BuildResult()
        {
            var latencies = samples.Select(sample => new LatencySample(sample.At, sample.RttMs)).ToArray();
            var summary = LatencyMetrics.Summarize(latencies);
            var interruptions = LatencyMetrics.FindInterruptions(
                samples.Select(sample => (sample.At, sample.AnyTargetSucceeded)).ToArray(), threshold);
            var elapsed = _clock.UtcNow - startedAt;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            if (elapsed > duration) elapsed = duration;
            return new StabilityMonitorResult
            {
                Mode = options.Mode,
                Status = state,
                Reason = reason,
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                At = startedAt,
                PlannedDuration = duration,
                Elapsed = elapsed,
                Targets = targets.Select(target => target.ToString()).ToArray(),
                PrimaryTarget = primary?.ToString(),
                Samples = samples.ToArray(),
                Latency = summary,
                LossPercent = summary.LossPercent,
                JitterMs = summary.JitterMs,
                Interruptions = interruptions.Count,
                InterruptionDetails = interruptions,
                FailedTicks = samples.Count(sample => !sample.AnyTargetSucceeded),
                InterfaceAttributionLimited = true,
            };
        }

        void Report()
        {
            var elapsed = _clock.UtcNow - startedAt;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            if (elapsed > duration) elapsed = duration;
            var fraction = duration > TimeSpan.Zero ? Math.Clamp(elapsed / duration, 0, 1) : 1;
            var summary = LatencyMetrics.Summarize(
                samples.Select(sample => new LatencySample(sample.At, sample.RttMs)).ToArray());
            var interruptions = LatencyMetrics.FindInterruptions(
                samples.Select(sample => (sample.At, sample.AnyTargetSucceeded)).ToArray(), threshold).Count;
            progress?.Report(new StabilityMonitorProgress(
                state, elapsed, duration - elapsed, fraction, samples.Count,
                samples.Count > 0 ? samples[^1].RttMs : null,
                summary.LossPercent, summary.JitterMs, interruptions));
        }

        _watcher.Changed += handler;
        try
        {
            _watcher.Start();
            Report();
            var nextAt = startedAt;
            var maxSamples = Math.Min(StabilityMonitorOptions.MaxSamples,
                (int)Math.Ceiling(duration.TotalMilliseconds / interval.TotalMilliseconds) + 1);
            while (samples.Count < maxSamples)
            {
                token.ThrowIfCancellationRequested();
                var now = _clock.UtcNow;
                if (now - startedAt >= duration && samples.Count > 0) break;

                double? primaryRtt = null;
                var anySuccess = false;
                foreach (var target in targets)
                {
                    PingProbeResult result;
                    using (await _sockets.AcquireAsync(token).ConfigureAwait(false))
                        result = await _ping.ProbeAsync(target, timeoutMs, token).ConfigureAwait(false);
                    if (result.Succeeded)
                    {
                        anySuccess = true;
                        if (ReferenceEquals(target, primary) || targets[0].Equals(target))
                            primaryRtt = result.RoundtripMs;
                    }
                }
                samples.Add(new StabilitySample(_clock.UtcNow, primaryRtt, anySuccess));
                Report();

                var elapsed = _clock.UtcNow - startedAt;
                if (elapsed >= duration) break;
                nextAt += interval;
                var delay = nextAt - _clock.UtcNow;
                if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
                if (elapsed + delay >= duration) break;
                await _clock.DelayAsync(delay, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                state = StabilityMonitorStatus.Cancelled;
                reason = "UserCancelled";
            }
            else if (Volatile.Read(ref networkChanged) != 0)
            {
                state = StabilityMonitorStatus.Interrupted;
                reason = "NetworkChanged";
            }
            else
            {
                state = StabilityMonitorStatus.Cancelled;
                reason = "Cancelled";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.monitor", ex, "stability monitor failed");
            state = StabilityMonitorStatus.Failed;
            reason = "UnexpectedError";
        }
        finally
        {
            _watcher.Changed -= handler;
            _watcher.Stop();
            stopwatch.Stop();
            lease.Dispose();
        }

        var end = BuildResult();
        progress?.Report(new StabilityMonitorProgress(
            state, end.Elapsed, TimeSpan.Zero, 1, end.Samples.Count,
            end.Samples.Count > 0 ? end.Samples[^1].RttMs : null,
            end.LossPercent, end.JitterMs, end.Interruptions));
        return end;
    }
}
