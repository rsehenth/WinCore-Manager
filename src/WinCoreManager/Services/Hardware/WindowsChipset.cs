using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

internal static class WindowsChipset
{
    private const string Source = "Windows Plug and Play · PCI";
    private const uint Intel = 0x8086, Amd = 0x1022;
    private const string Isa = "0601", SmBus = "0C05", PciBridge = "0604", Xhci = "0C0330";

    // Intel datasheets 648364 (600), 743835 (700) and 691222 (600 on-package).
    // A SKU needs its D31:F0 eSPI ID and the corresponding D31:F4 SMBus ID.
    private static readonly (uint Espi, uint Companion, string Name)[] IntelPch =
    [
        (0x7A83, 0x7AA3, "Intel Q670"), (0x7A84, 0x7AA3, "Intel Z690"),
        (0x7A85, 0x7AA3, "Intel H670"), (0x7A86, 0x7AA3, "Intel B660"),
        (0x7A87, 0x7AA3, "Intel H610"), (0x7A88, 0x7AA3, "Intel W680"),
        (0x7A8C, 0x7AA3, "Intel HM670"), (0x7A8D, 0x7AA3, "Intel WM690"),
        (0x7A04, 0x7A23, "Intel Z790"), (0x7A05, 0x7A23, "Intel H770"),
        (0x7A06, 0x7A23, "Intel B760"), (0x7A8A, 0x7A23, "Intel W790"),
        (0x7A0C, 0x7A23, "Intel HM770"), (0x7A0D, 0x7A23, "Intel WM790"),
        (0x7A13, 0x7A23, "Intel C266"), (0x7A14, 0x7A23, "Intel C262"),
        (0x5182, 0x51A3, "Intel 600 Series PCH (on-package)")
    ];

    internal static (string? Name, ReadingState State, string Detail) Identify(WmiResult result)
    {
        if (result.State is not (ReadingState.Available or ReadingState.NoReading))
            return (null, result.State, Source);
        if (result.Truncated)
            return (null, ReadingState.NoReading, LocalizationService.Source("Hardware.ChipsetPartial"));

        var devices = result.Rows
            .Where(row => row.Flag("Present") == true)
            .Select(row => (Pci: PciModel.Parse(row.Get("PNPDeviceID") as string), Classes: row.Get("CompatibleID") as string[]))
            .Where(row => row.Pci is not null && row.Classes is not null)
            .SelectMany(row => row.Classes!
                .Where(id => id.StartsWith(@"PCI\CC_", StringComparison.OrdinalIgnoreCase))
                .Select(id => (row.Pci!.Value.Vendor, row.Pci.Value.Device, Class: id[7..].ToUpperInvariant())))
            .ToHashSet();

        bool Has(uint vendor, uint device, string @class) => devices.Contains((vendor, device, @class));

        var intel = IntelPch.Where(part => Has(Intel, part.Espi, Isa)).ToArray();
        // Promontory functions identify silicon families. The same die can be used across retail SKUs.
        var promontory21 = Has(Amd, 0x43F4, PciBridge) &&
            (Has(Amd, 0x43F7, Xhci) || Has(Amd, 0x43F9, Xhci) || Has(Amd, 0x43FA, Xhci));
        var series300 = Has(Amd, 0x43B4, PciBridge) && Has(Amd, 0x43B9, Xhci);
        if (intel.Length + (promontory21 ? 1 : 0) + (series300 ? 1 : 0) > 1)
            return (null, ReadingState.NoReading, LocalizationService.Source("Hardware.ChipsetAmbiguous"));
        if (intel is [var part] && Has(Intel, part.Companion, SmBus))
        {
            var name = part.Espi == 0x5182 ? LocalizationService.Source("Hardware.ChipsetIntelOnPackage") : part.Name;
            return (name, ReadingState.Available, Source);
        }
        if (promontory21 || series300)
        {
            var name = LocalizationService.Source(promontory21 ? "Hardware.ChipsetAmdPromontory21" : "Hardware.ChipsetAmd300");
            return (name, ReadingState.Available, Source);
        }
        return (null, ReadingState.NoReading, LocalizationService.Source("Hardware.ChipsetUnidentified"));
    }
}
