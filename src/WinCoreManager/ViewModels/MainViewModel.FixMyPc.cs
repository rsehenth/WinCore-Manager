using WinCoreManager.Localization;
using WinCoreManager.Services.FixMyPc;

namespace WinCoreManager.ViewModels;

public partial class MainViewModel
{
    /// <summary>Null until something asks for the assistant, so it costs nothing to an app that never opens it.</summary>
    internal FixMyPcEngine? FixMyPc { get; private set; }

    internal FixMyPcViewModel? FixMyPcPage { get; private set; }

    /// <summary>Puts the page in the menu, right below the Dashboard. It happens before any window exists.</summary>
    internal MainViewModel Attach(FixMyPcViewModel page)
    {
        FixMyPcPage = page;
        page.OpenPage = OpenFixPage;
        Dashboard.Diagnostics = page;
        var items = NavItems.ToList();
        items.Insert(items.FindIndex(item => item.ViewModel == Dashboard) + 1, new(LocalizationService.Source("FixMyPc.Title"), "Art.fixmypc", page, false, OnNavSelected));
        NavItems = items;
        return this;
    }

    /// <summary>Gives the assistant the same locks that the pages use between themselves.</summary>
    internal FixMyPcEngine Attach(FixMyPcEngine engine)
    {
        engine.Executor.ServicingGate = ServicingGate;
        engine.Executor.TryReservePackageChange = Updates.TryReservePackageChange;
        engine.Executor.Busy = action => Settings.SelfUpdate.IsApplying || action.Service switch
        {
            FixService.Maintenance => Maintenance.IsRunning || Maintenance.ToolDisabledReason(action.Definition!) is not null,
            FixService.Cleanup => Cleanup.IsBusy || Cleanup.IsAnalyzing,
            FixService.Startup => Startup.IsBusy || Startup.ApplyCommand.IsRunning,
            _ => Tweaks.IsChanging,
        };
        engine.Sources.KnownUpdates = () => Updates.LastScanTime is { } at
            ? ([.. Updates.Rows.Where(row => row.Status is not (UpdateRowStatus.Success or UpdateRowStatus.SuccessRebootRequired)).Select(row => row.Package)], at) : null;
        engine.Sources.IsHiddenUpdate = Updates.IsHiddenPackage;
        return FixMyPc = engine;
    }

    /// <summary>Opens the page where a recommendation is reviewed. It only navigates.</summary>
    internal void OpenFixPage(FixPage page)
    {
        if (page == FixPage.DiskHealth) { OpenDiskHealth(); return; }
        if (page == FixPage.Security) { OpenWindowsSettings(WindowsSettingsSection.Security); return; }
        ViewModelBase? target = page switch
        {
            FixPage.Updates => Updates,
            FixPage.Maintenance => Maintenance,
            FixPage.Uninstaller => Uninstallers,
            FixPage.Startup => Startup,
            FixPage.Cleanup => Cleanup,
            FixPage.Tweaks => Tweaks,
            FixPage.ProcessMonitor => ProcessMonitor,
            FixPage.Privacy => Privacy,
            FixPage.Network => Network,
            _ => Hardware,
        };
        if (target is not null) OnNavigateRequested(target);
    }
}
