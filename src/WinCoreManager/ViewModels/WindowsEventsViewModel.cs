using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public sealed partial class WindowsEventItem : ObservableObject
{
    private readonly WindowsEvent _event;
    internal WindowsEventItem(WindowsEvent value, int count = 1) { _event = value; Count = count; }
    public int Count { get; }
    public string Provider => _event.Provider;
    public int Id => _event.Id;
    public string Channel => _event.Channel;
    public string Message => _event.Message;
    public DateTime Time => _event.Time;
    public string Severity => LocalizationService.Current[_event.Level switch { 1 => "WindowsEvents.Critical", 2 => "WindowsEvents.Error", _ => "WindowsEvents.Warning" }];
    public string Title => LocalizationService.Current[IsKernelPower ? "WindowsEvents.UnexpectedShutdown" : IsServiceFailure ? "WindowsEvents.ServiceTitle" : IsFirewall ? "WindowsEvents.FirewallTitle" : "WindowsEvents.RecordedEvent"];
    public string Explanation => LocalizationService.Current[IsKernelPower ? "WindowsEvents.KernelPowerExplanation" : IsServiceFailure ? "WindowsEvents.ServiceExplanation" : IsFirewall ? "WindowsEvents.FirewallExplanation" : "WindowsEvents.GeneralExplanation"];
    private bool IsServiceFailure => (_event.Id == 7031 || _event.Id == 7034) && string.Equals(_event.Provider, "Service Control Manager", StringComparison.OrdinalIgnoreCase);
    private bool IsFirewall => _event.Id == 2004 && string.Equals(_event.Provider, "Microsoft-Windows-Windows Firewall With Advanced Security", StringComparison.OrdinalIgnoreCase);
    private bool IsKernelPower => _event.Id == 41 && string.Equals(_event.Provider, "Microsoft-Windows-Kernel-Power", StringComparison.OrdinalIgnoreCase);
    internal void RefreshLanguage() { OnPropertyChanged(nameof(Severity)); OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(Explanation)); }
}

public sealed partial class WindowsEventsViewModel : ObservableObject
{
    private readonly Func<Task<WindowsEventsResult>> _readEvents;
    private WindowsEventsResult? _result;
    private bool _displayLimited;
    public ObservableCollection<WindowsEventItem> Items { get; } = new();
    public ObservableCollection<WindowsEventItem> Summary { get; } = new();
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private int _severityIndex;
    [ObservableProperty] private int _periodIndex = 1;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _summaryStatus = "";
    public WindowsEventsViewModel() : this(new WindowsEventsService().ReadAsync) { }
    internal WindowsEventsViewModel(Func<Task<WindowsEventsResult>> readEvents)
    {
        _readEvents = readEvents;
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }
    partial void OnSeverityIndexChanged(int value) => Apply();
    partial void OnPeriodIndexChanged(int value) => Apply();
    partial void OnSearchChanged(string value) => Apply();
    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LocalizationService.Culture)) return;
        foreach (var item in Items.Concat(Summary)) item.RefreshLanguage();
        UpdateStatus();
    }
    public async Task LoadAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        UpdateStatus();
        try { SetResult(await _readEvents()); }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        { _result = new WindowsEventsResult(Array.Empty<WindowsEvent>(), new[] { "System", "Application" }, false); Apply(); }
        finally { IsLoading = false; UpdateStatus(); }
    }
    internal void SetResult(WindowsEventsResult result) { _result = result; Apply(); }
    private void Apply()
    {
        if (_result is null) return;
        var days = PeriodIndex switch { 0 => 1, 2 => 30, _ => 7 };
        var cutoff = DateTime.Now.AddDays(-days);
        var search = Search?.Trim() ?? "";
        var filtered = _result.Events.Where(e => e.Time >= cutoff && (SeverityIndex == 0 || (SeverityIndex == 1 ? e.Level <= 2 : e.Level == 3)) &&
            (search.Length == 0 || e.Provider.Contains(search, StringComparison.OrdinalIgnoreCase) || e.Message.Contains(search, StringComparison.OrdinalIgnoreCase) || e.Id.ToString().Contains(search, StringComparison.OrdinalIgnoreCase)));
        var matching = filtered.Take(101).ToArray();
        _displayLimited = matching.Length > 100;
        Items.Clear();
        foreach (var item in matching.Take(100)) Items.Add(new WindowsEventItem(item));
        Summary.Clear();
        foreach (var group in _result.Events.Where(e => e.Time >= DateTime.Now.AddDays(-7))
            .GroupBy(e => (e.Channel, e.Provider, e.Id, e.Level)).OrderBy(g => g.Key.Level).ThenByDescending(g => g.Max(e => e.Time)).Take(3))
            Summary.Add(new WindowsEventItem(group.First(), group.Count()));
        UpdateStatus();
    }
    private void UpdateStatus()
    {
        var loc = LocalizationService.Current;
        if (IsLoading) { Status = SummaryStatus = loc["WindowsEvents.Loading"]; return; }
        if (_result is null) { Status = SummaryStatus = ""; return; }
        var notices = new List<string>();
        if (_result.Unavailable.Count > 0) notices.Add(loc["WindowsEvents.Unavailable"] + " " + string.Join(", ", _result.Unavailable));
        if (_result.Limited) notices.Add(loc["WindowsEvents.Limited"]);
        SummaryStatus = string.Join(" ", notices.Concat(Summary.Count == 0 && _result.Unavailable.Count == 0 ? new[] { loc["WindowsEvents.SummaryEmpty"] } : Array.Empty<string>()));
        if (_displayLimited) notices.Add(loc["WindowsEvents.DisplayLimited"]);
        if (Items.Count == 0 && _result.Unavailable.Count == 0) notices.Add(loc["WindowsEvents.Empty"]);
        Status = string.Join(" ", notices);
    }
    [RelayCommand]
    private void OpenViewer()
    {
        try { Process.Start(new ProcessStartInfo("eventvwr.msc") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Status = LocalizationService.Current["WindowsEvents.OpenFailed"]; }
    }
}
