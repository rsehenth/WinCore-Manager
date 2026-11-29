using System.Runtime.InteropServices;
using System.Security.Principal;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCoreManager.Services.Startup;

namespace WinCore.SensorSetup;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (!AdvancedSetupPolicy.AdministrativeEnabled) return (int)SensorSetupExit.GateClosed;
        if (!SensorServiceLayout.RestrictNativeLibrarySearch(installed: false)) return (int)SensorSetupExit.Failed;
        if (args is not [{ } verb, { } requestedSid] ||
            ParseOperation(verb) is not { } operation ||
            !SensorServiceLayout.IsExpectedAccountSid(requestedSid, out var user))
            return (int)SensorSetupExit.InvalidRequest;

        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            return (int)SensorSetupExit.ElevationRequired;

        try
        {
            var assembly = typeof(Program).Assembly;
            var signer = SensorServiceLayout.ReadPin(assembly, "WinCoreSensorSetupSignerSha256");
            var pins = SensorServiceLayout.ReadPayloadPins(assembly);
            if (Environment.ProcessPath is not { } image || Path.GetFileName(image) != SensorServiceLayout.SetupExecutable ||
                signer is null || pins.Count != SensorServiceLayout.Files.Count ||
                !StartupSignature.IsSignedBy(image, signer))
                return (int)SensorSetupExit.Untrusted;

            if (user != identity.User && !ConfirmOtherAccount(user!, operation))
                return (int)SensorSetupExit.Cancelled;

            var source = Path.Combine(Path.GetDirectoryName(image)!, SensorServiceLayout.PayloadDirectory);
            using var installation = new WindowsSensorInstallation(source, pins);
            var result = SensorSetupExit.Failed;
            var detail = 0;
            try { result = new InstallTransaction(installation, Version.Parse(SensorProtocol.HostVersion)).Run(operation, user!); }
            catch (UnauthorizedAccessException e) { result = SensorSetupExit.Untrusted; detail = e.HResult; }
            catch (Exception e) when (SensorServiceLayout.IsExpectedWindowsError(e) || e is TimeoutException) { detail = e.HResult; }

            installation.Log(operation, user!, result, detail);
            return (int)result;
        }
        catch (Exception e) when (SensorServiceLayout.IsExpectedWindowsError(e) || e is IdentityNotMappedException)
        {
            return (int)SensorSetupExit.Failed;
        }
    }

    private static SetupOperation? ParseOperation(string word) => word switch
    {
        "install" => SetupOperation.Install,
        "repair" => SetupOperation.Repair,
        "remove" => SetupOperation.Remove,
        _ => null
    };

    private static bool ConfirmOtherAccount(SecurityIdentifier user, SetupOperation operation)
    {
        var account = user.Translate(typeof(NTAccount)).Value;
        var portuguese = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt";
        var removing = operation == SetupOperation.Remove;
        var message = portuguese
            ? $"{(removing ? "Remover" : "Configurar")} o SensorHost do WinCore Manager para a conta {account}?\n{user.Value}"
            : $"{(removing ? "Remove" : "Set up")} WinCore Manager SensorHost for {account}?\n{user.Value}";
        return MessageBoxW(0, message, "WinCore Manager", 0x00000124) == 6; // Yes/No, question, No by default.
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}
