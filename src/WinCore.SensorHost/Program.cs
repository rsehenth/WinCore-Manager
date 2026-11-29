using WinCore.SensorClient;
using WinCore.SensorContracts;

namespace WinCore.SensorHost;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0) return (int)SensorSetupExit.ElevationRequired;
        if (args is not [SensorServiceLayout.ServiceArgument]) return (int)SensorSetupExit.InvalidRequest;
        if (!AdvancedSetupPolicy.AdministrativeEnabled) return (int)SensorSetupExit.GateClosed;
        return SensorServiceLayout.RestrictNativeLibrarySearch(installed: true) ? SensorWindowsService.Run() : (int)SensorSetupExit.Failed;
    }
}
