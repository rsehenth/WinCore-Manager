using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Scanner;

internal readonly record struct PingProbeResult(bool Succeeded, double? RoundtripMs);

internal interface IHostPingProbe
{
    Task<PingProbeResult> ProbeAsync(IPAddress address, int timeoutMs, CancellationToken cancellationToken);
}

internal interface ITcpProbe
{
    Task<ServicePortState> ProbeAsync(IPAddress address, int port, int timeoutMs, CancellationToken cancellationToken);
}

internal interface INetworkChangeWatcher
{
    event EventHandler? Changed;
    void Start();
    void Stop();
}

internal sealed class SystemHostPingProbe : IHostPingProbe
{
    public async Task<PingProbeResult> ProbeAsync(IPAddress address, int timeoutMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(timeoutMs),
                Array.Empty<byte>(), null, cancellationToken).ConfigureAwait(false);
            return reply.Status == IPStatus.Success
                ? new PingProbeResult(true, reply.RoundtripTime)
                : new PingProbeResult(false, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is PingException or InvalidOperationException or SocketException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PingProbeResult(false, null);
        }
    }
}

internal sealed class SystemTcpProbe : ITcpProbe
{
    public async Task<ServicePortState> ProbeAsync(IPAddress address, int port, int timeoutMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Math.Clamp(timeoutMs, 50, 5000));
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token).ConfigureAwait(false);
            return ServicePortState.Open;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ServicePortState.NoResponse;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ServicePortState.Refused;
        }
        catch (SocketException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ServicePortState.NoResponse;
        }
    }
}

internal sealed class SystemNetworkChangeWatcher : INetworkChangeWatcher
{
    private bool _started;

    public event EventHandler? Changed;

    public void Start()
    {
        if (_started) return;
        _started = true;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);
}
