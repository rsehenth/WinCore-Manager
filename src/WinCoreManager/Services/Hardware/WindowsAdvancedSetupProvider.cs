using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Hardware;

internal sealed class CandidateAdvancedSetupProvider : IAdvancedSetupProvider
{
    internal static bool AdministrativeInstallationEnabled => AdvancedSetupPolicy.AdministrativeEnabled;
    internal static string? ExpectedSetupDigest =>
        SensorServiceLayout.ReadPin(typeof(CandidateAdvancedSetupProvider).Assembly, "WinCoreSensorSetupSha256");
    private static string? ExpectedSigner => SensorServiceLayout.ReadPin(
        typeof(CandidateAdvancedSetupProvider).Assembly, "WinCoreSensorSetupSignerSha256");

    public bool CanConfigure => AdministrativeInstallationEnabled && !Environment.IsPrivilegedProcess &&
        ExpectedSigner is not null && ExpectedSetupDigest is not null &&
        WindowsAdvancedSensorEndpoint.ExpectedDigests.Count == SensorServiceLayout.Files.Count;

    public Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!AdministrativeInstallationEnabled)
            return Task.FromResult(action == AdvancedAction.Disable ? AdvancedSetupResult.Deferred : AdvancedSetupResult.Prepared);

        return Task.Run(() => ApplyWindowsAsync(action, token), token);
    }

    private static async Task<AdvancedSetupResult> ApplyWindowsAsync(AdvancedAction action, CancellationToken token)
    {
        var verb = action switch
        {
            AdvancedAction.Prepare => "install",
            AdvancedAction.Repair => "repair",
            AdvancedAction.Disable => "remove",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        // Refuse before UAC: an installed service could not start without the runtime. Removal needs no runtime.
        if (action != AdvancedAction.Disable && !SensorServiceLayout.IsHostRuntimeInstalled())
            return AdvancedSetupResult.RuntimeMissing;

        var signer = ExpectedSigner;
        var digest = ExpectedSetupDigest;
        if (Environment.IsPrivilegedProcess || signer is null || digest is null) return AdvancedSetupResult.Untrusted;

        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (!SensorServiceLayout.IsExpectedAccountSid(identity.User?.Value ?? "", out var user))
            return AdvancedSetupResult.Untrusted;

        var image = Path.Combine(AppContext.BaseDirectory, SensorServiceLayout.SetupExecutable);
        using var binary = SensorPackageFile.Open(image);
        if (!SensorServiceLayout.HashMatches(binary.Stream, digest) || !StartupSignature.IsSignedBy(image, signer))
            return AdvancedSetupResult.Untrusted;

        var launch = new ProcessStartInfo
        {
            FileName = image,
            WorkingDirectory = Environment.SystemDirectory,
            Verb = "runas",
            UseShellExecute = true
        };
        launch.ArgumentList.Add(verb);
        launch.ArgumentList.Add(user!.Value);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(launch) ?? throw new Win32Exception("Unable to start SensorHost setup.");
        // The helper owns the transaction after UAC. Wait for its recorded result.
        await process.WaitForExitAsync().ConfigureAwait(false);
        return (SensorSetupExit)process.ExitCode switch
        {
            SensorSetupExit.Applied => AdvancedSetupResult.Applied,
            SensorSetupExit.Cancelled => AdvancedSetupResult.Cancelled,
            SensorSetupExit.Incompatible => AdvancedSetupResult.Incompatible,
            SensorSetupExit.Untrusted => AdvancedSetupResult.Untrusted,
            _ => AdvancedSetupResult.Failed
        };
    }
}
