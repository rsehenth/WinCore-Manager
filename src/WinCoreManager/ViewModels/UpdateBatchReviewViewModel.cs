using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.ViewModels;

/// <summary>Apresentação da janela Revisar seleção, preservando a ordem exata do lote.</summary>
internal sealed partial class UpdateBatchReviewViewModel : ObservableObject
{
    internal UpdateBatchReviewViewModel(IReadOnlyList<WinGetPackage> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);
        var showNumbers = packages.Count > 1;
        Items = packages.Select((package, index) =>
            new UpdateBatchReviewItem(index + 1, showNumbers, index == packages.Count - 1, package)).ToArray();
    }

    public IReadOnlyList<UpdateBatchReviewItem> Items { get; }

    public int SelectedCount => Items.Count;

    public bool ShowNumbers => Items.Count > 1;

    public string Title => LocalizationService.Current.Format("UpdateOperation.ReviewTitle", Items.Count);

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        foreach (var item in Items)
        {
            item.RefreshLocalization();
        }
    }
}

internal sealed partial class UpdateBatchReviewItem : ObservableObject
{
    internal UpdateBatchReviewItem(int number, bool showNumber, bool isLast, WinGetPackage package)
    {
        Number = number;
        ShowNumber = showNumber;
        IsLast = isLast;
        Package = package;
    }

    public int Number { get; }

    public bool ShowNumber { get; }

    public bool IsLast { get; }

    public WinGetPackage Package { get; }

    public string NumberText => ShowNumber ? $"{Number}." : string.Empty;

    public string Name => Package.Name;

    public string Id => Package.Id;

    public string InstalledVersion => DisplayVersion(Package.InstalledVersion);

    public string AvailableVersion => DisplayVersion(Package.AvailableVersion);

    public bool ShowSeparator => !IsLast;

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(InstalledVersion));
        OnPropertyChanged(nameof(AvailableVersion));
    }

    private static string DisplayVersion(string value) => UpdateItemRow.IsUnverifiedVersion(value)
        ? LocalizationService.Current["UpdatesList.UnknownVersion"]
        : value;
}
