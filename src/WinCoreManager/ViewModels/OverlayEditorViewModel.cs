using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

/// <summary>A preset in the gallery, drawn by the same renderer with illustrative numbers.</summary>
public sealed class OverlayPresetRow(OverlayPreset preset) : ObservableObject
{
    public OverlayPreset Preset { get; } = preset;
    public string Name => CaptureText.Text($"GamingBoost.Overlay.Preset.{Preset}");
    public string Purpose => CaptureText.Text($"GamingBoost.Overlay.Preset.{Preset}.Purpose");
    public OverlaySettings Settings { get; } = OverlaySettings.For(preset) with { FontSize = 11 };
    public OverlayContent Content => OverlayContent.Sample(Settings, "");
    internal void RefreshText() => OnPropertyChanged(string.Empty);
}

/// <summary>A colour of the overlay: a few swatches and a free "#RRGGBB" box.</summary>
public sealed class OverlayColorRow(string key, Func<string> read, Action<string> write) : ObservableObject
{
    private static readonly string[] Palette =
        ["#FFFFFF", "#F4F7FF", "#000000", "#0B1020", "#1B2440", "#57DCF5", "#4CC9F0", "#8C7CFF", "#FF4FD8", "#FFE14D", "#62E08A", "#FF6B6B"];
    public string Name => CaptureText.Text($"GamingBoost.Overlay.Color.{key}");
    public IReadOnlyList<string> Swatches => Palette;
    public string Value
    {
        get => read();
        set { write(OverlaySettings.Color(value, read())); Refresh(); }
    }
    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>A metric the user can show, hide and move.</summary>
public sealed class OverlayMetricRow(OverlayMetric metric, OverlayEditorViewModel editor) : ObservableObject
{
    public OverlayMetric Metric { get; } = metric;
    public string Name => Metric is OverlayMetric.FrameTimeGraph ? CaptureText.Text("GamingBoost.Overlay.FrameTimeGraph")
        : CaptureText.Text($"GamingBoost.Overlay.Label.{Metric}");
    public bool IsShown { get => editor.Settings.Metrics.Contains(Metric); set => editor.Show(Metric, value); }
    public bool CanMoveUp => IsShown && editor.Settings.Metrics[0] != Metric;
    public bool CanMoveDown => IsShown && editor.Settings.Metrics[^1] != Metric;
    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>
/// Edits a copy of the overlay settings: the preview follows every change, and nothing is stored or shown over a game
/// before the user saves. Preview numbers are illustrative unless a capture is running; they are never recorded.
/// </summary>
public sealed partial class OverlayEditorViewModel : ObservableObject
{
    private static readonly OverlayPreset[] Order =
        [OverlayPreset.Performance, OverlayPreset.Minimal, OverlayPreset.Neon, OverlayPreset.Competitive, OverlayPreset.Hardware];

    private readonly GamingBoostViewModel _page;
    private readonly GameLibrary _library;
    private readonly IGameTelemetry _telemetry;
    private OverlaySettings _saved = OverlaySettings.For(OverlayPreset.Performance);
    private DispatcherTimer? _refresh;
    private bool _forGame;
    private LibraryGameRow? _game;

    internal OverlayEditorViewModel(GamingBoostViewModel page, GameLibrary library, IGameTelemetry telemetry)
    {
        _page = page;
        _library = library;
        _telemetry = telemetry;
        _game = page.SelectedGame;
        foreach (var (key, read, write) in new (string, Func<string>, Action<string>)[]
        {
            ("Background", () => Settings.Background, value => Change(Settings with { Background = value })),
            ("Text", () => Settings.Text, value => Change(Settings with { Text = value })),
            ("Accent", () => Settings.Accent, value => Change(Settings with { Accent = value })),
            ("Graph", () => Settings.Graph, value => Change(Settings with { Graph = value })),
        }) Colors.Add(new(key, read, write));
        foreach (var metric in Enum.GetValues<OverlayMetric>()) Metrics.Add(new(metric, this));
        Load();
    }

    internal OverlaySettings Settings { get; private set; } = OverlaySettings.For(OverlayPreset.Performance);
    public OverlaySettings PreviewSettings => Settings;
    public OverlayContent PreviewContent { get; private set; } = OverlayContent.Empty;
    public bool IsIllustrative { get; private set; } = true;

    public IReadOnlyList<OverlayPresetRow> Presets { get; } = [.. Order.Select(preset => new OverlayPresetRow(preset))];
    public ObservableCollection<OverlayColorRow> Colors { get; } = [];
    public ObservableCollection<OverlayMetricRow> Metrics { get; } = [];
    public ObservableCollection<LibraryGameRow> Games => _page.LibraryGames;

