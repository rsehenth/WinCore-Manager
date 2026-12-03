using System.Text.RegularExpressions;

namespace WinCoreManager.Services;

/// <summary>Leitura interpretativa do WinCore; não substitui a gravidade registrada pelo Windows.</summary>
public enum EventImpact { Informational, Attention, Serious }

internal sealed record EventInterpretation(string? Key, EventImpact Impact, string? Subject, string Identity,
    IReadOnlyList<(string Label, string Value)> Facts);

/// <summary>
/// Catálogo por provedor + ID + canal; o ID sozinho nunca identifica um evento. Cada chave tem
/// WindowsEvents.Cat.{Key}.Title/.What/.Impact e, quando há base para orientar, .Guidance.
/// Referências: learn.microsoft.com/troubleshoot/windows-client/performance/event-id-41-restart,
/// learn.microsoft.com/troubleshoot/windows-server/backup-and-storage/troubleshoot-data-corruption-and-disk-errors.
/// </summary>
internal static partial class WindowsEventCatalog
{
    private sealed record Rule(string Provider, int Id, string Channel, string Key, EventImpact Impact,
        int Subject = -1, int Path = -1, params (string Label, int Index)[] Facts);

    private const string FirewallProvider = "Microsoft-Windows-Windows Firewall With Advanced Security";

    private static readonly Rule[] Rules =
    [
        new("Microsoft-Windows-Kernel-Power", 41, "System", "KernelPower", EventImpact.Serious),
        new("Application Error", 1000, "Application", "AppCrash", EventImpact.Attention, 0, 10, ("Module", 3), ("ExceptionCode", 6)),
        new("Application Hang", 1002, "Application", "AppHang", EventImpact.Attention, 0, 5),
        new(".NET Runtime", 1026, "Application", "DotNetCrash", EventImpact.Attention),
        new("Service Control Manager", 7000, "System", "ServiceStartFailed", EventImpact.Attention, 0),
        new("Service Control Manager", 7001, "System", "ServiceDependency", EventImpact.Attention, 0, -1, ("Dependency", 1)),
        new("Service Control Manager", 7009, "System", "ServiceTimeout", EventImpact.Attention, 1),
        new("Service Control Manager", 7023, "System", "ServiceError", EventImpact.Attention, 0),
        new("Service Control Manager", 7031, "System", "ServiceStopped", EventImpact.Attention, 0),
        new("Service Control Manager", 7034, "System", "ServiceStopped", EventImpact.Attention, 0),
        new(FirewallProvider, 2004, FirewallProvider + "/Firewall", "FirewallRule", EventImpact.Informational),
        new("volsnap", 25, "System", "ShadowCopyDeleted", EventImpact.Attention),
        new("volsnap", 36, "System", "ShadowCopyAborted", EventImpact.Attention),
        new("Microsoft-Windows-WHEA-Logger", 17, "System", "HardwareCorrected", EventImpact.Attention),
        new("Microsoft-Windows-WHEA-Logger", 18, "System", "HardwareFatal", EventImpact.Serious),
        new("Microsoft-Windows-WHEA-Logger", 19, "System", "HardwareCorrected", EventImpact.Attention),
        new("Microsoft-Windows-WHEA-Logger", 47, "System", "HardwareCorrected", EventImpact.Attention),
        new("Microsoft-Windows-WindowsUpdateClient", 20, "System", "UpdateFailed", EventImpact.Attention, 1, -1, ("ErrorCode", 0)),
        new("disk", 7, "System", "DiskBadBlock", EventImpact.Serious, 0),
        new("disk", 11, "System", "DiskController", EventImpact.Attention, 0),
        new("disk", 51, "System", "DiskPaging", EventImpact.Attention, 0),
        new("disk", 153, "System", "DiskRetry", EventImpact.Attention, 0),
        new("Ntfs", 55, "System", "NtfsCorrupt", EventImpact.Serious),
        new("Microsoft-Windows-Ntfs", 55, "System", "NtfsCorrupt", EventImpact.Serious),
        new("storahci", 129, "System", "StorageReset", EventImpact.Attention, 0),
        new("stornvme", 129, "System", "StorageReset", EventImpact.Attention, 0),
        new("VBScriptDeprecationAlert", 4096, "Application", "VbScriptDeprecation", EventImpact.Informational),
    ];

    public static EventInterpretation Interpret(WindowsEvent value)
    {
        var rule = Array.Find(Rules, r => r.Id == value.Id &&
            string.Equals(r.Provider, value.Provider, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.Channel, value.Channel, StringComparison.OrdinalIgnoreCase));
        var subject = Field(value, rule?.Subject ?? -1);
        if (rule?.Key == "DotNetCrash" && DotNetApplication().Match(value.Message) is { Success: true } match)
            subject = Clean(match.Groups[1].Value);
        // Sem componente identificado, só mensagens equivalentes (ignorando GUIDs e contadores) são agrupadas.
        // Provedor sem descrição registrada deixa o XML como mensagem; horário e RecordID separariam tudo.
        var content = value.Message.StartsWith("<Event ", StringComparison.Ordinal)
            ? string.Join("|", value.Data ?? []) : value.Message;
        var identity = subject is null ? Volatile().Replace(content, "#") : subject + "|" + Field(value, rule?.Path ?? -1);
        var facts = (rule?.Facts ?? []).Select(f => (f.Label, Value: Field(value, f.Index)))
            .Where(f => f.Value is not null).Select(f => (f.Label, f.Value!)).ToArray();
        var impact = value.Level == 1 ? EventImpact.Serious
            : rule?.Impact ?? (value.Level is 2 or 3 ? EventImpact.Attention : EventImpact.Informational);
        return new(rule?.Key, impact, subject, identity, facts);
    }

    private static string? Field(WindowsEvent value, int index) =>
        index >= 0 && value.Data is { } data && index < data.Count ? Clean(data[index]) : null;

    private static string? Clean(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length == 0 ? null : text[..Math.Min(text.Length, 120)];
    }

    [GeneratedRegex(@"^Application:\s*(\S.*?)\s*$", RegexOptions.Multiline)]
    private static partial Regex DotNetApplication();

    [GeneratedRegex(@"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}|0x[0-9a-fA-F]+|\d{4,}")]
    private static partial Regex Volatile();
}
