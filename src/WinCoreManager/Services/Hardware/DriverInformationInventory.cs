// Inventory association adapted from StellarHub stellarhub/engine/drivers.py (present_devices, _devices_for).
// Copyright Esteban Arosemena and StellarHub contributors. GPL-3.0-only.
using System.Management;
using WinCoreManager.Services.Functional;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

// Device instance IDs are used only to correlate local records and never appear in reports.
public sealed record DriverInformationDevice(string Name, string? Category, string? Manufacturer, bool Present,
    string? Status, uint? ProblemCode, string? Provider, string? Version, DateTime? Date, string? Inf,
    bool? IsSigned, string? Signer)
{
    public override string ToString() => Name;
    public bool MissingDriver => Present && ProblemCode == 28;
    public bool HasProblem => Present && ProblemCode is > 0 and not 22;
    public string SignatureText => LocalizationService.Current[IsSigned switch { true => "DriverInfo.Signed", false => "DriverInfo.Unsigned", _ => "DriverInfo.Unknown" }];
    public string PresenceText => LocalizationService.Current[Present ? "DriverInfo.Yes" : "DriverInfo.No"];
    public string StateText => LocalizationService.Current[!Present ? "DriverInfo.Absent" : ProblemCode switch
    {
        28 => "DriverInfo.Missing", 22 => "DriverInfo.Disabled", 0 => "DriverInfo.Working", null => "DriverInfo.Unknown", _ => "DriverInfo.Problems"
    }];
}

internal sealed record DriverInformationResult(IReadOnlyList<DriverInformationDevice> Devices, bool Partial);
internal sealed record DriverEntity(string? Manufacturer, string? Status, uint? ProblemCode, string? Category);
internal sealed record DriverBinding(string? Provider, string? Version, DateTime? Date, string? Inf, bool? IsSigned, string? Signer);

internal static class DriverInformationInventory
{
    internal static Task<DriverInformationResult> ReadAsync(CancellationToken token) => Task.Run(() => Read(token), token);

    internal static DriverInformationResult Join(IReadOnlyDictionary<string, DriverSetupApi.Device> devices,
        IReadOnlyDictionary<string, DriverEntity> entities, IReadOnlyDictionary<string, DriverBinding> drivers, bool partial,
        CancellationToken token)
    {
        var result = new List<DriverInformationDevice>(devices.Count);
        foreach (var (id, device) in devices)
        {
            token.ThrowIfCancellationRequested();
            entities.TryGetValue(id, out var entity);
            drivers.TryGetValue(id, out var driver);
            var name = string.Equals(device.Name, id, StringComparison.OrdinalIgnoreCase) ? "" : device.Name;
            result.Add(new(name, entity?.Category ?? device.DeviceClass, entity?.Manufacturer, device.Present,
                entity?.Status, entity?.ProblemCode, driver?.Provider, driver?.Version, driver?.Date, driver?.Inf,
                driver?.IsSigned, driver?.Signer));
        }
        return new(result, partial);
    }

    private static DriverInformationResult Read(CancellationToken token)
    {
        var devices = DriverSetupApi.Read(token);
        var entities = new Dictionary<string, DriverEntity>(StringComparer.OrdinalIgnoreCase);
        var drivers = new Dictionary<string, DriverBinding>(StringComparer.OrdinalIgnoreCase);
        var ambiguousEntities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ambiguousDrivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var partial = false;
        if (!TryRead("hardware.drivers.entities", () =>
        {
            Query("SELECT DeviceID, Manufacturer, Status, ConfigManagerErrorCode, PNPClass FROM Win32_PnPEntity", token, row =>
            {
                if (row["DeviceID"] is string id && id.Length > 0)
                {
                    var entity = new DriverEntity(row["Manufacturer"] as string, row["Status"] as string,
                        row["ConfigManagerErrorCode"] as uint?, row["PNPClass"] as string);
                    AddUnique(entities, ambiguousEntities, id, entity);
                }
            });
        })) partial = true;
        if (!TryRead("hardware.drivers.bindings", () =>
        {
            Query("SELECT DeviceID, DriverProviderName, DriverVersion, DriverDate, InfName, IsSigned, Signer FROM Win32_PnPSignedDriver", token, row =>
            {
                if (row["DeviceID"] is not string id || id.Length == 0) return;
                DateTime? date = null;
                try { if (row["DriverDate"] is string value) date = ManagementDateTimeConverter.ToDateTime(value); }
                catch (ArgumentException) { }
                var binding = new DriverBinding(row["DriverProviderName"] as string, row["DriverVersion"] as string, date,
                    row["InfName"] as string, row["IsSigned"] as bool?, row["Signer"] as string);
                AddUnique(drivers, ambiguousDrivers, id, binding);
            });
        })) partial = true;
        return Join(devices, entities, drivers, partial || ambiguousEntities.Count > 0 || ambiguousDrivers.Count > 0, token);
    }

    internal static bool TryRead(string operation, Action read)
    {
        try { read(); return true; }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            DiagnosticTrace.Operation(operation, ex, "driver inventory information unavailable");
            return false;
        }
    }

    private static void AddUnique<T>(Dictionary<string, T> rows, HashSet<string> ambiguous, string id, T value)
    {
        if (ambiguous.Contains(id)) return;
        if (rows.TryGetValue(id, out var existing) && !EqualityComparer<T>.Default.Equals(existing, value))
        {
            rows.Remove(id);
            ambiguous.Add(id);
            return;
        }
        rows[id] = value;
    }

    private static void Query(string sql, CancellationToken token, Action<ManagementBaseObject> accept)
    {
        using var query = new ManagementObjectSearcher(sql) { Options = { ReturnImmediately = true, Timeout = TimeSpan.FromSeconds(15) } };
        using var rows = query.Get();
        foreach (ManagementBaseObject row in rows)
        {
            using (row) { token.ThrowIfCancellationRequested(); accept(row); }
        }
    }
}
