using CommunityToolkit.Mvvm.ComponentModel;
using static WinCoreManager.ViewModels.FunctionalPresentation;

namespace WinCoreManager.ViewModels;

public partial class TweaksViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PowerMatches), nameof(AppearanceMatches), nameof(VisualMatches), nameof(MenuDelayMatches),
        nameof(KeyboardMatches), nameof(PrintScreenMatches), nameof(FoldersMatches), nameof(NotificationsMatches), nameof(AppsMatches),
        nameof(VisibleOptimizationRows), nameof(NoSearchResults))]
    private string _search = "";

    public bool PowerMatches => Found("UI.Power", "UI.TheseTimeoutsApplyToTheActivePlanSwitch") || Power.Any(row => TextMatches(row.Label, Search));
    public bool VisualMatches => Found("Tweaks.VisualTitle", "Tweaks.VisualDescription", "Optimization.Animation", "Optimization.Animation.Description");
    public bool MenuDelayMatches => Found("MenuDelay.Title", "MenuDelay.Description");
    public bool PrintScreenMatches => Found("PrintScreen.Title", "PrintScreen.Description");
    public bool FoldersMatches => Found("UI.FolderOptions", "UI.FileExplorerPreferencesForTheCurrentUserWindows") ||
        FolderOptions.Any(row => TextMatches(row.Label, Search));
    public bool NotificationsMatches => Found("Tweaks.Notifications.Title", "Tweaks.Notifications.Description");
    public IReadOnlyList<OptimizationRow> VisibleOptimizationRows => OptimizationRows
        .Where(row => TextMatches(row.Name, Search) || TextMatches(row.Description, Search)).ToArray();
    public bool AppearanceMatches => VisualMatches || MenuDelayMatches;
    public bool KeyboardMatches => PrintScreenMatches || FoldersMatches;
    public bool AppsMatches => NotificationsMatches || VisibleOptimizationRows.Count > 0;
    public bool NoSearchResults => !PowerMatches && !AppearanceMatches && !KeyboardMatches && !AppsMatches;

    private bool Found(params string[] keys) => keys.Any(key => TextMatches(L(key), Search));
}
