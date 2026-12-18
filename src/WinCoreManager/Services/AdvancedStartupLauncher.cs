using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services;

internal enum AdvancedStartupRestartStatus { Requested, Missing, Denied, Failed }

internal sealed class AdvancedStartupLauncher
{
    internal static IReadOnlyList<string> Arguments { get; } = ["/r", "/o", "/t", "0"];

    internal Func<string, bool> Exists { get; init; } = File.Exists;
    internal Func<ProcessStartInfo, int?> Execute { get; init; } = DefaultExecute;

    internal static string Resolve()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows) || !Path.IsPathFullyQualified(windows))
            throw new InvalidOperationException("Windows directory unavailable");
        var folder = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32";
        return Path.Combine(windows, folder, "shutdown.exe");
    }

    internal AdvancedStartupRestartStatus Request()
    {
        try
        {
            var path = Resolve();
            if (!Exists(path) || !StartupPaths.IsSafeFile(path)) return AdvancedStartupRestartStatus.Missing;
            var info = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(path)!,
                CreateNoWindow = true,
            };
            foreach (var argument in Arguments) info.ArgumentList.Add(argument);
            return Execute(info) switch
            {
                0 => AdvancedStartupRestartStatus.Requested,
                5 or 1314 => AdvancedStartupRestartStatus.Denied,
                _ => AdvancedStartupRestartStatus.Failed,
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 5 or 1314) { return AdvancedStartupRestartStatus.Denied; }
        catch (UnauthorizedAccessException) { return AdvancedStartupRestartStatus.Denied; }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or ArgumentException)
        {
            return AdvancedStartupRestartStatus.Failed;
        }
    }

    private static int? DefaultExecute(ProcessStartInfo info)
    {
        using var process = Process.Start(info);
        if (process is null) return null;
        if (!process.WaitForExit(10_000)) return null;
        return process.ExitCode;
    }
}
