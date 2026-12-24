using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.ProcessMonitor;

namespace VisualHarness;

/// <summary>
/// Real overlay window over the lab graphics program. The numbers come from a simulated telemetry, so no capture, elevation or
/// game is involved. Usage: --overlay-lab framelab.exe --out folder [--overhead].
/// The borderless lab covers the screen while it runs and keys are sent to it; do not use the computer meanwhile.
/// </summary>
internal static partial class OverlayLab
{
    private static readonly StringBuilder Log = new();
    private static string _out = "";
    private static string _lab = "";

    internal static int Run(string lab, string outDir, bool overhead)
    {
        _lab = Path.GetFullPath(lab);
        _out = Path.GetFullPath(outDir);
        Directory.CreateDirectory(_out);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exit = 0;
        app.Startup += async (_, _) =>
        {
            try
            {
                if (overhead) await Overhead();
                else await Checks();
            }
            catch (Exception error)
            {
                Note(error.ToString());
                exit = 1;
            }
            File.WriteAllText(Path.Combine(_out, overhead ? "overhead.log" : "checks.log"), Log.ToString());
            app.Shutdown();
        };
        app.Run();
        return exit;
    }

    /// <summary>Sets the default overlay of a test data folder: --overlay-seed preset|full --out data-folder.</summary>
    internal static int Seed(string preset, string data)
    {
        var library = new GameLibrary(Path.GetFullPath(data));
        var settings = preset == "full"
            ? OverlaySettings.For(OverlayPreset.Performance) with { Metrics = Enum.GetValues<OverlayMetric>(), Graphs = true, Bars = true }
            : OverlaySettings.For(Enum.Parse<OverlayPreset>(preset, ignoreCase: true));
        library.Data.Overlay = settings with { ShowInSession = true };
        return library.Save() ? 0 : 1;
    }

    private static void Note(string line) => Log.AppendLine(line);
    private static void Check(string name, bool passed, string detail = "") =>
        Note($"{(passed ? "PASS" : "FAIL")} {name} {detail}".TrimEnd() + (passed ? "" : $" (in front: {FrontName()})"));

    private static string FrontName()
    {
        using var process = Process.GetProcessById(FrontProcess());
        return process.ProcessName;
    }

    // ------------------------------------------------------------------ rig

    private sealed class Rig : IDisposable
    {
        internal readonly SimulatedTelemetry Telemetry = new();
        internal readonly OverlayDesktop Desktop = new();
        internal readonly OverlayController Controller;
        internal OverlayWindow? Window;
        internal OverlaySettings Settings = OverlaySettings.For(OverlayPreset.Performance) with { ShowInSession = true };
        internal GameSession Session = null!;

        internal Rig() => Controller = new(Telemetry, () => Window = new OverlayWindow(), Desktop) { SettingsOf = _ => Settings };

        internal nint Handle => Window is null ? 0 : new WindowInteropHelper(Window).Handle;

        internal void Start(Process lab)
        {
            Session = new(new LibraryGame { Id = "lab", Name = "Lab" }, GameProfile.Default, launch: false)
            {
                State = SessionState.Running,
                Process = new(new ProcessIdentity(lab.Id, 1), _lab),
            };
            Telemetry.Start(Session.Id);
            Controller.Follow(Session);
        }

        internal async Task Apply(OverlaySettings settings)
        {
            Settings = settings;
            Controller.Refresh();
            await Wait(700);
        }

        public void Dispose()
        {
            Controller.Dispose();
            Desktop.Dispose();
            Telemetry.Dispose();
        }
    }

    /// <summary>Publishes what a running capture would, four times per second.</summary>
    private sealed class SimulatedTelemetry : IGameTelemetry, IDisposable
    {
        private readonly Queue<double> _fps = new(), _times = new();
        private DispatcherTimer? _timer;
        private int _step;

        public GameTelemetrySnapshot? Latest { get; private set; }
        public event Action<GameTelemetrySnapshot>? Published;

        internal void Start(Guid session)
        {
            _timer = new(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Publish(session), Dispatcher.CurrentDispatcher);
            Publish(session);
        }

