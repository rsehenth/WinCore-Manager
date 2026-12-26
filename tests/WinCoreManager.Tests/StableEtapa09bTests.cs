using System.IO;
using System.Text.RegularExpressions;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Tests;

// Stable Etapa 09B: installer repair (M-01), installed update elevation (B-02, reverted by owner decision), DLL search (B-01), legacy message (B-03).
public sealed partial class DualDistributionTests
{
    private static string Read(params string[] relative) => File.ReadAllText(Path.Combine([BenchmarkScoringTests.RepoRoot(), .. relative]));

    [Fact]
    public void Installed_update_keeps_the_direct_elevation_of_the_pinned_installer_and_the_final_page_choice()
    {
        // Owner decision in Etapa 09B: the verified, pinned EXE is elevated directly. Since 1.1.9 the final page also reopens the app.
        var source = Read("src", "WinCoreManager", "Services", "SelfUpdate", "InstalledUpdate.cs");
        Assert.Contains("Verb = \"runas\"", source);
        Assert.Contains("Arguments = $\"/WINCOREUPDATE /NORESTART /LANG={language}\"", source);
        var script = Read("installer", "WinCoreManager.iss");
        foreach (var removed in new[] { "ExecAsOriginalUser", "CreateEventW", "WINCOREUPDATEID", "UpdateSignal" })
            Assert.DoesNotContain(removed, script, StringComparison.Ordinal);

        // The final page offers to open the app, selected by default, never elevated and never in silent runs.
        var launch = Assert.Single(script.Split('\n'), line => line.Contains("\"--setup-finish\"", StringComparison.Ordinal));
        Assert.EndsWith("Flags: nowait postinstall skipifsilent runasoriginaluser", launch.TrimEnd());
        // The administrator option comes first, waits and starts unselected; it is independent and also absent from silent runs.
        var administrator = Assert.Single(script.Split('\n'), line => line.Contains("\"--setup-administrator\"", StringComparison.Ordinal));
        Assert.EndsWith("Flags: postinstall unchecked skipifsilent runasoriginaluser", administrator.TrimEnd());
        Assert.True(script.IndexOf(administrator, StringComparison.Ordinal) < script.IndexOf(launch, StringComparison.Ordinal));
        // The keyboard starts on opening the app, the last option, so a stray Space cannot select the administrator one.
        Assert.Contains("WizardForm.RunList.ItemIndex := WizardForm.RunList.Items.Count - 1;", script);
        Assert.Contains("WizardForm.RunList.OnEnter := @RunListEnter;", script);
        foreach (var language in new[] { "en", "es", "ptbr" })
        {
            Assert.Matches($@"(?m)^{language}\.OpenWhenFinished=.+", script);
            Assert.Matches($@"(?m)^{language}\.StartAsAdministrator=.+%n.+", script);
        }
    }

    [Theory]
    [InlineData(false, false, false, SetupFinish.OpenHere, 0)] // Setup already returned to the original user.
    [InlineData(true, false, false, SetupFinish.HandedOver, 1)] // App update, or Setup run as administrator.
    [InlineData(true, true, false, SetupFinish.OpenHere, 0)] // UAC off: Start opens it with the same rights.
    [InlineData(true, false, true, SetupFinish.OpenFromStart, 1)] // Another account's desktop: never open elevated instead.
    public void Setup_opens_the_app_once_and_only_elevated_when_the_desktop_has_no_standard_mode(bool elevated,
        bool alwaysPrivileged, bool refused, object expected, int launches)
    {
        var started = 0;
        var finish = SetupFinisher.Open(elevated, () => alwaysPrivileged, () =>
        {
            started++;
            if (refused) throw new System.ComponentModel.Win32Exception(5);
        });
        Assert.Equal((SetupFinish)expected, finish);
        Assert.Equal(launches, started);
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
