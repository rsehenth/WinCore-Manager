using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

/// <summary>Linha do gerenciador de backups: estado real, recuperação e descarte explícito.</summary>
public sealed partial class ResidueBackupRow : ObservableObject
{
    internal ResidueBackupRow(ResidueBackupEntry entry)
    {
        Entry = entry;
    }

    internal ResidueBackupEntry Entry { get; }
    public bool CanDiscard => Entry.CanDiscard;
    public bool CanRecover => Entry.CanRecover;
    public string Program => Entry.Program.Length > 0 ? Entry.Program : LocalizationService.Source("Uninstaller.Backup.UnknownProgram");
    public string StoreLabel => LocalizationService.Source($"Uninstaller.Backup.Store.{Entry.Store}");
    public string KindLabel => LocalizationService.Source($"Uninstaller.Backup.Kind.{Entry.Kind}");
    public string StateLabel => LocalizationService.Source($"Uninstaller.Backup.State.{Entry.State}");
    public string CategoryLabel => LocalizationService.Source($"Uninstaller.Backup.Category.{Entry.Category}");
    public string TimestampLabel => Entry.Timestamp.ToLocalTime().ToString("G", LocalizationService.Current.Culture);
    public string SizeText => StorageSize.Format(Entry.SizeBytes, LocalizationService.Current.Culture);
    public string Location => Entry.Location;
    public string SelectionLabel => $"{Program} · {Location}";
    public string? Detail => Entry.Detail;
    public long SizeBytes => Entry.SizeBytes;

    [ObservableProperty]
    private bool _isSelected;
}

internal partial class ResidueBackupViewModel : ViewModelBase
{
    private readonly ResidueBackupInventory _inventory;
    private readonly Services.Sounds.ISoundService? _sounds;
    internal IOperationNotificationService? Notifications { get; set; }
    private bool _selectingAll;

    public ResidueBackupViewModel(ResidueBackupInventory inventory, Services.Sounds.ISoundService? sounds = null)
    {
        _inventory = inventory;
        _sounds = sounds;
        Title = LocalizationService.Source("Uninstaller.Backup.Title");
        StatusText = LocalizationService.Source("Uninstaller.Backup.Loading");
    }

    public BulkObservableCollection<ResidueBackupRow> Entries { get; } = [];

