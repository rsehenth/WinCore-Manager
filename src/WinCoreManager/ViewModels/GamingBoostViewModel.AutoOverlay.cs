using System.Windows.Threading;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

/// <summary>
/// "Overlay in games": off by default. While it is on, the program in front is looked at, and a recognized game gets the overlay
/// (and, when authorized, live monitoring) until it closes. This is not an optimization session: nothing in Windows changes,
/// nothing is recorded and no history entry is written.
/// </summary>
public sealed partial class GamingBoostViewModel
{
    private DispatcherTimer? _gameWatch;
    private GameSession? _inGame;
    private int _lastFront;
    private Func<int>? _frontProcess;

    public bool OverlayInGames
    {
        get => _settings.Settings.GamingOverlayInGames;
        set
        {
            if (value == OverlayInGames) return;
            // The one explicit authorization: it covers showing the overlay and measuring FPS with it.
            if (value && Confirm?.Invoke(Text("GamingBoost.Overlay.InGames.ConfirmTitle"), Text("GamingBoost.Overlay.InGames.ConfirmBody"),
                    "GamingBoost.Overlay.InGames.Enable") != true)
            {
                OnPropertyChanged();
                return;
            }
            _settings.Settings.GamingOverlayInGames = value;
            _settings.Settings.GamingOverlayMeasure = value;
            _settings.Save();
            ApplyOverlayInGames();
        }
    }

    public bool OverlayMeasuresInGames
    {
        get => _settings.Settings.GamingOverlayMeasure;
        set
        {
            if (value == OverlayMeasuresInGames) return;
            _settings.Settings.GamingOverlayMeasure = value;
            _settings.Save();
            if (!value) Performance.Captures.StopMonitoring();
            ApplyOverlayInGames();
        }
    }

    private void ApplyOverlayInGames()
    {
        if (!OverlayInGames) Performance.Captures.StopMonitoring();
        // The controller reads the settings when a session begins, so it begins again.
        EndGameOverlay();
        _overlay?.Follow(null);
        _overlay?.Follow(CurrentSession);
        WatchGames();
        OnPropertyChanged(nameof(OverlayInGames));
        OnPropertyChanged(nameof(OverlayMeasuresInGames));
        RefreshOverlayState();
    }

    private OverlaySettings InGames(OverlaySettings settings) => !OverlayInGames ? settings : settings with
    {
        ShowInSession = true, MeasureInSession = settings.MeasureInSession || OverlayMeasuresInGames,
    };

    private void WatchGames()
    {
        if (!OverlayInGames || _overlay is null)
        {
            _gameWatch?.Stop();
            return;
        }
        _gameWatch ??= new(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => CheckFrontGame(), Dispatcher.CurrentDispatcher);
        _gameWatch.Start();
    }

    /// <summary>One cheap question per tick; a process is opened only when another program came to the front.</summary>
    internal void CheckFrontGame()
    {
        if (!OverlayInGames || _overlay is null || _frontProcess is null) return;
        // A session the user started owns the overlay.
        if (HasActiveSession)
        {
            EndGameOverlay();
            return;
        }
        var front = _frontProcess();
        if (front == _lastFront) return;
        _lastFront = front;
        if (_inGame?.Process?.Id.Pid == front || _system.Front(front) is not { } process) return;
        if (GameRecognition.Match(process.Path, Library.Visible, _system.WindowsGames) is not { } game)
        {
            process.Dispose();
            return;
        }
        EndGameOverlay();
        _lastFront = front;
        var session = _inGame = new(game, Library.ProfileOf(game), launch: false)
        {
            State = SessionState.Running, Process = new(process.Id, process.Path), GameSeen = true,
        };
        _overlay.Follow(CurrentSession);
        RefreshOverlayState();
        _ = FollowGameAsync(session, process);
    }

    private async Task FollowGameAsync(GameSession session, IGameProcess process)
    {
        try { await process.WaitForExitAsync(session.Ending.Token); }
        catch (OperationCanceledException) { }
        finally
        {
            process.Dispose();
            if (_inGame == session) EndGameOverlay();
        }
    }

    private void EndGameOverlay()
    {
        _lastFront = 0;
        if (_inGame is not { } session) return;
        _inGame = null;
        session.State = SessionState.Finished;
        session.Process = null;
        session.Ending.Cancel();
        _overlay?.Follow(CurrentSession);
        RefreshOverlayState();
    }
}