        private void Publish(Guid session)
        {
            var fps = 144 + 8 * Math.Sin(++_step / 3.0) - (_step % 23 == 0 ? 30 : 0);
            _fps.Enqueue(fps);
            _times.Enqueue(1000 / fps);
            if (_fps.Count > 60) { _fps.Dequeue(); _times.Dequeue(); }
            var system = new SystemReading
            {
                CpuLoad = 40 + _step % 9, CpuClock = 4650, CpuTemperature = 61, GpuLoad = 90 + _step % 7, GpuClock = 1905,
                GpuTemperature = 67, GpuPower = 285, GpuMemoryUsed = 7.4 * 1073741824, MemoryLoad = 44,
                MemoryAvailable = 17.9 * 1073741824, DiskActive = 6, DiskRate = 2.4e6,
            };
            Latest = new(DateTimeOffset.Now, session, "Lab", CaptureState.Capturing, TimeSpan.FromSeconds(_step / 4.0), _step * 36, fps, 1000 / fps,
                141, 112, 12.0 * 1073741824, 32.0 * 1073741824, system)
            { LowPointOnePercent = 96, Stutters = _step / 23, FpsHistory = _fps.ToArray(), FrameTimeHistory = _times.ToArray() };
            Published?.Invoke(Latest);
        }

        public void Dispose() => _timer?.Stop();
    }

    private static Task Wait(int milliseconds) => Task.Delay(milliseconds);

    private static async Task<Process> Lab(string arguments)
    {
        var process = Process.Start(new ProcessStartInfo(_lab, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        for (var i = 0; i < 100 && process.MainWindowHandle == 0; i++)
        {
            await Wait(100);
            process.Refresh();
        }
        await Wait(800);
        return process;
    }

    private static void Kill(Process process)
    {
        if (!process.HasExited) process.Kill();
        process.WaitForExit(5000);
        process.Dispose();
    }

    private static bool Front(nint window)
    {
        // Windows gives the foreground to the process that received the last input.
        Key(0x12, false);
        Key(0x12, true);
        SetForegroundWindow(window);
        return GetForegroundWindow() == window;
    }

    private static int FrontProcess()
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out var process);
        return (int)process;
    }

    // ------------------------------------------------------------------ functional checks

