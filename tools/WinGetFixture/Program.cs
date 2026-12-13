using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using WinCoreManager.Services;

switch (args[0])
{
    case "supervised-success":
        // The runner closes redirected input after attempting to attach the process to its Job Object.
        Console.ReadLine();
        goto case "success";
    case "supervised-exit-code":
        Console.ReadLine();
        goto case "exit-code";
    case "success":
        Console.WriteLine("Successfully installed");
        Console.Error.WriteLine("fixture stderr");
        return 0;
    case "success-with-reboot-warning":
        Console.WriteLine("Restart your PC to finish installation.");
        Console.WriteLine("Successfully installed");
        return 0;
    case "stdin":
        Console.WriteLine("waiting for input");
        Console.WriteLine(Console.ReadLine() is null ? "stdin closed" : "stdin available");
        return 0;
    case "exit-code":
        return int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
    case "update-stages":
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("Downloading synthetic payload");
        Console.WriteLine("40.0 MB / 200 MB");
        await Task.Delay(700);
        Console.WriteLine("85.4 MB / 200 MB");
        await Task.Delay(650);
        Console.WriteLine("Successfully verified installer hash");
        Console.WriteLine("Starting package install...");
        await Task.Delay(650);
        var code = int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
        Console.WriteLine(code == 0 ? "Synthetic installation completed" : $"Installer failed with exit code: {code}");
        return code;
    case "silent":
        await Task.Delay(TimeSpan.FromSeconds(30));
        return 0;
    case "never":
        Console.WriteLine($"ready {Environment.ProcessId}");
        await Task.Delay(TimeSpan.FromSeconds(30));
        return 42;
    case "brief":
        Console.WriteLine("ready");
        await Task.Delay(60);
        return 0;
    case "download-progress":
        Console.OutputEncoding = Encoding.UTF8;
        Console.Write("Baix");
        Console.Out.Flush();
        await Task.Delay(40);
        Console.WriteLine("ando https://example.invalid/payload");
        Console.Write("\r\u001b[32m██▒ 40.0 MB / 200 MB\u001b[0m\r");
        Console.Out.Flush();
        await Task.Delay(TimeSpan.FromMilliseconds(700));
        Console.Write("\r███▒ 65,0 MB / 200 MB\r\u001b[3");
        Console.Out.Flush();
        await Task.Delay(TimeSpan.FromMilliseconds(700));
        Console.Write("2m███▒ 85,");
        Console.Out.Flush();
        await Task.Delay(40);
        Console.Write("4 MB / 200 MB\u001b[0m\r");
        Console.Out.Flush();
        await Task.Delay(TimeSpan.FromSeconds(15));
        return 0;
    case "conpty-progress":
    case "conpty-complete":
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("Encontrado Fixture App [Fixture.App] Versão 2.0");
        Console.WriteLine("Baixando https://example.invalid/installer.msi");
        if (FixtureProcess.IsConsoleOutput())
        {
            Console.Write("\u001b]9;4;3;0\u001b\\\r   - ");
            Console.Out.Flush();
            await Task.Delay(150);
            Console.Write("\r   \\ ");
            Console.Out.Flush();
            await Task.Delay(150);
            Console.Write("\r\u001b]9;4;1;20\u001b\\\u001b[38;2;0;120;212m████  20.0 MB / 100 MB\u001b[0m\r");
            Console.Out.Flush();
            await Task.Delay(600);
            Console.Write("\r\u001b]9;4;1;45\u001b\\\u001b[38;2;0;120;212m████████▌  45.0 MB / 100 MB\u001b[0m\r");
            Console.Out.Flush();
            await Task.Delay(600);
            Console.Write("\r\u001b]9;4;1;75\u001b\\\u001b[38;2;0;120;212m███████████████  75.0 MB / 100 MB\u001b[0m\r");
            Console.Out.Flush();
            await Task.Delay(600);
            if (args[0] == "conpty-complete")
            {
                Console.Write("\r\u001b]9;4;1;100\u001b\\\u001b[38;2;0;120;212m██████████████████████████████  100 MB / 100 MB\u001b[0m\u001b]9;4;0;0\u001b\\\r\n");
                Console.WriteLine("Hash do instalador verificado com êxito");
                Console.WriteLine("Iniciando a instalação do pacote...");
                await Task.Delay(250);
                Console.WriteLine("Instalado com êxito");
                return 0;
            }
        }
        if (args[0] == "conpty-complete") return 0;
        await Task.Delay(TimeSpan.FromSeconds(15));
        return 0;
    case "maintenance-msvcrt-sfc":
        FixtureProcess.InitMsvcrtUnicode();
        FixtureProcess.WriteMsvcrtWide("Iniciando verificação de arquivos.\r\n");
        FixtureProcess.WriteMsvcrtWide("Iniciando fase de verificação de verificação do sistema.\r\n");
        FixtureProcess.WriteMsvcrtWide("Verificação 1% concluída.\r");
        await Task.Delay(1500);
        FixtureProcess.WriteMsvcrtWide("Verificação 39% concluída.\r");
        await Task.Delay(120);
        FixtureProcess.WriteMsvcrtWide("Verificação 100% concluída.\r\n");
        FixtureProcess.WriteMsvcrtWide("A Proteção de Recursos do Windows não encontrou nenhuma violação de integridade.\r\n");
        return 0;
    case "maintenance-cr-fragmented":
        Console.OutputEncoding = Encoding.UTF8;
        Console.Write("Estágio 1: examinando a estrutura básica do sistema de arquivos...\r\n");
        Console.Out.Flush();
        Console.Write("Progresso: 10 de 100");
        Console.Out.Flush();
        await Task.Delay(80);
        Console.Write(" concluídos; Estágio: 80%; Total: 12%; ETA: 0:02:15 \r");
        Console.Out.Flush();
        if (args is not [_, var progressAcknowledgement]) return 9;
        var progressDeadline = Stopwatch.StartNew();
        while (!File.Exists(progressAcknowledgement))
        {
            if (progressDeadline.Elapsed >= TimeSpan.FromSeconds(8)) return 8;
            await Task.Delay(30);
        }
        Console.Write("Progresso: 20 de 100 concluídos; Estágio: 100%; Total: 35%; ETA: 0:01:20 \r");
        Console.Out.Flush();
        await Task.Delay(80);
        Console.Write("O Windows examinou o sistema de arquivos e não encontrou problemas.\r\n");
        Console.Out.Flush();
        return 0;
    case "flood":
        Console.WriteLine("ready");
        for (var index = 0; index < 2_000; index++)
        {
            Console.WriteLine($"stdout {index}");
            Console.Error.WriteLine(new string('x', 512));
        }
        return 0;
    case "flood-live":
        Console.WriteLine("Downloading https://example.invalid/fixture");
        for (var index = 0; index < 1_200; index++)
        {
            Console.WriteLine($"fixture stdout {index}");
            Console.Error.WriteLine($"fixture stderr {index}");
            await Task.Delay(25);
        }
        return 0;
    case "child":
    case "orphan":
        // Give the launcher time to enroll the root before reproducing heredity.
        await Task.Delay(250);
        using (var child = Process.Start(new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!, ArgumentList = { "silent" }, UseShellExecute = false,
            CreateNoWindow = args is not ["child", "attached"],
        })!)
        {
            Console.WriteLine($"child {child.Id}");
            if (args[0] == "child") await child.WaitForExitAsync();
        }
        return 0;
    case "pipes-out":
    case "pipes-err":
        (args[0] == "pipes-out" ? Console.Out : Console.Error).Write(new string('x', 1024 * 1024));
        Console.WriteLine("ready");
        await Task.Delay(TimeSpan.FromSeconds(30));
        return 0;
    case "escaped":
        await Task.Delay(250);
        Console.WriteLine($"escaped {FixtureProcess.StartBreakaway()}");
        return 0;
    case "quiet-delegate":
    case "quiet-controlled":
        await Task.Delay(500);
        Console.WriteLine(FixtureProcess.StartQuiet(args[1], args[2], args[0] == "quiet-delegate"));
        using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            while (!File.Exists(args[1])) await Task.Delay(20, wait.Token);
        return 0;
    case "brief-relay":
        Console.ReadLine();
        using (var relay = Process.Start(new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            ArgumentList = { "brief-relay-child", args[1], args[2] },
            UseShellExecute = false,
            CreateNoWindow = true,
        })!)
        {
            await relay.WaitForExitAsync();
        }
        return 0;
    case "brief-relay-child":
        // Lives long enough for kernel NEW_PROCESS delivery, then exits well before a 250 ms tree poll.
        await Task.Delay(40);
        FixtureProcess.StartQuiet(args[1], args[2], breakaway: true);
        using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            while (!File.Exists(args[1])) await Task.Delay(10, wait.Token);
        return 0;
    case "wait-for-release":
        File.WriteAllText(args[1], Environment.ProcessId.ToString());
        using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
        {
            try { while (!File.Exists(args[2])) await Task.Delay(20, wait.Token); }
            catch (OperationCanceledException) { }
        }
        return 0;
    case "receipt-worker":
        return await ReceiptWorker.RunAsync(args);
    case "uninstall-fixture":
        return await UninstallFixture.RunAsync(args);
    case "administrator-handoff":
        return await AdministratorHandoffFixture.RunAsync(args);
    case "single-instance-probe":
        return await SingleInstanceProbeFixture.RunAsync(args);
    default:
        return 9;
}

