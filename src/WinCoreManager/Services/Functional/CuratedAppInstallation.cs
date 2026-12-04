using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Services.Functional;

internal interface ICuratedAppInstallation
{
    bool CanUse(WinGetPackage package);
    Task<EssentialDetection> DetectAsync(WinGetPackage package, CancellationToken token);
    Task<EssentialDetection> VerifyInstalledAsync(WinGetPackage package, CancellationToken token) => DetectAsync(package, token);
    Task<ProcessRunResult> InstallAsync(WinGetPackage package, Action<string, double?> stage,
        WinGetProcessControl control, CancellationToken token);
}

internal sealed class CuratedAppInstallation(IEssentialInstallationService localInventory, HttpClient? downloadClient = null) : ICuratedAppInstallation
{
    internal const string FeatureSource = "windows-feature", OfficialSource = "official";
    internal const string FeatureId = "NetFx3", StirlingId = "StirlingTools.StirlingPDF";
    private const string StirlingVersion = "3.5.0";
    private const long StirlingLength = 234663936;
    private const string StirlingHash = "632e07902c3aef8167dcc9038f712e8aa5ee382396d803caa7c8029812281856";
    private const string StirlingSigner = "F78CEA0464B0C80E38EA4C38503567B364C8DC4371690EDF95B933DD3BEDD288";
    private static readonly Guid StirlingProduct = new("FAF46DE8-C50E-4D41-B65A-E85DA671FAD7");
    private static readonly Uri StirlingUri = new("https://github.com/Stirling-Tools/Stirling-PDF/releases/download/v3.5.0/Stirling-PDF-windows-x86_64.msi");
    private static readonly HttpClient Downloads = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static bool FeatureSupported => OperatingSystem.IsWindowsVersionAtLeast(10) &&
        !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 28000);

    internal static bool IsIdentity(string id, string source) =>
        (id, source) is (FeatureId, FeatureSource) or (StirlingId, OfficialSource);

    internal static WinGetPackage Feature() => new() { Id = FeatureId, Name = ".NET Framework 3.5",
        Source = FeatureSource, AvailableVersion = "3.5" };

    internal static WinGetPackage OfficialStirling() => new() { Id = StirlingId, Name = "Stirling PDF",
        Source = OfficialSource, AvailableVersion = StirlingVersion };

    public bool CanUse(WinGetPackage package) => (package.Id, package.Source) switch
    {
        (FeatureId, FeatureSource) => FeatureSupported,
        (StirlingId, OfficialSource) => RuntimeInformation.OSArchitecture == Architecture.X64 &&
            OperatingSystem.IsWindowsVersionAtLeast(10),
        _ => false,
    };

    public async Task<EssentialDetection> DetectAsync(WinGetPackage package, CancellationToken token)
    {
        var exact = await VerifyInstalledAsync(package, token).ConfigureAwait(false);
        if (exact.State == EssentialState.Installed || package.Source != OfficialSource) return exact;
        var apps = await localInventory.DetectAsync(token).ConfigureAwait(false);
        return apps.GetValueOrDefault("stirling") is { State: EssentialState.Installed } existing ? existing : exact;
    }

    public Task<EssentialDetection> VerifyInstalledAsync(WinGetPackage package, CancellationToken token) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        if (!CanUse(package)) return new EssentialDetection(EssentialState.NotVerified);
        if (package.Source == FeatureSource)
        {
            var state = EssentialInstallationService.ReadFramework35();
            return new EssentialDetection(state, state == EssentialState.Installed ? "3.5" : null);
        }
        return WindowsMsiInventory.IsProductInstalled(StirlingProduct, WindowsMsiInventory.Machine) switch
        {
            true => new(EssentialState.Installed, StirlingVersion),
            false => new(EssentialState.NotInstalled),
            _ => new(EssentialState.NotVerified),
        };
    }, token);

    public async Task<ProcessRunResult> InstallAsync(WinGetPackage package, Action<string, double?> stage,
        WinGetProcessControl control, CancellationToken token)
    {
        if (!CanUse(package)) return Failure("AppHub.InstallNotApplicable");
        var windows = Environment.SystemDirectory;
        if (package.Source == FeatureSource)
        {
            var start = StartInfo(Path.Combine(windows, "Dism.exe"),
                "/Online /Enable-Feature /FeatureName:NetFx3 /All /NoRestart");
            return await RunWindowsInstallerAsync(start, stage, control, token).ConfigureAwait(false);
        }

        var directory = Directory.CreateTempSubdirectory("WinCore-Stirling-");
        var path = Path.Combine(directory.FullName, "Stirling-PDF-windows-x86_64.msi");
        var retain = false;
        try
        {
            await DownloadStirlingAsync(path, stage, token).ConfigureAwait(false);
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(directory.FullName);
            using var packageFile = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
            if (packageFile.Length != StirlingLength ||
                !Convert.ToHexString(await SHA256.HashDataAsync(packageFile, token).ConfigureAwait(false))
                    .Equals(StirlingHash, StringComparison.OrdinalIgnoreCase) ||
                !StartupSignature.IsSignedBy(path, StirlingSigner))
                return Failure("AppHub.InstallIntegrityFailed");

            // The approved MSI contains its cabinet and targets the machine. The OS displays the install UI.
            var start = StartInfo(Path.Combine(windows, "msiexec.exe"), $"/i \"{path}\" REBOOT=ReallySuppress /norestart");
            retain = true;
            var result = await RunWindowsInstallerAsync(start, stage, control, token).ConfigureAwait(false);
            retain = result.Interrupted || WinGetAttemptDecision.RequiresRestart(result);
            return result;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            if (control.LaunchIntentPersisted) return new() { Interrupted = true, HasExitCode = false };
            return Failure("AppHub.InstallDownloadFailed");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception)
        {
            DiagnosticTrace.Operation("app-center.curated", ex, "installer stopped before verification or launch");
            if (control.LaunchIntentPersisted) return new() { Interrupted = true, HasExitCode = false };
            return Failure("AppHub.InstallDownloadFailed");
        }
        finally
        {
            if (!retain)
            {
                try { File.Delete(path); directory.Delete(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { DiagnosticTrace.Operation("app-center.curated.cleanup", ex, "installer cache could not be cleared"); }
            }
        }
    }

    private static ProcessStartInfo StartInfo(string executable, string arguments) => new(executable, arguments)
    {
        WorkingDirectory = Environment.SystemDirectory,
        UseShellExecute = !WindowsSessionCapabilities.IsAdministrator,
        Verb = WindowsSessionCapabilities.IsAdministrator ? "" : "runas",
    };

    private static async Task<ProcessRunResult> RunWindowsInstallerAsync(ProcessStartInfo start,
        Action<string, double?> stage, WinGetProcessControl control, CancellationToken token)
    {
        stage("UpdateOperation.Installing", null);
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(start.WorkingDirectory);
        using var image = WindowsStartupFileMove.OpenVerifiedFileForRead(start.FileName);
        if (!MachineUninstallPolicy.IsProtectedUninstallImage(start.FileName)) return Failure("AppHub.InstallIntegrityFailed");
        var watch = Stopwatch.StartNew();
        Process? child;
        try
        {
            child = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                // Persist before ShellExecute even when UAC will keep the call pending.
                control.PersistLaunchIntent?.Invoke();
                return Process.Start(start);
            }).ConfigureAwait(false);
        }
        catch (Win32Exception error)
        {
            return new() { StartFailed = true, HasExitCode = false, Cancelled = error.NativeErrorCode == 1223,
                StartErrorCode = error.NativeErrorCode, DurationMs = watch.ElapsedMilliseconds };
        }
        if (child is null) return new() { Interrupted = true, HasExitCode = false };
        using (child)
        {
            control.CaptureRoot(child);
            var observed = await ProcessRunner.ObserveExitAsync(child, ProcessObservationPolicy.Uninstall, token,
                control: control, settleInstallerWork: true).ConfigureAwait(false);
            var exitCode = observed.Exited ? child.ExitCode : -1;
            const int sourceMissing = unchecked((int)0x800F081F);
            const int sourceDownloadFailed = unchecked((int)0x800F0906);
            return new()
            {
                ExitCode = exitCode, HasExitCode = observed.Exited,
                Cancelled = exitCode is 1602 or 1223,
                Interrupted = !observed.Exited || observed.DelegateActive,
                Observation = new(observed.Exited ? ControlledProcessState.Exited : ControlledProcessState.Active,
                    observed.DelegateActive ? DelegatedProcessState.KnownActive : DelegatedProcessState.Possible),
                StartError = exitCode is sourceMissing or sourceDownloadFailed ? "AppHub.FeatureSourceRequired" : null,
                DurationMs = watch.ElapsedMilliseconds,
            };
        }
    }

    private async Task DownloadStirlingAsync(string path, Action<string, double?> stage, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(12));
        var uri = StirlingUri;
        stage("UpdateOperation.Downloading", null);
        for (var hop = 0; hop < 4; hop++)
        {
            using var response = await (downloadClient ?? Downloads).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } redirect)
            {
                uri = new(uri, redirect);
                if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                    uri.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected installer download redirect.");
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK ||
                response.Content.Headers.ContentLength is long length && length != StirlingLength)
                throw new InvalidDataException("Unexpected installer response.");
            await using var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            var buffer = new byte[65536];
            long total = 0;
            var last = -1;
            while (await input.ReadAsync(buffer, deadline.Token).ConfigureAwait(false) is var count && count > 0)
            {
                total += count;
                if (total > StirlingLength) throw new InvalidDataException("Installer download exceeded the approved size.");
                await output.WriteAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
                var percent = (int)(100 * total / StirlingLength);
                if (percent == last) continue;
                last = percent;
                stage("UpdateOperation.Downloading", percent);
            }
            return;
        }
        throw new InvalidDataException("Installer download did not resolve to a file.");
    }

    private static ProcessRunResult Failure(string detail) => new() { StartFailed = true, HasExitCode = false, StartError = detail };
}
