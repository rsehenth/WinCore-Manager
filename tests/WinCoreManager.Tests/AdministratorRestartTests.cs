using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed partial class AdministratorRestartTests
{
    private const string Token = "1480fd41ee93420fbf9970420c6568e7";

    [Fact]
    public void The_child_accepts_only_a_fixed_page_and_a_single_handoff()
    {
        var request = Assert.IsType<AdministratorHandoff>(
            AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Sensors"]));
        Assert.Equal(AdministratorPage.Sensors, request.Page);
        Assert.Equal(123, request.ParentPid);
        Assert.Equal($"WinCore.Manager.Admin.{Token}", request.PipeName);
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Sensors", "--install"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "99"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "1"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, @"C:\payload.exe"]));
    }

    [Fact]
    public async Task A_busy_standard_window_does_not_request_Uac()
    {
        Assert.Equal(AdministratorRestartResult.Failed,
            await AdministratorRestart.RequestAsync(AdministratorPage.Settings, () => false));
    }

    [Fact]
    public void Retired_driver_handoff_is_rejected_and_other_page_values_remain_stable()
    {
        const string update = "6eecd4c34bc347439d1afed85dd5aaea";
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Drivers"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Drivers", $"{update}:7"]));
        Assert.False(Enum.IsDefined(typeof(AdministratorPage), 2));
        Assert.Equal(3, (int)AdministratorPage.Startup);
        Assert.Equal(8, (int)AdministratorPage.ResidueCleanup);
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Drivers", $"{update}:0"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Drivers", $"{update}:7,{update}:8"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Startup", $"{update}:7"]));
    }

    [Fact]
    public void Residue_handoff_accepts_a_validated_payload_only_on_the_residue_page()
    {
        var payload = NewPayload();
        var valid = Assert.IsType<AdministratorHandoff>(AdministratorHandoff.Parse(
            [AdministratorHandoff.Option, "123", Token, "ResidueCleanup", payload.Serialize()]));
        Assert.Equal(AdministratorPage.ResidueCleanup, valid.Page);
        Assert.Equal(payload, valid.ResidueSelection);

        var plain = Assert.IsType<AdministratorHandoff>(
            AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "ResidueCleanup"]));
        Assert.Null(plain.ResidueSelection);

        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "ResidueCleanup", "{invalid"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "ResidueCleanup", "{}"]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "Drivers", payload.Serialize()]));
        Assert.Null(AdministratorHandoff.Parse(
            [AdministratorHandoff.Option, "123", Token, "ResidueCleanup", NewPayload(residuePath: @"relative\path").Serialize()]));
        Assert.Null(AdministratorHandoff.Parse([AdministratorHandoff.Option, "123", Token, "ResidueCleanup",
            new string('a', 4600)]));
    }

    [Fact]
    public void Residue_payload_round_trips_and_validates()
    {
        var program = new WinCoreManager.Models.InstalledProgram
        {
            Name = "Revo Uninstaller Pro",
            Publisher = "VS Revo Group",
            RegistryKeyName = "RevoUninstallerPro",
            RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RevoUninstallerPro",
            Is64Bit = true,
            InstallLocation = @"C:\ProgramData\VS Revo Group\Revo Uninstaller Pro",
        };
        const string residue = @"C:\ProgramData\VS Revo Group\Revo Uninstaller Pro";
        var payload = ResidueRemovalPayload.FromProgram(program, residue);

        Assert.NotNull(payload);
        var parsed = ResidueRemovalPayload.Parse(payload!.Serialize());
        Assert.Equal(payload, parsed);
        Assert.Equal(program.RegistryPath, parsed!.ToProgram().RegistryPath);
        Assert.Equal(program.Name, parsed.ToProgram().Name);
        Assert.Equal(program.RegistryKeyName, parsed.ToProgram().RegistryKeyName);

        Assert.Null(ResidueRemovalPayload.Parse(string.Empty));
        Assert.Null(ResidueRemovalPayload.Parse("{\"name\":1}"));
        Assert.Null(ResidueRemovalPayload.FromProgram(program, @"relative\path"));
        Assert.Null(ResidueRemovalPayload.FromProgram(new WinCoreManager.Models.InstalledProgram
        {
            Name = "x", RegistryKeyName = "k", RegistryPath = string.Empty,
        }, residue));
    }

    private static ResidueRemovalPayload NewPayload(string residuePath = @"C:\ProgramData\VS Revo Group\Revo Uninstaller Pro") =>
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RevoUninstallerPro",
            "RevoUninstallerPro", true, "Revo Uninstaller Pro", "VS Revo Group",
            @"C:\ProgramData\VS Revo Group\Revo Uninstaller Pro", residuePath);

    [Theory]
    [InlineData("cooperate", true)]
    [InlineData("exit-without-ack", false)]
    public async Task The_standard_instance_requires_acknowledgement_from_the_launched_process(string behavior, bool transfer)
    {
        var handoff = NewHandoff();
        using var completed = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await AdministratorRestart.RunHandoffAsync(handoff, () => StartPeer(handoff, behavior),
            () => true, TimeSpan.FromSeconds(5)).WaitAsync(completed.Token);
        Assert.Equal(transfer ? AdministratorRestartResult.Transferred : AdministratorRestartResult.Failed, result);
    }

    [Theory]
    [InlineData("cooperate", true)]
    [InlineData("exit-without-ack", false)]
    [InlineData("different-sid", false)]
    public async Task Automatic_startup_uses_the_same_verified_handoff(string behavior, bool transferred)
    {
        var handoff = NewHandoff() with { Page = AdministratorPage.Dashboard, IsStartup = true };
        var attemptsToCommit = 0;
        var result = await AdministratorRestart.RunHandoffAsync(handoff, () => StartPeer(handoff, behavior),
            () => ++attemptsToCommit > 0, TimeSpan.FromSeconds(5));
        Assert.Equal(transferred ? AdministratorRestartResult.Transferred : AdministratorRestartResult.Failed, result);
        if (behavior == "different-sid") Assert.Equal(0, attemptsToCommit);
    }

    [Theory]
    [InlineData(true, 3, "DifferentAccount")]
    [InlineData(true, 1, "Failed")]
    [InlineData(false, 3, "Failed")]
    public async Task Only_the_startup_handoff_reports_an_elevation_into_another_account(bool startup, int exitCode, string expected)
    {
        var handoff = NewHandoff() with { Page = AdministratorPage.Dashboard, IsStartup = startup };
        var fixture = WinGetCancellationTests.Fixture("exit-code");
        fixture.ArgumentList.Add(exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        fixture.CreateNoWindow = true;
        var result = await AdministratorRestart.RunHandoffAsync(handoff, () => Process.Start(fixture),
            () => throw new InvalidOperationException("No transfer expected"), TimeSpan.FromSeconds(5));
        Assert.Equal(expected, result.ToString());
    }

    [Fact]
    public async Task Failed_startup_process_creation_keeps_the_standard_instance_open()
    {
        var handoff = NewHandoff() with { IsStartup = true };
        var result = await AdministratorRestart.RunHandoffAsync(handoff, () => throw new Win32Exception(5),
            () => throw new InvalidOperationException("No transfer expected"), TimeSpan.FromSeconds(5));
        Assert.Equal(AdministratorRestartResult.Failed, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_Uac_keeps_the_standard_instance_open(bool atStartup)
    {
        var consideredClosing = false;
        var handoff = NewHandoff() with { IsStartup = atStartup };
        var result = await AdministratorRestart.RunHandoffAsync(handoff, () => throw new Win32Exception(1223),
            () => consideredClosing = true, TimeSpan.FromSeconds(5));
        Assert.Equal(AdministratorRestartResult.Cancelled, result);
        Assert.False(consideredClosing);
    }

    [Fact]
    public async Task Acknowledgement_does_not_close_a_window_that_became_busy()
    {
        var handoff = NewHandoff();
        var checks = 0;
        var result = await AdministratorRestart.RunHandoffAsync(handoff, () => StartPeer(handoff, "cooperate"),
            () => ++checks == 1, TimeSpan.FromSeconds(5));

        Assert.Equal(2, checks);
        Assert.Equal(AdministratorRestartResult.Failed, result);
    }

    [Fact]
    public async Task An_unrelated_pipe_client_cannot_take_over_the_application()
    {
        var handoff = NewHandoff();
        var timeout = TimeSpan.FromSeconds(5);
        using var impostor = new NamedPipeClientStream(".", handoff.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var deadline = new CancellationTokenSource(timeout);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consideredClosing = false;
        var request = AdministratorRestart.RunHandoffAsync(handoff, () =>
        {
            // The server already exists. Connect before starting the short-lived fixture.
            impostor.Connect((int)timeout.TotalMilliseconds);
            connected.SetResult();
            return StartPeer(handoff, "hold");
        }, () => consideredClosing = true, timeout);
        await connected.Task.WaitAsync(deadline.Token);
        var read = 0;
        try
        {
            await impostor.WriteAsync(AdministratorRestart.ReadyProof(), deadline.Token);
            read = await impostor.ReadAsync(new byte[1], deadline.Token);
        }
        catch (IOException) { /* The server closed the untrusted connection. */ }
        Assert.Equal(0, read);
        Assert.Equal(AdministratorRestartResult.Failed, await request.WaitAsync(deadline.Token));
        Assert.False(consideredClosing);
    }

    private static AdministratorHandoff NewHandoff() => new(Environment.ProcessId, Guid.NewGuid(), AdministratorPage.Sensors);

    private static Process? StartPeer(AdministratorHandoff handoff, string behavior)
    {
        var start = WinGetCancellationTests.Fixture("administrator-handoff");
        start.CreateNoWindow = true;
        start.ArgumentList.Add(behavior);
        start.ArgumentList.Add(handoff.IsStartup ? AdministratorHandoff.StartupOption : AdministratorHandoff.Option);
        start.ArgumentList.Add(handoff.ParentPid.ToString());
        start.ArgumentList.Add(handoff.Token.ToString("N"));
        if (!handoff.IsStartup) start.ArgumentList.Add(handoff.Page.ToString());
        return Process.Start(start);
    }
}
