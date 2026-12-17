using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace WinCoreManager.Services;

internal enum NativeLaunchStatus { Opened, Missing, Denied, Cancelled, Failed }

internal sealed class NativeMaintenanceLauncher
{
    internal Func<string, bool> Exists { get; init; } = File.Exists;
    internal Func<ProcessStartInfo, Process?> Start { get; init; } = Process.Start;
    internal Func<bool> Elevated { get; init; } = () => WindowsSessionCapabilities.IsAdministrator;

    internal static string Resolve(string name)
    {
        if (name is not ("mrt.exe" or "mdsched.exe" or "perfmon.exe")) throw new ArgumentException("Unsupported tool", nameof(name));
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows) || !Path.IsPathFullyQualified(windows))
            throw new InvalidOperationException("Windows directory unavailable");
        return Path.Combine(windows, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32", name);
    }

    internal static string ArgumentsFor(string name) => name switch
    {
        "perfmon.exe" => "/rel",
        "mrt.exe" or "mdsched.exe" => "",
        _ => throw new ArgumentException("Unsupported tool", nameof(name)),
    };

    internal (NativeLaunchStatus Status, Process? Process) Launch(string name)
    {
        try
        {
            var path = Resolve(name);
            if (!Exists(path)) return (NativeLaunchStatus.Missing, null);
            // E15A-B05: elevated, the absolute image starts directly instead of through the exefile association.
            var process = Start(WindowsFeatures.WindowsTools.NativeStart(path, Elevated(), ArgumentsFor(name)));
            return process is null ? (NativeLaunchStatus.Failed, null) : (NativeLaunchStatus.Opened, process);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (NativeLaunchStatus.Cancelled, null); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5) { return (NativeLaunchStatus.Denied, null); }
        catch (UnauthorizedAccessException) { return (NativeLaunchStatus.Denied, null); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { return (NativeLaunchStatus.Failed, null); }
    }
}
