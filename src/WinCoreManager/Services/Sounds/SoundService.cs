using System.Windows;
using WinCoreManager.Services;

namespace WinCoreManager.Services.Sounds;

public enum SoundClip
{
    Startup,
    Completion,
}

/// <summary>Central playback for the two authorized effects. Never blocks the interface.</summary>
public interface ISoundService : IDisposable
{
    /// <summary>Plays the startup effect once per process, when the preference allows it.</summary>
    bool PlayStartup();

    /// <summary>Requests one completion effect when the preference allows it.</summary>
    bool NotifyTaskCompleted();

    /// <summary>Waits briefly for active audio and defers new effects while measurements run.</summary>
    Task<IDisposable> SuspendForMeasurementAsync();
}

internal interface ISoundPlayback : IDisposable
{
    bool IsPlaying { get; }
    event Action? Finished;
    void Play(string filePath);
    void Stop();
}

internal interface ISoundClipLibrary
{
    string Materialize(SoundClip clip);
}

/// <summary>Only a manual launch or its validated startup elevation can play the startup effect.</summary>
public static class SoundStartupPolicy
{
    public static bool IsManualLaunch(string[] args, bool startupAdministratorHandoff) =>
        args.Length == 0 || startupAdministratorHandoff;
}

/// <summary>A batch earns one completion effect only when every requested item truly succeeded.</summary>
public static class SoundCompletionPolicy
{
    public static bool AllSucceeded(int succeeded, int failed, int cancelled, int inconclusive) =>
        succeeded > 0 && failed == 0 && cancelled == 0 && inconclusive == 0;
}

public sealed class SoundService : ISoundService
{
    private readonly ISettingsService _settings;
    private readonly ISoundPlayback _playback;
    private readonly ISoundClipLibrary _clips;
    private readonly Action<Action> _dispatch;
    private readonly bool _prepareAsynchronously;
    private readonly Queue<SoundClip> _pending = new();
    private readonly List<TaskCompletionSource> _idleWaiters = [];
    private bool _preparing;
    private int _measurementHolds;
    private int _startupPlayed;
    private int _disposed;

    public SoundService(ISettingsService settings)
        : this(settings, new MediaPlayerPlayback(), new EmbeddedSoundLibrary(), UiDispatch, prepareAsynchronously: true)
    {
    }

    internal SoundService(ISettingsService settings, ISoundPlayback playback, ISoundClipLibrary clips,
        Action<Action>? dispatch = null, bool prepareAsynchronously = false)
    {
        _settings = settings;
        _playback = playback;
        _clips = clips;
        _dispatch = dispatch ?? (action => action());
        _prepareAsynchronously = prepareAsynchronously;
        _playback.Finished += OnPlaybackFinished;
    }

    public bool PlayStartup()
    {
        if (Volatile.Read(ref _disposed) != 0 || !_settings.Settings.StartupSoundEnabled) return false;
        // One request per process, even if the reveal is repeated.
        if (Interlocked.Exchange(ref _startupPlayed, 1) == 1) return false;
        return Play(SoundClip.Startup);
    }

    public bool NotifyTaskCompleted()
    {
        if (Volatile.Read(ref _disposed) != 0 || !_settings.Settings.TaskCompletionSoundEnabled) return false;
        return Play(SoundClip.Completion);
    }

    public async Task<IDisposable> SuspendForMeasurementAsync()
    {
        var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatch(() =>
        {
            if (Volatile.Read(ref _disposed) != 0) { idle.TrySetResult(); return; }
            _measurementHolds++;
            if (!_preparing && !_playback.IsPlaying) idle.TrySetResult();
            else _idleWaiters.Add(idle);
        });
        using var timeout = new CancellationTokenSource();
        var delay = Task.Delay(TimeSpan.FromSeconds(3), timeout.Token);
        if (await Task.WhenAny(idle.Task, delay).ConfigureAwait(false) != idle.Task)
        {
            // A missing endpoint must never leave a benchmark waiting indefinitely.
            _dispatch(() =>
            {
                try { _playback.Stop(); }
                catch (Exception error) when (Expected(error)) { }
                SignalIdle(force: true);
                idle.TrySetResult();
            });
        }
        else timeout.Cancel();
        try { await idle.Task.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
        catch (TimeoutException) { /* Dispatcher is shutting down or unavailable. */ }
        return new MeasurementHold(this);
    }

    private bool Play(SoundClip clip)
    {
        var started = false;
        _dispatch(() =>
        {
            try
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                if (_measurementHolds > 0 || _preparing || _playback.IsPlaying)
                {
                    _pending.Enqueue(clip);
                    started = true;
                }
                else started = StartPlayback(clip);
            }
            catch (Exception error) when (Expected(error))
            {
                // Playback problems are reported, never allowed to stop the application.
                DiagnosticTrace.Operation("sound.playback", error, "the interface keeps running");
            }
        });
        return started;
    }

