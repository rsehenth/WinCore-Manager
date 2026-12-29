using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.ViewModels;

/// <summary>Um grupo de ocorrências do mesmo evento; recriado a cada filtro.</summary>
public sealed class WindowsEventItem : ObservableObject
{
    private readonly WindowsEvent _event;
    private readonly EventInterpretation _info;
    private readonly string[] _messages;
    private readonly WindowsEvent[] _occurrences;

    internal WindowsEventItem(WindowsEvent value) : this(value, WindowsEventCatalog.Interpret(value), 1, value.Time) { }
    internal WindowsEventItem(WindowsEvent latest, EventInterpretation info, int count, DateTime first,
        string[]? messages = null, WindowsEvent[]? occurrences = null)
    {
        _messages = messages ?? [latest.Message];
        _occurrences = occurrences ?? [latest];
        _event = latest;
        _info = info;
        Count = count;
        FirstTime = first;
    }

    internal IReadOnlyList<WindowsEvent> Occurrences => _occurrences;

    private static LocalizationService Loc => LocalizationService.Current;
    private string? Entry(string part) => _info.Key is null ? null : Loc[$"WindowsEvents.Cat.{_info.Key}.{part}"];

    internal string GroupKey => GroupKeyOf(_event, _info);
    internal static string GroupKeyOf(WindowsEvent value, EventInterpretation info) =>
        $"{value.Channel}|{value.Provider}|{value.Id}|{value.Level}|{info.Identity}";

    public int Count { get; }
    public string Provider => _event.Provider;
    public int Id => _event.Id;
    public string Channel => _event.Channel;
    public string Message => _event.Message;
    public byte Level => _event.Level;
    public DateTime Time => _event.Time;
    public DateTime FirstTime { get; }
    public EventImpact Impact => _info.Impact;
    public string? Subject => _info.Subject;
    public bool HasSubject => Subject is not null;

    public string Severity => Loc[SeverityKey(Level)];
    internal static string SeverityKey(byte level) => level switch
    {
        1 => "WindowsEvents.Critical",
        2 => "WindowsEvents.Error",
        3 => "WindowsEvents.Warning",
        _ => "WindowsEvents.Information",
    };
    public string ImpactText => Loc[$"WindowsEvents.Impact.{Impact}"];

    public string Title => GetTitle(Loc.Culture);
    // What a screen reader says for this card.
    public override string ToString() => Title;

    internal string GetTitle(CultureInfo culture)
    {
        string Text(string key) => LocalizationService.Resources.GetString(key, culture) ?? key;
        var title = _info.Key is { } key ? Text($"WindowsEvents.Cat.{key}.Title")
            : string.Format(culture, Text("WindowsEvents.Generic.Title"), Text(SeverityKey(Level)), Provider, Id);
        return Subject is null ? title : $"{title} — {Subject}";
    }
    public string Explanation => Entry("What") ?? Loc["WindowsEvents.Generic.What"];
    public string Consequences => Entry("Impact") ?? Loc["WindowsEvents.Generic.Impact"];
    public string? Guidance
    {
        get
        {
            if (_info.Key is null) return null;
            var key = $"WindowsEvents.Cat.{_info.Key}.Guidance";
            var text = Loc[key];
            return text == key ? null : text;
        }
    }
    public bool HasGuidance => Guidance is not null;
    public string Facts => string.Join(Environment.NewLine,
        _info.Facts.Select(f => $"{Loc[$"WindowsEvents.Fact.{f.Label}"]}: {f.Value}"));
    public bool HasFacts => _info.Facts.Count > 0;

    public string FirstText => FirstTime.ToString("g", Loc.Culture);
    public string LastText => Time.ToString("g", Loc.Culture);
    public string CountText => Loc.Format(Count == 1 ? "WindowsEvents.CountOne" : "WindowsEvents.CountMany", Count);
    public string Source => $"{Provider} · ID {Id}";
    public string Classification => Loc.Format("WindowsEvents.Classification", ImpactText, Severity);
    public string AccessibleName => $"{Title}. {Classification}. {CountText}. {LastText}";

