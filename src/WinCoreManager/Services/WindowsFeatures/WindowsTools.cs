using WinCoreManager.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.WindowsFeatures;

public enum WindowsTool { DiskCleanup, Performance, SystemProtection, StartupApps, TaskScheduler, InstalledApps, RecycleBin, DeviceManager, DiskManagement, Notifications }

public sealed record WindowsActionResult(bool Success, string Message)
{
    internal long? RecoveredBytes { get; init; }
    internal bool IsInconclusive { get; init; }
    internal bool IsCancelled { get; init; }
    internal bool HistoryWriteFailed { get; init; }
}

public interface IWindowsTools
{
    bool IsAvailable(WindowsTool tool);
    WindowsActionResult Open(WindowsTool tool, string? driveRoot = null);
}

/// <summary>How a tool is started. Elevated, nothing goes through a file or protocol association (E15A-B05).</summary>
internal enum WindowsToolLaunchMode
{
    /// <summary>ShellExecute in WinCore's own, standard context, where associations cross no privilege boundary.</summary>
    Shell,
    /// <summary>CreateProcess of an absolute System32 image: no association is read.</summary>
    Direct,
    /// <summary>Explorer started with the interactive desktop's standard token opens the URI as the user.</summary>
    StandardDesktop,
}

internal sealed record WindowsToolLaunch(WindowsToolLaunchMode Mode, string Image, IReadOnlyList<string> Arguments);

