using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using WinCoreManager.Views;

namespace VisualHarness;

// --gpu-probe 1
// Diagnóstico do host gráfico: replica os passos de GpuBenchHost (mesmos ajustes, mesmo guarda de navegação e CSP)
// registrando cada evento do WebView2 com carimbo de tempo, para identificar por que a página não chega a postar "ready".
internal static partial class Program
{
    private sealed record Step(string At, string What, string Detail);

    private static async Task GpuProbe(string outDir)
    {
        var steps = new List<Step>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Log(string what, string detail = "")
        {
            lock (steps) steps.Add(new Step(DateTimeOffset.Now.ToString("HH:mm:ss.fff"), what, detail));
        }

        var control = new GpuBenchHostForProbe(Log, ready);
        var window = new System.Windows.Window
        {
            Width = 1100, Height = 700, Topmost = true,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
        };
        window.Content = control;
        window.Show();

        try
        {
            await Settle(500);
            Log("início", "InitializeAsync equivalente");
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(outDir, "probe-webview"),
                new CoreWebView2EnvironmentOptions { AllowSingleSignOnUsingOSPrimaryAccount = false });
            Log("ambiente criado");
            await control.EnsureCoreAsync(environment);
            Log("CoreWebView2 pronto");
            using var stream = typeof(GpuBenchHost).Assembly.GetManifestResourceStream("WinCoreManager.Benchmark.gpu-bench.html")
                ?? throw new InvalidOperationException("gpu-bench.html");
            using var reader = new StreamReader(stream);
            var html = await reader.ReadToEndAsync();
            Log("html carregado", html.Length + " bytes");
            control.Navigate(html);
            Log("navegação pedida");
            if (await Task.WhenAny(ready.Task, Task.Delay(10_000)) != ready.Task)
                Log("TIMEOUT", "ready não chegou em 10 s");
            else
                Log("ready recebido");
            // estado da página do ponto de vista do Chromium
            var state = await control.Execute("JSON.stringify({ readyState: document.readyState, vis: document.visibilityState,"
                + " bridge: typeof window.chrome !== 'undefined' && !!window.chrome.webview, canvas: !!document.getElementById('cv') })");
            Log("estado da página", state);
            await Settle(500);
        }
        catch (Exception e)
        {
            Log("EXCEÇÃO", e.Message);
        }
        finally
        {
            window.Close();
        }
        lock (steps) File.WriteAllText(Path.Combine(outDir, "gpu-probe.json"),
            JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Cópia mínima dos ajustes do GpuBenchHost com registro de eventos; não substitui o host do produto.</summary>
    private sealed class GpuBenchHostForProbe(Action<string, string> log, TaskCompletionSource ready)
        : Microsoft.Web.WebView2.Wpf.WebView2
    {
        private bool _navigated;

        public async Task EnsureCoreAsync(CoreWebView2Environment environment)
        {
            await EnsureCoreWebView2Async(environment);
            var core = CoreWebView2!;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreDefaultScriptDialogsEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.IsWebMessageEnabled = true;
            core.NavigationStarting += (_, e) => { log("NavigationStarting", e.Uri.Length > 80 ? e.Uri[..80] + "…" : e.Uri); if (_navigated) { log("NavigationStarting CANCELADA", ""); e.Cancel = true; } else _navigated = true; };
            core.FrameNavigationStarting += (_, e) => log("FrameNavigationStarting CANCELADA", e.Uri);
            core.NavigationCompleted += (_, e) => log("NavigationCompleted", $"ok={e.IsSuccess} erro={e.WebErrorStatus}");
            core.WebMessageReceived += (_, e) =>
            {
                try
                {
                    using var document = JsonDocument.Parse(e.WebMessageAsJson);
                    var type = document.RootElement.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                    log("WebMessage", type);
                    if (type == "ready") ready.TrySetResult();
                }
                catch (JsonException) { }
            };
            core.ProcessFailed += (_, e) => log("ProcessFailed", e.ProcessFailedKind.ToString());
        }

        public void Navigate(string html) => NavigateToString(html);

        public async Task<string> Execute(string script) =>
            await CoreWebView2!.ExecuteScriptAsync(script);
    }
}
