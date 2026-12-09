using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private sealed class InMemoryVisualStartupRegistration : IWindowsStartupRegistration
    {
        public WindowsStartupStatus CurrentStatus { get; set; } = new(WindowsStartupState.Disabled);

        public WindowsStartupStatus Inspect() => CurrentStatus;

        public WindowsStartupChangeResult SetEnabled(bool enabled)
        {
            if (CurrentStatus.State == WindowsStartupState.AnotherCopyRegistered)
                return new(false, CurrentStatus, "Settings.StartWithWindows.AnotherCopy", CurrentStatus.RegisteredExecutablePath);
            if (CurrentStatus.State == WindowsStartupState.InvalidOrOtherEntry)
                return new(false, CurrentStatus, "Settings.StartWithWindows.InvalidEntry");
            if (CurrentStatus.State == WindowsStartupState.DifferentDesktopUser)
                return new(false, CurrentStatus, "Settings.StartWithWindows.DifferentDesktopUser");

            CurrentStatus = enabled
                ? new(WindowsStartupState.Enabled, "\"C:\\Program Files\\WinCoreManager\\WinCoreManager.exe\" --windows-startup",
                    @"C:\Program Files\WinCoreManager\WinCoreManager.exe")
                : new(WindowsStartupState.Disabled);
            return new(true, CurrentStatus, enabled ? "Settings.StartWithWindows.Enabled" : "Settings.StartWithWindows.Disabled");
        }

        public WindowsStartupChangeResult RemoveStaleEntry()
        {
            CurrentStatus = new(WindowsStartupState.Disabled);
            return new(true, CurrentStatus, "Settings.StartWithWindows.StaleRemoved");
        }
    }

    private static async Task CapturePostRc22Etapa3Async(MainWindow window, MainViewModel vm, string outDir, string tag, double scale)
    {
        vm.NavItems.Single(item => item.ViewModel is SettingsViewModel).IsSelected = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Settle(250);

        var page = Descendant<SettingsPage>(window) ?? throw new InvalidOperationException("SettingsPage not loaded.");
        var card = (FrameworkElement)page.FindName("StartupBehaviorSettings");
        var registration = (InMemoryVisualStartupRegistration)App.Services.GetRequiredService<IWindowsStartupRegistration>();

        card.BringIntoView();
        await Settle(150);
        Shot(window, Path.Combine(outDir, $"{tag}-01-disabled.png"), scale);
        SaveFullElement((FrameworkElement)page, Path.Combine(outDir, $"{tag}-05-full-page.png"), scale);

        vm.Settings.StartWithWindows = true;
        card.BringIntoView();
        await Settle(150);
        Shot(window, Path.Combine(outDir, $"{tag}-02-enabled.png"), scale);

        registration.CurrentStatus = new(WindowsStartupState.StaleMissingExecutable,
            "\"D:\\OldFolder\\WinCoreManager.exe\" --windows-startup",
            @"D:\OldFolder\WinCoreManager.exe");
        vm.Settings.RefreshWindowsStartup();
        await Settle(150);
        card.BringIntoView();
        await Settle(150);
        Shot(window, Path.Combine(outDir, $"{tag}-03-stale-error.png"), scale);

        registration.CurrentStatus = new(WindowsStartupState.DisabledByWindows,
            "\"C:\\Program Files\\WinCoreManager\\WinCoreManager.exe\" --windows-startup",
            @"C:\Program Files\WinCoreManager\WinCoreManager.exe");
        vm.Settings.RefreshWindowsStartup();
        await Settle(150);
        card.BringIntoView();
        await Settle(150);
        Shot(window, Path.Combine(outDir, $"{tag}-04-disabled-by-windows.png"), scale);
    }
}
