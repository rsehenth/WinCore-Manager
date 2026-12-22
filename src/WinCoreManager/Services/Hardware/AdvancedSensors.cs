using System.ComponentModel;
using System.IO;
using System.Security;
using System.Text.Json;
using LibreHardwareMonitor.PawnIo;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services.Hardware;

internal enum AdvancedChoice { NotConfigured, Limited, Advanced }
internal enum AdvancedSetupState { NotConfigured, Limited, Pending, Prepared, Ready, RepairRequired, Activating, Incompatible }
internal enum AdvancedAction { Prepare, Repair, Disable, RestoreLimited }
internal enum AdvancedSetupResult { Prepared, Applied, Cancelled, Failed, Deferred, Incompatible, Untrusted, RuntimeMissing }
internal enum PawnIoAvailability { Checking, Missing, Incompatible, Detected, Ready, Restricted, Unavailable }

internal sealed record AdvancedPreference(AdvancedChoice Choice, string? PreparedFor = null, int IntervalMilliseconds = 1750,
    string? InstalledFor = null, AdvancedSetupResult? LastOutcome = null, bool RemovalPending = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Prepared => PreparedFor == SensorProtocol.HostVersion;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Installed => InstalledFor == SensorProtocol.HostVersion;

    [System.Text.Json.Serialization.JsonIgnore]
    public int PollInterval => Math.Clamp(IntervalMilliseconds, 1000, 5000);
}

internal sealed record AdvancedStatus(AdvancedSetupState Setup, SensorConnection? Host, PawnIoAvailability PawnIo,
    string? HostVersion = null, string? PawnIoVersion = null, string? ErrorKey = null, bool RuntimeAvailable = true);

internal interface IAdvancedSensorEndpoint
{
    (PawnIoAvailability Availability, string? Version) DetectPawnIo();
    bool HasHostRuntime() => true;
    Task<SensorHostResult> InspectAsync(CancellationToken token) => Task.FromResult(new SensorHostResult(SensorConnection.Unavailable));
    Task<SensorHostResult> ReadAsync(CancellationToken token);
}

internal sealed class WindowsAdvancedSensorEndpoint : IAdvancedSensorEndpoint
{
    internal static IReadOnlyDictionary<string, string> ExpectedDigests { get; } =
        SensorServiceLayout.ReadPayloadPins(typeof(WindowsAdvancedSensorEndpoint).Assembly);
    private readonly SensorHostClient _client = new(ExpectedDigests);

    public (PawnIoAvailability, string?) DetectPawnIo()
    {
        try
        {
            if (!PawnIo.IsInstalled) return (PawnIoAvailability.Missing, null);
            var version = PawnIo.Version;
            return (version is null || version < new Version(2, 2) ? PawnIoAvailability.Incompatible : PawnIoAvailability.Detected,
                version?.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or FormatException)
        { return (PawnIoAvailability.Unavailable, null); }
    }

    // With the administrative gate closed there is no service, so there is no runtime to ask for.
    public bool HasHostRuntime() => !AdvancedSetupPolicy.AdministrativeEnabled || SensorServiceLayout.IsHostRuntimeInstalled();

    public Task<SensorHostResult> InspectAsync(CancellationToken token) =>
        Task.Run(() => new SensorHostResult(_client.InspectInstallation()), token);

    public Task<SensorHostResult> ReadAsync(CancellationToken token) => _client.ReadAsync(token);
}

internal interface IAdvancedSetupProvider
{
    bool CanConfigure => true;
    Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token);
}

internal sealed class AdvancedSensors
{
    private const string PreferenceKey = "preferences";
    private readonly FunctionalStateStore _store;
    private readonly IAdvancedSensorEndpoint _endpoint;
    private readonly IAdvancedSetupProvider _provider;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private volatile bool _saving;
    private AdvancedPreference _preference = new(AdvancedChoice.NotConfigured);
    private AdvancedStatus _status = new(AdvancedSetupState.NotConfigured, null, PawnIoAvailability.Checking);

