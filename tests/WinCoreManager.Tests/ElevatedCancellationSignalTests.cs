using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

/// <summary>
/// Canal de cancelamento da manutenção elevada: uma única espera de conexão cancelável por pipe,
/// PID do cliente autenticado antes de qualquer transmissão, cancelamento entregue mesmo quando
/// pedido antes da conexão e descarte sem espera pendente. Nenhuma ferramenta real (SFC/DISM) roda.
/// </summary>
public class ElevatedCancellationSignalTests
{
    private static NamedPipeServerStream Server(out string name)
    {
        name = @"LOCAL\WinCoreSignalTest-" + Guid.NewGuid().ToString("N");
        return new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
    }

    private static async Task<string?> ConnectAndReadAsync(string name, TimeSpan readTimeout)
    {
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        using var timeout = new CancellationTokenSource(readTimeout);
        try
        {
            var ready = new byte[1];
            if (await client.ReadAsync(ready, timeout.Token) != 1)
            {
                return null;
            }

            Assert.Equal((byte)1, ready[0]);
            using var reader = new StreamReader(client, Encoding.UTF8);
            return await reader.ReadLineAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            return null;
        }
    }

    [Fact]
    public async Task ConexaoAtrasadaAlemDeUmSegundoAindaRecebeOCancelamento()
    {
        await using var server = Server(out var name);
        using var cts = new CancellationTokenSource();
        await using var signal = new ElevatedMaintenanceRunner.CancellationSignal(server, Environment.ProcessId, cts.Token);

        await Task.Delay(1100); // UAC real leva segundos: a espera não pode ter sido abandonada (>1s).
        var read = ConnectAndReadAsync(name, TimeSpan.FromSeconds(10));
        Assert.True(await signal.Connection.WaitAsync(TimeSpan.FromSeconds(10)));
        cts.Cancel();

        Assert.Equal("cancel", await read);
    }

    [Fact]
    public async Task CancelamentoAntesDaConexaoEhEntregueQuandoOWrapperConecta()
    {
        await using var server = Server(out var name);
        using var cts = new CancellationTokenSource();
        await using var signal = new ElevatedMaintenanceRunner.CancellationSignal(server, Environment.ProcessId, cts.Token);

        cts.Cancel();
        await Task.Delay(50);

        Assert.Equal("cancel", await ConnectAndReadAsync(name, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ClienteComPidIncorretoEhDesconectadoSemReceberComando()
    {
        await using var server = Server(out var name);
        using var cts = new CancellationTokenSource();
        // PIDs do Windows são múltiplos de 4: ProcessId + 1 nunca coincide com este cliente.
        var signal = new ElevatedMaintenanceRunner.CancellationSignal(server, Environment.ProcessId + 1, cts.Token);

        var read = ConnectAndReadAsync(name, TimeSpan.FromSeconds(3));
        await Task.Delay(150);
        cts.Cancel();

        Assert.Null(await read);
        Assert.False(signal.Connection.IsCompleted, "continua aguardando o wrapper correto");
        await signal.DisposeAsync();
        Assert.False(await signal.Connection.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task EncerramentoNormalCancelaAEsperaPendenteSemEnviarNada()
    {
        await using var server = Server(out _);
        using var cts = new CancellationTokenSource();
        var signal = new ElevatedMaintenanceRunner.CancellationSignal(server, Environment.ProcessId, cts.Token);

        await signal.DisposeAsync();
        cts.Cancel(); // Após o descarte, nenhum envio é tentado.

        Assert.False(await signal.Connection.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(server.IsConnected);
    }

    [Fact]
    public async Task TimeoutDeConexaoEncerraAEsperaNativaEFechaOPipe()
    {
        await using var server = Server(out var name);
        var handle = server.SafePipeHandle;
        await using var signal = new ElevatedMaintenanceRunner.CancellationSignal(
            server, Environment.ProcessId, CancellationToken.None, TimeSpan.FromMilliseconds(150));

        Assert.False(await signal.Connection.WaitAsync(TimeSpan.FromSeconds(5)));

        // A espera concluiu e a instância não pode aceitar silenciosamente um cliente atrasado.
        Assert.True(handle.IsClosed);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.In);
        await Assert.ThrowsAsync<TimeoutException>(() => client.ConnectAsync(150));
    }

    [Fact]
    public async Task CancelamentoSimuladoDoCanalElevadoConfirmaOTerminoDoProcessoControlado()
    {
        // Mesmo wrapper e canal de controle do caminho elevado, sem UAC; ferramenta inofensiva (ping).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var clock = Stopwatch.StartNew();
        var result = await ElevatedMaintenanceRunner.RunCoreAsync(
            Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 60 127.0.0.1",
            cts.Token, elevate: false, onOutputLine: _ => cts.Cancel());

        Assert.True(result.Cancelled, result.FullOutput);
        Assert.False(result.Interrupted);
        Assert.Equal(ControlledProcessState.Exited, result.Observation.ControlledProcesses);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"durou {clock.Elapsed}");
    }
}
