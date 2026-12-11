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
    private sealed record TaskEvaluation(string? Protection, bool IsMachineScoped, bool RequiresElevation, string? ChangeNote);
    private readonly string? _userSid = CurrentSid();
    private readonly string? _userName = CurrentUserName();
    private bool CanElevate() => (canElevate ?? ElevatedMaintenanceRunner.CanUseWinCoreWorker)();

    internal StartupChangeResult SetEnabled(StartupEntry expected, bool enabled, CancellationToken token)
    {
        if (!expected.CanChange || expected.Source != StartupSource.ScheduledTask ||
            expected.Id != $"task:{expected.Location}" || !ValidPath(expected.Location))
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));
        if (expected.RequiresElevation && !Environment.IsPrivilegedProcess)
            return new(StartupChangeStatus.AccessDenied, LocalizationService.Source("Message.YouDoNotHavePermissionToChangeThis2"));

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
                    var xml = (string)task.Xml;
                    var current = Parse((string)task.Path, (string)task.Name, before, xml);
                    if (current is null || !current.CanChange || current.Id != expected.Id ||
                        current.Fingerprint != expected.Fingerprint || current.Status != expected.Status ||
                        current.FilePath is not { } file) return Conflict();
                    if (before == enabled) return new(StartupChangeStatus.Unchanged, LocalizationService.Source("Message.NoChangeNeeded"));

                    var store = IsMachineScopedXml(xml) ? machineTaskBackups : taskBackups;
                    if (store is null)
                        return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));
                    using var held = store.Lock();
                    var key = BackupKey(expected.Id);

                    using var pins = new WindowsStartupFileMove.DirectoryPins();
                    pins.Pin(Path.GetDirectoryName(file)!);
                    using var image = WindowsStartupFileMove.OpenVerifiedFileForRead(file);
                    if (products.VerifiedPublisher(file) is null) return Conflict();
                    return ApplyTaskState(store, key, current, enabled, ReadLatest, value => task.Enabled = value, token);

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

    private static bool StoredTask(Functional.FunctionalStateStore? store, string id, string fingerprint, bool active)
    {
        try
        {
            return store?.Read<TaskBackup>(BackupKey(id)) is { Version: 1, Before: true, After: false } backup &&
                backup.Id == id && backup.Fingerprint == fingerprint && !active;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException) { return false; }
    }

    private TaskEvaluation EvaluateTask(XElement root, string path, string name, XElement[] triggers,
        StartupTarget target, StartupProduct? product)
    {
        if (taskBackups is null && machineTaskBackups is null)
            return new(LocalizationService.Source("Message.ScheduledTasksAreReadOnly"), false, false, null);
        if (!ValidPath(path))
            return new(LocalizationService.Source("Startup.TaskSystemPathProtected"), false, false, null);

        var ns = root.Name.Namespace;
        if (triggers.Any(t => t.Name == ns + "BootTrigger"))
            return new(LocalizationService.Source("Startup.TaskBootTriggerProtected"), false, false, null);

        var logonTriggers = triggers.Where(t => t.Name == ns + "LogonTrigger").ToArray();
        if (logonTriggers.Length == 0 || !logonTriggers.Any(t => (string?)t.Element(ns + "Enabled") is not ("false" or "0")))
            return new(LocalizationService.Source("Startup.TaskLogonTriggerInactive"), false, false, null);

        if (target.Path is not { } file || target.Problem is not null)
            return new(LocalizationService.Source("Startup.TaskIndirectActionProtected"), false, false, null);

        if (policy.RegistryProtection(product, name, file) is { } regProtection)
            return new(regProtection, false, false, null);
        if (policy.PersonalShortcutProtection(target, product, name) is { } targetProtection)
            return new(targetProtection, false, false, null);

        var principals = root.Element(ns + "Principals")?.Elements().ToArray();
        if (principals is not [var principal])
            return new(LocalizationService.Source("Startup.TaskPrincipalUnsupported"), false, false, null);

        var isCurrentUserTask = IsCurrentUserPrincipal(principal, logonTriggers, ns);
        if (!isCurrentUserTask)
        {
            var userId = ((string?)principal.Element(ns + "UserId"))?.Trim();
            var groupId = ((string?)principal.Element(ns + "GroupId"))?.Trim();
            if (string.IsNullOrEmpty(userId) && string.IsNullOrEmpty(groupId))
                return new(LocalizationService.Source("Startup.TaskPrincipalUnsupported"), true, false, null);
        }

        if (products.VerifiedPublisher(file) is null)
            return new(LocalizationService.Source("Startup.TaskSignatureRequired"), !isCurrentUserTask, false, null);

        var isMachineScoped = !isCurrentUserTask;
        var requiresElevation = isMachineScoped && !Environment.IsPrivilegedProcess;
        if (isMachineScoped)
        {
            if (machineTaskBackups is null || (requiresElevation && !CanElevate()))
                return new(LocalizationService.Source("Startup.ElevationUnavailable"), true, requiresElevation, null);
        }
        else if (taskBackups is null)
        {
            return new(LocalizationService.Source("Message.ScheduledTasksAreReadOnly"), false, false, null);
        }

        var allTriggers = root.Element(ns + "Triggers")?.Elements().ToArray() ?? [];
        var hasOtherTriggers = allTriggers.Any(t => t.Name != ns + "LogonTrigger");
        var changeNote = hasOtherTriggers ? LocalizationService.Source("Startup.TaskMultipleTriggersNote") : null;
        return new(null, isMachineScoped, requiresElevation, changeNote);
    }

    private bool IsCurrentUserPrincipal(XElement principal, XElement[] logonTriggers, XNamespace ns)
    {
        if (_userSid is null) return false;
        var userId = ((string?)principal.Element(ns + "UserId"))?.Trim();
        var groupId = ((string?)principal.Element(ns + "GroupId"))?.Trim();
        var logonType = ((string?)principal.Element(ns + "LogonType"))?.Trim();
        var runLevel = ((string?)principal.Element(ns + "RunLevel"))?.Trim();
        return MatchesCurrentUser(userId)
            && string.IsNullOrEmpty(groupId)
            && logonType is (null or "" or "InteractiveToken" or "InteractiveTokenOrPassword")
            && runLevel is (null or "" or "LeastPrivilege")
            && logonTriggers.All(t =>
            {
                var triggerUser = ((string?)t.Element(ns + "UserId"))?.Trim();
                return string.IsNullOrEmpty(triggerUser) || MatchesCurrentUser(triggerUser);
            });
    }

    private bool MatchesCurrentUser(string? identifier) =>
        !string.IsNullOrWhiteSpace(identifier)
        && (string.Equals(_userSid, identifier, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(_userName) && string.Equals(_userName, identifier, StringComparison.OrdinalIgnoreCase)));

    private bool IsMachineScopedXml(string xml)
    {
        using var reader = System.Xml.XmlReader.Create(new StringReader(xml), new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576,
        });
        var root = XDocument.Load(reader).Root;
        if (root is null) return true;
        var ns = root.Name.Namespace;
        var principals = root.Element(ns + "Principals")?.Elements().ToArray();
        var logonTriggers = root.Element(ns + "Triggers")?.Elements()
            .Where(e => e.Name == ns + "LogonTrigger").ToArray() ?? [];
        return principals is not [var principal] || !IsCurrentUserPrincipal(principal, logonTriggers, ns);
    }

    private static readonly string[] ProtectedNamespaces =
    [
        @"\Microsoft\Windows",
        @"\Microsoft\OneCore",
        @"\Microsoft\XblGameSave",
    ];

    internal static bool ValidPath(string? path) => path is { Length: > 1 and <= 238 } && path[0] == '\\' &&
        !ProtectedNamespaces.Any(prefix => path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase)) &&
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

    private static string? CurrentUserName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return string.IsNullOrWhiteSpace(identity.Name) ? null : identity.Name;
    }

    private static StartupChangeResult Conflict() => new(StartupChangeStatus.Conflict,
        LocalizationService.Source("Message.TheEntryChangedIsInUseOrIs"));

    private static StartupChangeResult Unconfirmed() => new(StartupChangeStatus.Unconfirmed,
        LocalizationService.Source("Startup.TaskChangeUnconfirmed"));
}