    public bool HasChanges => !Settings.Equals(_saved);

    // ------------------------------------------------------------ scope

    public bool ForAllGames { get => !_forGame; set { if (value) SetScope(false); } }
    public bool ForOneGame { get => _forGame; set { if (value) SetScope(true); } }
    public LibraryGameRow? Game
    {
        get => _game;
        set
        {
            if (value is null || value == _game) return;
            SaveIfChanged();
            _game = value;
            Load();
        }
    }
    /// <summary>The chosen game has no overlay of its own and follows the default.</summary>
    public bool FollowsDefault => _forGame && _game is { } row && _library.ProfileOf(row.Game).Overlay is null;
    public bool HasOwnOverlay => _forGame && _game is { } row && _library.ProfileOf(row.Game).Overlay is not null;

    private void SetScope(bool forGame)
    {
        if (_forGame == forGame) return;
        SaveIfChanged();
        _forGame = forGame;
        _game ??= _page.SelectedGame ?? _page.LibraryGames.FirstOrDefault();
        Load();
    }

    private void Load()
    {
        _saved = _forGame && _game is { } row ? _page.OverlayOf(row.Game)
            : _library.Data.Overlay ?? OverlaySettings.For(OverlayPreset.Performance);
        Settings = _saved;
        Refresh();
    }

    // ------------------------------------------------------------ changes

    internal void Change(OverlaySettings changed)
    {
        Settings = changed.Normalized();
        Refresh();
    }

    public OverlayPreset Preset { get => Settings.Preset; set => Change(Settings.WithPreset(value)); }
    public double Opacity { get => Settings.Opacity; set => Change(Settings with { Opacity = value }); }
    public double FontSize { get => Settings.FontSize; set => Change(Settings with { FontSize = value }); }
    public double Scale { get => Settings.Scale; set => Change(Settings with { Scale = value }); }
    public double Spacing { get => Settings.Spacing; set => Change(Settings with { Spacing = value }); }
    public double Margin { get => Settings.Margin; set => Change(Settings with { Margin = value }); }
    public double Border { get => Settings.Border; set => Change(Settings with { Border = value }); }
    public double Corner { get => Settings.Corner; set => Change(Settings with { Corner = value }); }
    public bool Titles { get => Settings.Titles; set => Change(Settings with { Titles = value }); }
    public bool Units { get => Settings.Units; set => Change(Settings with { Units = value }); }
    public bool Graphs { get => Settings.Graphs; set => Change(Settings with { Graphs = value }); }
    public bool Bars { get => Settings.Bars; set => Change(Settings with { Bars = value }); }
    public bool Horizontal { get => Settings.Horizontal; set => Change(Settings with { Horizontal = value }); }
    public int Density { get => (int)Settings.Density; set => Change(Settings with { Density = (OverlayDensity)value }); }
    public int AnchorIndex { get => (int)Settings.Anchor; set => Change(Settings with { Anchor = (OverlayAnchor)value }); }
    public bool OnlyOverGame { get => Settings.OnlyOverGame; set => Change(Settings with { OnlyOverGame = value }); }
    public bool ShowInSession { get => Settings.ShowInSession; set => Change(Settings with { ShowInSession = value }); }
    public bool MeasureInSession { get => Settings.MeasureInSession; set => Change(Settings with { MeasureInSession = value }); }

    internal void Show(OverlayMetric metric, bool shown)
    {
        var metrics = Settings.Metrics.ToList();
        if (shown && !metrics.Contains(metric)) metrics.Add(metric);
        else if (!shown && metrics.Count > 1) metrics.Remove(metric); // an empty overlay would be an invisible one
        var graph = metric is OverlayMetric.FpsGraph or OverlayMetric.FrameTimeGraph;
        Change(Settings with { Metrics = metrics, Graphs = Settings.Graphs || shown && graph });
    }

    [RelayCommand] private void MoveUp(OverlayMetricRow row) => Move(row.Metric, -1);
    [RelayCommand] private void MoveDown(OverlayMetricRow row) => Move(row.Metric, 1);

    private void Move(OverlayMetric metric, int step)
    {
        var metrics = Settings.Metrics.ToList();
        var index = metrics.IndexOf(metric);
        if (index < 0 || index + step < 0 || index + step >= metrics.Count) return;
        (metrics[index], metrics[index + step]) = (metrics[index + step], metrics[index]);
        Change(Settings with { Metrics = metrics });
    }

    // ------------------------------------------------------------ monitor and shortcut