internal static class AdministratorHandoffFixture
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 3 || AdministratorHandoff.Parse(args[2..]) is not { } handoff) return 9;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        try
        {
            if (args[1] == "hold")
            {
                await Task.Delay(1500, token);
                return 0;
            }
            if (args[1] == "cooperate")
            {
                if (!await AdministratorRestart.ReceiveCommitAsync(handoff, token)) return 9;
                await Task.Delay(1500, token);
                return 0;
            }
            if (args[1] is not ("exit-without-ack" or "different-sid")) return 9;
            using var pipe = new NamedPipeClientStream(".", handoff.PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(token);
            var proof = AdministratorRestart.ReadyProof(handoff);
            if (args[1] == "different-sid")
            {
                var otherAccount = AdministratorStartupPreference.AccountKey("S-1-5-21-1-2-3-2000");
                Convert.FromHexString(otherAccount).CopyTo(proof, 1);
            }
            await pipe.WriteAsync(proof, token);
            var commit = new byte[1];
            // Model a process that receives the commit and exits before it can acknowledge it.
            await pipe.ReadExactlyAsync(commit, token);
            return 0;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException) { return 9; }
    }
}

internal static class SingleInstanceProbeFixture
{
    [DllImport("advapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ImpersonateAnonymousToken(nint thread);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RevertToSelf();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateFileW(string name, uint access, uint share, nint attributes,
        uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct MandatoryLabel
    {
        internal nint Sid;
        internal uint Attributes;
    }

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetTokenInformation(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token,
        int informationClass, ref MandatoryLabel label, int length);

    private static int ExpectAccessDenied(string pipeName)
    {
        using var client = SingleInstanceChannel.CreateClient(pipeName);
        try { client.Connect(2000); }
        catch (UnauthorizedAccessException) { return 0; }
        return 4;
    }

    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 3) return 9;
        var pipeName = args[1];
        var mode = args[2];
        try
        {
            if (mode == "different-image-server")
            {
                using var rogue = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                Console.WriteLine("ready");
                await rogue.WaitForConnectionAsync(timeout.Token);
                return await rogue.ReadAsync(new byte[1], timeout.Token) == 0 ? 0 : 4;
            }

            if (mode == "activate")
            {
                var result = await SingleInstanceChannel.SendActivationAsync(
                    pipeName,
                    TimeSpan.FromSeconds(3),
                    isTrustedServer: _ => true,
                    allowForeground: _ => { });
                Console.WriteLine(result.ToString());
                return result == ActivationSendResult.Activated ? 0 : result == ActivationSendResult.ShuttingDown ? 2 : 1;
            }

            if (mode == "anonymous-client")
            {
                var path = $@"\\.\pipe\{pipeName}";
                nint handle;
                int error;
                if (!ImpersonateAnonymousToken(GetCurrentThread())) return 5;
                try
                {
                    handle = CreateFileW(path, 3, 0, 0, 3, 0, 0);
                    error = Marshal.GetLastPInvokeError();
                }
                finally { if (!RevertToSelf()) Environment.FailFast("Cannot revert disposable probe token."); }
                if (handle != -1)
                {
                    _ = CloseHandle(handle);
                    return 4;
                }
                return error is 5 or 1347 ? 0 : 5;
            }

            if (mode == "low-integrity-client")
            {
                var low = new SecurityIdentifier("S-1-16-4096");
                var bytes = new byte[low.BinaryLength];
                low.GetBinaryForm(bytes, 0);
                var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    using var current = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.AdjustDefault);
                    var label = new MandatoryLabel { Sid = pin.AddrOfPinnedObject(), Attributes = 0x20 };
                    if (!SetTokenInformation(current.AccessToken, 25, ref label, Marshal.SizeOf<MandatoryLabel>() + bytes.Length))
                        return 5;
                    return ExpectAccessDenied(pipeName);
                }
                finally { pin.Free(); }
            }

