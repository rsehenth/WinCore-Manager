using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal static class WindowsMsiInventory
{
    internal const uint Machine = 4;
    internal const uint ManagedUser = 1, UnmanagedUser = 2;
    private const uint UnknownProduct = 1605, MoreData = 234, NoMoreItems = 259;
    private static readonly uint[] Contexts = [Machine, UnmanagedUser, ManagedUser];

    internal static IReadOnlyList<InstalledProgram> IncludeMissing(IReadOnlyList<InstalledProgram> registry,
        CancellationToken token, bool strict = false)
    {
        var contextByCode = new Dictionary<Guid, uint>();
        var result = registry.Select(item =>
        {
            if (!item.IsMsi || item.MsiProductCode == Guid.Empty) return item;
            token.ThrowIfCancellationRequested();
            if (!contextByCode.TryGetValue(item.MsiProductCode, out var context))
                contextByCode[item.MsiProductCode] = context = ReadUniqueContext(item.MsiProductCode) ?? 0;
            item.MsiContext = context;
            if (context != 0 && ParseServiceDate(ReadProperty(item.MsiProductCode.ToString("B"), context, "InstallDate").Value) is { } date)
                item.SupplementInstallDate(date);
            return item;
        }).ToList();
        var registered = result.Where(item => item.IsMsi && item.MsiContext != 0)
            .Select(item => (item.MsiProductCode, item.MsiContext)).ToHashSet();
        var product = new StringBuilder(39);
        for (uint index = 0; ; index++)
        {
            token.ThrowIfCancellationRequested();
            if (strict && index >= 8192)
                throw new InvalidOperationException(LocalizationService.Source("Uninstaller.Residue.Limit"));
            product.Clear();
            var error = MsiEnumProductsEx(null, null, ManagedUser | UnmanagedUser | Machine, index, product,
                out var context, IntPtr.Zero, IntPtr.Zero);
            if (error == NoMoreItems) break;
            if (error != 0)
            {
                if (strict) throw new Win32Exception((int)error);
                DiagnosticTrace.Operation("uninstall.inventory.msi", new Win32Exception((int)error), "registry inventory retained");
                break;
            }
            var code = product.ToString();
            if (!Guid.TryParseExact(code, "B", out var guid) || registered.Contains((guid, context)) ||
                ReadProperty(code, context, "State").Value != "5") continue;
            var name = ReadProperty(code, context, "InstalledProductName").Value;
            if (string.IsNullOrWhiteSpace(name)) continue;
            result.Add(new InstalledProgram
            {
                Name = name,
                DisplayVersion = ReadProperty(code, context, "VersionString").Value ?? string.Empty,
                Publisher = ReadProperty(code, context, "Publisher").Value ?? string.Empty,
                InstallLocation = ReadProperty(code, context, "InstallLocation").Value ?? string.Empty,
                InstallDate = ParseServiceDate(ReadProperty(code, context, "InstallDate").Value),
                Origin = "Windows Installer",
                MsiProductCode = guid,
                Kind = ProgramKind.Msi,
                MsiContext = context,
            });
        }
        return result;
    }

    internal static DateTime? ParseServiceDate(string? value) =>
        DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    // MsiInfoAdder (BCU) fills inventory from Windows Installer. Query the exact instance and scope.
    internal static bool? IsProductInstalled(Guid code, uint context)
    {
        if (code == Guid.Empty || !Contexts.Contains(context)) return null;
        return ReadProperty(code.ToString("B"), context, "State") switch
        {
            (0, "5") => true,
            (0, "1" or "2") or (UnknownProduct, _) => false,
            _ => null,
        };
    }

    // The msiexec command takes a ProductCode without a context selector. Refuse ambiguous instances.
    internal static uint? ReadUniqueContext(Guid code)
    {
        uint? result = null;
        foreach (var context in Contexts)
        {
            var installed = IsProductInstalled(code, context);
            if (installed is null || installed == true && result.HasValue) return null;
            if (installed == true) result = context;
        }
        return result;
    }

    // Port of programs.py msi_info: the Windows Installer service's own property registry for a product.
    internal static string? ReadProductProperty(Guid code, string property)
    {
        foreach (var context in Contexts)
        {
            var (error, value) = ReadProperty(code.ToString("B"), context, property);
            if (error == 0 && !string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }

    internal static string? ReadInstallLocation(Guid code, uint context) =>
        code != Guid.Empty && Contexts.Contains(context)
            ? ReadProperty(code.ToString("B"), context, "InstallLocation").Value : null;

    private static (uint Error, string? Value) ReadProperty(string code, uint context, string property)
    {
        uint capacity = 256;
        var buffer = new StringBuilder((int)capacity);
        var error = MsiGetProductInfoEx(code, null, context, property, buffer, ref capacity);
        if (error == MoreData && capacity < 32768)
        {
            capacity++;
            buffer = new StringBuilder((int)capacity);
            error = MsiGetProductInfoEx(code, null, context, property, buffer, ref capacity);
        }
        return (error, error == 0 ? buffer.ToString() : null);
    }

    [DllImport("msi.dll", EntryPoint = "MsiEnumProductsExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint MsiEnumProductsEx(string? product, string? userSid, uint context, uint index,
        StringBuilder productCode, out uint installedContext, IntPtr sid, IntPtr sidLength);

    [DllImport("msi.dll", EntryPoint = "MsiGetProductInfoExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint MsiGetProductInfoEx(string product, string? userSid, uint context, string property,
        StringBuilder value, ref uint length);
}
