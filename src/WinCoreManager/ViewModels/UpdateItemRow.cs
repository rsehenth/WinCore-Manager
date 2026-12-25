using WinCoreManager.Localization;
using WinCoreManager.Helpers;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public enum UpdateRowStatus
{
    Idle = 0,
    Queued = 1,
    Running = 2,
    Success = 3,
    SuccessRebootRequired = 4,
    Failed = 5,
    Cancelled = 6,
    Interrupted = 7,
}

/// <summary>Linha da lista de atualizações: empacota WinGetPackage com estado de UI.</summary>
public partial class UpdateItemRow : ObservableObject
{
    public override string ToString() => Name;

    public UpdateItemRow(WinGetPackage package)
    {
        Package = package;
    }

    public WinGetPackage Package { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInterruptedDetails))]
    private UpdatePackageResult? _lastAttempt;

    public bool ShowInterruptedDetails => Status == UpdateRowStatus.Interrupted && LastAttempt is { HasDiagnosticDetails: true };

    public string Name => Package.Name;

    public string Id => Package.Id;

    public string InstalledVersion => Package.InstalledVersion;

    public string AvailableVersion => Package.AvailableVersion;

    public string Source => Package.Source;
    public string PackageLabel => $"{Name}\n{Id} · {Source}";
    public string InstalledVersionText => VersionForDisplay(InstalledVersion);
    public string AvailableVersionText => VersionForDisplay(AvailableVersion);
    public string? VersionWarning => Unverified(AvailableVersion) && AvailableVersion.Length > 0
        ? LocalizationService.Source("UpdatesList.UnknownTarget")
        : Unverified(InstalledVersion) && InstalledVersion.Length > 0
            ? LocalizationService.Source(WinGetBattleNetInstallation.IsExactTarget(Package)
                ? "UpdatesList.UnknownBattleNet" : "UpdateOperation.UnknownInstalledVersion")
            : null;
    public bool CanSelect => Status is not (UpdateRowStatus.Success or UpdateRowStatus.SuccessRebootRequired) &&
        (AvailableVersion.Length == 0 || !Unverified(AvailableVersion)) &&
        (InstalledVersion.Length == 0 || !Unverified(InstalledVersion) || WinGetBattleNetInstallation.IsExactTarget(Package));

    private static bool Unverified(string value) => IsUnverifiedVersion(value);

    internal static bool IsUnverifiedVersion(string value) =>
        !WingetTableParser.IsCompleteField(value) || WingetTableParser.IsUnknownVersion(value);

    /// <summary>
    /// True only when the offered version is proven to be the ignored one or an older one. Unknown versions and versions with
    /// text, such as "1.2-beta", have no reliable order: a possible update is never hidden because of them.
    /// </summary>
    internal static bool IsSameOrOlderVersion(string offered, string ignored)
    {
        if (IsUnverifiedVersion(offered)) return false;
        if (string.Equals(offered, ignored, StringComparison.Ordinal)) return true;
        if (NumericParts(offered) is not { } left || NumericParts(ignored) is not { } right) return false;
        for (var index = 0; index < Math.Max(left.Length, right.Length); index++)
        {
            // 2.0 and 2.0.0 are the same version.
            var order = left.ElementAtOrDefault(index).CompareTo(right.ElementAtOrDefault(index));
            if (order != 0) return order < 0;
        }
        return true;
    }

    private static ulong[]? NumericParts(string version)
    {
        var parts = (version is ['v' or 'V', .. var number] ? number : version).Split('.');
        var values = new ulong[parts.Length];
        for (var index = 0; index < parts.Length; index++)
            if (!ulong.TryParse(parts[index], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out values[index])) return null;
        return values;
    }

    internal static string VersionForDisplay(string value) => IsUnverifiedVersion(value)
        ? LocalizationService.Source("UpdatesList.UnknownVersion") : value;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(StatusBrush))]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    [NotifyPropertyChangedFor(nameof(ShowInterruptedDetails))]
    private UpdateRowStatus _status = UpdateRowStatus.Idle;

    public string StatusText => Status switch
    {
        UpdateRowStatus.Idle => "—",
        UpdateRowStatus.Queued => LocalizationService.Source("Message.Queued"),
        UpdateRowStatus.Running => LocalizationService.Source("Message.Updating"),
        UpdateRowStatus.Success => LocalizationService.Source("Message.Success"),
        UpdateRowStatus.SuccessRebootRequired => LocalizationService.Source("Message.SuccessRestartPending"),
        UpdateRowStatus.Failed => LocalizationService.Source("Message.Failed"),
        UpdateRowStatus.Cancelled => LocalizationService.Source("Message.Canceled"),
        UpdateRowStatus.Interrupted => LocalizationService.Source("UpdateOperation.Interrupted"),
        _ => "—",
    };

    public Brush StatusBrush => Status switch
    {
        UpdateRowStatus.Success or UpdateRowStatus.SuccessRebootRequired => BrushExtensions.SolidSuccess,
        UpdateRowStatus.Failed => BrushExtensions.SolidDanger,
        UpdateRowStatus.Interrupted => BrushExtensions.SolidWarning,
        UpdateRowStatus.Running => BrushExtensions.SolidAccent,
        _ => BrushExtensions.SolidSecondary,
    };
}

/// <summary>Pincéis fixos referenciados pelas linhas (evita resolver ResourceDictionary por item).</summary>
internal static class BrushExtensions
{
    public static Brush SolidSuccess => ThemeBrushes.Success;
    public static Brush SolidDanger => ThemeBrushes.Danger;
    public static Brush SolidAccent => ThemeBrushes.Accent;
    public static Brush SolidSecondary => ThemeBrushes.Secondary;
    public static Brush SolidWarning => ThemeBrushes.Warning;
}