            using var pipe = SingleInstanceChannel.CreateClient(pipeName);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await pipe.ConnectAsync(deadline.Token);
            var payload = mode switch
            {
                "invalid-command" => "EXEC calc.exe\n",
                "trailing-command" => "ACTIVATE\nEXEC calc.exe\n",
                "oversized" => new string('A', 40) + "\n",
                "unterminated" => "ACTIVATE",
                "silent" => null,
                _ => throw new ArgumentException("Invalid activation probe mode.")
            };
            if (payload is not null)
            {
                await pipe.WriteAsync(Encoding.ASCII.GetBytes(payload), deadline.Token);
                await pipe.FlushAsync(deadline.Token);
            }
            var reply = await SingleInstanceChannel.ReadLineAsync(pipe, deadline.Token);
            Console.WriteLine(reply ?? "<eof>");
            return reply is null ? 0 : 4;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name);
            return 5;
        }
    }
}

internal static class UninstallFixture
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var folder = AppContext.BaseDirectory;
        var installed = Path.Combine(folder, "synthetic-registration");
        // The test owns this marker. This executable cannot modify a real uninstall key or app.
        if (!File.Exists(installed)) return 1605;
        var started = Path.Combine(folder, "synthetic-started");
        var release = Path.Combine(folder, "synthetic-release");
        if (args[1] == "delegated")
        {
            var supervisorReady = Path.Combine(folder, "synthetic-supervisor-ready");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!File.Exists(supervisorReady)) await Task.Delay(20, deadline.Token);
            FixtureProcess.StartQuiet(started, release, breakaway: false);
            while (!File.Exists(started)) await Task.Delay(20, deadline.Token);
            File.Delete(installed);
            return 0;
        }
        if (args[1] == "interactive")
        {
            File.WriteAllText(started, Environment.ProcessId.ToString());
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(release)) await Task.Delay(20, deadline.Token);
        }
        if (args[1] is "remove" or "interactive") File.Delete(installed);
        return args[1] switch { "failure" => 23, "reboot" => 3010, "installer-cancel" => 1602, _ => 0 };
    }
}