    private static async Task Checks()
    {
        var lab = await Lab("mode=borderless api=d3d11 fps=144 seconds=300");
        var rig = new Rig();
        var other = new Window { Title = "Another program", Width = 320, Height = 200, Left = 200, Top = 200 };
        try
        {
            var game = lab.MainWindowHandle;
            Check("lab in front", Front(game) || FrontProcess() == lab.Id);
            rig.Start(lab);
            await Wait(1500);
            var overlay = rig.Handle;
            Check("overlay visible over the game", overlay != 0 && IsWindowVisible(overlay));
            var style = (long)GetWindowLongPtr(overlay, -20);
            Check("click-through, no activate, not in taskbar, topmost, layered",
                (style & 0x20) != 0 && (style & 0x08000000) != 0 && (style & 0x80) != 0 && (style & 0x8) != 0 && (style & 0x80000) != 0, $"0x{style:X}");
            Check("focus stayed with the game", GetForegroundWindow() == game);
            GetWindowRect(overlay, out var bounds);
            var center = new Point32 { X = (bounds.Left + bounds.Right) / 2, Y = (bounds.Top + bounds.Bottom) / 2 };
            Check("a click at its center reaches the game", WindowFromPoint(center) == game);

            var monitor = WindowPlacement.MonitorOf(game).Area;
            foreach (var anchor in Enum.GetValues<OverlayAnchor>())
            {
                await rig.Apply(rig.Settings with { Anchor = anchor, X = 0.5, Y = 0.5 });
                GetWindowRect(overlay, out bounds);
                var inside = bounds.Left >= monitor.Left && bounds.Top >= monitor.Top && bounds.Right <= monitor.Right && bounds.Bottom <= monitor.Bottom;
                Check($"position {anchor}", inside, $"{bounds.Left},{bounds.Top} {bounds.Right - bounds.Left}x{bounds.Bottom - bounds.Top}");
            }

            foreach (var preset in Enum.GetValues<OverlayPreset>())
            {
                await rig.Apply(OverlaySettings.For(preset) with { ShowInSession = true });
                GetWindowRect(overlay, out bounds);
                Check($"preset {preset}", IsWindowVisible(overlay) && bounds.Right > bounds.Left, $"{bounds.Right - bounds.Left}x{bounds.Bottom - bounds.Top}");
                Screenshot($"over-game-{preset}.png", lab);
            }
            await rig.Apply(OverlaySettings.For(OverlayPreset.Performance) with { ShowInSession = true });

            Key(0x11, false); Key(0x10, false); Key(0x4F, false); Key(0x4F, true); Key(0x10, true); Key(0x11, true);
            await Wait(700);
            Check("shortcut hides", !rig.Controller.Requested && !IsWindowVisible(overlay));
            Key(0x11, false); Key(0x10, false); Key(0x4F, false); Key(0x4F, true); Key(0x10, true); Key(0x11, true);
            await Wait(700);
            Check("shortcut shows again", rig.Controller.Requested && IsWindowVisible(overlay));
            using (var second = new OverlayDesktop())
                Check("a taken shortcut is reported", !second.Register(OverlayController.DefaultHotkey, () => { }));

            other.Show();
            Front(new WindowInteropHelper(other).Handle);
            await Wait(900);
            Check("hidden while another program is in front", !IsWindowVisible(overlay));
            other.Hide();
            Front(game);
            await Wait(900);
            Check("back with the game", IsWindowVisible(overlay));

            ShowWindow(game, 6); // minimize
            await Wait(900);
            Check("hidden while the game is minimized", !IsWindowVisible(overlay));
            ShowWindow(game, 9);
            Front(game);
            await Wait(900);
            Check("back after restore", IsWindowVisible(overlay));

            OverlaySettings? saved = null;
            rig.Controller.Position(rig.Settings, moved => saved = moved);
            await Wait(900);
            style = (long)GetWindowLongPtr(overlay, -20);
            Check("edit mode takes clicks and focus", (style & 0x20) == 0 && GetForegroundWindow() == overlay, $"0x{style:X}");
            for (var i = 0; i < 5; i++) { Key(0x27, false); Key(0x27, true); Key(0x28, false); Key(0x28, true); }
            Key(0x0D, false); Key(0x0D, true);
            await Wait(700);
            Check("keyboard positioning is saved", saved is { Anchor: OverlayAnchor.Custom, X: > 0, Y: > 0 }, $"{saved?.X:F4},{saved?.Y:F4}");
            style = (long)GetWindowLongPtr(overlay, -20);
            Check("locked again after saving", (style & 0x20) != 0);

            Front(game);
            await Wait(600);
            rig.Controller.Follow(null);
            await Wait(500);
            Check("session end closes the window", !IsWindow(overlay));
            using (var after = new OverlayDesktop())
                Check("session end releases the shortcut", after.Register(OverlayController.DefaultHotkey, () => { }));
        }
        finally
        {
            other.Close();
            rig.Dispose();
            Kill(lab);
        }

        // Exclusive full screen: observation only, a normal window is not promised to cover it.
        lab = await Lab("mode=exclusive api=d3d11 fps=144 seconds=60");
        rig = new Rig();
        try
        {
            for (var attempt = 0; attempt < 8 && FrontProcess() != lab.Id; attempt++)
            {
                Front(lab.MainWindowHandle);
                await Wait(500);
            }
            rig.Start(lab);
            await Wait(2500);
            Note($"INFO exclusive: in front={FrontName()} overlay window visible={rig.Handle != 0 && IsWindowVisible(rig.Handle)}");
            Screenshot("exclusive.png", lab);
        }
        finally
        {
            rig.Dispose();
            Kill(lab);
        }
    }

    // ------------------------------------------------------------------ overhead