/// <param name="elevated">Overrides the process elevation, for tests.</param>
/// <param name="start">Starts a process, for tests.</param>
/// <param name="startAsDesktopUser">Starts an image with the standard desktop token, for tests.</param>
internal sealed class WindowsTools(bool? elevated = null, Func<ProcessStartInfo, Process?>? start = null,
    Action<string, string>? startAsDesktopUser = null) : IWindowsTools
{
    private bool Elevated => elevated ?? WindowsSessionCapabilities.IsAdministrator;

    public bool IsAvailable(WindowsTool tool) => GetPath(tool) is not null;

    public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null)
    {
        var path = GetPath(tool);
        if (path is null) return new(false, LocalizationService.Source("Message.TheWindowsToolIsUnavailable"));
        if (tool == WindowsTool.DiskCleanup ? !WindowsVolume.IsDriveRoot(driveRoot) : driveRoot is not null)
            return new(false, LocalizationService.Source("Message.CouldNotVerifyTheToolSDestination"));
        if (Plan(tool, path, driveRoot, Elevated) is not { } launch)
            return new(false, LocalizationService.Source("Message.TheWindowsToolIsUnavailable"));

        try
        {
            if (launch.Mode == WindowsToolLaunchMode.StandardDesktop)
            {
                (startAsDesktopUser ?? StartAsDesktopUser)(launch.Image, string.Join(' ', launch.Arguments.Select(Quote)));
                return new(true, LocalizationService.Source("Message.WindowsToolOpened"));
            }
            var info = new ProcessStartInfo(launch.Image)
            {
                UseShellExecute = launch.Mode == WindowsToolLaunchMode.Shell, WorkingDirectory = Environment.SystemDirectory,
            };
            foreach (var argument in launch.Arguments) info.ArgumentList.Add(argument);
            using var process = (start ?? Process.Start)(info);
            if (IsShellTarget(tool))
                return new(true, LocalizationService.Source("Message.WindowsToolOpened"));
            return process is null ? new(false, LocalizationService.Source("Message.WindowsDidNotConfirmThatTheToolOpened"))
                : new(true, LocalizationService.Source("Message.WindowsToolOpened"));
        }
        catch (WindowsSessionCapabilities.DesktopUserMismatchException)
        { return new(false, LocalizationService.Source("Message.WindowsToolNeedsStandardDesktop")); }
        catch (Win32Exception ex) when (launch.Mode == WindowsToolLaunchMode.StandardDesktop && ex.NativeErrorCode is 5 or 1168)
        { return new(false, LocalizationService.Source("Message.WindowsToolNeedsStandardDesktop")); }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 5 or 740 or 1223)
        { return new(false, LocalizationService.Source("Message.OpeningTheWindowsToolWasCanceledOrPermission")); }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        { return new(false, LocalizationService.Source("Message.CouldNotOpenTheWindowsTool")); }
    }

    /// <summary>
    /// Elevated, ShellExecute would resolve <c>mscfile</c>, <c>exefile</c> and <c>ms-settings</c> through Classes, where
    /// the user's writable HKCU entries take precedence: the classic route to run code with WinCore's token. So the
    /// System32 images start directly, consoles through the absolute <c>mmc.exe</c>, and URIs in the user's own context.
    /// </summary>
    internal static WindowsToolLaunch? Plan(WindowsTool tool, string path, string? driveRoot, bool elevated)
    {
        string[] arguments = tool == WindowsTool.DiskCleanup ? ["/d", driveRoot![..1]] : [];
        if (!elevated) return new(WindowsToolLaunchMode.Shell, path, arguments);
        if (IsShellTarget(tool))
            return new(WindowsToolLaunchMode.StandardDesktop,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), [path]);
        if (!path.EndsWith(".msc", StringComparison.OrdinalIgnoreCase)) return new(WindowsToolLaunchMode.Direct, path, arguments);
        var console = Path.Combine(Environment.SystemDirectory, "mmc.exe");
        return StartupPaths.IsSafeFile(console) ? new(WindowsToolLaunchMode.Direct, console, [path]) : null;
    }

    /// <summary>Start information for an absolute System32 image or console, without associations when elevated.</summary>
    internal static ProcessStartInfo NativeStart(string path, bool elevated, string? arguments = null)
    {
        if (!elevated)
        {
            var standard = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! };
            if (!string.IsNullOrEmpty(arguments)) standard.Arguments = arguments;
            return standard;
        }
        var console = path.EndsWith(".msc", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo(console ? Path.Combine(Environment.SystemDirectory, "mmc.exe") : path)
        {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)!,
        };
        if (console) info.ArgumentList.Add(path);
        else if (!string.IsNullOrEmpty(arguments)) info.Arguments = arguments;
        return info;
    }

    private static bool IsShellTarget(WindowsTool tool) =>
        tool is WindowsTool.StartupApps or WindowsTool.InstalledApps or WindowsTool.RecycleBin or WindowsTool.Notifications;

    private static string Quote(string argument) => $"\"{argument}\"";

    private static void StartAsDesktopUser(string image, string arguments)
    {
        using var process = WindowsSessionCapabilities.LaunchStandardProcess(image, arguments, Environment.SystemDirectory);
    }

    private static string? GetPath(WindowsTool tool)
    {
        var shellTarget = tool switch
        {
            WindowsTool.StartupApps => "ms-settings:startupapps",
            WindowsTool.InstalledApps => "ms-settings:appsfeatures",
            WindowsTool.RecycleBin => "shell:RecycleBinFolder",
            WindowsTool.Notifications => "ms-settings:notifications",
            _ => null,
        };
        if (shellTarget is not null) return shellTarget;
        var executable = tool switch
        {
            WindowsTool.DiskCleanup => "cleanmgr.exe",
            WindowsTool.Performance => "SystemPropertiesPerformance.exe",
            WindowsTool.SystemProtection => "SystemPropertiesProtection.exe",
            WindowsTool.TaskScheduler => "taskschd.msc",
            WindowsTool.DeviceManager => "devmgmt.msc",
            WindowsTool.DiskManagement => "diskmgmt.msc",
            _ => null,
        };
        if (executable is null) return null;
        var path = Path.Combine(Environment.SystemDirectory, executable);
        return StartupPaths.IsSafeFile(path) ? path : null;
    }
}