internal static class FixtureProcess
{
    internal static uint StartQuiet(string marker, string release, bool breakaway)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var path = Environment.ProcessPath!;
        var command = new StringBuilder($"\"{path}\" wait-for-release \"{marker}\" \"{release}\"");
        if (!CreateProcess(path, command, 0, 0, false, 0x08000000u | (breakaway ? 0x01000000u : 0),
                0, null, ref startup, out var info))
            throw new System.ComponentModel.Win32Exception();
        CloseHandle(info.Thread);
        CloseHandle(info.Process);
        return info.ProcessId;
    }

    internal static uint StartBreakaway()
    {
        var startup = new StartupInfo
        {
            Size = Marshal.SizeOf<StartupInfo>(), Flags = 0x100,
            Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12),
        };
        var path = Environment.ProcessPath!;
        if (!CreateProcess(path, new StringBuilder($"\"{path}\" silent"), 0, 0, true,
                0x01000000 | 0x08000000, 0, null, ref startup, out var info))
            throw new System.ComponentModel.Win32Exception();
        CloseHandle(info.Thread);
        CloseHandle(info.Process);
        return info.ProcessId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        internal int Size;
        internal nint Reserved, Desktop, Title;
        internal int X, Y, XSize, YSize, XChars, YChars, FillAttribute, Flags;
        internal short ShowWindow, ReservedSize;
        internal nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        internal nint Process, Thread;
        internal uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string application, StringBuilder arguments, nint processAttributes, nint threadAttributes,
        bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfo startup, out ProcessInfo process);

    internal static bool IsConsoleOutput() => GetConsoleMode(GetStdHandle(-11), out _);

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int standardHandle);

    [DllImport("kernel32.dll")]
    private static extern bool GetConsoleMode(nint consoleHandle, out uint mode);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    internal static void InitMsvcrtUnicode() => _ = _setmode(1, 0x20000);

    internal static void WriteMsvcrtWide(string text) => _ = wprintf("%s", text);

    [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int _setmode(int fd, int mode);

    [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int wprintf(string format, string value);
}
