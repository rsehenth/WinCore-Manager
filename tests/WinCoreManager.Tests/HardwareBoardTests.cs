using System.Buffers.Binary;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using static WinCoreManager.Tests.HardwareInventoryTests;

namespace WinCoreManager.Tests;

public sealed class HardwareBoardTests
{
    // Data in SMBIOS rows and payloads is synthetic. The PCI vendor/device/class values are published IDs.
    [Theory]
    [InlineData("  Dell  Inc. ", " Model   900 ", " A02 ", "Dell Inc.", "Model 900", "A02")]
    [InlineData("Default string.", "BaseBoard Product Name", "Rev X.0", null, null, null)]
    [InlineData("", " ", "To Be Filled By O.E.M.", null, null, null)]
    [InlineData("Vendor without a known alias", "Custom model", "1.0", "Vendor without a known alias", "Custom model", "1.0")]
    [InlineData("Microsoft Corporation", "Virtual Machine", "  ", "Microsoft Corporation", "Virtual Machine", null)]
    public void Preserves_reported_identity_and_distinguishes_board_version_from_bios(
        string maker, string model, string revision, string? expectedMaker, string? expectedModel, string? expectedRevision)
    {
        var wmi = new TestHardwareWmi();
        wmi.Add("Win32_BaseBoard", R(("Manufacturer", maker), ("Product", model), ("Version", revision)));
        wmi.Add("Win32_BIOS", R(("Manufacturer", "AMI"), ("SMBIOSBIOSVersion", "20.01"), ("ReleaseDate", "20241001000000.000000+000")));
        var raw = new TestSmbios(new(ReadingState.NoReading));

        var devices = new WindowsBoardProvider(wmi, raw).Read(default).Devices;

        Assert.Equal(expectedMaker, Field(devices[0], "Fabricante").Value);
        Assert.Equal(expectedModel, Field(devices[0], "Modelo").Value);
        Assert.Equal(expectedRevision, Field(devices[0], "Versão da placa").Value);
        Assert.Equal("20.01", Field(devices[1], "Versão do firmware").Value);
        Assert.Equal(new DateTime(2024, 10, 1), Field(devices[1], "Data do firmware").Value);
        Assert.Equal(expectedRevision is null ? 1 : 0, raw.ReadCount);
        Assert.Contains(wmi.Requests, x => x is { Class: "Win32_PnPEntity", Filter: "Present = TRUE AND PNPDeviceID LIKE 'PCI%'" });
        Assert.Single(wmi.Requests, x => x.Class == "Win32_PnPEntity");
    }

    [Theory]
    [InlineData("ThinkPad board", "REV 2.1", "REV 2.1")]
    [InlineData("Another board", "REV 2.1", null)]
    public void Fills_a_missing_revision_only_for_the_matching_board(string rawModel, string rawVersion, string? expected)
    {
        var wmi = new TestHardwareWmi();
        wmi.Add("Win32_BaseBoard", R(("Manufacturer", "Lenovo"), ("Product", "ThinkPad board")));
        wmi.Add("Win32_BIOS", R(("Manufacturer", "Lenovo"), ("SMBIOSBIOSVersion", "1.23")));
        var raw = new TestSmbios(new(ReadingState.Available, new("LENOVO", rawModel, rawVersion), new("Lenovo", "0.99", "04/10/2024")));

        var devices = new WindowsBoardProvider(wmi, raw).Read(default).Devices;

        Assert.Equal("ThinkPad board", Field(devices[0], "Modelo").Value);
        Assert.Equal(expected, Field(devices[0], "Versão da placa").Value);
        if (expected is not null) Assert.Contains("Type 2", Field(devices[0], "Versão da placa").Source);
        Assert.Equal("1.23", Field(devices[1], "Versão do firmware").Value);
        Assert.Null(Field(devices[1], "Data do firmware").Value);
    }

    [Theory]
    [InlineData(ReadingState.Error)]
    [InlineData(ReadingState.TimedOut)]
    [InlineData(ReadingState.Restricted)]
    [InlineData(ReadingState.Unsupported)]
    public void Distinguishes_enumeration_failures_and_preserves_partial_inventory(ReadingState failure)
    {
        var wmi = new TestHardwareWmi();
        wmi.Results["Win32_BaseBoard"] = new(failure, []);
        wmi.Results["Win32_PnPEntity"] = new(failure, []);
        wmi.Add("Win32_BIOS", R(("SMBIOSBIOSVersion", "1.23")));
        var raw = new TestSmbios(new(ReadingState.Available, new("OEM name", "Notebook board", null)));

        var devices = new WindowsBoardProvider(wmi, raw).Read(default).Devices;

        Assert.Equal("Notebook board", Field(devices[0], "Modelo").Value);
        Assert.Equal(ReadingState.NoReading, Field(devices[0], "Versão da placa").State);
        Assert.Equal(failure, Field(devices[0], "Chipset").State);
        Assert.Equal("1.23", Field(devices[1], "Versão do firmware").Value);
        Assert.Equal(ReadingState.NoReading, Field(devices[1], "Data do firmware").State);
    }

