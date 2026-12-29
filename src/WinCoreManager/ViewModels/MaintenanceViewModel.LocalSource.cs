using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public partial class MaintenanceViewModel
{
    private readonly Lazy<WindowsInstallationTarget> _detectedTarget = new(WindowsInstallationTarget.ReadCurrent);
    private bool _syncingLocalImages;

    internal WindowsInstallationTarget? TargetOverride { get; set; }
    internal string? UiLanguageOverride { get; set; }
    internal string? WindowsDirectoryOverride { get; set; }

    public WindowsInstallationTarget WindowsTarget => TargetOverride ?? _detectedTarget.Value;

    public string WindowsTargetSummary => WindowsTarget.SummaryLabel;

    public MaintenanceToolDef DismLocalTool { get; } =
        MaintenanceService.Tools.Single(tool => tool.Key == MaintenanceService.DismRestoreHealthLocalKey);

    public ObservableCollection<DismWimImageInfo> LocalSourceImages { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocalSourcePath))]
    private string _localSourcePath = string.Empty;

    public bool HasLocalSourcePath => !string.IsNullOrWhiteSpace(LocalSourcePath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalSourceCommandPreview))]
    private bool _localSourceLimitAccess;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocalSourceInspection))]
    [NotifyPropertyChangedFor(nameof(HasLocalSourceImages))]
    [NotifyPropertyChangedFor(nameof(LocalSourceCompatibilityBadge))]
    [NotifyPropertyChangedFor(nameof(LocalSourceCompatibilitySymbol))]
    [NotifyPropertyChangedFor(nameof(LocalSourceStatusMessage))]
    [NotifyPropertyChangedFor(nameof(LocalSourceCommandPreview))]
    [NotifyPropertyChangedFor(nameof(HasLocalSourceCommandPreview))]
    [NotifyCanExecuteChangedFor(nameof(RunDismLocalCommand))]
    private DismLocalSourceInspection? _localSourceInspection;

    [ObservableProperty]
    private DismWimImageInfo? _selectedLocalImage;

    public bool HasLocalSourceInspection => LocalSourceInspection is not null;

    public bool HasLocalSourceImages => LocalSourceImages.Count > 0;

    public string LocalSourceCompatibilitySymbol => LocalSourceInspection?.Compatibility switch
    {
        DismSourceCompatibility.Confirmed => "success",
        DismSourceCompatibility.Unproven => "attention",
        _ => "failure",
    };

    public string? LocalSourceCompatibilityBadge => LocalSourceInspection?.Compatibility switch
    {
        DismSourceCompatibility.Confirmed => LocalizationService.Source("Maintenance.DismLocal.Compat.Confirmed"),
        DismSourceCompatibility.Unproven => LocalizationService.Source("Maintenance.DismLocal.Compat.Unproven"),
        DismSourceCompatibility.Incompatible => LocalizationService.Source("Maintenance.DismLocal.Compat.Incompatible"),
        _ => null,
    };

    public LocalizedMessages? LocalSourceStatusMessage
    {
        get
        {
            if (LocalSourceInspection is not { } inspection) return null;
            var keys = new List<string> { "Maintenance.DismLocal.Status." + inspection.StatusCode };
            if (inspection.NewerOsUpdatesCaveat) keys.Add("Maintenance.DismLocal.Caveat.NewerUpdates");
            if (inspection.LanguageDiffersCaveat) keys.Add("Maintenance.DismLocal.Caveat.LanguageDiffers");
            return new LocalizedMessages(keys.ToArray());
        }
    }

    public string LocalSourceCommandPreview
    {
        get
        {
            var selection = LocalSourceInspection?.ToSelection(LocalSourceLimitAccess);
            return DismLocalSourceValidator.TryBuildRestoreHealthArguments(selection, out var args, WindowsDirectoryOverride)
                ? $"{DismLocalTool.ExecutableName} {args}"
                : string.Empty;
        }
    }

    public bool HasLocalSourceCommandPreview => !string.IsNullOrEmpty(LocalSourceCommandPreview);

    partial void OnSelectedLocalImageChanged(DismWimImageInfo? value)
    {
        if (_syncingLocalImages || value is null || string.IsNullOrWhiteSpace(LocalSourcePath)) return;
        InspectLocalSource(LocalSourcePath, value.Index);
    }

    [RelayCommand]
    private void InspectLocalSource() => InspectLocalSource(LocalSourcePath, null);

    [RelayCommand]
    private void ClearLocalSource()
    {
        _syncingLocalImages = true;
        try
        {
            LocalSourcePath = string.Empty;
            LocalSourceImages.Clear();
            SelectedLocalImage = null;
            LocalSourceInspection = null;
            OnPropertyChanged(nameof(HasLocalSourceImages));
        }
        finally
        {
            _syncingLocalImages = false;
        }
    }

    internal void InspectLocalSource(string? path, int? requestedIndex = null)
    {
        var inspection = DismLocalSourceValidator.Inspect(
            path,
            requestedIndex,
            WindowsTarget,
            UiLanguageOverride,
            WindowsDirectoryOverride);

        _syncingLocalImages = true;
        try
        {
            if (!string.IsNullOrEmpty(inspection.CanonicalPath))
                LocalSourcePath = inspection.CanonicalPath;

            LocalSourceImages.Clear();
            foreach (var image in inspection.Images)
                LocalSourceImages.Add(image);

            SelectedLocalImage = inspection.SelectedIndex is int idx
                ? LocalSourceImages.FirstOrDefault(image => image.Index == idx)
                : null;
            LocalSourceInspection = inspection;
            OnPropertyChanged(nameof(HasLocalSourceImages));
        }
        finally
        {
            _syncingLocalImages = false;
        }
    }

    private bool CanRunDismLocal() =>
        !IsRunning &&
        ToolDisabledReason(DismLocalTool) is null &&
        LocalSourceInspection is { IsValid: true };

    [RelayCommand(CanExecute = nameof(CanRunDismLocal))]
    private async Task RunDismLocalAsync()
    {
        if (!CanRunDismLocal() || LocalSourceInspection is not { IsValid: true } inspection) return;
        var selection = inspection.ToSelection(LocalSourceLimitAccess);
        if (selection is null || !DismLocalSourceValidator.TryBuildRestoreHealthArguments(selection, out var arguments, WindowsDirectoryOverride))
        {
            StatusText = LocalizationService.Source("Maintenance.DismLocal.InvalidSource");
            return;
        }

        var sourceSummary = BuildLocalSourceDisplay(inspection, selection);
        var warning = BuildLocalSourceWarning(inspection);
        var request = new MaintenanceConfirmationRequest
        {
            Title = DismLocalTool.DisplayName,
            Symbol = SymbolFor(DismLocalTool.Key),
            Description = DismLocalTool.Description,
            TargetLabel = WindowsTargetSummary,
            SourceLabel = sourceSummary,
            WarningNotice = warning,
            CommandText = $"{DismLocalTool.ExecutableName} {arguments}",
            Effects = LocalSourceLimitAccess
                ? LocalizationService.Source("Maintenance.DismLocal.EffectsLimitAccess")
                : DismLocalTool.PossibleEffects,
            TypicalDuration = DismLocalTool.TypicalDuration,
            RequiresElevation = DismLocalTool.RequiresElevation && !IsElevatedSession,
            ConfirmLabelKey = "Maintenance.StartRepair",
        };

        var displayTitle = $"{DismLocalTool.DisplayName} ({System.IO.Path.GetFileName(selection.CanonicalPath)})";
        await RunToolInternalAsync(DismLocalTool, driveOverride: null, localSource: selection,
            customRequest: request, customDisplayTitle: displayTitle, customCommandArguments: arguments).ConfigureAwait(true);
    }

    private static string BuildLocalSourceDisplay(DismLocalSourceInspection inspection, DismLocalSourceSelection selection)
    {
        var compat = inspection.Compatibility == DismSourceCompatibility.Confirmed
            ? LocalizationService.Source("Maintenance.DismLocal.Compat.Confirmed")
            : LocalizationService.Source("Maintenance.DismLocal.Compat.Unproven");
        var kindText = selection.Kind switch
        {
            DismLocalSourceKind.Wim => $"WIM ({selection.CanonicalPath}, #{selection.ImageIndex})",
            DismLocalSourceKind.Esd => $"ESD ({selection.CanonicalPath}, #{selection.ImageIndex})",
            _ => $"WinSxS ({selection.CanonicalPath})",
        };
        return $"{kindText} · {compat}";
    }

    private static string? BuildLocalSourceWarning(DismLocalSourceInspection inspection)
    {
        if (inspection.Compatibility == DismSourceCompatibility.Unproven)
            return LocalizationService.Source("Maintenance.DismLocal.ConfirmWarning.Unproven");
        if (inspection.NewerOsUpdatesCaveat)
            return LocalizationService.Source("Maintenance.DismLocal.Caveat.NewerUpdates");
        if (inspection.LanguageDiffersCaveat)
            return LocalizationService.Source("Maintenance.DismLocal.Caveat.LanguageDiffers");
        return null;
    }
}