    public IReadOnlyList<GamingBoostOption> Monitors
    {
        get
        {
            var options = new List<GamingBoostOption> { new("", CaptureText.Text("GamingBoost.Overlay.Monitor.Game")) };
            var index = 0;
            foreach (var monitor in WindowPlacement.Monitors())
                options.Add(new(monitor.Name, LocalizationService.Current.Format("GamingBoost.Overlay.Monitor.Item", ++index, monitor.Area.Width, monitor.Area.Height)));
            // A monitor that is not connected stays listed, so saving does not silently change the choice.
            if (Settings.Monitor.Length > 0 && options.All(option => option.Key != Settings.Monitor))
                options.Add(new(Settings.Monitor, CaptureText.Text("GamingBoost.Overlay.Monitor.Missing")));
            return options;
        }
    }
    public string Monitor { get => Settings.Monitor; set => Change(Settings with { Monitor = value ?? "" }); }

    public string Hotkey => (_library.Data.OverlayHotkey ?? OverlayController.DefaultHotkey) is { Length: > 0 } gesture
        ? gesture : CaptureText.Text("GamingBoost.Overlay.Hotkey.None");

    /// <summary>Stored at once: it belongs to the whole application, not to one overlay. Empty turns it off.</summary>
    internal void SetHotkey(string gesture)
    {
        if (gesture.Length > 0 && !OverlayController.TryParseHotkey(gesture, out _, out _)) return;
        _library.Data.OverlayHotkey = gesture == OverlayController.DefaultHotkey ? null : gesture;
        _page.OverlayChanged();
        OnPropertyChanged(nameof(Hotkey));
    }

    [RelayCommand] private void ClearHotkey() => SetHotkey("");
    [RelayCommand] private void ResetHotkey() => SetHotkey(OverlayController.DefaultHotkey);

    // ------------------------------------------------------------ actions

    [RelayCommand]
    private void Save()
    {
        if (_forGame && _game is { } row) _page.SetOverlay(row, Settings);
        else _library.Data.Overlay = Settings;
        _saved = Settings;
        _page.OverlayChanged();
        Refresh();
    }

    private void SaveIfChanged()
    {
        if (HasChanges) Save();
    }

    [RelayCommand] private void Discard() => Load();
    [RelayCommand] private void RestorePreset() => Change(Settings.WithPreset(Settings.Preset));

    [RelayCommand]
    private void UseDefault()
    {
        if (_game is not { } row) return;
        _page.SetOverlay(row, null);
        _page.OverlayChanged();
        Load();
    }

    /// <summary>Unlocks the real overlay on the screen; where the user leaves it is saved at once.</summary>
    [RelayCommand]
    private void Position() => _page.Overlay?.Position(Settings, moved =>
    {
        Change(moved);
        Save();
    });

    // ------------------------------------------------------------ preview

    /// <summary>The preview follows a running capture twice per second, and only while the editor is on screen.</summary>
    internal void SetActive(bool visible)
    {
        if (!visible) { _refresh?.Stop(); return; }
        _refresh ??= new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => RefreshPreview(), Dispatcher.CurrentDispatcher);
        _refresh.Start();
        if (_game is null) _game = _page.SelectedGame;
        Refresh();
    }

    internal void RefreshSession() => RefreshPreview();

    internal void RefreshText()
    {
        foreach (var row in Presets) row.RefreshText();
        Refresh();
    }

    private void RefreshPreview()
    {
        var now = _telemetry.Latest;
        var live = now is { State: CaptureState.Capturing };
        var content = live ? OverlayContent.From(Settings, now, _page.CurrentSession is { } session ? DateTimeOffset.Now - session.Started : null, "")
            : OverlayContent.Sample(Settings, CaptureText.Text("GamingBoost.Overlay.Illustrative"));
        if (content.Equals(PreviewContent) && IsIllustrative == !live) return;
        (PreviewContent, IsIllustrative) = (content, !live);
        OnPropertyChanged(nameof(PreviewContent));
        OnPropertyChanged(nameof(IsIllustrative));
    }

    private void Refresh()
    {
        RefreshPreview();
        foreach (var row in Colors) row.Refresh();
        foreach (var row in Metrics) row.Refresh();
        ArrangeMetrics();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Shown metrics first, in the order of the overlay; the others after them, in their natural order.</summary>
    private void ArrangeMetrics()
    {
        var wanted = Settings.Metrics.Concat(Enum.GetValues<OverlayMetric>().Except(Settings.Metrics)).ToArray();
        for (var index = 0; index < wanted.Length; index++)
        {
            var from = index;
            while (Metrics[from].Metric != wanted[index]) from++;
            if (from != index) Metrics.Move(from, index);
        }
    }
}
