using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>
/// Reads which legacy PhysX files a game will use. NVIDIA files are never distributed: they come from the installed
/// PhysX System Software or from the PhysX installer that is part of the user's own copy of the game.
/// </summary>
internal sealed class PhysXRuntime
{
    internal Func<string, string?> InstalledCore { get; init; } = ReadInstalledCore;
    internal Func<bool> IsGpuSelected { get; init; } = ReadGpuSelected;
    internal Func<string, string?> Publisher { get; init; } = StartupSignature.VerifiedPublisher;
    /// <summary>Unpacks an MSI (first argument) into a new folder (second argument) without installing it.</summary>
    internal Func<string, string, Task> Unpack { get; init; } = UnpackAsync;

    internal static string BundlePath(BundledPhysX bundle, string gameDirectory) =>
        Path.GetFullPath(Path.Combine(gameDirectory, bundle.RelativePath));

    internal bool IsUsable(BundledPhysX bundle, string gameDirectory)
    {
        try
        {
            using var file = OpenBundle(bundle, gameDirectory);
            return file is not null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    // The handle stays open (no writers) from the identity check until the last byte was read.
    private FileStream? OpenBundle(BundledPhysX bundle, string gameDirectory)
    {
        var path = BundlePath(bundle, gameDirectory);
        if (!File.Exists(path)) return null;
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length == bundle.Size && (GameFiles.Sha256(path) == bundle.Sha256 || Publisher(path) is { } publisher &&
            (publisher.StartsWith("NVIDIA", StringComparison.Ordinal) || publisher.StartsWith("AGEIA", StringComparison.OrdinalIgnoreCase))))
            return file;
        file.Dispose();
        return null;
    }

    /// <summary>Copies the 32-bit core, its cooking library and its CUDA runtime out of the game's own PhysX installer.</summary>
    internal async Task ExtractAsync(GameDefinition game, BundledPhysX bundle, string gameDirectory, string destination, string temporary)
    {
        var package = Path.Combine(temporary, "physx.msi");
        using (var source = OpenBundle(bundle, gameDirectory) ?? throw new GamingBoostException("GamingBoost.Error.Bundle"))
        using (var target = new FileStream(package, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            source.Position = bundle.MsiOffset;
            var buffer = new byte[1 << 16];
            for (var left = bundle.MsiLength; left > 0;)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)));
                if (read == 0) throw new GamingBoostException("GamingBoost.Error.Bundle");
                await target.WriteAsync(buffer.AsMemory(0, read));
                left -= read;
            }
        }
        var unpacked = Path.Combine(temporary, "files");
        using (new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read)) await Unpack(package, unpacked);

        var core = Directory.EnumerateFiles(unpacked, "PhysXCore.dll", SearchOption.AllDirectories).FirstOrDefault(path =>
            string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "v" + game.RuntimeVersion, StringComparison.OrdinalIgnoreCase));
        if (core is null) throw new GamingBoostException("GamingBoost.Error.Bundle");
        Directory.CreateDirectory(destination);
        File.Copy(core, Path.Combine(destination, "PhysXCore.dll"));
        File.Copy(Path.Combine(Path.GetDirectoryName(core)!, "PhysXCooking.dll"), Path.Combine(destination, "PhysXCooking.dll"));
        foreach (var cuda in Directory.EnumerateFiles(unpacked, "*cudart*.dll", SearchOption.AllDirectories))
            if (!Path.GetFileName(cuda).Contains("64", StringComparison.Ordinal))
                File.Copy(cuda, Path.Combine(destination, Path.GetFileName(cuda)), overwrite: true);
        var staged = Path.Combine(destination, "PhysXCore.dll");
        if (new FileInfo(staged).Length != bundle.Core.Size || GameFiles.Crc32(staged) != bundle.Core.Crc32)
            throw new GamingBoostException("GamingBoost.Error.Bundle");
    }

    // An administrative install (/a) only copies the files out of the package; nothing is installed or registered.
    private static async Task UnpackAsync(string package, string destination)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        if (WindowsIdentity.GetCurrent(ifImpersonating: true) is { } acting)
        {
            // A new process would start with WinCore's administrator token, not with the user's rights in use here.
            acting.Dispose();
            using var worker = WindowsIdentity.RunImpersonated(SafeAccessTokenHandle.InvalidHandle, () => WindowsSessionCapabilities.LaunchStandardWorker(
                Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/a \"{package}\" /qn TARGETDIR=\"{destination}\""));
            try { await worker.WaitForExitAsync(deadline.Token); }
            catch (OperationCanceledException) { throw new GamingBoostException("GamingBoost.Error.Bundle"); }
            if (worker.ExitCode != 0) throw new GamingBoostException(worker.ExitCode == 1618 ? "GamingBoost.Error.InstallerBusy" : "GamingBoost.Error.Bundle");
            return;
        }
        var result = await ProcessRunner.RunAsync(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            // msiexec parses its own command line and needs the quotes inside the property.
            Arguments = $"/a \"{package}\" /qn TARGETDIR=\"{destination}\"",
        }, cancellationToken: deadline.Token);
        if (result.ExitCode == 1618) throw new GamingBoostException("GamingBoost.Error.InstallerBusy");
        if (result.StartFailed || result.Cancelled || result.ExitCode != 0) throw new GamingBoostException("GamingBoost.Error.Bundle");
    }

    private static string? ReadInstalledCore(string version)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        foreach (var path in new[] { @"SOFTWARE\NVIDIA Corporation\PhysX\Runtimes", @"SOFTWARE\Ageia Technologies" })
        {
            using var key = machine.OpenSubKey(path);
            if (key?.GetValue("PhysXCore Path") is not string engine || !Path.IsPathFullyQualified(engine)) continue;
            var core = Path.Combine(engine, "v" + version, "PhysXCore.dll");
            if (File.Exists(core)) return core;
        }
        return null;
    }

    /// <summary>True when the NVIDIA PhysX setting names a graphics card or is automatic. UnhobbleX only speeds up PhysX on the CPU.</summary>
    private static bool ReadGpuSelected()
    {
        try
        {
            using var driver = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\nvlddmkm\Parameters");
            using var api = driver?.OpenSubKey("NVAPI");
            using var tweak = driver?.OpenSubKey(@"Global\NVTweak");
            return api?.GetValue("physxGpuId") is byte[] id && id.Any(value => value != 0) || tweak?.GetValue("NvCplPhysxAuto") is 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
}
