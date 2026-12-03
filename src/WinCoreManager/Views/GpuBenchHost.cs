using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.Views;

/// <summary>
/// Host do teste gráfico: um WebView2 isolado (pasta de dados própria, sem DevTools, sem menus, sem navegação, CSP sem
/// rede) que executa as cenas WebGL2 portadas do StellarHub. Toda chamada é levada ao despachante da interface.
/// Recursos gráficos são liberados ao fim de cada teste e o WebView2 é descartado quando o host sai da árvore visual.
/// </summary>
public sealed class GpuBenchHost : ContentControl, IGpuBenchmarkHost
{
    private WebView2? _view;
    private Task? _initializing;
    private TaskCompletionSource? _ready;
    private int _id;
    private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _pending = [];
    private IProgress<BenchmarkProgress>? _progress;
    private volatile string? _failure;
    private double _fps;
    private volatile bool _hasFps;
    private string _renderer = "";

    public string DataFolder { get; set; } = Path.Combine(Path.GetTempPath(), "WinCoreBenchmarkWebView");

    public GpuBenchHost()
    {
        Focusable = false;
        Unloaded += (_, _) => Release();
    }

    public double? Fps => _hasFps ? Volatile.Read(ref _fps) : null;
    public string? Failure => _failure;

    private async Task EnsureAsync()
    {
        if (_view?.CoreWebView2 is not null && _ready?.Task.IsCompletedSuccessfully == true) return;
        _initializing ??= InitializeAsync();
        try { await _initializing; }
        catch { _initializing = null; throw; }
    }