    /// <summary>Confirmação explícita; recebe a quantidade, o total de bytes e quantos ainda permitem recuperação.</summary>
    public Func<int, long, int, Task<bool>>? ConfirmDiscard { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    private string _volumesText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStoreNotice))]
    private string _storeNotice = string.Empty;

    public bool HasStoreNotice => StoreNotice.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DiscardSelectedCommand))]
    private int _selectedCount;

    public bool HasEntries => Entries.Count > 0;

    public bool SelectAllDiscardable
    {
        get => Entries.Any(row => row.CanDiscard) && Entries.Where(row => row.CanDiscard).All(row => row.IsSelected);
        set
        {
            _selectingAll = true;
            try
            {
                foreach (var row in Entries)
                    row.IsSelected = value && row.CanDiscard;
            }
            finally { _selectingAll = false; }
            Recount();
        }
    }

    internal Task LoadAsync() => ReloadAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        await ReloadAsync().ConfigureAwait(true);
    }

    private async Task ReloadAsync(ResidueBackupDiscardResult? discard = null)
    {
        IsBusy = true;
        try
        {
            var report = await Task.Run(_inventory.Enumerate).ConfigureAwait(true);
            var rows = new List<ResidueBackupRow>(report.Entries.Count);
            foreach (var entry in report.Entries)
            {
                var row = new ResidueBackupRow(entry);
                row.PropertyChanged += (_, args) =>
                {
                    if (!_selectingAll && args.PropertyName == nameof(ResidueBackupRow.IsSelected)) Recount();
                };
                rows.Add(row);
            }

            Entries.ReplaceAll(rows);

            var bytes = StorageSize.Format(report.TotalBytes, LocalizationService.Current.Culture);
            SummaryText = LocalizationService.Source("Uninstaller.Backup.Summary", report.TotalItems, bytes,
                report.AvailableCount, report.PartialCount, report.PendingCount, report.InconclusiveCount, report.ConflictCount);
            VolumesText = string.Join(Environment.NewLine, report.Volumes.Select(volume =>
                LocalizationService.Source(volume.Ready ? "Uninstaller.Backup.Volume" : "Uninstaller.Backup.VolumeUnavailableRow",
                    volume.Root, StorageSize.Format(volume.StoreBytes, LocalizationService.Current.Culture), volume.Items,
                    StorageSize.Format(volume.FreeBytes, LocalizationService.Current.Culture),
                    StorageSize.Format(volume.TotalBytes, LocalizationService.Current.Culture))));
            var notices = new List<string>();
            if (!report.UserStoreAccessible || report.UserStoreProblem is not null)
                notices.Add(LocalizationService.Source(report.UserStoreProblem ?? "Uninstaller.Backup.UserStoreUnavailable"));
            if (!report.MachineStoreAccessible || report.MachineStoreProblem is not null)
                notices.Add(LocalizationService.Source(report.MachineStoreProblem ?? "Uninstaller.Backup.MachineStoreUnavailable"));
            StoreNotice = string.Join(" ", notices);
            StatusText = report.TotalItems == 0
                ? LocalizationService.Source("Uninstaller.Backup.Empty")
                : LocalizationService.Source("Uninstaller.Backup.Loaded", report.TotalItems);
            if (discard is not null)
            {
                StatusText = LocalizationService.Source("Uninstaller.Backup.DiscardResult",
                    discard.Discarded, discard.Skipped, discard.Failed);
                if (discard.Messages.Count > 0)
                    StatusText += Environment.NewLine + string.Join(Environment.NewLine, discard.Messages);
            }
            Recount();
            OnPropertyChanged(nameof(HasEntries));
            OnPropertyChanged(nameof(SelectAllDiscardable));
        }
        catch (Exception ex)
        {
            Entries.Clear();
            StatusText = LocalizationService.Source("Uninstaller.Backup.LoadFailed", ex.Message);
            SummaryText = string.Empty;
            VolumesText = string.Empty;
            StoreNotice = string.Empty;
            Recount();
            OnPropertyChanged(nameof(HasEntries));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanDiscardSelected => SelectedCount > 0 && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanDiscardSelected))]
    private async Task DiscardSelectedAsync()
    {
        var selected = Entries.Where(row => row.IsSelected && row.CanDiscard).ToArray();
        if (selected.Length == 0) return;
        var bytes = selected.Sum(row => row.SizeBytes);
        if (IsBusy || ConfirmDiscard is not { } confirm) return;
        IsBusy = true;
        DiscardSelectedCommand.NotifyCanExecuteChanged();
        try
        {
            // E11-B05: the confirmation says how many selected items would lose their recovery.
            if (!await confirm(selected.Length, bytes, selected.Count(row => row.CanRecover)).ConfigureAwait(true)) return;
            var result = await Task.Run(() => _inventory.Discard(selected.Select(row => row.Entry.Id).ToArray()))
                .ConfigureAwait(true);
            var playedSound = result.Discarded == selected.Length && result.Skipped == 0 && result.Failed == 0 &&
                _sounds?.NotifyTaskCompleted() == true;
            Notifications?.Publish(ModuleNotificationFactory.ForResidueBackupDiscard(
                $"uninstall:backup-discard:{Guid.NewGuid():N}",
                result.Discarded, result.Skipped, result.Failed, playedSound));
            await ReloadAsync(result).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = LocalizationService.Source("Uninstaller.Backup.LoadFailed", ex.Message);
            Notifications?.Publish(ModuleNotificationFactory.ForResidueBackupDiscard(
                $"uninstall:backup-discard:{Guid.NewGuid():N}",
                discarded: 0, skipped: 0, failed: selected.Length, alreadyPlayedSound: false));
        }
        finally
        {
            IsBusy = false;
            DiscardSelectedCommand.NotifyCanExecuteChanged();
        }
    }

    private void Recount()
    {
        SelectedCount = Entries.Count(row => row.IsSelected && row.CanDiscard);
        DiscardSelectedCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(SelectAllDiscardable));
    }
}
