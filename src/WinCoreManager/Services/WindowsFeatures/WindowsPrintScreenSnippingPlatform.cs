using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.WindowsFeatures;

internal sealed class WindowsPrintScreenSnippingPlatform : IPrintScreenSnippingPlatform
{
    internal const string KeyboardPath = @"Control Panel\Keyboard";
    internal const string ValueName = "PrintScreenKeyForSnippingEnabled";
    // Windows 10 1809 (build 17763) introduced the Print Screen -> Snipping setting (default off).
    // Windows 11 22H2+ (build 22621+, updated via KB5026446 / 23H2 / 24H2+) defaults it to on when absent.
    internal const int MinimumSupportedBuild = 17763;
    internal const int Windows11DefaultEnabledBuild = 22621;

    private readonly Func<int> _readOsBuild;
    private readonly Func<bool> _matchesInteractiveUser;
    private readonly Func<bool> _isPolicyBlocked;

    internal WindowsPrintScreenSnippingPlatform(Func<int>? readOsBuild = null,
        Func<bool>? matchesInteractiveUser = null, Func<bool>? isPolicyBlocked = null)
    {
        _readOsBuild = readOsBuild ?? (() => Environment.OSVersion.Version.Build);
        _matchesInteractiveUser = matchesInteractiveUser ?? WindowsOptimizationPlatform.MatchesInteractiveUser;
        _isPolicyBlocked = isPolicyBlocked ?? IsSnippingToolPolicyBlocked;
    }

    public string CurrentUserSid() => WindowsSessionCapabilities.CurrentUserSid();

    public PrintScreenSnippingObservation Read()
    {
        if (!_matchesInteractiveUser())
            return new(PrintScreenSnippingState.Unavailable, false, PrintScreenRegistryKind.None, null, null,
                LocalizationService.Source("Optimization.WrongUser"));

        var build = _readOsBuild();
        if (build < MinimumSupportedBuild)
            return new(PrintScreenSnippingState.Unavailable, false, PrintScreenRegistryKind.None, null, null,
                LocalizationService.Source("PrintScreen.UnsupportedWindows"));

        var restriction = _isPolicyBlocked() ? LocalizationService.Source("Message.WindowsPolicyManagesThisSetting") : null;
        var (exists, kind, raw) = ReadRegistry();
        return Classify(build, exists, kind, raw, restriction);
    }

    internal static PrintScreenSnippingObservation Classify(int osBuild, bool exists, PrintScreenRegistryKind kind,
        int? raw, string? restriction = null)
    {
        if (osBuild < MinimumSupportedBuild)
            return new(PrintScreenSnippingState.Unavailable, exists, kind, raw, null,
                restriction ?? LocalizationService.Source("PrintScreen.UnsupportedWindows"));

        if (!exists)
        {
            var defaultEnabled = osBuild >= Windows11DefaultEnabledBuild;
            return new(defaultEnabled ? PrintScreenSnippingState.DefaultEnabled : PrintScreenSnippingState.DefaultDisabled,
                false, PrintScreenRegistryKind.None, null, defaultEnabled, restriction);
        }

        if (kind == PrintScreenRegistryKind.DWord && raw is 0 or 1)
        {
            var enabled = raw == 1;
            return new(enabled ? PrintScreenSnippingState.Enabled : PrintScreenSnippingState.Disabled,
                true, kind, raw, enabled, restriction);
        }

        return new(PrintScreenSnippingState.Invalid, true, kind, raw, null, restriction);
    }

    public void Apply(bool enabled)
    {
        EnsureInteractiveUser();
        if (_isPolicyBlocked()) throw new Win32Exception(1260);
        using var key = Registry.CurrentUser.CreateSubKey(KeyboardPath, writable: true)
            ?? throw new UnauthorizedAccessException();
        key.SetValue(ValueName, enabled ? 1 : 0, RegistryValueKind.DWord);
        BroadcastKeyboardChange();
    }

    public void Restore(PrintScreenSnippingBackup backup)
    {
        EnsureInteractiveUser();
        if (!string.Equals(backup.OwnerSid, CurrentUserSid(), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException();
        if (_isPolicyBlocked()) throw new Win32Exception(1260);
        using var key = Registry.CurrentUser.CreateSubKey(KeyboardPath, writable: true)
            ?? throw new UnauthorizedAccessException();
        if (!backup.OriginalExists)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else if (backup.OriginalKind == PrintScreenRegistryKind.DWord && backup.OriginalValue is 0 or 1)
        {
            key.SetValue(ValueName, backup.OriginalValue.Value, RegistryValueKind.DWord);
        }
        else
        {
            throw new InvalidDataException();
        }
        BroadcastKeyboardChange();
    }

    private void EnsureInteractiveUser()
    {
        if (!_matchesInteractiveUser()) throw new UnauthorizedAccessException();
    }

    private static (bool Exists, PrintScreenRegistryKind Kind, int? Raw) ReadRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyboardPath);
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return (false, PrintScreenRegistryKind.None, null);
        var kind = key!.GetValueKind(ValueName) == RegistryValueKind.DWord
            ? PrintScreenRegistryKind.DWord : PrintScreenRegistryKind.Other;
        return (true, kind, value is int dword ? dword : null);
    }

    private static bool IsSnippingToolPolicyBlocked()
    {
        try
        {
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Policies\Microsoft\TabletPC");
                if (key?.GetValue("DisableSnippingTool") is 1) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        { return false; }
    }

    private static void BroadcastKeyboardChange() =>
        _ = SendMessageTimeoutW(0xFFFF, 0x001A, 0, KeyboardPath, 0x0002, 250, out _);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SendMessageTimeoutW(nint destination, uint message, nuint wParam,
        string area, uint flags, uint timeout, out nuint result);
}
