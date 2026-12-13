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

    /// <summary>Plays the completion effect once, when the preference allows it and nothing is playing.</summary>
    bool NotifyTaskCompleted();
}

internal interface ISoundPlayback : IDisposable
{
    bool IsPlaying { get; }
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
    private int _startupPlayed;
    private int _disposed;

    public SoundService(ISettingsService settings)
        : this(settings, new MediaPlayerPlayback(), new EmbeddedSoundLibrary(), UiDispatch)
    {
    }

    internal SoundService(ISettingsService settings, ISoundPlayback playback, ISoundClipLibrary clips,
        Action<Action>? dispatch = null)
    {
        _settings = settings;
        _playback = playback;
        _clips = clips;
        _dispatch = dispatch ?? (action => action());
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

    private bool Play(SoundClip clip)
    {
        var started = false;
        _dispatch(() =>
        {
            try
            {
                // A sound already playing is never restarted, so effects never overlap or double.
                if (_playback.IsPlaying) return;
                if (Volatile.Read(ref _disposed) != 0) return;
                _playback.Play(_clips.Materialize(clip));
                started = true;
            }
            catch (Exception error) when (Expected(error))
            {
                // Playback problems are reported, never allowed to stop the application.
                DiagnosticTrace.Operation("sound.playback", error, "the interface keeps running");
            }
        });
        return started;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _dispatch(() =>
        {
            try { _playback.Dispose(); }
            catch (Exception error) when (Expected(error)) { }
            try { (_clips as IDisposable)?.Dispose(); }
            catch (Exception error) when (Expected(error)) { }
        });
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