    internal AdvancedSensors(FunctionalStateStore store, IAdvancedSensorEndpoint endpoint, IAdvancedSetupProvider provider)
    {
        (_store, _endpoint, _provider) = (store, endpoint, provider);
        try
        {
            if (_store.Read<AdvancedPreference>(PreferenceKey) is { } preference && Enum.IsDefined(preference.Choice))
                _preference = preference;
            _status = Evaluate(Preference, new(SensorConnection.Unavailable), PawnIoAvailability.Checking, null) with { Host = null };
            if (Preference is { Choice: AdvancedChoice.Advanced, Installed: true })
                _status = _status with { Setup = AdvancedSetupState.Pending, ErrorKey = null };
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            _preference = new(AdvancedChoice.Limited);
            _status = _status with { Setup = AdvancedSetupState.Limited, ErrorKey = "Advanced.PreferenceReadFailed" };
        }
    }

    internal TimeSpan VerificationTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public AdvancedPreference Preference => Volatile.Read(ref _preference);
    public AdvancedStatus Current => Volatile.Read(ref _status);
    public bool NeedsOnboarding => Preference.Choice == AdvancedChoice.NotConfigured;
    public bool CanConfigure => _provider.CanConfigure;
    // A check can write too (it adopts an existing installation), so writes are reported apart from reads.
    public bool IsSaving => _saving;
    public event EventHandler? StatusChanged;

    public Task CheckAsync(CancellationToken token = default) => RunAsync(null, token);

    public Task ChangeAsync(AdvancedAction action, CancellationToken token = default) => RunAsync(action, token);