    // A pesquisa vê as mensagens de todas as ocorrências do grupo, não só a exibida.
    internal bool Matches(string search) =>
        new[] { Title, Explanation, Provider, Subject ?? "", Id.ToString() }.Concat(_messages)
            .Any(text => text.Contains(search, StringComparison.CurrentCultureIgnoreCase));

    internal void RefreshLanguage() => OnPropertyChanged(string.Empty);

    public string ToClipboardText()
    {
        var text = new StringBuilder().AppendLine(Title);
        void Line(string key, string? value) { if (value is not null) text.AppendLine($"{Loc[key]}: {value}"); }
        Line("WindowsEvents.WinCoreRating", ImpactText);
        Line("WindowsEvents.OriginalSeverity", Severity);
        Line("WindowsEvents.WhatHappened", Explanation);
        Line("WindowsEvents.Consequences", Consequences);
        Line("WindowsEvents.Guidance", Guidance);
        Line("WindowsEvents.Component", Subject);
        if (HasFacts) text.AppendLine(Facts);
        Line("WindowsEvents.First", FirstText);
        Line("WindowsEvents.Last", LastText);
        Line("WindowsEvents.Occurrences", Count.ToString(Loc.Culture));
        Line("WindowsEvents.Channel", Channel);
        Line("WindowsEvents.Provider", Provider);
        Line("WindowsEvents.EventId", Id.ToString(Loc.Culture));
        return text.AppendLine().AppendLine(Loc["WindowsEvents.Original"] + ":").Append(Message).ToString();
    }
}

public sealed partial class WindowsEventsViewModel : ObservableObject
{
    private const int SummaryGroups = 20;
    private readonly Func<Task<WindowsEventsResult>> _readEvents;
    internal Services.Sounds.ISoundService? Sounds { get; set; }
    private WindowsEventsResult? _result;
    private (WindowsEvent Event, EventInterpretation Info)[] _entries = [];
    public ObservableCollection<WindowsEventItem> Items { get; } = new();
    public ObservableCollection<WindowsEventItem> Summary { get; } = new();
    [ObservableProperty] private bool _isLoading;
    // 0 todas, 1 crítico, 2 erro, 3 aviso (gravidade original do Windows)
    [ObservableProperty] private int _severityIndex;
    // 0 24 h, 1 7 dias, 2 30 dias
    [ObservableProperty] private int _periodIndex = 1;
    // 0 todos, 1 System, 2 Application
    [ObservableProperty] private int _channelIndex;
    // 0 data, 1 gravidade, 2 ocorrências
    [ObservableProperty] private int _sortIndex;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _summaryStatus = "";
    [ObservableProperty] private string _periodSummary = "";
    [ObservableProperty] private int _criticalCount;
    [ObservableProperty] private int _errorCount;
    [ObservableProperty] private int _warningCount;
    [ObservableProperty] private WindowsEventItem? _selected;
    [ObservableProperty] private bool _isExporting;

