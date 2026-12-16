using WinCoreManager.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.IO;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public sealed partial class HardwareViewModel : ViewModelBase
{
    private readonly IHardwareInventory _inventory;
    private readonly ISensorScheduler _scheduler;
    private readonly ISettingsService? _settings;
    private readonly Services.Sounds.ISoundService? _sounds;

    private readonly ThermalSession? _thermal;

    public HardwareViewModel(IHardwareInventory inventory, ISensorScheduler scheduler, ISettingsService? settings = null,
        ThermalSession? thermal = null, Services.Sounds.ISoundService? sounds = null)
    {
        _inventory = inventory;
        _scheduler = scheduler;
        _settings = settings;
        _sounds = sounds;
        _thermal = thermal;
        _showFullList = settings?.Settings.HardwareFullList == true;
        Title = LocalizationService.Source("Message.MyComputer");
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullListSections))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    private IReadOnlyList<HardwareSection> _sections = [];
    [ObservableProperty] private IReadOnlyList<HardwareSection> _summaryCards = [];
    [ObservableProperty] private IReadOnlyList<HardwareOverviewCategory> _overview = [];
    [ObservableProperty] private string? _windowsSummary;
    [ObservableProperty] private string _status = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    private bool _isReading;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    private bool _isExporting;
    [ObservableProperty] private string? _exportStatus;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCategories))]
    [NotifyPropertyChangedFor(nameof(ShowCategoryTab))]
    [NotifyPropertyChangedFor(nameof(ShowListTab))]
    private bool _showFullList;
    // First tab and the default on every open; the saved preference only chooses between the two detailed views.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    [NotifyPropertyChangedFor(nameof(ShowCategoryTab))]
    [NotifyPropertyChangedFor(nameof(ShowListTab))]
    private bool _showOverview = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    [NotifyPropertyChangedFor(nameof(ShowCategoryTab))]
    [NotifyPropertyChangedFor(nameof(ShowListTab))]
    private bool _showDriversTab;
    public DriverInformationViewModel Drivers { get; internal init; } = new();
    internal IWindowsTools WindowsTools { get; set; } = new WindowsTools();
    [ObservableProperty] private string? _viewModeStatus;
    public bool ShowCategories => !ShowFullList;
    public bool ShowDetails => !ShowOverview && !ShowDriversTab;
    public bool ShowCategoryTab => ShowDetails && ShowCategories;
    public bool ShowListTab => ShowDetails && ShowFullList;
    public bool CanExport => !IsReading && !IsExporting && Sections.Count > 0;
    public IReadOnlyList<HardwareSection> FullListSections => ExpandSections(Sections);

    internal static IReadOnlyList<HardwareSection> ExpandSections(IReadOnlyList<HardwareSection> sections) => sections.SelectMany(section =>
    {
        if (section.Title != LocalizationService.Source("Message.MotherboardAndFirmware")) return new[] { section };
        var (firmware, board) = (section.Devices.Where(IsFirmware).ToArray(),
            section.Devices.Where(device => !IsFirmware(device)).ToArray());
        return new[]
        {
            InventoryText.Section(LocalizationService.Source("Hardware.Motherboard"), board, section.State),
            InventoryText.Section(LocalizationService.Source("Hardware.Firmware"), firmware, section.State == ReadingState.Available ? ReadingState.NoReading : section.State),
        };
    }).ToArray();

    private static bool IsFirmware(HardwareDevice device) => device.Id.StartsWith("firmware/", StringComparison.Ordinal);

    [RelayCommand]
    private void ShowOverviewView() { ShowDriversTab = false; ShowOverview = true; }

    [RelayCommand]
    private async Task ShowDriversViewAsync()
    {
        ShowOverview = false;
        ShowDriversTab = true;
        await Drivers.OpenAsync();
    }

    [RelayCommand]
    private void ShowCategoryView() => SetViewMode(false);

    [RelayCommand]
    private void ShowListView() => SetViewMode(true);

    private void SetViewMode(bool fullList)
    {
        ShowDriversTab = false;
        ShowOverview = false;
        ShowFullList = fullList;
        ViewModeStatus = null;
        if (_settings is null || _settings.Settings.HardwareFullList == fullList) return;
        var previous = _settings.Settings.HardwareFullList;
        _settings.Settings.HardwareFullList = fullList;
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _settings.Settings.HardwareFullList = previous;
            ViewModeStatus = LocalizationService.Source("Hardware.ViewSaveFailed");
        }
    }

    public SensorPanelViewModel CreateSensorPanel() => new(_scheduler, _thermal);

    internal async Task ExportAsync(Func<string, string, HardwareReportTarget?> pickDestination)
    {
        if (!CanExport) return;
        var snapshot = FullListSections;
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        IsExporting = true;
        ExportStatus = null;
        try
        {
            var target = pickDestination("WinCoreManager-Hardware.txt", loc["Hardware.ReportFilter"]);
            if (target is null) return;
            await Task.Run(() => HardwareReport.SaveAsync(target, HardwareReport.Render(snapshot, culture)));
            ExportStatus = LocalizationService.Source("Hardware.ReportSaved");
            _sounds?.NotifyTaskCompleted();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            ExportStatus = LocalizationService.Source("Hardware.ReportAccessDenied");
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            ExportStatus = LocalizationService.Source("Hardware.ReportWriteFailed");
        }
        finally { IsExporting = false; }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAsync(CancellationToken token)
    {
        IsReading = true;
        Status = LocalizationService.Source("Message.ReadingWindowsAndHardwareInformation");
        try
        {
            var sections = await _inventory.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            Sections = sections;
            Overview = HardwareOverview.Build(sections);
            string[] summaries = ["Message.Processor", "Message.GraphicsCard", "Message.MemoryRAM", "Message.Storage"];
            var summaryTitles = summaries.Select(LocalizationService.Source).ToHashSet(StringComparer.Ordinal);
            SummaryCards = sections.Where(section => summaryTitles.Contains(section.Title)).ToArray();
            var windows = sections.FirstOrDefault(s => s.Title == LocalizationService.Source("Message.OperatingSystem"));
            var activation = windows?.Devices.FirstOrDefault()?.Fields.FirstOrDefault(f => f.Label == LocalizationService.Source("Message.Activation"));
            WindowsSummary = activation is null ? windows?.Summary : $"{windows!.Summary} · {activation.Display}";
            Status = "";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = LocalizationService.Source("Message.ScanCanceled"); }
        catch (Exception e) when (e is not OutOfMemoryException) { Status = LocalizationService.Source("Message.TheInventoryScanWasInterrupted"); }
        finally { IsReading = false; }
    }

    internal void PatchActivation(WindowsActivationSnapshot snapshot)
    {
        if (snapshot.State == WindowsActivationState.Unknown) return;
        var label = LocalizationService.Source("Message.Activation");
        var osTitle = LocalizationService.Source("Message.OperatingSystem");
        var display = LocalizationService.Source(snapshot.State.StatusKey());
        var changed = false;
        var sections = Sections.ToArray();
        for (var sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
        {
            if (sections[sectionIndex].Title != osTitle) continue;
            var devices = sections[sectionIndex].Devices.ToArray();
            var deviceChanged = false;
            for (var deviceIndex = 0; deviceIndex < devices.Length; deviceIndex++)
            {
                var fields = devices[deviceIndex].Fields.ToArray();
                var index = Array.FindIndex(fields, field => field.Label == label);
                if (index < 0 || fields[index].DisplayOverride == display) continue;
                fields[index] = fields[index] with
                {
                    Value = display,
                    State = ReadingState.Available,
                    Timestamp = DateTimeOffset.Now,
                    DisplayOverride = display,
                };
                devices[deviceIndex] = devices[deviceIndex] with { Fields = fields };
                deviceChanged = true;
            }
            if (!deviceChanged) continue;
            sections[sectionIndex] = sections[sectionIndex] with { Devices = devices };
            changed = true;
        }
        if (!changed) return;
        Sections = sections;
        var windows = sections.FirstOrDefault(section => section.Title == osTitle);
        if (windows is null) return;
        var activation = windows.Devices.FirstOrDefault()?.Fields.FirstOrDefault(field => field.Label == label);
        WindowsSummary = activation is null ? windows.Summary : $"{windows.Summary} · {activation.Display}";
    }
}
