using System.Globalization;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

internal sealed class WindowsBoardProvider(IHardwareWmi wmi, ISmbiosReader smbios) : IBoardProvider
{
    private const string BoardWmi = "WMI Win32_BaseBoard · SMBIOS";
    private const string BiosWmi = "WMI Win32_BIOS · SMBIOS";
    private const string BoardSmbios = "Windows GetSystemFirmwareTable · SMBIOS Type 2";
    private const string BiosSmbios = "Windows GetSystemFirmwareTable · SMBIOS Type 0";
    private static readonly string[] BiosDateFormats = ["M/d/yyyy", "M/d/yy"];

    private static readonly HashSet<string> OemPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Base Board", "Base Board Version", "BaseBoard Version", "BaseBoard Product Name", "BaseBoard Manufacturer",
        "Motherboard", "Mainboard", "System Version", "System Board", "System Board Version", "Not Applicable",
        "Not Defined", "Undefined", "Not Provided", "No Version", "BIOS Version", "Default", "x.x", "Rev X.0", "Rev X.X"
    };

    public HardwareSection Read(CancellationToken token)
    {
        var time = DateTimeOffset.Now;
        var boards = wmi.Read(HardwareWmi.Cim, "Win32_BaseBoard", "Manufacturer,Product,Version", token);
        var firmwares = wmi.Read(HardwareWmi.Cim, "Win32_BIOS", "Manufacturer,SMBIOSBIOSVersion,ReleaseDate", token);
        var pci = wmi.Read(HardwareWmi.Cim, "Win32_PnPEntity", "PNPDeviceID,CompatibleID,Present", token,
            "Present = TRUE AND PNPDeviceID LIKE 'PCI%'");
        token.ThrowIfCancellationRequested();

        var boardRows = boards.Rows.Select(row => new SmbiosBoard(Clean(row.Get("Manufacturer") as string),
            Clean(row.Get("Product") as string), Clean(row.Get("Version") as string))).ToArray();
        var biosRows = firmwares.Rows.Select(row => new SmbiosBios(Clean(row.Get("Manufacturer") as string),
            Clean(row.Get("SMBIOSBIOSVersion") as string), row.Get("ReleaseDate") as string)).ToArray();
        var fallback = NeedsSmbios(boardRows, biosRows) ? smbios.Read() : new SmbiosReading(ReadingState.NoReading);
        var rawBoard = fallback.Board is { } board
            ? new SmbiosBoard(Clean(board.Manufacturer), Clean(board.Model), Clean(board.Version)) : null;
        var rawBios = fallback.Bios is { } bios ? new SmbiosBios(Clean(bios.Manufacturer), Clean(bios.Version), bios.Date) : null;
        var chipset = WindowsChipset.Identify(pci);
        var devices = new List<HardwareDevice>();

        var hasRawBoard = rawBoard is { Manufacturer: not null } or { Model: not null } or { Version: not null };
        var hasRawBios = rawBios is { Manufacturer: not null } or { Version: not null } || RawDate(rawBios?.Date) is not null;
        if (boardRows.Length == 0 && (hasRawBoard || chipset.Name is not null || biosRows.Length > 0 || hasRawBios))
            boardRows = [new(null, null, null)];
        if (biosRows.Length == 0 && (hasRawBios || boardRows.Length > 0))
            biosRows = [new(null, null, null)];

        foreach (var row in boardRows)
        {
            var raw = boardRows.Length == 1 && rawBoard is not null &&
                SameDevice(row.Manufacturer, row.Model, rawBoard.Manufacturer, rawBoard.Model) ? rawBoard : null;
            var model = row.Model ?? raw?.Model;
            var device = new InventoryDevice($"board/{devices.Count}", HardwareKind.Board,
                model ?? LocalizationService.Source("Message.MotherboardModelUnavailable"), time, model is null);
            var absent = Absent(boards.State, fallback.State, rawBoard is not null);
            Add(device, "Message.Manufacturer", row.Manufacturer, raw?.Manufacturer, BoardWmi, BoardSmbios, absent);
            Add(device, "Message.Model", row.Model, raw?.Model, BoardWmi, BoardSmbios, absent);
            Add(device, "Message.BoardVersion", row.Version, raw?.Version, BoardWmi, BoardSmbios, absent);
            if (boardRows.Length == 1)
                device.Add(LocalizationService.Source("Message.Chipset"), chipset.Name, chipset.Detail,
                    absent: chipset.State, localizeValue: true);
            else
                device.Add(LocalizationService.Source("Message.Chipset"), null, LocalizationService.Source("Hardware.ChipsetAmbiguous"));
            devices.Add(device.Build());
        }

        foreach (var row in biosRows)
        {
            var raw = biosRows.Length == 1 && rawBios is not null &&
                SameDevice(row.Manufacturer, row.Version, rawBios.Manufacturer, rawBios.Version) ? rawBios : null;
            var device = new InventoryDevice($"firmware/{devices.Count}", HardwareKind.Board, "Firmware BIOS/UEFI", time);
            var absent = Absent(firmwares.State, fallback.State, rawBios is not null);
            Add(device, "Message.Manufacturer", row.Manufacturer, raw?.Manufacturer, BiosWmi, BiosSmbios, absent);
            Add(device, "Message.FirmwareVersion", row.Version, raw?.Version, BiosWmi, BiosSmbios, absent);
            Add(device, "Message.FirmwareDate", CimDate(row.Date), RawDate(raw?.Date), BiosWmi, BiosSmbios, absent);
            devices.Add(device.Build());
        }

        return InventoryText.Section(LocalizationService.Source("Message.MotherboardAndFirmware"), devices,
            Absent(boards.State, fallback.State, rawBoard is not null));
    }

    private static bool NeedsSmbios(SmbiosBoard[] boards, SmbiosBios[] bios) =>
        boards.Length == 0 || boards is [{ Manufacturer: null } or { Model: null } or { Version: null }] ||
        bios.Length == 0 || bios is [{ Manufacturer: null } or { Version: null }] ||
        bios is [var firmware] && CimDate(firmware.Date) is null;

    private static string? Clean(string? value)
    {
        var text = InventoryText.Clean(value);
        if (text is null) return null;
        var comparison = text.TrimEnd('.');
        return OemPlaceholders.Contains(comparison) ||
            comparison.Length != text.Length && InventoryText.Clean(comparison) is null ? null : text;
    }

    // Never fill a gap from a different board or firmware identity.
    private static bool SameDevice(string? first, string? second, string? rawFirst, string? rawSecond)
    {
        var firstMatches = Same(first, rawFirst);
        var secondMatches = Same(second, rawSecond);
        return (first is null || rawFirst is null || firstMatches) &&
            (second is null || rawSecond is null || secondMatches) &&
            (firstMatches || secondMatches || first is null && second is null);
    }

    private static bool Same(string? first, string? second) =>
        first is not null && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static ReadingState Absent(ReadingState primary, ReadingState fallback, bool fallbackRead) => primary switch
    {
        ReadingState.TimedOut or ReadingState.Restricted or ReadingState.Error =>
            fallbackRead ? ReadingState.NoReading : primary,
        _ => fallback is ReadingState.Available or ReadingState.Unsupported ? ReadingState.NoReading : fallback
    };

    private static void Add(InventoryDevice device, string label, object? primary, object? fallback,
        string primarySource, string fallbackSource, ReadingState absent) =>
        device.Add(LocalizationService.Source(label), primary ?? fallback,
            primary is null && fallback is not null ? fallbackSource : primarySource, absent: absent);

    // CIM reports the SMBIOS calendar date at midnight UTC. Converting to local time can show the previous day.
    private static DateTime? CimDate(string? value) =>
        value is { Length: 25 } && DateTime.TryParseExact(value.AsSpan(0, 8), "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? ValidDate(date) : null;

    private static DateTime? RawDate(string? value) =>
        DateTime.TryParseExact(value, BiosDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? ValidDate(date) : null;

    private static DateTime? ValidDate(DateTime date) =>
        date.Year >= 1980 && date <= DateTime.Today.AddDays(1) ? date : null;
}
