using WinCoreManager.Localization;
using Microsoft.Win32;

namespace WinCoreManager.Services.Startup;

internal interface IStartupRegistry
{
    bool HasSeparateMachineViews { get; }
    IReadOnlyDictionary<string, object> Read(RegistryHive hive, RegistryView view, string path);
}

internal interface IStartupApprovalStore
{
    bool CanModify(RegistryHive hive, string kind, out bool requiresElevation);
    bool CompareExchange(RegistryHive hive, string kind, string name, byte[]? expected, byte[]? replacement, CancellationToken token);
}

internal sealed record ExpandableStartupCommand(string Text);

internal sealed class WindowsStartupRegistry : IStartupRegistry
{
    public bool HasSeparateMachineViews => Environment.Is64BitOperatingSystem;

    public IReadOnlyDictionary<string, object> Read(RegistryHive hive, RegistryView view, string path)
    {
        var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var key = root.OpenSubKey(path, writable: false);
        if (key is null) return values;
        foreach (var name in key.GetValueNames())
        {
            try
            {
                if (key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is { } value)
                    values[name] = value is string command && key.GetValueKind(name) == RegistryValueKind.ExpandString
                        ? new ExpandableStartupCommand(command) : value;
            }
            catch (Exception ex) when (StartupErrors.Expected(ex))
            {
                values[name] = Unreadable;
            }
        }

        return values;
    }

    internal static object Unreadable { get; } = new();
}

