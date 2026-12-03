using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Diagnostics;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Views;

/// <summary>Janela de inicialização. Não usa recursos do aplicativo, para poder rodar em thread própria.</summary>
public partial class SplashWindow : Window
{
    internal SplashWindow(AppTheme theme, string tagline, string version, string status, bool? highContrast = null)
    {
        // Antes de qualquer filho: a busca de recursos para nesta janela e nunca alcança Application.Resources.
        InheritanceBehavior = InheritanceBehavior.SkipToThemeNext;
        var contrast = highContrast ?? SystemParameters.HighContrast;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/WinCoreManager;component/Themes/Tokens.{(contrast ? "HighContrast" : theme.ToString())}.xaml"),
        });
        InitializeComponent();

        Tagline.Text = tagline;
        Version.Text = "v" + version;
        Status.Text = status;
        if (contrast)
        {
            Mountains.Visibility = Halo.Visibility = Visibility.Collapsed;
        }
        else if (theme == AppTheme.Light)
        {
            // A mesma arte do painel, como silhueta suave sobre o fundo claro.
            Mountains.Opacity = 0.2;
            SkyEnd.Offset = 0.25;
            PeaksStart.Offset = 0.65;
            Halo.Opacity = 0.22;
        }
        else
        {
            Mountains.Opacity = 0.65; // os pontos do carregador ficam sobre a arte
        }

        // Aparição suave; o carregador cuida da própria animação. Sem animações no Windows, aparece na hora.
        if (SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }
    }

    internal string StatusText
    {
        get => Status.Text;
        set => Status.Text = value;
    }

    /// <summary>Esmaece e fecha. Sem animações no Windows, fecha na hora.</summary>
    internal void FadeAndClose()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            Close();
            return;
        }

        IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}

/// <summary>
/// Mantém a <see cref="SplashWindow"/> numa thread de interface própria: ela continua animando enquanto a thread do
/// aplicativo monta a janela principal. Falha na splash nunca impede a abertura do programa.
/// </summary>
internal sealed class SplashHost
{
    private readonly Thread _thread;
    private SplashWindow? _window;
    private int _closed;
    private long _shownAt;

    private SplashHost(Func<SplashWindow> create, ManualResetEventSlim ready)
    {
        _thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.UnhandledException += (_, e) =>
                {
                    DiagnosticTrace.Operation("startup.splash", e.Exception, "splash discarded");
                    e.Handled = true;
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                };
                var window = create();
                window.Closed += (_, _) => dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                _window = window;
                if (Volatile.Read(ref _closed) != 0) return;
                window.Show();
                _shownAt = Stopwatch.GetTimestamp();
                ready.Set();
                Dispatcher.Run();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                DiagnosticTrace.Operation("startup.splash", error, "starting without splash");
            }
            finally
            {
                ready.Set();
            }
        }) { IsBackground = true, Name = "WinCore splash" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    internal SplashWindow? Window => _window;
    internal TimeSpan VisibleElapsed => Volatile.Read(ref _shownAt) is var shownAt && shownAt != 0
        ? Stopwatch.GetElapsedTime(shownAt) : TimeSpan.Zero;

    internal Task WaitUntilReadyAsync(Task initialization)
    {
        var shownAt = Volatile.Read(ref _shownAt);
        if (shownAt == 0) return initialization;
        return Task.WhenAll(initialization, WaitMinimumVisibleAsync(shownAt));
    }

    private static async Task WaitMinimumVisibleAsync(long shownAt)
    {
        var minimum = TimeSpan.FromMilliseconds(2400);
        // Task.Delay truncates to whole ms and follows the coarse system tick, so it can end before the Stopwatch does.
        for (var remaining = minimum - Stopwatch.GetElapsedTime(shownAt); remaining > TimeSpan.Zero;
             remaining = minimum - Stopwatch.GetElapsedTime(shownAt))
        {
            await Task.Delay(remaining + TimeSpan.FromMilliseconds(1));
        }
    }

    internal static SplashHost Start(Func<SplashWindow> create)
    {
        var ready = new ManualResetEventSlim();
        var host = new SplashHost(create, ready);
        host._thread.Start();
        // Espera só a construção (XAML e imagens), para as duas threads não carregarem recursos ao mesmo tempo.
        ready.Wait(TimeSpan.FromSeconds(3));
        return host;
    }

    internal void Report(string status) => Post(window => window.StatusText = status);

    /// <summary>Fica acima da janela principal (que vai ser revelada por baixo) até o esmaecimento terminar.</summary>
    internal void BringToFront()
    {
        if (_window is { } window && !window.Dispatcher.HasShutdownStarted)
        {
            try { window.Dispatcher.Invoke(() => window.Topmost = true, TimeSpan.FromMilliseconds(500)); }
            catch (Exception error) when (error is TimeoutException or OperationCanceledException)
            {
                DiagnosticTrace.Operation("startup.splash", error, "splash stays behind");
            }
        }
    }

    internal void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            Post(window => window.FadeAndClose());
        }
    }

    internal bool WaitForExit(TimeSpan timeout) => _thread.Join(timeout);

    private void Post(Action<SplashWindow> action)
    {
        if (_window is { } window && !window.Dispatcher.HasShutdownStarted)
        {
            window.Dispatcher.BeginInvoke(() => action(window));
        }
    }
}