    private async Task InitializeAsync()
    {
        if (!IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            RoutedEventHandler handler = (_, _) => loaded.TrySetResult();
            Loaded += handler;
            try { await Task.WhenAny(loaded.Task, Task.Delay(5000)); } finally { Loaded -= handler; }
            if (!IsLoaded) throw new BenchmarkUnavailableException("Benchmark.Gpu.HostUnavailable");
        }
        CoreWebView2Environment environment;
        try
        {
            Directory.CreateDirectory(DataFolder);
            environment = await CoreWebView2Environment.CreateAsync(null, DataFolder,
                new CoreWebView2EnvironmentOptions { AllowSingleSignOnUsingOSPrimaryAccount = false });
        }
        catch (WebView2RuntimeNotFoundException)
        {
            throw new BenchmarkUnavailableException("Benchmark.Gpu.NoRuntime");
        }
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
        Content = view;
        _view = view;
        await view.EnsureCoreWebView2Async(environment);
        if (!IsLoaded || !ReferenceEquals(_view, view))
        {
            view.Dispose();
            throw new BenchmarkUnavailableException("Benchmark.Gpu.HostUnavailable");
        }
        var core = view.CoreWebView2;
        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsWebMessageEnabled = true;
        var navigated = false;
        core.NavigationStarting += (_, e) =>
        {
            // a primeira navegação é o próprio NavigateToString; a URI interna dele não é estável entre versões do
            // WebView2 (about:blank em algumas, esquema virtual <<ccr:...>> em outras) — o que se protege é a página
            // já carregada: qualquer navegação posterior é cancelada
            if (navigated) e.Cancel = true;
            else navigated = true;
        };
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
            e.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "");
        core.WebMessageReceived += OnMessage;
        core.ProcessFailed += (_, e) => Fail(e.ProcessFailedKind == CoreWebView2ProcessFailedKind.GpuProcessExited ? "gpuprocess" : "process");
        _ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stream = typeof(GpuBenchHost).Assembly.GetManifestResourceStream("WinCoreManager.Benchmark.gpu-bench.html")
            ?? throw new InvalidOperationException("gpu-bench.html");
        using var reader = new StreamReader(stream);
        core.NavigateToString(await reader.ReadToEndAsync());
        if (await Task.WhenAny(_ready.Task, Task.Delay(10_000)) != _ready.Task)
            throw new BenchmarkUnavailableException("Benchmark.Gpu.HostUnavailable");
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            var m = document.RootElement.Clone();
            var type = m.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            var id = m.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out var parsedId) ? parsedId : 0;
            switch (type)
            {
                case "ready": _ready?.TrySetResult(); break;
                case "probe":
                    _renderer = m.TryGetProperty("renderer", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "";
                    Complete(id, m, keep: true);
                    break;
                case "tick":
                    if (TryFiniteDouble(m, "frac", out var frac) && TryFiniteDouble(m, "fps", out var tickFps) &&
                        m.TryGetProperty("scene", out var sc) && sc.ValueKind == JsonValueKind.String)
                        _progress?.Report(new(Math.Clamp(frac, 0, 1), "gpu." + sc.GetString(), tickFps, "fps"));
                    break;
                case "fps":
                    if (TryFiniteDouble(m, "fps", out var liveFps) && liveFps >= 0)
                    {
                        Volatile.Write(ref _fps, liveFps);
                        _hasFps = true;
                    }
                    break;
                case "done" or "stopped" or "released": Complete(id, m, keep: false); break;
                case "error":
                    var code = m.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "unknown" : "unknown";
                    _failure = code;
                    if (_pending.Remove(id, out var pending)) pending.TrySetException(Error(code));
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
    }

    private static bool TryFiniteDouble(JsonElement element, string name, out double value)
    {
        if (element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out value) && double.IsFinite(value))
            return true;
        value = 0;
        return false;
    }

    private void Complete(int id, JsonElement message, bool keep)
    {
        if (keep) { if (_pending.TryGetValue(-id, out var probe)) { _pending.Remove(-id); probe.TrySetResult(message); } return; }
        if (_pending.Remove(id, out var pending)) pending.TrySetResult(message);
    }

    private static BenchmarkUnavailableException Error(string code) => new(code switch
    {
        "nowebgl2" => "Benchmark.Gpu.NoWebGl",
        "contextlost" or "gpuprocess" => "Benchmark.Gpu.ContextLost",
        "hidden" => "Benchmark.Gpu.Hidden",
        _ => "Benchmark.Gpu.Failed",
    });

    private void Fail(string code)
    {
        _failure = code;
        foreach (var pending in _pending.Values.ToArray()) pending.TrySetException(Error(code));
        _pending.Clear();
    }

    private (Task<JsonElement> Done, Task<JsonElement> Probe, int Id) Send(object command)
    {
        var id = ++_id;
        var done = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = done;
        _pending[-id] = probe;
        var json = JsonSerializer.Serialize(command).TrimEnd('}') + $",\"id\":{id}}}";
        _view!.CoreWebView2.PostWebMessageAsJson(json);
        return (done.Task, probe.Task, id);
    }

    private Task<T> OnUi<T>(Func<Task<T>> work) => Dispatcher.CheckAccess() ? work() : Dispatcher.InvokeAsync(work).Task.Unwrap();

    public Task<GpuMeasurement> MeasureAsync(IProgress<BenchmarkProgress>? progress, CancellationToken token) => OnUi(async () =>
    {
        await EnsureAsync();
        _failure = null;
        _progress = progress;
        var (done, probe, _) = Send(new { cmd = "measure", secs = 6 });
        using var cancel = token.Register(() => Dispatcher.InvokeAsync(() =>
        {
            _view?.CoreWebView2?.PostWebMessageAsJson("{\"cmd\":\"stop\"}");
            foreach (var p in _pending.Values.ToArray()) p.TrySetCanceled(token);
            _pending.Clear();
        }));
        try
        {
            await probe;
            if (GpuBenchmark.IsSoftware(_renderer))
            {
                _view!.CoreWebView2.PostWebMessageAsJson("{\"cmd\":\"stop\"}");
                return new GpuMeasurement(null, null, _renderer, 0);
            }
            var result = await done;
            if (!TryFiniteDouble(result, "fill", out var fill) || !TryFiniteDouble(result, "geo", out var geo) ||
                !TryFiniteDouble(result, "secs", out var secs))
                throw new BenchmarkUnavailableException("Benchmark.Gpu.Failed");
            return new GpuMeasurement(fill, geo, _renderer, Math.Max(0, secs));
        }
        finally
        {
            _progress = null;
            await ReleaseContextAsync();
        }
    });

    public Task StartAsync(bool full, CancellationToken token) => OnUi(async () =>
    {
        await EnsureAsync();
        _failure = null;
        _hasFps = false;
        var (_, probe, _) = Send(new { cmd = "stress", full });
        var first = await Task.WhenAny(probe, Task.Delay(10_000, token));
        if (first != probe) throw new BenchmarkUnavailableException("Benchmark.Gpu.HostUnavailable");
        await probe;
        if (GpuBenchmark.IsSoftware(_renderer))
        {
            await StopCoreAsync();
            throw new BenchmarkUnavailableException("Benchmark.Gpu.Software");
        }
        return true;
    });

    public Task StopAsync() => OnUi(async () => { await StopCoreAsync(); return true; });

    private async Task StopCoreAsync()
    {
        if (_view?.CoreWebView2 is null) return;
        _view.CoreWebView2.PostWebMessageAsJson("{\"cmd\":\"stop\"}");
        _hasFps = false;
        var stopped = _pending.Where(p => p.Key > 0).Select(p => p.Value.Task).ToArray();
        await Task.WhenAny(Task.WhenAll(stopped), Task.Delay(2000));
        _pending.Clear();
        await ReleaseContextAsync();
    }

    /// <summary>Destrói o contexto WebGL (buffers, programas, framebuffer) sem fechar o WebView2.</summary>
    private async Task ReleaseContextAsync()
    {
        if (_view?.CoreWebView2 is null) return;
        try
        {
            var (done, _, _) = Send(new { cmd = "release" });
            await Task.WhenAny(done, Task.Delay(2000));
        }
        catch (InvalidOperationException) { }
        _pending.Clear();
    }

    /// <summary>Encerra o WebView2 (e seus processos de GPU) ao sair da tela.</summary>
    public void Release()
    {
        Fail("hidden");
        _initializing = null;
        _ready = null;
        if (_view is not null)
        {
            _view.Dispose();
            _view = null;
            Content = null;
        }
    }
}
