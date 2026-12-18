using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Security.AccessControl;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCore.SensorHost;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class SensorHostPipeTests
{
    [Fact]
    public async Task Desktop_client_can_read_status_and_temperatures_using_exact_pipe_rights()
    {
        await using var host = new PipeFixture();
        var status = await host.Client.CheckAsync();
        Assert.Equal(SensorConnection.Connected, status.Connection);
        Assert.Empty(status.Snapshot!.Readings);
        Assert.Equal(0, host.ReadCount);
        var reading = await host.Client.ReadAsync();
        Assert.Equal(SensorConnection.Connected, reading.Connection);
        Assert.Equal(48d, Assert.Single(reading.Snapshot!.Readings).Celsius);
        Assert.Equal(1, host.ReadCount);
    }

    [Fact]
    public async Task Nobody_except_the_authorized_sid_can_connect()
    {
        await using var host = new PipeFixture(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        Assert.Equal(SensorConnection.Untrusted, (await host.Client.CheckAsync()).Connection);
        Assert.Equal(0, host.ReadCount);
    }

    [Fact]
    public void Acl_grants_only_data_rights_to_the_user_and_the_first_instance_is_exclusive()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var name = "WinCore.SensorHost.acl." + Guid.NewGuid().ToString("N");
        using var server = SensorPipeServer.CreatePipe(name, identity.User!);
        var rules = server.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>();
        var user = Assert.Single(rules, rule => rule.IdentityReference.Equals(identity.User));
        Assert.Equal(AccessControlType.Allow, user.AccessControlType);
        Assert.Equal(PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, user.PipeAccessRights);
        Assert.DoesNotContain(rules, rule => rule.AccessControlType == AccessControlType.Allow &&
            rule.PipeAccessRights.HasFlag(PipeAccessRights.CreateNewInstance));
        Assert.Throws<IOException>(() => SensorPipeServer.CreatePipe(name, identity.User!));
    }

    [Fact]
    public async Task A_client_from_the_wrong_session_cannot_trigger_collection()
    {
        await using var host = new PipeFixture(sessionOffset: 1);
        Assert.Equal(SensorConnection.Error, (await host.Client.ReadAsync()).Connection);
        Assert.Equal(0, host.ReadCount);
    }

    [Fact]
    public async Task Untrusted_server_receives_no_application_request()
    {
        await using var host = new PipeFixture();
        using var identity = WindowsIdentity.GetCurrent();
        var verifier = new SensorServerIdentity(identity.User!, new Dictionary<string, string>
        {
            [SensorProtocol.HostExecutable] = new('0', 64),
            [SensorProtocol.WindowsMonoHelper] = new('0', 64),
            [SensorProtocol.WindowsLibMonoHelper] = new('0', 64)
        });
        var client = new SensorHostClient(host.Name, verifier.Validate);
        Assert.Equal(SensorConnection.Untrusted, (await client.ReadAsync()).Connection);
        Assert.Equal(0, host.ReadCount);
        Assert.Equal(SensorConnection.Connected, (await host.Client.CheckAsync()).Connection);
    }

    [Theory]
    [InlineData("shutdown", 1)]
    [InlineData("snapshot", 99)]
    [InlineData("write_registry", 1)]
    public async Task Server_rejects_mutations_and_incompatible_requests_without_stopping(string operation, int version)
    {
        await using var host = new PipeFixture();
        using var pipe = Connect(host.Name);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await SensorFrame.WriteAsync(pipe, new SensorRequest(operation, version), SensorProtocol.MaxRequestBytes, deadline.Token);
        var response = await SensorFrame.ReadAsync<SensorResponse>(pipe, SensorProtocol.MaxResponseBytes, deadline.Token);
        Assert.False(response.Ok);
        Assert.Equal("unsupported_request", response.Error);
        pipe.Dispose();
        Assert.Equal(0, host.ReadCount);
        Assert.Equal(SensorConnection.Connected, (await host.Client.CheckAsync()).Connection);
    }

    [Fact]
    public async Task Oversize_partial_and_disconnected_clients_release_the_pipe()
    {
        await using var host = new PipeFixture(requestTimeout: TimeSpan.FromMilliseconds(180));
        using (var pipe = Connect(host.Name))
        {
            await pipe.WriteAsync(new byte[] { 0x00, 0x01, 0x01, 0x00 });
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Assert.Equal(0, await pipe.ReadAsync(new byte[1], deadline.Token));
        }
        using (var pipe = Connect(host.Name))
        {
            await pipe.WriteAsync(new byte[] { 10, 0 });
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Assert.Equal(0, await pipe.ReadAsync(new byte[1], deadline.Token));
        }
        using (Connect(host.Name)) { }
        Assert.Equal(SensorConnection.Connected, (await host.Client.CheckAsync()).Connection);
    }

    [Fact]
    public async Task Valid_requests_keep_the_host_alive_past_its_initial_idle_window()
    {
        await using var host = new PipeFixture(idle: TimeSpan.FromMilliseconds(450));
        for (var request = 0; request < 4; request++)
        {
            Assert.Equal(SensorConnection.Connected, (await host.Client.CheckAsync()).Connection);
            await Task.Delay(150);
        }
        Assert.False(host.Running.IsCompleted);
    }

    [Fact]
    public async Task Host_exits_on_idle_and_client_reports_unavailable()
    {
        await using var host = new PipeFixture(idle: TimeSpan.FromMilliseconds(300));
        await host.Running.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(SensorConnection.Unavailable, (await host.Client.CheckAsync()).Connection);
    }

    [Fact]
    public async Task Client_preserves_cancellation_and_times_out_after_connecting()
    {
        var name = "WinCore.SensorHost.timeout." + Guid.NewGuid().ToString("N");
        using var identity = WindowsIdentity.GetCurrent();
        using var server = SensorPipeServer.CreatePipe(name, identity.User!);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var connect = server.WaitForConnectionAsync(deadline.Token);
        var client = new SensorHostClient(name, _ => true, requestTimeout: TimeSpan.FromMilliseconds(100));

        var pending = client.ReadAsync(deadline.Token);
        await connect;
        Assert.Equal(SensorConnection.TimedOut, (await pending).Connection);
        server.Disconnect();

        using var caller = new CancellationTokenSource();
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CheckAsync(caller.Token));
    }

    [Theory]
    [InlineData(99, SensorProtocol.HostVersion)]
    [InlineData(1, "0.1.0")]
    public async Task Client_rejects_wrong_protocol_or_host_version(int protocolVersion, string hostVersion)
    {
        var name = "WinCore.SensorHost.version." + Guid.NewGuid().ToString("N");
        using var identity = WindowsIdentity.GetCurrent();
        using var server = SensorPipeServer.CreatePipe(name, identity.User!);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var connect = server.WaitForConnectionAsync(deadline.Token);
        var result = new SensorHostClient(name, _ => true, connectTimeout: TimeSpan.FromSeconds(2)).CheckAsync(deadline.Token);
        if (await Task.WhenAny(connect, result) == result)
            Assert.Fail("Client returned before the server accepted the connection: " + (await result).Connection);
        await connect;
        _ = await SensorFrame.ReadAsync<SensorRequest>(server, SensorProtocol.MaxRequestBytes, deadline.Token);
        await SensorFrame.WriteAsync(server, new SensorResponse(true, Snapshot() with { HostVersion = hostVersion }, null, protocolVersion),
            SensorProtocol.MaxResponseBytes, deadline.Token);
        Assert.Equal(SensorConnection.Incompatible, (await result).Connection);
    }

    [Fact]
    public async Task Service_pipe_allows_identification_from_an_interactive_owner_and_rejects_higher_impersonation()
    {
        await using var host = new PipeFixture(service: true);
        Assert.Equal(SensorConnection.Connected, (await host.Client.ReadAsync()).Connection);
        using var wrongLevel = Connect(host.Name, TokenImpersonationLevel.Impersonation);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await SensorFrame.WriteAsync(wrongLevel, new SensorRequest("snapshot", SensorProtocol.Version),
            SensorProtocol.MaxRequestBytes, deadline.Token);
        await Assert.ThrowsAnyAsync<IOException>(() =>
            SensorFrame.ReadAsync<SensorResponse>(wrongLevel, SensorProtocol.MaxResponseBytes, deadline.Token));
        Assert.Equal(1, host.ReadCount);
    }
    private static SensorSnapshot Snapshot() => new(DateTimeOffset.UtcNow, SensorProtocol.HostVersion, true,
        "2.2.0.0", SensorState.Ok, [], null);

    private static NamedPipeClientStream Connect(string name, TokenImpersonationLevel level = TokenImpersonationLevel.Identification)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, level, HandleInheritability.None);
        try { pipe.Connect(3000); return pipe; }
        catch { pipe.Dispose(); throw; }
    }

    private sealed class PipeFixture : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(12));
        private int _readCount;
        public string Name { get; } = "WinCore.SensorHost.tests." + Guid.NewGuid().ToString("N");
        public Task Running { get; }
        public int ReadCount => Volatile.Read(ref _readCount);
        public SensorHostClient Client { get; }

        public PipeFixture(SecurityIdentifier? user = null, TimeSpan? idle = null, TimeSpan? requestTimeout = null, int sessionOffset = 0, bool service = false)
        {
            using var identity = WindowsIdentity.GetCurrent();
            using var process = Process.GetCurrentProcess();
            var server = new SensorPipeServer(Name, user ?? identity.User!, service ? null : process.SessionId + sessionOffset,
                () =>
                {
                    Interlocked.Increment(ref _readCount);
                    return Snapshot() with { Readings = [new("/cpu/temperature/0", SensorArea.Cpu, "CPU Package", 48,
                        SensorState.Ok, null, "/cpu/0", "Intel Core")] };
                },
                Snapshot, idle ?? TimeSpan.FromSeconds(8), requestTimeout);
            Running = server.RunAsync(_stop.Token);
            Client = new(Name, _ => true, connectTimeout: TimeSpan.FromMilliseconds(250));
        }

        public async ValueTask DisposeAsync()
        {
            using (_stop)
            {
                _stop.Cancel();
                await Running.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }
}
