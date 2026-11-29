namespace WinCore.SensorContracts;

public static class AdvancedSetupPolicy
{
    // This build-time gate is shared by the UI, service and elevated helper. There is no runtime override.
    public static bool AdministrativeEnabled { get; } =
#if WINCORE_SENSOR_ADMINISTRATION_HOMOLOGATED
        true;
#else
        false;
#endif
}

public enum SensorSetupExit
{
    Applied = 0,
    InvalidRequest = 2,
    ElevationRequired = 3,
    Failed = 4,
    Untrusted = 5,
    Cancelled = 6,
    Incompatible = 7,
    GateClosed = 20
}