    [Fact]
    public void Fallback_preserves_restriction_and_reads_only_documented_smbios_fields()
    {
        var wmi = new TestHardwareWmi();
        wmi.Results["Win32_BaseBoard"] = new(ReadingState.Restricted, []);
        wmi.Results["Win32_BIOS"] = new(ReadingState.Restricted, []);
        var board = Record(2, 14, [1, 2, 3, 4], ["Fixture OEM", "Board", "REV A", "SECRET-SERIAL"], 0x0a);
        var daughter = Record(2, 14, [1, 2, 3], ["Fixture", "Daughter", "V1"], 0x08);
        var bios = Record(0, 9, [1, 2, 0, 0, 3], ["Firmware OEM", "5.02", "04/26/2024"]);
        var bytes = Table(daughter, board, bios, [127, 4, 0, 0, 0, 0]);
        var raw = WindowsSmbios.Parse(bytes);
        Assert.Equal(ReadingState.Error, WindowsSmbios.Parse(bytes.AsSpan(0, bytes.Length - 1)).State);
        Assert.Equal(ReadingState.Error, WindowsSmbios.Parse(Table([2, 20, 0, 0, 0, 0])).State);
        Assert.Null(WindowsSmbios.Parse(Table(board, board)).Board);
        Assert.Equal(new SmbiosBoard("Fixture OEM", "Board", "REV A"), raw.Board);
        Assert.Equal(new SmbiosBios("Firmware OEM", "5.02", "04/26/2024"), raw.Bios);
        var devices = new WindowsBoardProvider(wmi, new TestSmbios(raw)).Read(default).Devices;
        Assert.Equal("REV A", Field(devices[0], "Versão da placa").Value);
        Assert.Equal(new DateTime(2024, 4, 26), Field(devices[1], "Data do firmware").Value);
        Assert.Equal(ReadingState.Restricted, new WindowsBoardProvider(wmi,
            new TestSmbios(new(ReadingState.Restricted))).Read(default).State);
    }

    [Theory]
    [InlineData("8086", "7A84", "0601", "7AA3", "0C05", "Intel Z690")]
    [InlineData("8086", "7A83", "0601", "7AA3", "0C05", "Intel Q670")]
    [InlineData("8086", "7A8C", "0601", "7AA3", "0C05", "Intel HM670")]
    [InlineData("8086", "7A04", "0601", "7A23", "0C05", "Intel Z790")]
    [InlineData("8086", "5182", "0601", "51A3", "0C05", "Intel série 600 (PCH integrado ao encapsulamento)")]
    [InlineData("1022", "43F4", "0604", "43F7", "0C0330", "AMD Promontory 21 (família do chipset)")]
    [InlineData("1022", "43B4", "0604", "43B9", "0C0330", "AMD série 300 (família do chipset)")]
    [InlineData("1022", "790B", "0C05", "7901", "010601", null)] // Generic FCH functions, no discrete SKU.
    [InlineData("8086", "7000", "0601", "7113", "0680", null)] // Legacy guest-visible bridge/PnP devices.
    [InlineData("8086", "7A84", "0604", "7AA3", "0C05", null)] // Synthetic wrong class.
    [InlineData("8086", "7A84", "0601", "7A23", "0C05", null)] // Synthetic mismatched companion.
    public void Chipset_requires_corroborating_present_pci_functions(
        string vendor, string first, string firstClass, string second, string secondClass, string? expected)
    {
        var result = WindowsChipset.Identify(new(ReadingState.Available, [Pci(vendor, first, firstClass), Pci(vendor, second, secondClass)]));
        Assert.Equal(expected, result.Name);
        Assert.Equal(expected is null ? ReadingState.NoReading : ReadingState.Available, result.State);
    }

    [Fact]
    public void Chipset_rejects_ambiguous_phantom_and_truncated_results()
    {
        var z690 = Pci("8086", "7A84", "0601");
        var b660 = Pci("8086", "7A86", "0601");
        var smbus = Pci("8086", "7AA3", "0C05");
        var ambiguous = WindowsChipset.Identify(new(ReadingState.Available, [z690, b660, smbus]));
        Assert.Equal(LocalizationService.Source("Hardware.ChipsetAmbiguous"), ambiguous.Detail);
        Assert.Null(ambiguous.Name);
        Assert.Null(WindowsChipset.Identify(new(ReadingState.Available, [z690])).Name);
        Assert.Null(WindowsChipset.Identify(new(ReadingState.Available, [z690, Pci("8086", "7AA3", "0C05", false)])).Name);
        Assert.Null(WindowsChipset.Identify(new(ReadingState.Available, [z690, smbus], Truncated: true)).Name);
        Assert.Equal("Intel Z690", WindowsChipset.Identify(new(ReadingState.Available, [z690, z690, smbus])).Name);
    }

    private static WmiRow Pci(string vendor, string device, string @class, bool present = true) =>
        R(("PNPDeviceID", $@"PCI\VEN_{vendor}&DEV_{device}\SYNTHETIC-INSTANCE"),
            ("CompatibleID", new[] { $@"PCI\CC_{@class}" }), ("Present", present));

    private static byte[] Record(byte type, byte size, byte[] indexes, string[] strings, byte boardType = 0)
    {
        var bytes = new byte[size];
        bytes[0] = type;
        bytes[1] = size;
        indexes.CopyTo(bytes, 4);
        if (type == 2) bytes[13] = boardType;
        return [..bytes, ..Encoding.UTF8.GetBytes(string.Join('\0', strings) + "\0\0")];
    }

    private static byte[] Table(params byte[][] records)
    {
        byte[] bytes = [..new byte[8], ..records.SelectMany(record => record)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        return bytes;
    }
}

internal sealed class TestSmbios(SmbiosReading reading) : ISmbiosReader
{
    internal int ReadCount { get; private set; }
    public SmbiosReading Read()
    {
        ReadCount++;
        return reading;
    }
}
