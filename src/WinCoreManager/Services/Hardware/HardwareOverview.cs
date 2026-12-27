using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

/// <summary>One line of the overview. Text is in the source culture and translated at presentation, like every other inventory string.</summary>
public sealed record HardwareOverviewItem(string Primary, string? Secondary = null, bool Available = true)
{
    // What a screen reader says for this card.
    public override string ToString() => PresentationText.Translate(Secondary is null ? Primary : $"{Primary}, {Secondary}", LocalizationService.Current.Culture);
}

/// <summary>Title is the source-culture section title, so the existing icon and translation paths apply.</summary>
public sealed record HardwareOverviewCategory(string Title, IReadOnlyList<HardwareOverviewItem> Items)
{
    public override string ToString() => PresentationText.Translate(Title, LocalizationService.Current.Culture);
}

/// <summary>
/// Compact projection of the inventory sections already read for the detailed views. It performs no query of its
/// own: every value comes from a field the providers produced, so summary and details cannot disagree.
/// </summary>
internal static class HardwareOverview
{

    internal static IReadOnlyList<HardwareOverviewCategory> Build(IReadOnlyList<HardwareSection> sections)
    {
        if (sections.Count == 0) return [];
        HardwareSection? Find(string title) => sections.FirstOrDefault(s => s.Title == LocalizationService.Source(title));
        return
        [
            Category("Message.OperatingSystem", Find("Message.OperatingSystem"), Windows),
            Category("Hardware.Motherboard", Find("Message.MotherboardAndFirmware"), Motherboard),
            Category("Message.Processor", Find("Message.Processor"), Processor),
            Category("Message.MemoryRAM", Find("Message.MemoryRAM"), Memory),
            Category("Message.GraphicsCard", Find("Message.GraphicsCard"), Graphics),
            Category("Message.Storage", Find("Message.Storage"), Storage),
        ];
    }

    private static HardwareOverviewCategory Category(string titleKey, HardwareSection? section,
        Func<HardwareSection, IEnumerable<HardwareOverviewItem>> project)
    {
        var items = section is null ? [] : project(section).ToArray();
        return new(LocalizationService.Source(titleKey), items.Length > 0 ? items : [Unavailable(section)]);
    }

    private static HardwareOverviewItem Unavailable(HardwareSection? section) =>
        new(LocalizationService.Source("Hardware.Overview.Unavailable"), section?.Status, Available: false);

    private static IEnumerable<HardwareOverviewItem> Windows(HardwareSection section)
    {
        if (section.Devices.FirstOrDefault() is not { } device || Text(device, "Message.Name") is not { } name) yield break;
        var details = new List<string>();
        if (Text(device, "Message.SystemArchitecture") is { } architecture) details.Add(Architecture(architecture));
        if (Text(device, "Message.Version") is { } version) details.Add(LocalizationService.Source("Hardware.Overview.Version", version));
        if (Text(device, "Message.Build") is { } build) details.Add(LocalizationService.Source("Hardware.Overview.Build", build));
        yield return new(name, Join(details));
    }

    private static IEnumerable<HardwareOverviewItem> Motherboard(HardwareSection section)
    {
        foreach (var device in section.Devices.Where(d => d.Id.StartsWith("board/", StringComparison.Ordinal)).Take(1))
        {
            var model = Text(device, "Message.Model");
            var name = WithVendor(Text(device, "Message.Manufacturer"), model);
            if (name is null) continue;
            var chipset = Text(device, "Message.Chipset");
            yield return new(name, chipset is null ? null : LocalizationService.Source("Hardware.Overview.Chipset", chipset));
        }
    }

    private static IEnumerable<HardwareOverviewItem> Processor(HardwareSection section)
    {
        foreach (var device in section.Devices)
        {
            var model = Text(device, "Message.Model");
            var vendor = CpuVendor(Text(device, "Message.Manufacturer"));
            var name = model is null ? null : vendor is not null && !model.Contains(vendor, StringComparison.OrdinalIgnoreCase)
                ? $"{vendor} {model}" : model;
            if (name is null) continue;
            var cores = Number(device, "Message.PhysicalCores");
            var threads = Number(device, "Message.LogicalProcessors");
            yield return new(name, cores is null || threads is null ? null
                : LocalizationService.Source("Hardware.Overview.CoresThreads", cores, threads));
        }
    }

