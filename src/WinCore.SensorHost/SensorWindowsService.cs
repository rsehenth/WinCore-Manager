using System.Runtime.InteropServices;
using System.Security.Principal;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using static WinCore.SensorClient.SensorServiceControl;

namespace WinCore.SensorHost;

internal sealed class SensorWindowsService
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);
    private readonly object _statusLock = new();
    private readonly CancellationTokenSource _stop = new();
    private nint _status;
    private bool _stopping;

    internal static int Run()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!identity.IsSystem || Environment.ProcessPath is not { } image ||
            !string.Equals(image, SensorServiceLayout.ImagePath, StringComparison.OrdinalIgnoreCase))
            return (int)SensorSetupExit.ElevationRequired;

        var service = new SensorWindowsService();
        ServiceMain main = service.Execute;
        var name = Marshal.StringToHGlobalUni(SensorServiceLayout.ServiceName);
        try
        {
            ServiceEntry[] table = [new() { Name = name, Main = Marshal.GetFunctionPointerForDelegate(main) }, default];
            return StartServiceCtrlDispatcherW(table) ? 0 : (int)SensorSetupExit.Failed;
        }
        finally
        {
            GC.KeepAlive(main);
            Marshal.FreeHGlobal(name);
            service._stop.Dispose();
        }
    }

    private void Execute(uint argc, nint arguments)
    {
        Handler handler = HandleControl;
        _status = RegisterServiceCtrlHandlerExW(SensorServiceLayout.ServiceName, handler, 0);
        if (_status == 0) return;

        uint exit = 0;
        try
        {
            lock (_statusLock) Report(StartPending);
            var record = SensorServiceLayout.ReadRecord();
            if (argc != 1 || record is not { Committed: true } || record.Version.ToString() != SensorProtocol.HostVersion)
            {
                exit = 13; // ERROR_INVALID_DATA
                return;
            }

            using var reader = new SensorReader(SensorProtocol.HostVersion);
            var server = new SensorPipeServer(SensorServiceLayout.PipeName(record.User), record.User, null,
                reader.Read, reader.Status, Idle);
            lock (_statusLock)
            {
                if (_stopping) return;
                Report(Running);
            }
            // Running is reported first: clients only trust a pipe whose service is already in that state.
            using var pipe = SensorPipeServer.CreatePipe(SensorServiceLayout.PipeName(record.User), record.User, service: true);
            server.RunAsync(pipe, _stop.Token).GetAwaiter().GetResult();
        }
        catch (Exception e) when (SensorServiceLayout.IsExpectedWindowsError(e) || e is InvalidOperationException)
        {
            exit = 1064; // ERROR_EXCEPTION_IN_SERVICE
        }
        finally
        {
            lock (_statusLock)
            {
                _stopping = true;
                Report(Stopped, exit);
            }
            GC.KeepAlive(handler);
        }
    }

    private uint HandleControl(uint control, uint eventType, nint eventData, nint context)
    {
        if (control == 4) return 0; // INTERROGATE
        if (control is not (1 or 5)) return 120; // STOP / SHUTDOWN

        lock (_statusLock)
        {
            if (_stopping) return 0;
            _stopping = true;
            Report(StopPending);
            _stop.Cancel();
        }
        return 0;
    }

    private void Report(uint state, uint exit = 0)
    {
        var pending = state is StartPending or StopPending;
        var status = new BasicStatus
        {
            Type = OwnProcess, State = state, Controls = state == Running ? 5u : 0u,
            ExitCode = exit, Checkpoint = pending ? 1u : 0u, WaitHint = pending ? 10000u : 0u
        };
        _ = SetServiceStatus(_status, ref status);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ServiceMain(uint argc, nint argv);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint Handler(uint control, uint eventType, nint eventData, nint context);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceEntry { public nint Name, Main; }

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcherW([In] ServiceEntry[] table);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint RegisterServiceCtrlHandlerExW(string name, Handler handler, nint context);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(nint handle, ref BasicStatus status);
}