    public WindowsEventsViewModel() : this(new WindowsEventsService().ReadAsync) { }
    internal WindowsEventsViewModel(Func<Task<WindowsEventsResult>> readEvents)
    {
        _readEvents = readEvents;
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    /// <summary>Visão com filtros próprios sobre a mesma coleta, sem nova consulta ao Windows.</summary>
    internal WindowsEventsViewModel CreateView(int periodIndex, string? selectedKey = null)
    {
        var view = new WindowsEventsViewModel(_readEvents) { PeriodIndex = periodIndex, Sounds = Sounds };
        if (_result is not null) view.SetResult(_result);
        if (selectedKey is not null)
            view.Selected = view.Items.FirstOrDefault(i => i.GroupKey == selectedKey) ?? view.Selected;
        return view;
    }

    internal bool HasResult => _result is not null;

    internal async Task SaveReportAsync(string path, Func<string> buildReport)
    {
        var content = await Task.Run(buildReport);
        await WindowsEventsReport.WriteAsync(path, content);
        Sounds?.NotifyTaskCompleted();
    }

    public bool HasEvents => Items.Count > 0;
    public bool CanExport => HasEvents && !IsExporting;

    partial void OnIsExportingChanged(bool value) => OnPropertyChanged(nameof(CanExport));

    partial void OnSeverityIndexChanged(int value) => Apply();
    partial void OnPeriodIndexChanged(int value) => Apply();
    partial void OnChannelIndexChanged(int value) => Apply();
    partial void OnSortIndexChanged(int value) => Apply();
    partial void OnSearchChanged(string value) => Apply();

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LocalizationService.Culture)) return;
        // Só notifica: recriar as coleções fora da thread da interface derrubaria as listas ligadas.
        foreach (var item in Items.Concat(Summary)) item.RefreshLanguage();
        UpdateStatus();
    }

    public async Task LoadAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        UpdateStatus();
        try
        {
            var result = await _readEvents();
            // The first interpretation compiles the event patterns: keep that off the interface thread.
            SetResult(result, await Task.Run(() => Interpret(result)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException
            or System.Diagnostics.Eventing.Reader.EventLogException)
        { SetResult(new WindowsEventsResult(Array.Empty<WindowsEvent>(), new[] { "System", "Application" }, false)); }
        finally { IsLoading = false; UpdateStatus(); }
    }

    internal void SetResult(WindowsEventsResult result) => SetResult(result, Interpret(result));

    private void SetResult(WindowsEventsResult result, (WindowsEvent Event, EventInterpretation Info)[] entries)
    {
        _result = result;
        _entries = entries;
        Apply();
    }

    private static (WindowsEvent Event, EventInterpretation Info)[] Interpret(WindowsEventsResult result) =>
        result.Events.Select(e => (e, WindowsEventCatalog.Interpret(e))).ToArray();

    private static IEnumerable<WindowsEventItem> Group(IEnumerable<(WindowsEvent Event, EventInterpretation Info)> entries) =>
        entries.GroupBy(x => WindowsEventItem.GroupKeyOf(x.Event, x.Info)).Select(g =>
        {
            var latest = g.MaxBy(x => x.Event.Time);
            return new WindowsEventItem(latest.Event, latest.Info, g.Count(), g.Min(x => x.Event.Time),
                g.Select(x => x.Event.Message).Distinct().ToArray(), g.Select(x => x.Event).ToArray());
        });

    /// <summary>Grupos que passam por período, canal e pesquisa; a gravidade é aplicada por quem exibe ou exporta.</summary>
    private WindowsEventItem[] MatchingGroups()
    {
        var days = PeriodIndex switch { 0 => 1, 2 => 30, _ => 7 };
        var cutoff = DateTime.Now.AddDays(-days);
        var channel = ChannelIndex switch { 1 => "System", 2 => "Application", _ => null };
        var search = Search?.Trim() ?? "";
        var scope = _entries.Where(x => x.Event.Time >= cutoff && (channel is null || x.Event.Channel == channel));
        return Group(scope).Where(i => search.Length == 0 || i.Matches(search)).ToArray();
    }

    /// <summary>Captura os filtros e os grupos exibidos antes de gerar o relatório em segundo plano.</summary>
    internal Func<string> PrepareExportReport(DateTime exportedAt, CultureInfo culture)
    {
        string Label(string key) => LocalizationService.Resources.GetString(key, culture) ?? key;
        var groups = Items.ToArray();
        var filters = new WindowsEventsExportFilters(
            Label(PeriodIndex switch { 0 => "WindowsEvents.ExportPeriod24h", 2 => "WindowsEvents.ExportPeriod30d", _ => "WindowsEvents.ExportPeriod7d" }),
            Label(SeverityIndex switch { 1 => "WindowsEvents.Critical", 2 => "WindowsEvents.Error", 3 => "WindowsEvents.Warning", _ => "WindowsEvents.AllLevels" }),
            Label(ChannelIndex switch { 1 => "WindowsEvents.ChannelSystem", 2 => "WindowsEvents.ChannelApplication", _ => "WindowsEvents.AllChannels" }),
            string.IsNullOrWhiteSpace(Search) ? Label("WindowsEvents.ExportNoSearch") : Search.Trim());
        var unavailable = _result?.Unavailable.ToArray() ?? [];
        var limited = _result?.Limited ?? false;
        return () => WindowsEventsReport.Build(groups, filters, unavailable, limited,
            GitHubReleases.InstalledVersion.ToString(), exportedAt, culture);
    }

    private void Apply()
    {
        if (_result is null) return;
        var matching = MatchingGroups();

        CriticalCount = matching.Where(i => i.Level == 1).Sum(i => i.Count);
        ErrorCount = matching.Where(i => i.Level == 2).Sum(i => i.Count);
        WarningCount = matching.Where(i => i.Level == 3).Sum(i => i.Count);

        var visible = matching.Where(i => SeverityIndex == 0 || i.Level == SeverityIndex);
        visible = SortIndex switch
        {
            1 => visible.OrderByDescending(i => i.Impact).ThenBy(i => i.Level).ThenByDescending(i => i.Time),
            2 => visible.OrderByDescending(i => i.Count).ThenByDescending(i => i.Time),
            _ => visible.OrderByDescending(i => i.Time),
        };
        var selectedKey = Selected?.GroupKey;
        var items = visible.ToArray();
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        Selected = items.FirstOrDefault(i => i.GroupKey == selectedKey) ?? items.FirstOrDefault();

        Summary.Clear();
        foreach (var item in Group(_entries.Where(x => x.Event.Time >= DateTime.Now.AddDays(-7)))
            .OrderByDescending(i => i.Impact).ThenBy(i => i.Level).ThenByDescending(i => i.Time).Take(SummaryGroups))
            Summary.Add(item);
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        OnPropertyChanged(nameof(HasEvents));
        OnPropertyChanged(nameof(CanExport));
        var loc = LocalizationService.Current;
        if (IsLoading) { Status = SummaryStatus = loc["WindowsEvents.Loading"]; return; }
        if (_result is null) { Status = SummaryStatus = ""; return; }
        PeriodSummary = loc.Format("WindowsEvents.PeriodSummary", Items.Sum(i => i.Count), Items.Count,
            loc[PeriodIndex switch { 0 => "WindowsEvents.24h", 2 => "WindowsEvents.30d", _ => "WindowsEvents.7d" }]);
        var notices = new List<string>();
        if (_result.Unavailable.Count > 0) notices.Add(loc["WindowsEvents.Unavailable"] + " " + string.Join(", ", _result.Unavailable));
        if (_result.Limited) notices.Add(loc["WindowsEvents.Limited"]);
        SummaryStatus = string.Join(" ", notices.Concat(Summary.Count == 0 && _result.Unavailable.Count == 0 ? new[] { loc["WindowsEvents.SummaryEmpty"] } : []));
        if (Items.Count == 0 && _result.Unavailable.Count == 0) notices.Add(loc["WindowsEvents.Empty"]);
        Status = string.Join(" ", notices);
    }

    [RelayCommand]
    private void OpenViewer()
    {
        // E15A-B05: absolute console; elevated, through mmc.exe instead of the mscfile association.
        try { Process.Start(Services.WindowsFeatures.WindowsTools.NativeStart(
            System.IO.Path.Combine(Environment.SystemDirectory, "eventvwr.msc"), Services.WindowsSessionCapabilities.IsAdministrator))?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Status = LocalizationService.Current["WindowsEvents.OpenFailed"]; }
    }
}