    private bool StartPlayback(SoundClip clip)
    {
        if (_prepareAsynchronously)
        {
            _preparing = true;
            _ = PrepareAndPlayAsync(clip);
            return true;
        }
        try
        {
            _playback.Play(_clips.Materialize(clip));
            return true;
        }
        catch (Exception error) when (Expected(error))
        {
            DiagnosticTrace.Operation("sound.playback", error, "the interface keeps running");
            return false;
        }
    }

    private async Task PrepareAndPlayAsync(SoundClip clip)
    {
        string? path = null;
        Exception? failure = null;
        try { path = await Task.Run(() => _clips.Materialize(clip)).ConfigureAwait(false); }
        catch (Exception error) when (Expected(error)) { failure = error; }
        _dispatch(() =>
        {
            _preparing = false;
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_measurementHolds > 0)
            {
                if (failure is null) _pending.Enqueue(clip);
                else DiagnosticTrace.Operation("sound.playback", failure, "the interface keeps running");
                SignalIdle();
                return;
            }
            if ((clip == SoundClip.Startup && !_settings.Settings.StartupSoundEnabled) ||
                (clip == SoundClip.Completion && !_settings.Settings.TaskCompletionSoundEnabled))
            {
                DrainPending();
                return;
            }
            if (failure is not null) DiagnosticTrace.Operation("sound.playback", failure, "the interface keeps running");
            else
            {
                try { _playback.Play(path!); }
                catch (Exception error) when (Expected(error))
                { DiagnosticTrace.Operation("sound.playback", error, "the interface keeps running"); }
            }
            DrainPending();
        });
    }

    private void OnPlaybackFinished() => _dispatch(() => { SignalIdle(); DrainPending(); });

    private void SignalIdle(bool force = false)
    {
        if (!force && (_preparing || _playback.IsPlaying)) return;
        foreach (var waiter in _idleWaiters) waiter.TrySetResult();
        _idleWaiters.Clear();
    }

    private void DrainPending()
    {
        while (Volatile.Read(ref _disposed) == 0 && _measurementHolds == 0 && !_preparing && !_playback.IsPlaying && _pending.TryDequeue(out var clip))
        {
            if ((clip == SoundClip.Startup && !_settings.Settings.StartupSoundEnabled) ||
                (clip == SoundClip.Completion && !_settings.Settings.TaskCompletionSoundEnabled)) continue;
            if (StartPlayback(clip)) break;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _dispatch(() =>
        {
            _playback.Finished -= OnPlaybackFinished;
            _pending.Clear();
            SignalIdle(force: true);
            try { _playback.Dispose(); }
            catch (Exception error) when (Expected(error)) { }
            if (_preparing) _ = Task.Run(DisposeClips);
            else DisposeClips();
        });
    }

    private void DisposeClips()
    {
        try { (_clips as IDisposable)?.Dispose(); }
        catch (Exception error) when (Expected(error)) { }
    }

    private sealed class MeasurementHold(SoundService owner) : IDisposable
    {
        private int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            owner._dispatch(() =>
            {
                if (owner._measurementHolds > 0) owner._measurementHolds--;
                owner.DrainPending();
            });
        }
    }

    private static bool Expected(Exception error) => error is not OutOfMemoryException;

    private static void UiDispatch(Action action)
    {
        try
        {
            var app = Application.Current;
            if (app is null || app.Dispatcher.CheckAccess())
            {
                action();
                return;
            }
            app.Dispatcher.BeginInvoke(action);
        }
        catch (Exception error) when (error is InvalidOperationException or TaskCanceledException)
        {
            // The dispatcher is shutting down; the effect is simply skipped.
        }
    }
}
