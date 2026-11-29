using System.IO;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Startup;

internal sealed class StartupStoreTaskSource : IStartupSource
{
    private sealed record ManifestTask(string Family, string AppId, string TaskId, string DisplayName);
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
                            }
                        }
                    } catch { $partial = $true }
                })
                ConvertTo-Json -InputObject @{ Rows = $rows; Partial = $partial } -Depth 3 -Compress
            } catch { exit 21 }
            """);
        var result = ProcessRunner.RunAsync(start, cancellationToken: deadline.Token).GetAwaiter().GetResult();
        token.ThrowIfCancellationRequested();
        if (result is { StartFailed: false, Cancelled: false, Interrupted: false, HasExitCode: true, ExitCode: 0 })
        {
            var scan = JsonSerializer.Deserialize<Scan>(string.Join("", result.Output));
            if (scan?.Rows is not null)
            {
                var valid = scan.Rows.Where(row => Safe(row.Family) && Safe(row.AppId) && Safe(row.TaskId))
                    .DistinctBy(row => (row.Family, row.AppId, row.TaskId));
                entries.AddRange(valid.Select(row => new StartupEntry($"store:{row.Family}!{row.AppId}:{row.TaskId}",
                    Safe(row.DisplayName) && !row.DisplayName.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)
                        ? row.DisplayName : row.TaskId, null, StartupSource.StoreTask, StartupStatus.Unknown,
                    row.Family, null, null, null, Protection: LocalizationService.Source("Startup.StoreTaskManaged"))));
                if (!scan.Partial) return;
            }
        }
        warnings.Add(LocalizationService.Source("Message.0IncompleteScan", Label));
    }

    private static bool Safe(string? value) => value is { Length: > 0 and <= 255 } &&
        !value.Any(ch => char.IsControl(ch) || ch is '\\' or '/' or '!' or ':');
}
