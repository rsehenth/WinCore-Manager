using WinCoreManager.Localization;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using WinCoreManager.Models;

namespace WinCoreManager.Helpers;

public sealed class HistoryStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value switch
        {
            HistoryStatus.Success => ThemeBrushes.Success,
            HistoryStatus.Failure => ThemeBrushes.Danger,
            HistoryStatus.Interrupted => ThemeBrushes.Warning,
            _ => ThemeBrushes.Secondary,
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>The Target column of a history record, in the display language. Receives the whole record.</summary>
public sealed class HistoryTargetConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is HistoryRecord record
        ? record.Type switch
        {
            // Privacy stores the option id, which undo depends on; show its name instead.
            HistoryType.Privacy => PresentationText.Translate(
                LocalizationService.Source($"Functional.PrivacyName.{record.Target}"), culture),
            // Tweak and cleanup targets are WinCore's own labels. Every other target is a product name and stays literal.
            HistoryType.Tweak or HistoryType.Cleanup => string.Join(", ",
                record.Target.Split(", ").Select(part => PresentationText.Translate(part, culture))),
            // A path stays literal and a power action is a label.
            HistoryType.Tools when !System.IO.Path.IsPathFullyQualified(record.Target) => PresentationText.Translate(record.Target, culture),
            _ => record.Target,
        }
        : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class HistoryTypeToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is HistoryType type
            ? type switch
            {
                HistoryType.Update => LocalizationService.Source("Message.Update"),
                HistoryType.Maintenance => LocalizationService.Source("Message.Maintenance"),
                HistoryType.Uninstall => LocalizationService.Source("Message.Uninstall"),
                HistoryType.Startup => LocalizationService.Source("Message.Startup"),
                HistoryType.Cleanup => LocalizationService.Source("Message.Cleanup"),
                HistoryType.Privacy => LocalizationService.Source("Functional.Privacy"),
                HistoryType.AppInstall => LocalizationService.Source("Functional.AppInstall"),
                HistoryType.Tweak => LocalizationService.Source("Message.Tweaks"),
                HistoryType.ResidueCleanup => LocalizationService.Source("Message.LeftoverCleanup"),
                HistoryType.BackgroundApps => LocalizationService.Source("Message.BackgroundApps"),
                HistoryType.ProcessMonitor => LocalizationService.Source("ProcessMonitor.Title"),
                HistoryType.GamingBoost => LocalizationService.Source("GamingBoost.Title"),
                HistoryType.Tools => LocalizationService.Source("Tools.Title"),
                _ => string.Empty,
            }
            : string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class HistoryStatusToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is HistoryStatus status
            ? status switch
            {
                HistoryStatus.Success => LocalizationService.Source("Message.Success"),
                HistoryStatus.Failure => LocalizationService.Source("Message.Failed"),
                HistoryStatus.Cancelled => LocalizationService.Source("Message.Canceled"),
                HistoryStatus.NotExecutable => LocalizationService.Source("Message.Unsupported"),
                HistoryStatus.Interrupted => LocalizationService.Source("UpdateOperation.Interrupted"),
                _ => string.Empty,
            }
            : string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