    private static IEnumerable<HardwareOverviewItem> Memory(HardwareSection section)
    {
        if (section.Devices.FirstOrDefault() is not { } device || Bytes(device, "Message.TotalInstalled") is not { } total) yield break;
        var modules = device.Children ?? [];
        var details = new List<string>();
        var types = modules.Select(m => Text(m, "Message.Type")).OfType<string>().Distinct().ToArray();
        if (types.Length > 0) details.Add(string.Join("/", types));
        var speeds = modules.Select(m => Number(m, "Message.ConfiguredSpeed")).OfType<ulong>().Distinct().Order().ToArray();
        if (speeds.Length > 0) details.Add(string.Join("/", speeds) + " MT/s");
        var sizes = modules.Select(m => Bytes(m, "Message.Capacity")).OfType<ulong>().ToArray();
        if (sizes.Length > 0 && sizes.Length == modules.Count)
            details.Add(LocalizationService.Source("Hardware.Overview.Modules", string.Join(" + ", sizes.GroupBy(s => s)
                .OrderByDescending(g => g.Key).Select(g => g.Count() > 1 ? $"{g.Count()} × {Memory(g.Key)}" : Memory(g.Key)))));
        yield return new(Memory(total), Join(details));
    }

    private static IEnumerable<HardwareOverviewItem> Graphics(HardwareSection section)
    {
        // Integrated versus dedicated is not reported reliably by the inventory, so it is not guessed.
        foreach (var device in section.Devices)
        {
            var name = WithVendor(Text(device, "Message.Manufacturer"), Text(device, "Message.Model"));
            if (name is null) continue;
            var video = Bytes(device, "Message.DedicatedVideoMemory");
            yield return new(name, video is null ? null
                : LocalizationService.Source("Hardware.Overview.VideoMemory", Memory(video.Value)));
        }
    }

    private static IEnumerable<HardwareOverviewItem> Storage(HardwareSection section)
    {
        // Only physical drives: partitions and volumes are children of these devices and never listed.
        foreach (var device in section.Devices.Where(d => d.Kind == HardwareKind.Disk && d.Id.StartsWith("disk/", StringComparison.Ordinal)))
        {
            var model = Text(device, "Message.Model");
            if (model is null) continue;
            var details = new List<string>();
            // Not Text(): InventoryText.Clean rejects the bare placeholders "SSD" and "HDD", which are valid media here.
            if (MediaType(Field(device, "Message.Type")?.Value as string) is { } media) details.Add(media);
            if (Bytes(device, "Message.Capacity") is { } capacity)
                details.Add(HardwareReading.FormatBytes(capacity, LocalizationService.SourceCulture));
            yield return new(model, Join(details));
        }
    }

    internal static string? MediaType(string? type) => type switch
    {
        "NVMe" => "SSD NVMe",
        "SSD SATA" or "SSD" or "HDD" => type,
        _ => null,
    };

    private static string? CpuVendor(string? value) => value switch
    {
        null => null,
        _ when value.Contains("Intel", StringComparison.OrdinalIgnoreCase) => "Intel",
        _ when value.Contains("AMD", StringComparison.OrdinalIgnoreCase) => "AMD",
        _ => value,
    };

    private static string? WithVendor(string? vendor, string? model) =>
        model is null ? null : vendor is null || model.Contains(vendor, StringComparison.OrdinalIgnoreCase) ? model : $"{vendor} {model}";

    private static string Architecture(string value) => value.ToUpperInvariant() switch
    {
        "X64" => "x64", "X86" => "x86", "ARM64" => "ARM64", _ => value,
    };

    private static string Memory(ulong bytes) => StorageSize.FormatMemory(bytes, LocalizationService.SourceCulture);

    private static string? Join(List<string> parts) => parts.Count == 0 ? null : string.Join(" · ", parts);

    private static HardwareReading? Field(HardwareDevice device, string key)
    {
        var label = LocalizationService.Source(key);
        return device.Fields.FirstOrDefault(f => f.Label == label && f.State == ReadingState.Available && f.Value is not null);
    }

    internal static string? Text(HardwareDevice device, string key) => InventoryText.Clean(Field(device, key)?.Value as string);
    internal static ulong? Number(HardwareDevice device, string key) => Field(device, key)?.Value is ulong value ? value : null;
    internal static ulong? Bytes(HardwareDevice device, string key) => Field(device, key) is { Unit: "B", Value: ulong value } ? value : null;
}
