using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

public sealed partial class GamingBoostViewModel
{
    private OverlayController? _overlay;
    private OverlayEditorViewModel? _editor;

    internal OverlayController? Overlay => _overlay;
    /// <summary>The overlay editor, built on the first visit.</summary>
    public OverlayEditorViewModel OverlayEditor => _editor ??= new(this, Library, Performance.Captures);

    /// <summary>The session the overlay and the overview follow: the running one, or else one still getting ready.</summary>
    internal GameSession? CurrentSession => Sessions.Select(row => row.Session).Where(session => session.IsActive)
        .OrderByDescending(session => session.State == SessionState.Running).FirstOrDefault() ?? _inGame;

    /// <summary>The overlay needs windows and the interface thread, so the application attaches it; tests use fakes.</summary>
    internal void AttachOverlay(Func<IOverlayWindow> window, IOverlayDesktop desktop)
    {
        _overlay?.Dispose();
        _overlay = new(Performance.Captures, window, desktop)
        {
            SettingsOf = session => InGames(OverlayOf(session.Game)),
            Hotkey = () => Library.Data.OverlayHotkey ?? OverlayController.DefaultHotkey,
            Measure = Performance.Monitor,
            MayMeasureAgain = () => !Performance.Captures.Source.NeedsApproval,
            Text = Text,
        };
        Performance.Captures.KeepsLive = session => _overlay is { Requested: true } overlay && overlay.Session == session;
        _overlay.Changed += RefreshOverlayState;
        _overlay.Follow(CurrentSession);
        _frontProcess = () => desktop.Foreground.Process;
        WatchGames();
    }

    internal OverlaySettings OverlayOf(LibraryGame game) =>
        Library.ProfileOf(game).Overlay ?? DefaultOverlay;
    private OverlaySettings DefaultOverlay => Library.Data.Overlay ?? OverlaySettings.For(OverlayPreset.Performance);

    /// <summary>Gives a game its own overlay, or takes it back. A template or the global profile is not this game's to change, so the game gets a copy.</summary>
    internal void SetOverlay(LibraryGameRow row, OverlaySettings? settings)
    {
        var profile = Library.ProfileOf(row.Game);
        var index = Library.Data.Profiles.FindIndex(item => item.Id == profile.Id);
        if (index >= 0) Library.Data.Profiles[index] = profile with { Overlay = settings };
        else if (settings is not null)
        {
            var own = profile with
            {
                Id = Guid.NewGuid().ToString("N"), GameId = row.Game.Id, Overlay = settings,
                Name = UniqueProfileName(row.Game, Text("GamingBoost.Profile.Custom")),
            };
            Library.Data.Profiles.Add(own);
            row.Game.ProfileId = own.Id;
        }
        if (row == SelectedGame) ShowProfiles(row.Game.ProfileId);
        RefreshGlobalText();
    }

    /// <summary>The user saved the overlay of a game or the default, or changed the shortcut.</summary>
    internal void OverlayChanged()
    {
        SaveLibrary();
        foreach (var row in LibraryGames) row.RefreshText();
        _overlay?.Refresh();
        OnPropertyChanged(nameof(OverlaySummary));
        OnPropertyChanged(nameof(OverlayLookText));
        OnPropertyChanged(nameof(OverlayMeasureText));
        RefreshOverlayState();
    }

    public bool IsOverlayRequested => _overlay?.Requested == true;
    public string OverlayButtonText => Text(IsOverlayRequested ? "GamingBoost.Overlay.Hide" : "GamingBoost.Overlay.Show");
    public string OverlayStateText
    {
        get
        {
            if (_overlay?.Session is null)
                return Text(OverlayInGames ? "GamingBoost.Overlay.State.Waiting" : SelectedGame is { } game && OverlayOf(game.Game).ShowInSession
                    ? "GamingBoost.Overlay.State.Auto" : SelectedGame is null ? "GamingBoost.Overlay.State.Disabled" : "GamingBoost.Overlay.State.Off");
            var key = !_overlay.Requested ? "GamingBoost.Overlay.State.Hidden"
                : _overlay.IsOnScreen ? "GamingBoost.Overlay.State.Visible" : "GamingBoost.Overlay.State.Behind";
            return Text(key);
        }
    }
    /// <summary>Things that keep the overlay from being seen or reached.</summary>
    public string OverlayWarning
    {
        get
        {
            var lines = new List<string>(2);
            if (_overlay is { HotkeyTaken: true }) lines.Add(Text("GamingBoost.Overlay.HotkeyTaken"));
            // PresentMon names exclusive full screen "Hardware: Legacy …"; a normal window cannot be drawn over it.
            if (Performance.Captures.Latest is { State: CaptureState.Capturing } now && now.PresentMode.Contains("Legacy", StringComparison.Ordinal))
                lines.Add(Text("GamingBoost.Overlay.Exclusive"));
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>One line about the overlay and the capture of the chosen game.</summary>
    public string OverlaySummary
    {
        get
        {
            if (SelectedGame is not { } game) return "";
            var settings = OverlayOf(game.Game);
            var lines = new List<string> { Text($"GamingBoost.Overlay.Preset.{settings.Preset}") };
            lines.Add(Text(settings.ShowInSession ? "GamingBoost.Overlay.Summary.Shown" : "GamingBoost.Overlay.Summary.Manual"));
            if (settings.MeasureInSession) lines.Add(Text("GamingBoost.Overlay.Summary.Measure"));
            return string.Join(" · ", lines);
        }
    }

    [RelayCommand]
    private void EditGameOverlay()
    {
        if (ProfilesForAll) OverlayEditor.ForAllGames = true;
        else if (SelectedGame is { } game)
        {
            OverlayEditor.Game = game;
            OverlayEditor.ForOneGame = true;
        }
        SelectedTab = OverlayTab;
    }

    private bool CanToggleOverlay => _overlay?.Session is not null;

    [RelayCommand(CanExecute = nameof(CanToggleOverlay))]
    private void ToggleOverlay() => _overlay?.Toggle();

    private void RefreshOverlayState()
    {
        foreach (var name in new[] { nameof(IsOverlayRequested), nameof(OverlayButtonText), nameof(OverlayStateText), nameof(OverlayWarning) })
            OnPropertyChanged(name);
        ToggleOverlayCommand.NotifyCanExecuteChanged();
        _editor?.RefreshSession();
    }
}
