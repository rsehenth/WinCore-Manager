using System.IO;
using System.Text.RegularExpressions;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Tests;

// Stable Etapa 09B: installer repair (M-01), installed update handoff and relaunch (B-02), DLL search (B-01), legacy message (B-03).
public sealed class StableEtapa09bTests
{
    private static string Read(params string[] relative) => File.ReadAllText(Path.Combine([BenchmarkScoringTests.RepoRoot(), .. relative]));

    [Fact]
    public async Task Installed_update_waits_for_elevated_setup_and_stays_open_when_setup_ends_first()
    {
        var polls = 0;
        Assert.Equal(SetupHandoff.Elevated, await InstalledUpdate.WaitForElevationAsync(
            () => ++polls >= 3, () => false, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(5), default));
        Assert.Equal(SetupHandoff.Exited, await InstalledUpdate.WaitForElevationAsync(
            () => false, () => true, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(5), default));
        Assert.Equal(SetupHandoff.TimedOut, await InstalledUpdate.WaitForElevationAsync(
            () => false, () => false, TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(5), default));
        // Setup can signal and finish between two polls: that is still an elevated handoff.
        var signalled = false;
        Assert.Equal(SetupHandoff.Elevated, await InstalledUpdate.WaitForElevationAsync(
            () => signalled, () => signalled = true, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(5), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InstalledUpdate.WaitForElevationAsync(
            () => false, () => false, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(5), new CancellationToken(true)));
    }

    [Fact]
    public void Setup_signal_is_detected_only_while_setup_holds_it()
    {
        var name = InstalledUpdate.SignalName(Guid.NewGuid());
        Assert.False(InstalledUpdate.SignalExists(name));
        using (new EventWaitHandle(true, EventResetMode.ManualReset, name)) Assert.True(InstalledUpdate.SignalExists(name));
        Assert.False(InstalledUpdate.SignalExists(name));
    }

    [Fact]
    public void Installed_update_starts_setup_without_elevation_and_with_a_matching_signal_id()
    {
        var id = Guid.Parse("0123456789abcdef0123456789abcdef");
        Assert.Equal("/SILENT /NORESTART /WINCOREUPDATE /WINCOREUPDATEID=0123456789abcdef0123456789abcdef /LANG=es",
            InstalledUpdate.LaunchArguments("es", id));
        Assert.EndsWith(@"\WinCoreManager.UpdateSetup.0123456789abcdef0123456789abcdef", InstalledUpdate.SignalName(id));
        var source = Read("src", "WinCoreManager", "Services", "SelfUpdate", "InstalledUpdate.cs");
        Assert.DoesNotContain("Verb =", source, StringComparison.Ordinal);

        var script = Read("installer", "WinCoreManager.iss");
        Assert.Contains("if ApplicationUpdate and IsAdmin and IsUpdateId(Id) then", script);
        Assert.Contains("'Local\\WinCoreManager.UpdateSetup.' + Id", script);
        var postInstall = script[script.IndexOf("procedure CurStepChanged", StringComparison.Ordinal)..];
        postInstall = postInstall[..postInstall.IndexOf("end;\r\n\r\n", StringComparison.Ordinal)];
        Assert.True(postInstall.IndexOf("ReleaseLease(Lease)", StringComparison.Ordinal) <
            postInstall.IndexOf("ExecAsOriginalUser(", StringComparison.Ordinal));
        Assert.Contains("'--setup-finish'", postInstall);
    }

    [Fact]
    public void Installed_copies_restrict_dll_search_before_every_worker_mode()
    {
        var app = Read("src", "WinCoreManager", "App.xaml.cs");
        var restriction = app.IndexOf("SetupInstallation.RestrictDllSearch()", StringComparison.Ordinal);
        Assert.True(restriction > 0);
        Assert.Equal(restriction, app.LastIndexOf("SetupInstallation.RestrictDllSearch()", StringComparison.Ordinal));
        foreach (var mode in new[] { "StandardWinGetWorker.Option", "ElevatedMaintenanceRunner.WorkerOption",
                     "ElevatedStartupRunner.WorkerOption", "\"--verify-wincore-package\"", "AdministratorHandoff.Parse(" })
            Assert.True(restriction < app.IndexOf(mode, StringComparison.Ordinal), mode);
    }

    [Fact]
    public void Repair_and_uninstall_accept_only_independent_proof_when_the_deployment_path_is_missing()
    {
        var script = Read("installer", "WinCoreManager.iss");
        var check = Regex.Match(script, @"function DestinationError\(.*?\r\nend;", RegexOptions.Singleline).Value;
        // The marker proof sits before every other ownership decision and never replaces the destination checks.
        Assert.True(check.IndexOf("if not HasMarker(Registered) then", StringComparison.Ordinal) <
            check.IndexOf("Result := CustomMessage('UnsafeDestination');", StringComparison.Ordinal));
        Assert.Contains("CompareText(ExtractFileDir(Directory), ProgramFiles)", check);
        Assert.Contains("not SafeTree(Directory)", check);
        Assert.Contains("(FILE_ATTRIBUTE_DIRECTORY or FILE_ATTRIBUTE_REPARSE_POINT)", script);
        Assert.Contains("Error := DestinationError(Directory, ModeUninstall);", script);
        Assert.DoesNotContain("RequireOwned", script);
        // [UninstallDelete] runs last, so an interrupted uninstall still leaves the marker that proves ownership.
        Assert.Contains("Type: files; Name: \"{app}\\WinCoreManager.installed\"", script);
        Assert.Contains("if Step = usUninstall then", script);
        foreach (var language in new[] { "en", "es", "ptbr" })
        {
            Assert.Matches($@"(?m)^{language}\.LegacyInstallation=.+%1", script);
            Assert.Matches($@"(?m)^{language}\.UnverifiedInstallation=.+", script);
        }
    }
}
