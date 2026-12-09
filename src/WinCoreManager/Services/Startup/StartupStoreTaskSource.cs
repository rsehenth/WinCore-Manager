using System.IO;
using System.Security.Principal;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Startup;

internal sealed class StartupStoreTaskSource : IStartupSource
{
    // Task Manager's own switch, per user: 0 off, 1 off by the user, 2 on, 3 off by policy, 4 on by policy.
    private const string StateRoot = @"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    internal static Func<string, string, int?> ReadState { get; set; } = (family, task) =>
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        if (identity.User is not { } sid) return -1;
        var classes = sid.Value + "_Classes";
        var relative = StatePath(family, task);
        using var key = Microsoft.Win32.Registry.Users.OpenSubKey($@"{classes}\{relative}");
        if (key is null) return null;
        if (!WindowsStartupRunRegistry.MatchesPath(key.Handle, $@"\REGISTRY\USER\{classes}", relative)) return -1;
        return key.GetValue("State") switch { int value => value, null => null, _ => -1 };
    };

    internal static Func<string, string, int, int, CancellationToken, bool> CompareState { get; set; } =
        (family, task, before, after, token) => WindowsStartupRunRegistry.CompareStoreTaskState(StatePath(family, task), before, after, token);
    private static string StatePath(string family, string task) => $@"{StateRoot}\{family}\{task}";

    // The fingerprint is the observed state, so a change made elsewhere since the scan is a conflict, never overwritten.
    internal static (StartupStatus Status, string Fingerprint, bool Policy) Evaluate(int? state) => state switch
    {
        null => (StartupStatus.Unknown, "store:unregistered", true),
        0 or 1 => (StartupStatus.Disabled, $"store:{state}", false),
        2 => (StartupStatus.Enabled, "store:2", false),
        3 => (StartupStatus.Disabled, "store:3", true),
        4 => (StartupStatus.Enabled, "store:4", true),
        _ => (StartupStatus.Unknown, $"store:{state}", true),
    };

    internal static StartupChangeResult SetEnabled(StartupEntry expected, bool enabled, Func<StartupChangeResult> conflict,
        CancellationToken token = default)
    {
        var parts = expected.Id.StartsWith("store:", StringComparison.Ordinal) ? expected.Id[6..].Split('!', ':') : [];
        if (parts is not [var family, var app, var task] || !SafeIdentifier(family) || !SafeIdentifier(app) ||
            !SafeIdentifier(task) || expected.Source != StartupSource.StoreTask || expected.Location != family || expected.Fingerprint is null)
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));
        var state = ReadState(family, task);
        var current = Evaluate(state);
        if (current.Fingerprint != expected.Fingerprint || current.Status != expected.Status) return conflict();
        if (!expected.CanChange || current.Policy || state is null || Environment.IsPrivilegedProcess)
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Startup.StoreTaskManaged"));
        if (current.Status == (enabled ? StartupStatus.Enabled : StartupStatus.Disabled))
            return new(StartupChangeStatus.Unchanged, LocalizationService.Source("Message.NoChangeNeeded"));
        if (!CompareState(family, task, state.Value, enabled ? 2 : 1, token)) return conflict();
        return ReadState(family, task) == (enabled ? 2 : 1)
            ? new(StartupChangeStatus.Applied, LocalizationService.Source("Message.ChangesTakeEffectAtTheNextSignIn"))
            : new(StartupChangeStatus.Unconfirmed, LocalizationService.Source("Message.CouldNotFinishChangingTheEntry"));
    }

    private sealed record ManifestTask(string Family, string AppId, string TaskId, string DisplayName, string? InstallLocation);
    private sealed record Scan(ManifestTask[] Rows, bool Partial);
    public string Label => LocalizationService.Source("Startup.StoreTask");

    public void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        var start = OfficialAppx.CreateStartInfo(OfficialAppx.LoadAppx + """

            try {
                $partial = $false
                $rows = @(foreach ($package in @(Get-CurrentPackages)) {
                    try {
                        $manifest = Get-AppxPackageManifest -Package $package.PackageFullName -ErrorAction Stop
                        foreach ($node in $manifest.SelectNodes("//*[local-name()='Application']/*[local-name()='Extensions']/*[local-name()='Extension' and @Category='windows.startupTask']/*[local-name()='StartupTask']")) {
                            [pscustomobject]@{
                                Family = [string]$package.PackageFamilyName
                                AppId = [string]$node.ParentNode.ParentNode.ParentNode.GetAttribute('Id')
                                TaskId = [string]$node.GetAttribute('TaskId')
                                DisplayName = [string]$node.GetAttribute('DisplayName')
                                InstallLocation = [string]$package.InstallLocation
                            }
                        }
                    } catch { $partial = $true }
                })
                ConvertTo-Json -InputObject @{ Rows = $rows; Partial = $partial } -Depth 3 -Compress
            } catch { exit 21 }
            """);
        var result = ProcessRunner.RunAsync(start, cancellationToken: deadline.Token).GetAwaiter().GetResult();
        token.ThrowIfCancellationRequested();
        if (result is { StartFailed: false, Cancelled: false, Interrupted: false, HasExitCode: true, ExitCode: 0, OutputIncomplete: false })
        {
            var scan = JsonSerializer.Deserialize<Scan>(string.Join("", result.Output));
            if (scan?.Rows is not null)
            {
                var valid = scan.Rows.Where(row => SafeIdentifier(row.Family) && SafeIdentifier(row.AppId) && SafeIdentifier(row.TaskId))
                    .GroupBy(row => $"{row.Family}!{row.TaskId}", StringComparer.OrdinalIgnoreCase);
                entries.AddRange(valid.Select(group =>
                {
                    var row = group.First();
                    var (status, fingerprint, policy) = Evaluate(ReadStateOrNull(row.Family, row.TaskId));
                    return new StartupEntry($"store:{row.Family}!{row.AppId}:{row.TaskId}",
                        Safe(row.DisplayName) && !row.DisplayName.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)
                            ? row.DisplayName : row.TaskId, null, StartupSource.StoreTask, status,
                        row.Family, null, null, null,
                        Protection: policy || Environment.IsPrivilegedProcess || group.Skip(1).Any()
                            ? LocalizationService.Source("Startup.StoreTaskManaged") : null, Fingerprint: fingerprint)
                    { PackageIconRoot = row.InstallLocation };
                }));
                if (!scan.Partial) return;
            }
        }
        warnings.Add(LocalizationService.Source("Message.0IncompleteScan", Label));
    }

    // An unreadable state stays visible but protected instead of failing the whole source.
    private static int? ReadStateOrNull(string family, string task)
    {
        try { return ReadState(family, task); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return -1; }
    }

    private static bool Safe(string? value) => value is { Length: > 0 and <= 255 } &&
        !value.Any(ch => char.IsControl(ch) || ch is '\\' or '/' or '!' or ':');
    private static bool SafeIdentifier(string? value) => value is { Length: > 0 and <= 255 } &&
        char.IsAsciiLetterOrDigit(value[0]) && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_');
}
