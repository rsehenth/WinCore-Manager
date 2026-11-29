using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.ViewModels;

public abstract class FunctionalPresentation : ObservableObject
{
    protected FunctionalPresentation() => PropertyChangedEventManager.AddHandler(
        LocalizationService.Current, (_, _) => OnLanguageChanged(), nameof(LocalizationService.Culture));

    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);
    internal static string L(string key) => LocalizationService.Current[key];
    internal static string F(string key, params object?[] args) => LocalizationService.Current.Format(key, args);
    internal static string TextOrDash(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    internal static string Date(DateTimeOffset value) => value.ToLocalTime().ToString("g", LocalizationService.Current.Culture);

    internal static FeatureStatus HistoryStatus(HistoryRecord record) => record.Status switch
    {
        Models.HistoryStatus.Success => new(L("Message.Success"), "Success"),
        Models.HistoryStatus.Cancelled => new(L("Message.Canceled"), "Neutral"),
        Models.HistoryStatus.Interrupted => new(L("UpdateOperation.Interrupted"), "Warning"),
        Models.HistoryStatus.NotExecutable => new(L("Message.Unsupported"), "Locked"),
        _ => new(L("Message.Failed"), "Danger"),
    };
}

public sealed record FeatureStatus(string Text, string Tone);
