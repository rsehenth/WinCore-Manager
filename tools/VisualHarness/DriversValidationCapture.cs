using System.IO;
using System.Text.Json;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    // The same first-open coordinator and SetupAPI/WUA providers used by the app, without installation access.
    private static int ProbeDriversValidation(string path)
    {
        Directory.CreateDirectory(path);
        return RunDriverProbeAsync(path).GetAwaiter().GetResult();
    }

    private static async Task<int> RunDriverProbeAsync(string path)
    {
        var model = new DriversViewModel(new DriverUpdateService(new WindowsDriverPlatform(), ""));
        model.Open();
        await Task.WhenAll(model.ReadInventoryCommand.ExecutionTask!, model.SearchUpdatesCommand.ExecuteAsync(null));
        var report = new
        {
            model.InventoryRead, model.InventoryFailed, model.Error,
            PresentDevices = model.Installed.Count(driver => driver.Present),
            InstalledDriverRows = model.Installed.Count(driver => driver.Inf.Length != 0),
            OemInfCount = model.Installed.Select(driver => driver.Inf).Where(DriverUpdateService.IsExportableInf)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            Partial = model.Search?.Partial, RestartPending = model.Search?.RestartPending,
            OfficialWindowsUpdate = model.Search?.OfficialWindowsUpdate,
            Offers = model.Presentation.Updates.Select(row => new
            {
                row.Candidate.Title, row.Candidate.HardwareId, row.Candidate.Optional, row.AvailableVersion,
                WindowsRestriction = row.Candidate.Restriction?.ToString(),
                row.InstalledVersion, row.CanSelect, row.SelectionReason,
                Restriction = model.InventoryRead ? DriverUpdateService.EligibilityRestriction(row.Candidate, model.Installed) : null,
                PresentMatches = model.Installed.Count(device => DriverUpdateService.Matches(row.Candidate, device)),
            }).ToArray(),
        };
        var file = Path.Combine(path, "drivers-validation.json");
        File.WriteAllText(file, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"SetupAPI devices: {report.PresentDevices}; installed driver rows: {report.InstalledDriverRows}; offers: {report.Offers.Length}.");
        Console.WriteLine($"Evidence: {file}");
        return report.InventoryRead && model.Search is not null ? 0 : 1;
    }
}
