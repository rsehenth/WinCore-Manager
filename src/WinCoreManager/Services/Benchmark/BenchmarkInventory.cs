using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.Benchmark;

internal sealed record BenchmarkMemoryProfile(ulong InstalledBytes, string? Type, ulong? Speed, string Configuration);
internal sealed record BenchmarkStorageProfile(string? Model, string? Technology, string? VolumePath, string? Fingerprint);

internal static partial class BenchmarkInventory
{
    internal static BenchmarkMemoryProfile? Memory(HardwareSection? section)
    {
        if (section?.Devices is not [var device] || device.Children is not { Count: > 0 } modules) return null;
        var installed = Field<ulong>(device, "Message.TotalInstalled");
        if (installed == 0) return null;
        ulong total = 0;
        var configuration = new List<string>(modules.Count);
        foreach (var module in modules)
        {
            var bytes = Field<ulong>(module, "Message.Capacity");
            if (bytes == 0 || bytes > installed - total) return null;
            total += bytes;
            configuration.Add(string.Create(CultureInfo.InvariantCulture,
                $"{bytes}|{Field<string>(module, "Message.Type")}|{Field<ulong>(module, "Message.ConfiguredSpeed")}|{Field<string>(module, "Message.ModelPartNumber")}|{Text(module, "Slot")}"));
        }
        if (total != installed) return null;

        var types = modules.Select(module => Field<string>(module, "Message.Type")).Distinct().ToArray();
        var speed = modules.Min(module => Field<ulong>(module, "Message.ConfiguredSpeed"));
        return new(installed, types is [var type] ? type : null, speed == 0 ? null : speed,
            Hash(string.Join('\n', configuration.Order(StringComparer.Ordinal))));
    }

    internal static DiskTarget AttachStorage(DiskTarget target, HardwareSection? section, string? volumePath)
    {
        if (volumePath is null) return target;
        var disks = (section?.Devices ?? []).Where(disk => (disk.Children ?? []).Any(partition =>
            (partition.Children ?? []).Any(volume => string.Equals(volume.StorageIdentity, volumePath, StringComparison.OrdinalIgnoreCase))))
            .ToArray();
        var mapped = disks is [var disk] ? disk : null;
        var model = mapped is null ? null : Field<string>(mapped, "Message.Model");
        var technology = mapped is null ? null : Field<string>(mapped, "Message.Type");
        // The volume GUID is available even when the storage provider cannot identify the backing disk.
        // Include its identity and configuration when Windows can verify that association.
        var fingerprint = Hash($"{volumePath}|{mapped?.StorageIdentity}|{model}|{technology}|{target.FileSystem}");
        return target with { Inventory = new(model, technology, volumePath, fingerprint) };
    }

    internal static string? VolumePath(DiskTarget target)
    {
        var path = new StringBuilder(64);
        return GetVolumeNameForVolumeMountPoint(target.Root, path, (uint)path.Capacity) ? path.ToString() : null;
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant())));

    private static T? Field<T>(HardwareDevice device, string resource) => Available<T>(device, LocalizationService.Source(resource));
    private static string? Text(HardwareDevice device, string label) => Available<string>(device, label);
    private static T? Available<T>(HardwareDevice device, string label) =>
        device.Fields.FirstOrDefault(field => field.Label == label && field.State == ReadingState.Available && !field.LocalizeValue)?.Value is T value
            ? value : default;

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumePath, uint length);
}
