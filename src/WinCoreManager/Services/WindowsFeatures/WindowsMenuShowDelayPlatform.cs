using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.WindowsFeatures;

internal sealed class WindowsMenuShowDelayPlatform : IMenuShowDelayPlatform
{
    private const string Desktop = @"Control Panel\Desktop";
    private const string Name = "MenuShowDelay";
    // winuser.h: 0x0069 is SPI_SETWHEELSCROLLLINES; a read through it would reset the mouse wheel setting.
    internal const uint SpiGetMenuShowDelay = 0x006A;
    internal const uint SpiSetMenuShowDelay = 0x006B;
    private const uint PersistAndBroadcast = 0x0001 | 0x0002;

    public string CurrentUserSid() => WindowsSessionCapabilities.CurrentUserSid();

    public MenuDelayObservation Read()
    {
        if (!WindowsOptimizationPlatform.MatchesInteractiveUser())
            return new(MenuDelayState.Unavailable, false, MenuDelayRegistryKind.None, null, null,
                LocalizationService.Source("Optimization.WrongUser"));

        var (exists, kind, raw) = ReadRegistry();
        var effective = ReadEffective();
        if (!exists) return new(MenuDelayState.Missing, false, MenuDelayRegistryKind.None, null, effective);
        var parsed = MenuDelayObservation.Parse(kind, raw);
        if (parsed is not int delay)
            return new(MenuDelayState.Invalid, true, kind, raw, effective);
        return new(MenuDelayObservation.Classify(delay), true, kind, raw, effective);
    }

    public void Apply(int milliseconds)
    {
        EnsureInteractiveUser();
        Check(SystemParametersInfoWrite(SpiSetMenuShowDelay, (uint)milliseconds, 0, PersistAndBroadcast));
    }

    public void Restore(MenuDelayBackup backup)
    {
        EnsureInteractiveUser();
        if (!string.Equals(backup.OwnerSid, CurrentUserSid(), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException();
        if (backup.OriginalEffective is not int effective) throw new InvalidDataException();

        // The SPI call must run first: it restores the effective delay and can recreate the registry value.
        // The exact registry condition is written after it, so an originally absent value stays absent.
        Check(SystemParametersInfoWrite(SpiSetMenuShowDelay, (uint)effective, 0, PersistAndBroadcast));
        using var key = Registry.CurrentUser.CreateSubKey(Desktop, writable: true)
            ?? throw new UnauthorizedAccessException();
        if (!backup.OriginalExists)
        {
            key.DeleteValue(Name, throwOnMissingValue: false);
            return;
        }

        switch (backup.OriginalKind)
        {
            case MenuDelayRegistryKind.String:
                key.SetValue(Name, backup.OriginalContent ?? "", RegistryValueKind.String);
                break;
            case MenuDelayRegistryKind.DWord:
                if (!int.TryParse(backup.OriginalContent, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dword))
                    throw new InvalidDataException();
                key.SetValue(Name, dword, RegistryValueKind.DWord);
                break;
            default:
                throw new InvalidDataException();
        }
    }

    private static void EnsureInteractiveUser()
    {
        if (!WindowsOptimizationPlatform.MatchesInteractiveUser()) throw new UnauthorizedAccessException();
    }

    private static (bool Exists, MenuDelayRegistryKind Kind, string? Raw) ReadRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Desktop);
        var value = key?.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return (false, MenuDelayRegistryKind.None, null);
        var kind = key!.GetValueKind(Name) switch
        {
            RegistryValueKind.String => MenuDelayRegistryKind.String,
            RegistryValueKind.DWord => MenuDelayRegistryKind.DWord,
            _ => MenuDelayRegistryKind.Other,
        };
        return (true, kind, value switch
        {
            string text => text,
            int number => number.ToString(CultureInfo.InvariantCulture),
            uint number => number.ToString(CultureInfo.InvariantCulture),
            long number => number.ToString(CultureInfo.InvariantCulture),
            _ => value.ToString(),
        });
    }

    private static int? ReadEffective()
    {
        try { return SystemParametersInfoRead(SpiGetMenuShowDelay, 0, out var delay, 0) ? delay : null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    private static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoRead(uint action, uint uiParam, out int value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoWrite(uint action, uint uiParam, nint value, uint flags);
}
