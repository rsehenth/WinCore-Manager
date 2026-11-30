using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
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

        // "Mostrar animações" desligado no Windows: a barra fica parada.
        if (SystemParameters.ClientAreaAnimation)
        {
            SweepShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-150, 444, TimeSpan.FromSeconds(1.25))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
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
                ready.Set();
                if (Volatile.Read(ref _closed) != 0) return;
                window.Show();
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
