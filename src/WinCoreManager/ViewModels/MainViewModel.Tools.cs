using WinCoreManager.Localization;

namespace WinCoreManager.ViewModels;

public partial class MainViewModel
{
    internal ToolsViewModel? Tools { get; private set; }

    /// <summary>Puts the page in the menu, before the App Center. It happens before any window exists.</summary>
    internal MainViewModel Attach(ToolsViewModel tools)
    {
        Tools = tools;
        tools.Files.Busy = () => Settings.SelfUpdate.IsApplying;
        var items = NavItems.ToList();
        items.Insert(items.FindIndex(item => item.ViewModel == Essentials), new(LocalizationService.Source("Tools.Title"), "Art.tools", tools, false, OnNavSelected));
        NavItems = items;
        return this;
    }
}
