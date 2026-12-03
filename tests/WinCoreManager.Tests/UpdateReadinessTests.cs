using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Tests;

// F2: the helper finalizes only after the exact child it launched proves, over the private session pipe,
// that its interface was presented. These run both endpoints in this process; the lab rehearsal covers real binaries.
public sealed class UpdateReadinessTests
{
    private static readonly UpdateVersion Version = UpdateVersion.TryParse("1.0.2", out var parsed) ? parsed : throw new InvalidOperationException();
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Presented_interface_commits_exactly_once_and_is_acknowledged()
    {
        var (name, job) = NewSession();
        var commits = 0;
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => commits++, Wait);

        using var session = await UpdateReadiness.JoinAsync(name, Environment.ProcessPath!, job, Version, Wait);
        Assert.NotNull(session);
        Assert.True(await session.ConfirmAsync(Wait));
        Assert.True(await host);
        Assert.Equal(1, commits);
    }

    [Fact]
    public async Task Confirmation_from_a_process_other_than_the_launched_child_is_refused()
    {
        var (name, job) = NewSession();
        var commits = 0;
        using var other = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c ping -n 30 127.0.0.1 >nul")
        { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            using var server = UpdateReadiness.CreateServer(name);
            var host = UpdateReadiness.ConfirmAsync(server, other, job, Version, () => commits++, Wait);
            using var session = await UpdateReadiness.JoinAsync(name, Environment.ProcessPath!, job, Version, TimeSpan.FromSeconds(3));
            if (session is not null) Assert.False(await session.ConfirmAsync(Wait));
            Assert.False(await host);
            Assert.Equal(0, commits);
        }
        finally { other.Kill(entireProcessTree: true); }
    }

    [Fact]
    public async Task Interface_never_presented_times_out_without_committing()
    {
        var (name, job) = NewSession();
        var commits = 0;
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => commits++, TimeSpan.FromSeconds(1));
        using var session = await UpdateReadiness.JoinAsync(name, Environment.ProcessPath!, job, Version, Wait);
        Assert.NotNull(session);

        Assert.False(await host);
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task Late_readiness_after_the_deadline_is_refused()
    {
        var (name, job) = NewSession();
        var commits = 0;
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => commits++, TimeSpan.FromSeconds(1));
        using var session = await UpdateReadiness.JoinAsync(name, Environment.ProcessPath!, job, Version, Wait);
        Assert.NotNull(session);
        await Task.Delay(TimeSpan.FromSeconds(2));

        Assert.False(await session.ConfirmAsync(Wait));
        Assert.False(await host);
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task No_connection_times_out_without_committing()
    {
        var (name, job) = NewSession();
        var commits = 0;
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();

        Assert.False(await UpdateReadiness.ConfirmAsync(server, self, job, Version, () => commits++, TimeSpan.FromMilliseconds(500)));
        Assert.Equal(0, commits);
    }

    [Theory]
    [InlineData("replayed-nonce")]
    [InlineData("other-job")]
    [InlineData("other-pid")]
    [InlineData("other-version")]
    [InlineData("trailing-data")]
    public async Task Forged_or_replayed_readiness_is_refused(string forgery)
    {
        // A proof captured from an earlier session carries another one-time nonce.
        var (name, job) = NewSession();
        var commits = 0;
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => commits++, Wait);

        using var client = await ConnectRawAsync(name);
        var challenge = (await ReadLineAsync(client))!.Split(' ');
        var nonce = forgery == "replayed-nonce" ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) : challenge[3];
        var line = forgery switch
        {
            "other-job" => $"READY {Guid.NewGuid():N} {Environment.ProcessId} {Version} {nonce}",
            "other-pid" => $"READY {job} {Environment.ProcessId + 4} {Version} {nonce}",
            "other-version" => $"READY {job} {Environment.ProcessId} 1.0.3 {nonce}",
            "trailing-data" => $"READY {job} {Environment.ProcessId} {Version} {nonce} again",
            _ => $"READY {job} {Environment.ProcessId} {Version} {nonce}",
        };
        await client.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"));

        Assert.False(await host);
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task Disconnected_channel_is_detected_before_the_deadline()
    {
        var (name, job) = NewSession();
        var commits = 0;
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var timer = Stopwatch.StartNew();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => commits++, TimeSpan.FromSeconds(30));

        var session = await UpdateReadiness.JoinAsync(name, Environment.ProcessPath!, job, Version, Wait);
        Assert.NotNull(session);
        session.Dispose();

        Assert.False(await host);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(20), timer.Elapsed.ToString());
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task Failure_writing_the_final_marker_propagates_and_is_not_acknowledged()
    {
        var (name, job) = NewSession();
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => throw new IOException("synthetic marker failure"), Wait);
        using var session = await UpdateReadiness.JoinAsync(name, Environment.ProcessPath!, job, Version, Wait);
        Assert.NotNull(session);
        var confirmed = session.ConfirmAsync(Wait);

        await Assert.ThrowsAsync<IOException>(() => host);
        server.Dispose();
        Assert.False(await confirmed);
    }

    [Theory]
    [InlineData("other-helper-image")]
    [InlineData("other-job")]
    [InlineData("other-version")]
    [InlineData("malformed-name")]
    public async Task Child_refuses_a_session_that_does_not_match_its_installation(string mismatch)
    {
        var (name, job) = NewSession();
        using var server = UpdateReadiness.CreateServer(name);
        using var self = Process.GetCurrentProcess();
        var host = UpdateReadiness.ConfirmAsync(server, self, job, Version, () => { }, TimeSpan.FromSeconds(5));

        var helper = mismatch == "other-helper-image" ? Path.Combine(Path.GetTempPath(), PortablePackage.Helper) : Environment.ProcessPath!;
        var expectedJob = mismatch == "other-job" ? Guid.NewGuid().ToString("N") : job;
        var installed = mismatch == "other-version" && UpdateVersion.TryParse("1.0.3", out var other) ? other : Version;
        var pipe = mismatch == "malformed-name" ? "WinCore.Update.zz" : name;

        Assert.Null(await UpdateReadiness.JoinAsync(pipe, helper, expectedJob, installed, TimeSpan.FromSeconds(2)));
        Assert.False(await host);
    }

    [Fact]
    public void Second_server_on_the_same_session_name_is_refused()
    {
        var (name, _) = NewSession();
        using var first = UpdateReadiness.CreateServer(name);
        var error = Record.Exception(() => UpdateReadiness.CreateServer(name));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
    }

    [Fact]
    public void Data_contract_tracks_the_history_schema_so_rollback_never_meets_migrated_data()
    {
        var schema = typeof(WinCoreManager.Services.HistoryService).GetField("SchemaVersion",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue();
        Assert.Equal(PortableUpdateTransaction.DataContract, schema);
    }

    private static (string Name, string Job) NewSession() =>
        ("WinCore.Update." + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), Guid.NewGuid().ToString("N"));

    private static async Task<NamedPipeClientStream> ConnectRawAsync(string name)
    {
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(10_000);
        return client;
    }

    private static async Task<string?> ReadLineAsync(Stream stream)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (await stream.ReadAsync(one) == 1 && one[0] != '\n') bytes.Add(one[0]);
        return Encoding.ASCII.GetString(bytes.ToArray());
    }
}
