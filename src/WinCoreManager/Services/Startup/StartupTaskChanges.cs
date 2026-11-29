using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Startup;

internal sealed partial class StartupTaskSource
{
    private sealed record TaskBackup(int Version, string Id, string Fingerprint, bool Before, bool After);
    private readonly string? _userSid = CurrentSid();

    internal StartupChangeResult SetEnabled(StartupEntry expected, bool enabled, CancellationToken token)
    {
        if (taskBackups is null || !expected.CanChange || expected.Source != StartupSource.ScheduledTask ||
            expected.Id != $"task:{expected.Location}" || !ValidPath(expected.Location) || Environment.IsPrivilegedProcess)
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));
        using var held = taskBackups.Lock();
        var key = BackupKey(expected.Id);
        var type = Type.GetTypeFromProgID("Schedule.Service", true)!;
        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            var separator = expected.Location.LastIndexOf('\\');
            dynamic folder = service.GetFolder(separator == 0 ? @"\" : expected.Location[..separator]);
            try
            {
                dynamic task = folder.GetTask(expected.Location[(separator + 1)..]);
                try
                {
                    var before = (bool)task.Enabled;
                    var current = Parse((string)task.Path, (string)task.Name, before, (string)task.Xml);
                    if (current is null || !current.CanChange || current.Id != expected.Id ||
                        current.Fingerprint != expected.Fingerprint || current.Status != expected.Status ||
                        current.FilePath is not { } file) return Conflict();
                    if (before == enabled) return new(StartupChangeStatus.Unchanged, LocalizationService.Source("Message.NoChangeNeeded"));

                    using var pins = new WindowsStartupFileMove.DirectoryPins();
                    pins.Pin(Path.GetDirectoryName(file)!);
                    using var image = WindowsStartupFileMove.OpenVerifiedFileForRead(file);
                    if (products.VerifiedPublisher(file) is null) return Conflict();
                    return ApplyTaskState(taskBackups, key, current, enabled, ReadLatest, value => task.Enabled = value, token);

                    StartupEntry? ReadLatest()
                    {
                        dynamic verified = folder.GetTask(expected.Location[(separator + 1)..]);
                        try { return Parse((string)verified.Path, (string)verified.Name, (bool)verified.Enabled, (string)verified.Xml); }
                        finally { Marshal.ReleaseComObject(verified); }
                    }
                }
                finally { Marshal.ReleaseComObject(task); }
            }
            finally { Marshal.ReleaseComObject(folder); }
        }
        finally { Marshal.ReleaseComObject(service); }
    }

    internal static StartupChangeResult ApplyTaskState(Functional.FunctionalStateStore store, string key,
        StartupEntry current, bool enabled, Func<StartupEntry?> read, Action<bool> write, CancellationToken token)
    {
        if (!current.CanChange || current.Source != StartupSource.ScheduledTask) return Conflict();
        var before = current.Status == StartupStatus.Enabled;
        if (before == enabled) return new(StartupChangeStatus.Unchanged, LocalizationService.Source("Message.NoChangeNeeded"));
        var backup = store.Read<TaskBackup>(key);
        if (backup is not null && (backup.Version != 1 || backup.Id != current.Id ||
            backup.Fingerprint != current.Fingerprint || backup.Before == backup.After)) return Conflict();
        token.ThrowIfCancellationRequested();
        if (!Matches(read(), current.Status)) return Conflict();
        if (backup is null) store.Save(key, new TaskBackup(1, current.Id, current.Fingerprint!, before, enabled));
        if (token.IsCancellationRequested)
        {
            if (backup is null) store.Delete(key);
            return new(StartupChangeStatus.Cancelled, LocalizationService.Source("Message.TheChangeWasCanceledBeforeWriting"));
        }
        try
        {
            // The scheduler does not offer a transaction. Recheck consented identity at the write boundary.
            if (!Matches(read(), current.Status)) return Conflict();
            write(enabled);
            if (!Matches(read(), enabled ? StartupStatus.Enabled : StartupStatus.Disabled)) return Unconfirmed();
            if (backup?.Before == enabled) store.Delete(key);
            return new(StartupChangeStatus.Applied, LocalizationService.Source("Message.ChangesTakeEffectAtTheNextSignIn"));
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return Unconfirmed(); }

        bool Matches(StartupEntry? entry, StartupStatus state) => entry is { CanChange: true } &&
            entry.Id == current.Id && entry.Fingerprint == current.Fingerprint && entry.Status == state;
    }

    private static string BackupKey(string id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant())));

    private bool StoredTask(string id, string fingerprint, bool active)
    {
        try
        {
            return taskBackups?.Read<TaskBackup>(BackupKey(id)) is { Version: 1, Before: true, After: false } backup &&
                backup.Id == id && backup.Fingerprint == fingerprint && !active;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException) { return false; }
    }

    private bool EligibleTask(XElement root, string path, string name, XElement[] triggers,
        StartupTarget target, StartupProduct? product)
    {
        if (taskBackups is null || _userSid is null || Environment.IsPrivilegedProcess || !ValidPath(path) ||
            target.Path is not { } file || !string.IsNullOrWhiteSpace(target.Arguments) ||
            policy.RegistryProtection(product, name, file) is not null ||
            policy.PersonalShortcutProtection(target, product, name) is not null) return false;
        var ns = root.Name.Namespace;
        var allTriggers = root.Element(ns + "Triggers")?.Elements().ToArray();
        var principals = root.Element(ns + "Principals")?.Elements().ToArray();
        return allTriggers is [var logon] && triggers.Length == 1 && logon.Name == ns + "LogonTrigger" &&
            (string?)logon.Element(ns + "Enabled") is not ("false" or "0") &&
            _userSid.Equals((string?)logon.Element(ns + "UserId"), StringComparison.OrdinalIgnoreCase) &&
            principals is [var principal] && _userSid.Equals((string?)principal.Element(ns + "UserId"), StringComparison.OrdinalIgnoreCase) &&
            (string?)principal.Element(ns + "LogonType") == "InteractiveToken" &&
            (string?)principal.Element(ns + "RunLevel") is (null or "LeastPrivilege") &&
            principal.Element(ns + "GroupId") is null && products.VerifiedPublisher(file) is not null;
    }

    internal static bool ValidPath(string? path) => path is { Length: > 1 and <= 238 } && path[0] == '\\' &&
        !path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) &&
        !path.StartsWith(@"\Microsoft Corporation\", StringComparison.OrdinalIgnoreCase) &&
        path[1..].Split('\\').All(segment => segment is { Length: > 0 } && segment is not ("." or "..") &&
            !segment.Any(ch => char.IsControl(ch) || ch is ':' or '/' or '*' or '?'));

    private static string Fingerprint(XElement root)
    {
        var copy = new XElement(root);
        copy.Element(copy.Name.Namespace + "Settings")?.Element(copy.Name.Namespace + "Enabled")?.Remove();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(copy.ToString(SaveOptions.DisableFormatting))));
    }

    private static string? CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    private static StartupChangeResult Conflict() => new(StartupChangeStatus.Conflict,
        LocalizationService.Source("Message.TheEntryChangedIsInUseOrIs"));

    private static StartupChangeResult Unconfirmed() => new(StartupChangeStatus.Unconfirmed,
        LocalizationService.Source("Startup.TaskChangeUnconfirmed"));
}