internal sealed record StartupApproval(StartupStatus Status, string Token)
{
    private const string Prefix = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static IReadOnlyDictionary<string, object>? Read(IStartupRegistry registry, RegistryHive hive, string kind)
    {
        try
        {
            return registry.Read(hive, registry.HasSeparateMachineViews ? RegistryView.Registry64 : RegistryView.Default,
                Prefix + kind);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    public static StartupApproval For(string name, IReadOnlyDictionary<string, object>? user,
        IReadOnlyDictionary<string, object>? machine)
    {
        var first = ReadValue(user, name);
        var second = ReadValue(machine, name);
        var status = (first.Status, second.Status) switch
        {
            (StartupStatus.Unknown, _) or (_, StartupStatus.Unknown) => StartupStatus.Unknown,
            (StartupStatus.Disabled, _) or (_, StartupStatus.Disabled) => StartupStatus.Disabled,
            _ => StartupStatus.Enabled,
        };
        return new(status, $"{first.Token}/{second.Token}");
    }

    private static StartupApproval ReadValue(IReadOnlyDictionary<string, object>? key, string name)
    {
        if (key is null) return new(StartupStatus.Unknown, "?");
        if (!key.TryGetValue(name, out var value)) return new(StartupStatus.Enabled, "-");
        if (value is not byte[] { Length: 12 } bytes) return new(StartupStatus.Unknown, "?");
        var state = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var status = state switch
        {
            2 or 6 => StartupStatus.Enabled,
            3 or 7 => StartupStatus.Disabled,
            _ => StartupStatus.Unknown,
        };
        return new(status, Convert.ToHexString(bytes));
    }

    internal static readonly byte[] EnabledBytes = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    internal static byte[] CreateDisabledBytes(DateTimeOffset? utcNow = null)
    {
        var bytes = new byte[12];
        bytes[0] = 3;
        var fileTime = (utcNow ?? DateTimeOffset.UtcNow).ToFileTime();
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(4, 8), fileTime);
        return bytes;
    }

    internal static bool TryEnable(string token, out string enabled)
    {
        enabled = "";
        if (token.Length != 26 || !token.EndsWith("/-", StringComparison.Ordinal) ||
            !token.StartsWith("03000000", StringComparison.Ordinal) ||
            !token.AsSpan(8, 16).ToArray().All(char.IsAsciiHexDigit))
            return false;
        enabled = "020000000000000000000000/-";
        return true;
    }

    internal static bool TryResolveTarget(string token, bool machineScoped, out RegistryHive targetHive, out byte[]? currentBytes)
    {
        targetHive = RegistryHive.CurrentUser;
        currentBytes = null;
        if (!TrySplitParts(token, out var userPart, out var machinePart)) return false;
        var userKind = ClassifyPart(userPart);
        var machineKind = ClassifyPart(machinePart);
        if (userKind == PartKind.Unsupported || machineKind == PartKind.Unsupported) return false;

        if (!machineScoped)
        {
            if (machineKind == PartKind.Disabled) return false;
            targetHive = RegistryHive.CurrentUser;
            currentBytes = userKind == PartKind.Absent ? null : Convert.FromHexString(userPart);
            return true;
        }

        if (userKind == PartKind.Disabled)
        {
            if (machineKind == PartKind.Disabled) return false;
            targetHive = RegistryHive.CurrentUser;
            currentBytes = Convert.FromHexString(userPart);
            return true;
        }

        targetHive = RegistryHive.LocalMachine;
        currentBytes = machineKind == PartKind.Absent ? null : Convert.FromHexString(machinePart);
        return true;
    }

    internal static string WithHiveBytes(string token, RegistryHive hive, byte[]? bytes)
    {
        if (!TrySplitParts(token, out var userPart, out var machinePart)) return token;
        var part = bytes is null ? "-" : Convert.ToHexString(bytes);
        return hive == RegistryHive.LocalMachine ? $"{userPart}/{part}" : $"{part}/{machinePart}";
    }

    internal static bool TryGetHiveBytes(string token, RegistryHive hive, out byte[]? bytes)
    {
        bytes = null;
        if (!TrySplitParts(token, out var userPart, out var machinePart)) return false;
        var part = hive == RegistryHive.LocalMachine ? machinePart : userPart;
        var kind = ClassifyPart(part);
        if (kind == PartKind.Unsupported) return false;
        bytes = kind == PartKind.Absent ? null : Convert.FromHexString(part);
        return true;
    }

    internal static bool IsKnownToken(string? token) =>
        token is not null && TrySplitParts(token, out var userPart, out var machinePart)
        && ClassifyPart(userPart) != PartKind.Unsupported && ClassifyPart(machinePart) != PartKind.Unsupported;

    internal static bool IsDisabledPart(byte[]? bytes) =>
        bytes is { Length: 12 } && bytes[0] is 3 or 7 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0;

    internal static bool IsEnabledPart(byte[]? bytes) =>
        bytes is null || (bytes.Length == 12 && bytes[0] is 2 or 6 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0);

    private enum PartKind { Absent, Enabled, Disabled, Unsupported }

    private static bool TrySplitParts(string token, out string userPart, out string machinePart)
    {
        userPart = "";
        machinePart = "";
        var slash = token.IndexOf('/');
        if (slash <= 0 || slash != token.LastIndexOf('/') || slash == token.Length - 1) return false;
        userPart = token[..slash];
        machinePart = token[(slash + 1)..];
        return true;
    }

    private static PartKind ClassifyPart(string part)
    {
        if (part == "-") return PartKind.Absent;
        if (part.Length != 24 || !part.All(char.IsAsciiHexDigit)) return PartKind.Unsupported;
        if (part.StartsWith("02000000", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("06000000", StringComparison.OrdinalIgnoreCase)) return PartKind.Enabled;
        if (part.StartsWith("03000000", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("07000000", StringComparison.OrdinalIgnoreCase)) return PartKind.Disabled;
        return PartKind.Unsupported;
    }

    public static IReadOnlyDictionary<string, object> Empty { get; } = new Dictionary<string, object>();
}

internal sealed class StartupRegistrySource(IStartupRegistry registry, IStartupProductReader products, StartupPolicy policy,
    StartupRunSource? userRun = null, MachineStartupSources? machineRun = null)
    : IStartupSource
{
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public string Label => LocalizationService.Source("Message.Registry");

    public void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token)
    {
        var native = registry.HasSeparateMachineViews ? RegistryView.Registry64 : RegistryView.Default;
        if (userRun is null) ReadRun(RegistryHive.CurrentUser, native, StartupSource.UserRun, "Run");
        else
        {
            try { userRun.Read(entries, warnings, token); }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { warnings.Add(LocalizationService.Source("Message.HKCURunIncompleteScan")); }
        }
        if (machineRun is null)
        {
            ReadRun(RegistryHive.LocalMachine, native, StartupSource.MachineRun64, "Run");
            if (registry.HasSeparateMachineViews)
                ReadRun(RegistryHive.LocalMachine, RegistryView.Registry32, StartupSource.MachineRun32, "Run32");
        }
        else
        {
            ReadMachine(machineRun.Native);
            if (registry.HasSeparateMachineViews) ReadMachine(machineRun.Wow);
        }

        void ReadMachine(StartupRunSource run)
        {
            try { run.Read(entries, warnings, token); }
            catch (Exception ex) when (StartupErrors.Expected(ex))
            { warnings.Add(LocalizationService.Source("Message.0IncompleteScan", run.Label)); }
        }

        void ReadRun(RegistryHive hive, RegistryView view, StartupSource source, string approvalKey)
        {
            var root = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
            var suffix = source == StartupSource.MachineRun32 ? " (32 bits)"
                : source == StartupSource.MachineRun64 && registry.HasSeparateMachineViews ? " (64 bits)" : "";
            try
            {
                var values = registry.Read(hive, view, RunKey);
                if (values.Count == 0) return;
                var user = StartupApproval.Read(registry, RegistryHive.CurrentUser, approvalKey);
                var machine = hive == RegistryHive.LocalMachine
                    ? StartupApproval.Read(registry, RegistryHive.LocalMachine, approvalKey) : StartupApproval.Empty;
                if (user is null || machine is null) warnings.Add(LocalizationService.Source("Message.01PartialStatus", root, suffix));
                foreach (var (name, command) in values)
                {
                    token.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var text = command switch { string literal => literal, ExpandableStartupCommand expansion => expansion.Text, _ => null };
                    if (text is null)
                    {
                        warnings.Add(LocalizationService.Source("Message.01UnreadableOrInvalidStartupValues", root, suffix));
                        continue;
                    }
                    var target = StartupPaths.Command(text, expand: command is ExpandableStartupCommand);
                    var product = products.Read(target.Path);
                    entries.Add(new($"{source}:{name}", name, product?.Publisher, source,
                        StartupApproval.For(name, user, machine).Status, $@"{root}\{RunKey}{suffix} · {name}",
                        target.Path, target.Arguments, target.Problem, policy.Recognized(name, product),
                        LocalizationService.Source("Message.RegistryEntriesAreReadOnly"),
                        OriginalCommand: target.Problem is null ? null : text));
                }
            }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { warnings.Add(LocalizationService.Source("Message.01IncompleteScan", root, suffix)); }
        }
    }
}

internal sealed record MachineStartupSources(StartupRunSource Native, StartupRunSource Wow);
