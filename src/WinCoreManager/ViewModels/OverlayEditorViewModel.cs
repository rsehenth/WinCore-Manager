using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

/// <summary>A preset or an own template in the gallery, drawn by the same renderer with illustrative numbers.</summary>
public sealed class OverlayPresetRow(OverlayPreset preset, OverlayTemplate? template = null) : ObservableObject
{
    public OverlayPreset Preset { get; } = preset;
    public OverlayTemplate? Template { get; } = template;
    public bool IsOwn => Template is not null;
    public string Name => Template?.Name ?? CaptureText.Text($"GamingBoost.Overlay.Preset.{Preset}");
    public string Purpose => Template is null ? CaptureText.Text($"GamingBoost.Overlay.Preset.{Preset}.Purpose")
        : LocalizationService.Current.Format("GamingBoost.Overlay.Template.Based", CaptureText.Text($"GamingBoost.Overlay.Preset.{Preset}"));
    public OverlaySettings Settings { get; } = (template?.Settings ?? OverlaySettings.For(preset)) with { FontSize = 11 };
    public OverlayContent Content => OverlayContent.Sample(Settings, "");
    internal void RefreshText() => OnPropertyChanged(string.Empty);
}

/// <summary>The metrics of one component, offered together.</summary>
public sealed class OverlayMetricGroup(string key, IReadOnlyList<OverlayMetricRow> metrics) : ObservableObject
{
    public string Name => CaptureText.Text($"GamingBoost.Overlay.Group.{key}");
    public IReadOnlyList<OverlayMetricRow> Metrics { get; } = metrics;
    internal void RefreshText() => OnPropertyChanged(nameof(Name));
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
        [OverlayPreset.Performance, OverlayPreset.Text, OverlayPreset.Minimal, OverlayPreset.Neon, OverlayPreset.Competitive, OverlayPreset.Hardware,
         OverlayPreset.Strip, OverlayPreset.Glass, OverlayPreset.Precision, OverlayPreset.Modular, OverlayPreset.Compact];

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
        var rows = Metrics.ToArray();
        MetricGroups = [.. new (string, OverlayMetric, OverlayMetric)[]
        {
            ("Frames", OverlayMetric.Fps, OverlayMetric.Stutters), ("Cpu", OverlayMetric.CpuUsage, OverlayMetric.CpuTemperature),
            ("Gpu", OverlayMetric.GpuUsage, OverlayMetric.VideoMemory), ("Session", OverlayMetric.Memory, OverlayMetric.SessionTime),
        }.Select(group => new OverlayMetricGroup(group.Item1, [.. rows.Where(row => row.Metric >= group.Item2 && row.Metric <= group.Item3)]))];
        ShowGallery();
        Load();
    }

    internal OverlaySettings Settings { get; private set; } = OverlaySettings.For(OverlayPreset.Performance);
    public OverlaySettings PreviewSettings => Settings;
    public OverlayContent PreviewContent { get; private set; } = OverlayContent.Empty;
    public bool IsIllustrative { get; private set; } = true;

    public ObservableCollection<OverlayPresetRow> Presets { get; } = [];
    public IReadOnlyList<OverlayMetricGroup> MetricGroups { get; }

    // ------------------------------------------------------------ the switch and the state

    public bool InGames { get => _page.OverlayInGames; set { _page.OverlayInGames = value; RefreshPage(); } }
    public bool MeasureInGames { get => _page.OverlayMeasuresInGames; set { _page.OverlayMeasuresInGames = value; RefreshPage(); } }
    // With the switch off and no session, "off for this game" would be wrong while editing the default for all games.
    public string State => ForAllGames && !InGames && _page.Overlay?.Session is null ? CaptureText.Text("GamingBoost.Overlay.State.Disabled") : _page.OverlayStateText;
    /// <summary>What the state means and what to do next.</summary>
    public string StateDetail => CaptureText.Text("GamingBoost.Overlay.Detail." + (_page.Overlay switch
    {
        { Session: not null, Requested: false } => "Hidden",
        { Session: not null, IsOnScreen: true } => "Visible",
        { Session: not null } => "Behind",
        _ => InGames ? "Waiting" : "Off",
    }));
    public string Warning => _page.OverlayWarning;

    private void RefreshPage()
    {
        foreach (var name in new[] { nameof(InGames), nameof(MeasureInGames), nameof(State), nameof(StateDetail), nameof(Warning) }) OnPropertyChanged(name);
    }

    /// <summary>A bright stand-in for the game behind the preview, to judge contrast.</summary>
    [ObservableProperty] private bool _lightBackdrop;

    // ------------------------------------------------------------ gallery and own templates

    private void ShowGallery()
    {
        Presets.Clear();
        foreach (var preset in Order) Presets.Add(new(preset));
        foreach (var template in _library.Data.OverlayTemplates) Presets.Add(new(template.Settings.Preset, template));
    }

    public OverlayPresetRow? Selected
    {
        get => Presets.FirstOrDefault(row => row.Template?.Id == Settings.Template && Settings.Template.Length > 0)
            ?? Presets.FirstOrDefault(row => !row.IsOwn && row.Preset == Settings.Preset);
        set
        {
            if (value is null || value == Selected) return;
            Change(value.Template is { } template ? Settings.WithTemplate(template) : Settings.WithPreset(value.Preset));
        }
    }

    public bool IsOwnTemplate => Selected?.IsOwn == true;

    public string TemplateName
    {
        get => Selected?.Template?.Name ?? "";
        set
        {
            var name = value?.Trim();
            if (Selected?.Template is { } template && GameProfile.IsName(name) && name != template.Name)
                StoreTemplate(template with { Name = UniqueTemplateName(name!, template.Id) });
            else OnPropertyChanged();
        }
    }

    private string UniqueTemplateName(string name, string except = "") =>
        GameProfile.UniqueName(name, _library.Data.OverlayTemplates.Where(item => item.Id != except).Select(item => item.Name));

    private void AddTemplate(string name, OverlaySettings look)
    {
        if (_library.Data.OverlayTemplates.Count >= OverlayTemplate.Maximum) return;
        var template = new OverlayTemplate(Guid.NewGuid().ToString("N"), UniqueTemplateName(name), look with { Template = "" });
        StoreTemplate(template);
        Change(Settings.WithTemplate(template));
    }

    private void StoreTemplate(OverlayTemplate template)
    {
        var index = _library.Data.OverlayTemplates.FindIndex(item => item.Id == template.Id);
        if (index < 0) _library.Data.OverlayTemplates.Add(template);
        else _library.Data.OverlayTemplates[index] = template;
        _page.SaveLibrary();
        ShowGallery();
        Refresh();
    }

    [RelayCommand] private void NewTemplate() => AddTemplate(CaptureText.Text("GamingBoost.Overlay.Template.Name"), Settings);

    [RelayCommand]
    private void DuplicateTemplate()
    {
        if (Selected is { } row) AddTemplate(row.Name, row.Template?.Settings ?? OverlaySettings.For(row.Preset));
    }

    /// <summary>Writes the current look over the chosen own template.</summary>
    [RelayCommand]
    private void UpdateTemplate()
    {
        if (Selected?.Template is { } template) StoreTemplate(template with { Settings = Settings with { Template = "" } });
    }

    [RelayCommand]
    private void DeleteTemplate()
    {
        if (Selected?.Template is not { } template || _page.Confirm?.Invoke(
                LocalizationService.Current.Format("GamingBoost.Overlay.Template.DeleteTitle", template.Name),
                CaptureText.Text("GamingBoost.Overlay.Template.DeleteBody"), "GamingBoost.Overlay.Template.Delete") != true) return;
        _library.Data.OverlayTemplates.RemoveAll(item => item.Id == template.Id);
        _page.SaveLibrary();
        ShowGallery();
        Change(Settings with { Template = "" });
    }

    public IReadOnlyList<GamingBoostOption> Fonts => [.. OverlaySettings.Fonts.Select(font =>
        new GamingBoostOption(font, font.Length == 0 ? CaptureText.Text("GamingBoost.Overlay.Font.Windows") : font))];
    public string Font { get => Settings.Font; set => Change(Settings with { Font = value ?? "" }); }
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
    public string FollowsDefaultText => CaptureText.Text(_game is { } row && _library.ProfileOf(row.Game).Id == GameProfile.GlobalId
        ? "GamingBoost.Overlay.Editor.LeavesGlobal" : "GamingBoost.Overlay.Editor.FollowsDefault");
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
    public bool Vertical { get => !Settings.Horizontal; set { if (value) Horizontal = false; } }
    public double Opacity { get => Settings.Opacity; set => Change(Settings with { Opacity = value }); }
    public double FontSize { get => Settings.FontSize; set => Change(Settings with { FontSize = value }); }
    public double Scale { get => Settings.Scale; set => Change(Settings with { Scale = value }); }
    public double Spacing { get => Settings.Spacing; set => Change(Settings with { Spacing = value }); }
    public double Margin { get => Settings.Margin; set => Change(Settings with { Margin = value }); }
    public double Border { get => Settings.Border; set => Change(Settings with { Border = value }); }
    public double Corner { get => Settings.Corner; set => Change(Settings with { Corner = value }); }
    public bool Titles { get => Settings.Titles; set => Change(Settings with { Titles = value }); }
    public bool Units { get => Settings.Units; set => Change(Settings with { Units = value }); }
    public bool Outline { get => Settings.Outline; set => Change(Settings with { Outline = value }); }
    public bool Discreet { get => Settings.Discreet; set => Change(Settings with { Discreet = value }); }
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
        ? Readable(gesture) : CaptureText.Text("GamingBoost.Overlay.Hotkey.None");
    // Windows Presentation Foundation calls the digit keys D0 to D9.
    private static string Readable(string gesture) => gesture.Length > 2 && gesture[^2] == 'D' && char.IsAsciiDigit(gesture[^1]) && gesture[^3] == '+'
        ? gesture[..^2] + gesture[^1] : gesture;

    private (string Key, string Gesture, bool Problem) _hotkeyAnswer = ("GamingBoost.Overlay.Editor.HotkeyNote", "", false);
    /// <summary>What happened to the last combination, or how the shortcut works.</summary>
    public string HotkeyStatus => LocalizationService.Current.Format(_hotkeyAnswer.Key, _hotkeyAnswer.Gesture);
    public bool HotkeyProblem => _hotkeyAnswer.Problem;

    /// <summary>
    /// Stored at once: it belongs to the whole application, not to one overlay. Empty turns it off. A combination that cannot
    /// work is refused with its reason and the one in use stays.
    /// </summary>
    internal void SetHotkey(string gesture)
    {
        if (gesture.Length > 0 && !OverlayController.TryParseHotkey(gesture, out _, out _)) Answer("Invalid", true);
        else if (gesture.Length > 0 && _page.Overlay?.IsFree(gesture) == false) Answer("Taken", true);
        else
        {
            _library.Data.OverlayHotkey = gesture == OverlayController.DefaultHotkey ? null : gesture;
            _page.OverlayChanged();
            Answer(gesture.Length == 0 ? "Off" : OverlayController.IsCommon(gesture) ? "Common" : "Saved", false);
        }

        void Answer(string key, bool problem)
        {
            _hotkeyAnswer = ("GamingBoost.Overlay.Hotkey." + key, Readable(gesture), problem);
            foreach (var name in new[] { nameof(Hotkey), nameof(HotkeyStatus), nameof(HotkeyProblem) }) OnPropertyChanged(name);
        }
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
    [RelayCommand]
    private void RestorePreset() => Change(Selected?.Template is { } template ? Settings.WithTemplate(template) : Settings.WithPreset(Settings.Preset) with { Template = "" });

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

    internal void RefreshSession()
    {
        RefreshPreview();
        RefreshPage();
    }

    internal void RefreshText()
    {
        foreach (var row in Presets) row.RefreshText();
        foreach (var group in MetricGroups) group.RefreshText();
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
