using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCore.SensorContracts;

namespace WinCore.SensorClient;

public enum SensorConnection { Connected, Unavailable, Stopped, TimedOut, Untrusted, Incompatible, Error }

public sealed record SensorHostResult(SensorConnection Connection, SensorSnapshot? Snapshot = null);

public sealed class SensorHostClient
{
    private readonly string _pipeName;
    private readonly Func<SafePipeHandle, bool> _authorizeServer;
    private readonly SensorServerIdentity? _service;
    private readonly SemaphoreSlim _startup = new(1, 1);
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _requestTimeout;

    public SensorHostClient(IReadOnlyDictionary<string, string> expectedDigests)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("Windows user SID unavailable.");
        _pipeName = SensorServiceLayout.PipeName(user);
        _service = new SensorServerIdentity(user, expectedDigests);
        _authorizeServer = _service.Validate;
        _connectTimeout = TimeSpan.FromMilliseconds(450);
        _requestTimeout = TimeSpan.FromSeconds(4);
    }
    internal SensorHostClient(string pipeName, Func<SafePipeHandle, bool> authorizeServer,
        TimeSpan? connectTimeout = null, TimeSpan? requestTimeout = null)
    {
        _pipeName = pipeName;
        _authorizeServer = authorizeServer;
        _connectTimeout = connectTimeout ?? TimeSpan.FromMilliseconds(450);
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(4);
    }

    public Task<SensorHostResult> CheckAsync(CancellationToken token = default) => ReadOperationAsync(SensorProtocol.Status, token);
    public Task<SensorHostResult> ReadAsync(CancellationToken token = default) => ReadOperationAsync(SensorProtocol.Snapshot, token);
    public SensorConnection InspectInstallation() => _service?.InspectInstallation() ?? SensorConnection.Unavailable;

    private async Task<SensorHostResult> ReadOperationAsync(string operation, CancellationToken token)
    {
        if (_service is not null && !AdvancedSetupPolicy.AdministrativeEnabled)
            return new(InspectInstallation());

        var result = await SendAsync(operation, token).ConfigureAwait(false);
        if (result.Connection != SensorConnection.Unavailable || _service is null) return result;

        await _startup.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var installation = await Task.Run(_service.EnsureStarted, token).ConfigureAwait(false);
            if (installation != SensorConnection.Stopped) return new(installation);
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
            startup.CancelAfter(TimeSpan.FromSeconds(3));
            do
            {
                result = await SendAsync(operation, token, startup.Token).ConfigureAwait(false);
                if (result.Connection != SensorConnection.Unavailable) return result;
            } while (!startup.IsCancellationRequested);
            return new(SensorConnection.Stopped);
        }
        finally { _startup.Release(); }
    }
    private async Task<SensorHostResult> SendAsync(string operation, CancellationToken token, CancellationToken startup = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        // Request specific rights: GENERIC_WRITE would also request FILE_CREATE_PIPE_INSTANCE.
        using var pipe = new NamedPipeClientStream(".", _pipeName, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        var connected = false;
        try
        {
            deadline.CancelAfter(_connectTimeout);
            using (var dial = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, startup))
                await pipe.ConnectAsync(dial.Token).ConfigureAwait(false);
            connected = true;
            deadline.CancelAfter(_requestTimeout);
            if (!_authorizeServer(pipe.SafePipeHandle)) return new(SensorConnection.Untrusted);

            await SensorFrame.WriteAsync(pipe, new SensorRequest(operation, SensorProtocol.Version),
                SensorProtocol.MaxRequestBytes, deadline.Token).ConfigureAwait(false);
            var response = await SensorFrame.ReadAsync<SensorResponse>(
                pipe, SensorProtocol.MaxResponseBytes, deadline.Token).ConfigureAwait(false);
            if (response.ProtocolVersion != SensorProtocol.Version ||
                response.Snapshot is { HostVersion: not SensorProtocol.HostVersion })
                return new(SensorConnection.Incompatible);

            if (!response.Ok || response.Snapshot is not { } snapshot || !IsValid(snapshot) ||
                (operation == SensorProtocol.Status && snapshot.Readings.Count != 0))
                return new(SensorConnection.Error);

            return new(SensorConnection.Connected, snapshot);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new(connected ? SensorConnection.TimedOut : SensorConnection.Unavailable); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException || ex is System.ComponentModel.Win32Exception { NativeErrorCode: 5 }) { return new(SensorConnection.Untrusted); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or System.ComponentModel.Win32Exception)
        { return new(connected ? SensorConnection.Error : SensorConnection.Unavailable); }
    }

    private static bool IsValid(SensorSnapshot snapshot) =>
        snapshot.Elevated && Enum.IsDefined(snapshot.PawnIoState) && snapshot.PawnIoVersion is null or { Length: <= 40 } &&
        snapshot.Error is null or { Length: <= 120 } &&
        snapshot.Readings is { Count: <= SensorProtocol.MaxReadings } &&
        snapshot.Readings.All(r => r is not null &&
            r.Id is { Length: > 0 and <= 160 } && r.Label is { Length: > 0 and <= 160 } &&
            r.HardwareId is { Length: > 0 and <= 160 } && r.HardwareName is { Length: > 0 and <= 160 } &&
            r.Reason is null or { Length: <= 120 } && Enum.IsDefined(r.Area) && Enum.IsDefined(r.State) &&
            (r.State == SensorState.Ok ? r.Celsius is >= -30 and <= 150 : r.Celsius is null));
}