    private static async Task Overhead()
    {
        string[] states = ["no-overlay", "minimal", "performance", "full-graphs", "hidden"];
        var frames = Path.Combine(_out, "frames.bin");
        Note("state,round,fps,p99_ms,process_cpu_percent,system_cpu_percent,private_mb,managed_mb,handles,allocated_kb_per_s,game_in_front");
        var self = Process.GetCurrentProcess();
        for (var round = 1; round <= 3; round++)
        {
            foreach (var state in round % 2 == 1 ? states : states.Reverse())
            {
                var rig = new Rig();
                var lab = await Lab($"mode=borderless api=d3d11 fps=0 cpu=2 seconds=14 log={frames}");
                Front(lab.MainWindowHandle);
                var all = Enum.GetValues<OverlayMetric>();
                rig.Settings = state switch
                {
                    "no-overlay" => rig.Settings with { ShowInSession = false },
                    "minimal" => OverlaySettings.For(OverlayPreset.Minimal) with { ShowInSession = true },
                    "full-graphs" => rig.Settings with { Metrics = all, Graphs = true, Bars = true },
                    _ => rig.Settings,
                };
                rig.Start(lab);
                if (state == "hidden") rig.Controller.Toggle();
                await Wait(1500);
                self.Refresh();
                var (cpu, system, allocated) = (self.TotalProcessorTime, SystemBusy(), GC.GetTotalAllocatedBytes());
                var watch = Stopwatch.StartNew();
                var inFront = FrontProcess() == lab.Id;
                await Wait(8000);
                inFront &= FrontProcess() == lab.Id;
                self.Refresh();
                var seconds = watch.Elapsed.TotalSeconds;
                var processCpu = (self.TotalProcessorTime - cpu).TotalSeconds / seconds / Environment.ProcessorCount * 100;
                var now = SystemBusy();
                var systemCpu = (double)(now.Busy - system.Busy) / Math.Max(1, now.Total - system.Total) * 100;
                var allocation = (GC.GetTotalAllocatedBytes() - allocated) / 1024.0 / seconds;
                var (memory, handles) = (self.PrivateMemorySize64 / 1048576.0, self.HandleCount);
                await lab.WaitForExitAsync();
                var (fps, p99) = Frames(frames);
                Note(FormattableString.Invariant(
                    $"{state},{round},{fps:F1},{p99:F3},{processCpu:F3},{systemCpu:F2},{memory:F1},{GC.GetTotalMemory(false) / 1048576.0:F1},{handles},{allocation:F1},{(inFront ? 1 : 0)}"));
                rig.Dispose();
                Kill(lab);
            }
        }
        File.Delete(frames);
    }

    /// <summary>The lab log is the counter frequency followed by one timestamp per frame. The first second is warm-up.</summary>
    private static (double Fps, double P99) Frames(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var frequency = BitConverter.ToInt64(bytes, 0);
        var stamps = new long[bytes.Length / 8 - 1];
        Buffer.BlockCopy(bytes, 8, stamps, 0, stamps.Length * 8);
        var times = stamps.Zip(stamps.Skip(1), (a, b) => (At: (b - stamps[0]) / (double)frequency, Ms: (b - a) * 1000.0 / frequency))
            .Where(frame => frame.At > 2).Select(frame => frame.Ms).Order().ToArray();
        return (1000 / times.Average(), times[(int)(times.Length * 0.99)]);
    }

    private static (long Busy, long Total) SystemBusy()
    {
        GetSystemTimes(out var idle, out var kernel, out var user);
        return (kernel + user - idle, kernel + user);
    }

    // Only while the full screen lab is in front, so nothing of the user's desktop is ever captured.
    private static void Screenshot(string name, Process lab)
    {
        if (FrontProcess() != lab.Id) return;
        var area = WindowPlacement.MonitorOf(lab.MainWindowHandle).Area;
        using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size);
        bitmap.Save(Path.Combine(_out, name), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Key(byte key, bool up) => keybd_event(key, 0, up ? 2u : 0u, 0);

    private struct Point32 { public int X, Y; }
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect32 rectangle);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point32 point);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