    public async Task<SensorHostResult> ReadAsync(CancellationToken token)
    {
        var preference = Preference;
        if (preference is not { Choice: AdvancedChoice.Advanced, Installed: true })
            return new(SensorConnection.Unavailable);

        var sample = await _endpoint.ReadAsync(token).ConfigureAwait(false);
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(preference, Preference)) return new(SensorConnection.Unavailable);
            var current = Current;
            UpdateStatus(Evaluate(preference, sample, current.PawnIo, current.PawnIoVersion));
            return sample;
        }
        finally { _operations.Release(); }
    }

    public async Task<bool> SetIntervalAsync(int milliseconds, CancellationToken token = default)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await SaveAsync(Preference with { IntervalMilliseconds = Math.Clamp(milliseconds, 1000, 5000) },
                token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    private async Task RunAsync(AdvancedAction? action, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string? error = Current.ErrorKey is "Advanced.PreferenceReadFailed" or "Advanced.PreferenceSaveFailed"
                ? Current.ErrorKey : null;
            if (action is { } requested)
            {
                if (requested != AdvancedAction.RestoreLimited)
                    UpdateStatus(Current with { Setup = AdvancedSetupState.Activating, ErrorKey = null });
                error = await ApplyAsync(requested, token).ConfigureAwait(false);
            }

            var preference = Preference;
            var (host, pawn, version, runtime) = await VerifyAsync(preference, token).ConfigureAwait(false);
            // A protected, committed installation for this Windows SID may outlive the local preference.
            if (action is null && NeedsOnboarding && CanConfigure && runtime && host.Connection == SensorConnection.Stopped)
            {
                var existing = preference with { Choice = AdvancedChoice.Advanced, InstalledFor = SensorProtocol.HostVersion };
                if (await SaveAsync(existing, token).ConfigureAwait(false))
                {
                    preference = existing;
                    (host, pawn, version, runtime) = await VerifyAsync(preference, token).ConfigureAwait(false);
                }
                else error = "Advanced.PreferenceSaveFailed";
            }
            UpdateStatus(Evaluate(preference, host, pawn, version, error, runtime));
        }
        catch (OperationCanceledException)
        {
            if (Current.Setup == AdvancedSetupState.Activating)
                UpdateStatus(Evaluate(Preference, new(SensorConnection.Unavailable), PawnIoAvailability.Checking, null,
                    "Advanced.UacCancelled"));
            throw;
        }
        finally { _operations.Release(); }
    }

    // SCM, file and pipe checks can block a thread; a deadline keeps the dialog and the operation lock free. Late answers are dropped.
    private async Task<(SensorHostResult Host, PawnIoAvailability PawnIo, string? Version, bool Runtime)> VerifyAsync(
        AdvancedPreference preference, CancellationToken token)
    {
        (PawnIoAvailability Availability, string? Version) pawn = (PawnIoAvailability.Unavailable, null);
        var runtime = true;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(VerificationTimeout);
        try
        {
            pawn = await Task.Run(_endpoint.DetectPawnIo, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            runtime = await Task.Run(_endpoint.HasHostRuntime, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            var host = await Task.Run(() => preference is { Choice: AdvancedChoice.Advanced, Installed: true }
                    ? _endpoint.ReadAsync(deadline.Token) : _endpoint.InspectAsync(deadline.Token), deadline.Token)
                .WaitAsync(deadline.Token).ConfigureAwait(false);
            return (host, pawn.Availability, pawn.Version, runtime);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return (new(SensorConnection.TimedOut), pawn.Availability, pawn.Version, runtime); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { return (new(SensorConnection.Error), pawn.Availability, pawn.Version, runtime); }
    }

    private async Task<string?> ApplyAsync(AdvancedAction action, CancellationToken token)
    {
        var choice = action is AdvancedAction.Disable or AdvancedAction.RestoreLimited ? AdvancedChoice.Limited : AdvancedChoice.Advanced;
        var before = Preference with
        {
            Choice = choice,
            PreparedFor = null,
            InstalledFor = action == AdvancedAction.RestoreLimited ? Preference.InstalledFor : null,
            LastOutcome = null,
            RemovalPending = action == AdvancedAction.Disable || action == AdvancedAction.RestoreLimited && Preference.RemovalPending
        };
        if (!await SaveAsync(before, token).ConfigureAwait(false)) return "Advanced.PreferenceSaveFailed";
        if (action == AdvancedAction.RestoreLimited) return null;

        AdvancedSetupResult result;
        try { result = await _provider.ApplyAsync(action, token).ConfigureAwait(false); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { result = AdvancedSetupResult.Cancelled; }
        catch (Exception ex) when (ex is not OperationCanceledException) { result = AdvancedSetupResult.Failed; }

        var disable = action == AdvancedAction.Disable;
        var after = before with
        {
            LastOutcome = result,
            PreparedFor = !disable && result is (AdvancedSetupResult.Prepared or AdvancedSetupResult.Applied) ? SensorProtocol.HostVersion : null,
            InstalledFor = !disable && result == AdvancedSetupResult.Applied ? SensorProtocol.HostVersion : null,
            RemovalPending = disable && result != AdvancedSetupResult.Applied
        };
        return await SaveAsync(after, token).ConfigureAwait(false) ? null : "Advanced.PreferenceSaveFailed";
    }

    private static AdvancedStatus Evaluate(AdvancedPreference preference, SensorHostResult host, PawnIoAvailability pawn,
        string? version, string? error = null, bool runtime = true)
    {
        var runtimeMissing = !runtime && preference.Choice == AdvancedChoice.Advanced;
        var sample = host.Connection == SensorConnection.Connected && host.Snapshot is { HostVersion: SensorProtocol.HostVersion } live
            ? live : null;
        if (sample is not null)
        {
            version = sample.PawnIoVersion ?? version;
            pawn = sample.PawnIoState switch
            {
                SensorState.Ok => PawnIoAvailability.Ready,
                SensorState.Restricted => PawnIoAvailability.Restricted,
                SensorState.Unsupported when version is null => PawnIoAvailability.Missing,
                SensorState.Unsupported => PawnIoAvailability.Incompatible,
                _ => PawnIoAvailability.Unavailable
            };
        }
        var hasReadings = preference.Installed && sample is not null &&
            HostTemperatures.Project(sample, TimeProvider.System.GetUtcNow()).Host?.SampleAt is not null;
        var setup = preference.Choice switch
        {
            AdvancedChoice.NotConfigured => AdvancedSetupState.NotConfigured,
            AdvancedChoice.Limited => AdvancedSetupState.Limited,
            _ when runtimeMissing => AdvancedSetupState.Pending,
            _ when preference.LastOutcome == AdvancedSetupResult.Cancelled => AdvancedSetupState.Pending,
            _ when preference.LastOutcome == AdvancedSetupResult.Incompatible ||
                host.Connection == SensorConnection.Incompatible || pawn == PawnIoAvailability.Incompatible => AdvancedSetupState.Incompatible,
            _ when hasReadings => AdvancedSetupState.Ready,
            // A healthy host without PawnIO only waits for the manual install; repairing the service would not help.
            _ when preference.Installed && pawn == PawnIoAvailability.Missing &&
                host.Connection is SensorConnection.Connected or SensorConnection.Stopped => AdvancedSetupState.Pending,
            _ when preference.Installed || host.Connection == SensorConnection.Untrusted ||
                preference.LastOutcome is AdvancedSetupResult.Failed or AdvancedSetupResult.Untrusted => AdvancedSetupState.RepairRequired,
            _ when preference.Prepared => AdvancedSetupState.Prepared,
            _ => AdvancedSetupState.Pending
        };
        var connectionError = host.Connection switch
        {
            SensorConnection.Untrusted => "Advanced.HostUntrusted",
            SensorConnection.Incompatible => "Advanced.HostIncompatible",
            SensorConnection.TimedOut => "Advanced.HostTimedOut",
            SensorConnection.Error => "Advanced.HostError",
            SensorConnection.Unavailable when preference.Installed => "Advanced.HostUnavailable",
            SensorConnection.Stopped when preference.Installed => "Advanced.HostStopped",
            _ when pawn == PawnIoAvailability.Missing => "Advanced.PawnMissing",
            _ when pawn == PawnIoAvailability.Incompatible => "Advanced.PawnIncompatible",
            _ when pawn == PawnIoAvailability.Restricted => "Advanced.PawnRestricted",
            _ when sample is not null && pawn == PawnIoAvailability.Unavailable => "Advanced.PawnUnavailable",
            _ when sample is not null && !HostTemperatures.IsFresh(sample, TimeProvider.System.GetUtcNow()) => "Advanced.SensorStale",
            _ when sample?.Error is not null => "Advanced.CollectorError",
            _ when sample is not null && !hasReadings => "Advanced.NoSensorReadings",
            _ => null
        };
        var outcomeError = preference.LastOutcome switch
        {
            AdvancedSetupResult.Cancelled => "Advanced.UacCancelled",
            AdvancedSetupResult.Failed => "Advanced.SetupFailed",
            AdvancedSetupResult.Untrusted => "Advanced.HostUntrusted",
            AdvancedSetupResult.Incompatible => "Advanced.HostIncompatible",
            AdvancedSetupResult.Deferred => "Advanced.RemovalDeferred",
            _ => null
        };
        var hostVersion = host.Connection == SensorConnection.Stopped ? SensorProtocol.HostVersion : host.Snapshot?.HostVersion;
        return new(setup, host.Connection, pawn, hostVersion, version,
            error ?? (runtimeMissing ? "Advanced.RuntimeMissing" : outcomeError ?? connectionError), runtime);
    }

    private void UpdateStatus(AdvancedStatus status)
    {
        if (Interlocked.Exchange(ref _status, status) != status) StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> SaveAsync(AdvancedPreference preference, CancellationToken token)
    {
        if (Preference == preference) return true;
        try
        {
            _saving = true;
            await Task.Run(() =>
            {
                using var fileLock = _store.Lock();
                _store.Save(PreferenceKey, preference, replace: true);
            }, token).ConfigureAwait(false);
            Volatile.Write(ref _preference, preference);
            return true;
        }
        catch (Exception ex) when (IsStorageError(ex)) { return false; }
        finally { _saving = false; }
    }

    private static bool IsStorageError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or Win32Exception or JsonException;
}
