using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using WinCoreManager.Localization;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Services.Hardware;

internal sealed record HardwareReportTarget(string Path, bool Overwrite);

internal static partial class HardwareReport
{
    private sealed record Section(string Title, HardwareKind Kind, string[] Fields, string? Item = null);

    private static readonly Dictionary<string, Section> AllowedSections = new Section[]
    {
        new("Message.OperatingSystem", HardwareKind.Windows,
            ["Message.Name", "Message.Edition", "Message.Version", "Message.Build", "Message.SystemArchitecture",
                "Message.ProcessorArchitecture", "Message.BootMode", "Secure Boot"]),
        new("Message.Processor", HardwareKind.Cpu,
            ["Message.Manufacturer", "Message.Model", "Message.CpuArchitecture", "Message.PhysicalCores",
                "Message.LogicalProcessors", "Message.ReportedBaseClock", "Cache L2", "Cache L3"], "Hardware.ReportCpu"),
        new("Hardware.Motherboard", HardwareKind.Board,
            ["Message.Manufacturer", "Message.Model", "Message.BoardVersion", "Message.Chipset"]),
        new("Hardware.Firmware", HardwareKind.Board,
            ["Message.Manufacturer", "Message.FirmwareVersion", "Message.FirmwareDate"]),
        new("Message.GraphicsCard", HardwareKind.Gpu,
            ["Message.Manufacturer", "Message.Model", "Message.DedicatedVideoMemory",
                "Message.TotalMemoryReportedByNVIDIA", "Hardware.ReportDriver"], "Hardware.ReportGpu"),
        new("Message.MemoryRAM", HardwareKind.Ram,
            ["Message.TotalInstalled", "Message.TotalUsable", "Message.ModulesDetected", "Message.ReportedTypes"]),
        new("Message.Storage", HardwareKind.Disk,
            ["Message.Manufacturer", "Message.Model", "Message.Capacity", "Message.Type", "Hardware.ReportInterface",
                "Hardware.ReportDriveFirmware"], "Hardware.ReportDrive"),
        new("Message.Displays", HardwareKind.Display,
            ["Message.ManufacturerCode", "Message.DesktopResolution", "Message.RefreshRate"], "Hardware.ReportDisplay")
    }.ToDictionary(section => LocalizationService.Source(section.Title), StringComparer.Ordinal);

    private static readonly string[] ModuleFields =
        ["Message.Manufacturer", "Message.ModelPartNumber", "Message.Capacity", "Message.Type", "Message.ConfiguredSpeed"];
    private static readonly string Version = UpdateVersion.FromAssembly(typeof(HardwareReport).Assembly).ToString();

    internal static string Render(IReadOnlyList<HardwareSection> sections, CultureInfo culture)
    {
        var report = new StringBuilder();
        report.AppendLine(Resources("Hardware.ReportTitle", culture));
        report.AppendLine(string.Format(culture, Resources("Hardware.ReportVersion", culture), Version));
        report.AppendLine(Resources("Hardware.ReportUnits", culture));
        foreach (var section in sections)
        {
            if (!AllowedSections.TryGetValue(section.Title, out var schema)) continue;
            report.AppendLine();
            report.AppendLine(Resources(schema.Title, culture));
            var devices = section.Devices.Where(device => device.Kind == schema.Kind).ToArray();
            if (devices.Length == 0)
            {
                report.AppendLine("  " + PresentationText.Translate(HardwareReading.StateLabel(
                    section.State == ReadingState.Available ? ReadingState.NoReading : section.State), culture));
                continue;
            }

            for (var index = 0; index < devices.Length; index++)
            {
                var device = devices[index];
                if (schema.Item is { } item) AppendItem(report, item, index + 1, culture);
                AppendFields(report, device, schema.Fields, culture);
                if (schema.Kind != HardwareKind.Ram || device.Children is not { } children) continue;
                var moduleNumber = 0;
                foreach (var module in children.Where(child => child.Kind == HardwareKind.Ram))
                {
                    AppendItem(report, "Message.Module0", ++moduleNumber, culture);
                    AppendFields(report, module, ModuleFields, culture);
                }
            }
        }
        return report.ToString();
    }

    private static void AppendItem(StringBuilder report, string key, int number, CultureInfo culture) =>
        report.Append("  ").AppendLine(string.Format(culture, Resources(key, culture), number));

    private static void AppendFields(StringBuilder report, HardwareDevice device, string[] fields, CultureInfo culture)
    {
        foreach (var key in fields)
        {
            var label = LocalizationService.Source(key);
            var reading = device.Fields.FirstOrDefault(field => field.Label == label);
            if (reading is null && key == "Message.TotalMemoryReportedByNVIDIA") continue;
            var value = reading?.State switch
            {
                ReadingState.Available when reading.Value is not null && SafeValue(reading.Value, key) =>
                    (reading with { DisplayOverride = null }).Render(culture),
                ReadingState.Available or null =>
                    PresentationText.Translate(HardwareReading.StateLabel(ReadingState.NoReading), culture),
                _ => PresentationText.Translate(HardwareReading.StateLabel(reading.State), culture)
            };
            report.Append("    ").Append(Resources(key, culture)).Append(": ").AppendLine(value);
        }
    }

    private static string Resources(string key, CultureInfo culture) =>
        LocalizationService.Resources.GetString(key, culture) ?? key;

    private static bool SafeValue(object value, string key) => value switch
    {
        string text => text.Length is > 0 and <= 512 && !string.IsNullOrWhiteSpace(text) &&
            !text.Any(char.IsControl) && !text.Contains('\\') && !text.Contains("://", StringComparison.Ordinal) &&
            !text.TrimStart().StartsWith('/') && !text.Contains(":/", StringComparison.Ordinal) &&
            (!Identifier().IsMatch(text) || IsDottedVersion(text, key)),
        DateTime or bool or byte or ushort or uint or ulong or short or int or long or double or decimal => true,
        _ => false
    };

    private static bool IsDottedVersion(string text, string key) =>
        key is "Message.Version" or "Message.FirmwareVersion" or "Hardware.ReportDriveFirmware" or "Hardware.ReportDriver" &&
        System.Version.TryParse(text, out _);

    // Hardware names are external strings. Exclude obvious addresses and UUID-shaped identifiers in allowed labels.
    [GeneratedRegex(@"\b(?:[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}|[0-9a-f]{2}(?:[:-][0-9a-f]{2}){5}|[a-z0-9]{5}(?:-[a-z0-9]{5}){4})\b|(?<![\w.])(?:[0-9]{1,3}\.){3}[0-9]{1,3}(?![\w.])|::|(?:[0-9a-f]{1,4}:){3}|\b(?:serial(?: number)?|s/n|uuid|mac|token|password|api key|product key)\s*[:=]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();

    internal static async Task SaveAsync(HardwareReportTarget target, string text)
    {
        var path = Path.GetFullPath(target.Path);
        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(directory, $".wincore-hardware-{Guid.NewGuid():N}.tmp");
        var ownsTemporary = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                ownsTemporary = true;
                await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                await writer.WriteAsync(text);
            }
            File.Move(temporary, path, target.Overwrite);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
            {
                try { File.Delete(temporary); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
