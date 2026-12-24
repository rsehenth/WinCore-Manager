using System.Globalization;
using WinCoreManager.Localization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

internal static class WpfTestThread
{
    private static readonly Lazy<Task<Dispatcher>> ThreadDispatcher = new(Start);

    private static readonly SemaphoreSlim TestLease = new(1);

    private static string? StartTokens;

    private static string? CurrentTokens() => Application.Current.Resources.MergedDictionaries
        .FirstOrDefault(d => d.Source?.OriginalString.Contains("/Tokens.", StringComparison.Ordinal) == true)?.Source.OriginalString;

    /// <summary>
    /// Runs a test on the interface thread. Also needed by a test that shows nothing but changes the language: the change reaches every
    /// page still in memory, and lists that earlier tests put on screen accept changes from this thread only, as in the application.
    /// </summary>
    public static async Task Run(Func<Task> action)
    {
        var dispatcher = await ThreadDispatcher.Value.WaitAsync(TimeSpan.FromSeconds(15));
        await dispatcher.InvokeAsync(async () =>
        {
            await TestLease.WaitAsync();
            var localization = LocalizationService.Current;
            var language = localization.CultureName;
            var culture = CultureInfo.CurrentCulture;
            var uiCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = LocalizationService.SourceCulture;
                localization.Apply(LocalizationService.Portuguese);
                // Classes share this application when the runner batches them: every test starts from the skin a new test process has.
                if (ThemeResources.Current != AppTheme.Dark || CurrentTokens() != StartTokens)
                    ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
                await action();
            }
            finally
            {
                try { localization.Apply(language); }
                finally
                {
                    CultureInfo.CurrentCulture = culture;
                    CultureInfo.CurrentUICulture = uiCulture;
                    TestLease.Release();
                }
            }
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(25));
    }

    private static Task<Dispatcher> Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                ThemeResources.Install(app.Resources, AppTheme.Dark);
                StartTokens = CurrentTokens();
                // As janelas de teste não recebem foco; quem testa a pausa por janela inativa troca isto no próprio escopo.
                WinCoreManager.Helpers.Motion.IsWindowActive = static _ => true;
                // Tests drive input through synthetic routed events. Real keystrokes and IME/dead-key
                // text delivered to the test windows while a modal dialog pumps can corrupt WPF's
                // TextCompositionManager state and abort the shared dispatcher, so they are discarded.
                InputManager.Current.PreProcessInput += DiscardPhysicalInput;
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }
            catch (Exception ex) { ready.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }

    private static void DiscardPhysicalInput(object sender, PreProcessInputEventArgs e)
    {
        // Only raw reports produced by the OS input providers (keyboard, IME/dead-key text, mouse) are dropped.
        // Synthetic routed events and programmatic focus changes never reach the staging area this way.
        if (e.StagingItem?.Input?.GetType().Name == "InputReportEventArgs")
            e.Cancel();
    }
}
