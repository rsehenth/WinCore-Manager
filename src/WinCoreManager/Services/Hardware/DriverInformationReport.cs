using System.Text;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

internal static class DriverInformationReport
{
    internal static string Render(IReadOnlyList<DriverInformationDevice> devices, bool csv)
    {
        var loc = LocalizationService.Current;
        string[] headers = [loc["Drivers.Device"], loc["DriverInfo.Category"], loc["Drivers.Manufacturer"], loc["DriverInfo.Provider"],
            loc["Drivers.Version"], loc["DriverInfo.Date"], loc["Functional.Inf"], loc["Drivers.Signature"],
            loc["DriverInfo.Signer"], loc["DriverInfo.Present"], loc["Common.Status"], loc["DriverInfo.WindowsStatus"], loc["DriverInfo.ProblemCode"]];
        var output = new StringBuilder();
        if (csv) output.AppendLine(string.Join(",", headers.Select(Cell)));
        foreach (var device in devices)
        {
            string[] values = [device.Name, device.Category ?? "", device.Manufacturer ?? "", device.Provider ?? "", device.Version ?? "",
                device.Date?.ToString("d", loc.Culture) ?? "", device.Inf ?? "", loc[device.IsSigned switch { true => "DriverInfo.Signed", false => "DriverInfo.Unsigned", _ => "DriverInfo.Unknown" }],
                device.Signer ?? "", device.PresenceText, device.StateText, device.Status ?? "", device.ProblemCode?.ToString() ?? ""];
            if (csv) output.AppendLine(string.Join(",", values.Select(Cell)));
            else
            {
                for (var i = 0; i < headers.Length; i++) output.Append(headers[i]).Append(": ").AppendLine(values[i]);
                output.AppendLine();
            }
        }
        return output.ToString();
    }

    private static string Cell(string value)
    {
        var trimmed = value.TrimStart();
        if (value.Length > 0 && (value[0] is '\t' or '\r' or '\n' || trimmed.StartsWith('=') || trimmed.StartsWith('+') || trimmed.StartsWith('-') || trimmed.StartsWith('@')))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
