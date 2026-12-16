using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.ViewModels;

public sealed partial class DriverInformationViewModel : ObservableObject
{
    private readonly Func<CancellationToken, Task<DriverInformationResult>> _read;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly ObservableCollection<DriverInformationDevice> _devices = [];
    private bool _loaded;

    internal DriverInformationViewModel(Func<CancellationToken, Task<DriverInformationResult>>? read = null)
    {
        _read = read ?? DriverInformationInventory.ReadAsync;
        Devices = CollectionViewSource.GetDefaultView(_devices);
        Devices.Filter = Matches;
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    public ICollectionView Devices { get; }
    internal void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_dispatcher.CheckAccess()) Devices.Refresh();
        else if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => Devices.Refresh());
    }
    public ObservableCollection<string> Categories { get; } = [];
    public int Total => _devices.Count;
    public int ProblemCount => _devices.Count(item => item.HasProblem);
    public int MissingCount => _devices.Count(item => item.MissingDriver);
    public bool IsAllFilter => StateFilter == 0;
    public bool IsProblemFilter => StateFilter == 1;
    public bool IsMissingFilter => StateFilter == 2;
    public bool CanSelectAll => Total > 0;
    public bool CanSelectProblems => ProblemCount > 0;
    public bool CanSelectMissing => MissingCount > 0;
    [ObservableProperty] private bool _isReading;
    [ObservableProperty] private bool _partial;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string? _category;
    [ObservableProperty] private int _stateFilter;
    [ObservableProperty] private DriverInformationDevice? _selected;

    partial void OnSearchChanged(string value) => Devices.Refresh();
    partial void OnCategoryChanged(string? value) => Devices.Refresh();
    partial void OnStateFilterChanged(int value)
    {
        Devices.Refresh();
        OnPropertyChanged(nameof(IsAllFilter));
        OnPropertyChanged(nameof(IsProblemFilter));
        OnPropertyChanged(nameof(IsMissingFilter));
    }

    [RelayCommand(CanExecute = nameof(CanSelectAll))]
    private void SelectAllDevices()
    {
        if (!CanSelectAll) return;
        Search = string.Empty;
        Category = null;
        StateFilter = 0;
    }

    [RelayCommand(CanExecute = nameof(CanSelectProblems))]
    private void SelectProblemDevices()
    {
        if (!CanSelectProblems) return;
        Search = string.Empty;
        Category = null;
        StateFilter = 1;
    }

    [RelayCommand(CanExecute = nameof(CanSelectMissing))]
    private void SelectMissingDevices()
    {
        if (!CanSelectMissing) return;
        Search = string.Empty;
        Category = null;
        StateFilter = 2;
    }

    internal async Task OpenAsync()
    {
        // Through the command, so the Cancel button can stop the first read as well.
        if (!_loaded && !IsReading) await RefreshCommand.ExecuteAsync(null);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAsync(CancellationToken token)
    {
        if (IsReading) return;
        IsReading = true;
        Status = LocalizationService.Current["Message.ReadingWindowsAndHardwareInformation"];
        try
        {
            var result = await _read(token);
            token.ThrowIfCancellationRequested();
            _devices.Clear();
            foreach (var item in result.Devices) _devices.Add(item);
            Categories.Clear();
            foreach (var item in _devices.Select(x => x.Category).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase))
                Categories.Add(item!);
            Category = null;
            Partial = result.Partial;
            _loaded = true;
            Status = result.Partial ? LocalizationService.Current["DriverInfo.Partial"] : "";
            OnPropertyChanged(nameof(Total));
            OnPropertyChanged(nameof(ProblemCount));
            OnPropertyChanged(nameof(MissingCount));
            OnPropertyChanged(nameof(CanSelectAll));
            OnPropertyChanged(nameof(CanSelectProblems));
            OnPropertyChanged(nameof(CanSelectMissing));
            SelectAllDevicesCommand.NotifyCanExecuteChanged();
            SelectProblemDevicesCommand.NotifyCanExecuteChanged();
            SelectMissingDevicesCommand.NotifyCanExecuteChanged();
            if (StateFilter == 1 && ProblemCount == 0 || StateFilter == 2 && MissingCount == 0)
                StateFilter = 0;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = LocalizationService.Current["Message.ScanCanceled"]; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Services.DiagnosticTrace.Operation("hardware.drivers", ex, "inventory unavailable");
            Status = LocalizationService.Current["Message.TheInventoryScanWasInterrupted"];
        }
        finally { IsReading = false; }
    }

    private bool Matches(object value)
    {
        if (value is not DriverInformationDevice item) return false;
        if (Category is not null && !string.Equals(Category, item.Category, StringComparison.CurrentCultureIgnoreCase)) return false;
        if (StateFilter == 1 && !item.HasProblem || StateFilter == 2 && !item.MissingDriver ||
            StateFilter == 3 && item.Present || StateFilter == 4 && item.ProblemCode != 22 ||
            StateFilter == 5 && item.IsSigned != true || StateFilter == 6 && item.IsSigned == true) return false;
        return string.IsNullOrWhiteSpace(Search) || new[] { item.Name, item.Category, item.Manufacturer, item.Provider, item.Version, item.Inf }
            .Any(text => text?.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase) == true);
    }
}
