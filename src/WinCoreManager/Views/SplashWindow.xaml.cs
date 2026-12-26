using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>Janela de inicialização. Não usa recursos do aplicativo, para poder rodar em thread própria.</summary>
public partial class SplashWindow : Window
{
    private readonly string _installed;
    private TaskCompletionSource<bool>? _updateDecision;
    internal Action? CancelStartupUpdate { get; init; }
    internal TimeSpan UpdateDecisionTimeout { get; init; } = TimeSpan.FromSeconds(60);

    internal SplashWindow(AppTheme theme, string tagline, string version, string status, bool? highContrast = null)
    {
        // Antes de qualquer filho: a busca de recursos para nesta janela e nunca alcança Application.Resources.
        InheritanceBehavior = InheritanceBehavior.SkipToThemeNext;
        var contrast = highContrast ?? SystemParameters.HighContrast;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/WinCoreManager;component/Themes/Tokens.{(contrast ? "HighContrast" : theme.ToString())}.xaml"),
        });
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/WinCoreManager;component/Themes/MarqueeProgress.xaml"),
        });
        InitializeComponent();
        Loader.Style = TransferProgress.Style = (Style)Resources["MarqueeProgressBar"];
        // Só este botão enxerga Controls.xaml: na janela, os estilos implícitos mudariam os botões secundários.
        AcceptUpdate.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/WinCoreManager;component/Themes/Controls.xaml"),
        });
        AcceptUpdate.Style = (Style)AcceptUpdate.FindResource("PrimaryButton");

        Tagline.Text = tagline;
        _installed = version;
        Version.Text = "v" + version;
        Status.Text = status;
        var flat = contrast || theme is AppTheme.FullBlack or AppTheme.FullWhite;
        if (flat)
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
            Mountains.Opacity = 0.65; // a barra de carregamento fica sobre a arte
        }

        // Aparição suave; o carregador cuida da própria animação. Sem animações no Windows, aparece na hora.
        if (!flat && Motion.SystemAllows())
        {
            BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
        }
    }

    internal string StatusText
    {
        get => Status.Text;
        set => Status.Text = value;
    }

    internal void ShowUpdate(StartupUpdateStatus update)
    {
        var loc = LocalizationService.Current;
        CancelTransfer.Content = loc["Common.Cancel"];
        CancelTransfer.Visibility = update.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        StatusText = update.Phase == StartupUpdatePhase.Handoff
            ? loc.Format("Splash.Update.Handoff", update.Version)
            : loc[$"Splash.Update.{update.Phase}"];
        Version.Text = update.Version is { } target
            ? loc.Format("Splash.Update.Versions", _installed, target)
            : "v" + _installed;

        if (update.Phase != StartupUpdatePhase.Downloading)
        {
            Loader.Visibility = Visibility.Visible;
            TransferProgress.Visibility = Visibility.Collapsed;
            TransferProgress.IsIndeterminate = false;
            TransferDetails.Visibility = Visibility.Collapsed;
            TransferPercent.Visibility = TransferMetrics.Visibility = Visibility.Collapsed;
            return;
        }

        Loader.Visibility = Visibility.Collapsed;
        TransferDetails.Visibility = Visibility.Collapsed;
        TransferProgress.Visibility = Visibility.Visible;
        TransferMetrics.Visibility = Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetName(TransferProgress, loc["Updater.DownloadProgress"]);
        ShowDownload(update.Transfer, loc);
    }

    internal async Task<bool> ConfirmInstalledUpdateAsync(string version, CancellationToken token)
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return false;
        ShowUpdate(new(StartupUpdatePhase.Available, version));
        Loader.Visibility = Visibility.Collapsed;
        var loc = LocalizationService.Current;
        DeferUpdate.Content = loc["Updater.Later"];
        AcceptUpdate.Content = loc["Updater.DownloadAndUpdate"];
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _updateDecision = decision;
        UpdateChoices.Visibility = Visibility.Visible;
        Activate();
        DeferUpdate.Focus();
        // The deadline covers only the question; an unanswered offer is "Not now", never consent.
        try { return await decision.Task.WaitAsync(UpdateDecisionTimeout, token); }
        catch (TimeoutException) { return false; }
        finally
        {
            UpdateChoices.Visibility = Visibility.Collapsed;
            _updateDecision = null;
        }
    }

    private void DeferUpdate_Click(object sender, RoutedEventArgs e) => _updateDecision?.TrySetResult(false);
    private void AcceptUpdate_Click(object sender, RoutedEventArgs e) => _updateDecision?.TrySetResult(true);

    private void CancelTransfer_Click(object sender, RoutedEventArgs e)
    {
        CancelTransfer.IsEnabled = false;
        CancelStartupUpdate?.Invoke();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && _updateDecision is { } decision)
            e.Handled = decision.TrySetResult(false);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized) _updateDecision?.TrySetResult(false);
    }

    // Only data reported by the downloader reaches the splash. With no total the bar stays indeterminate,
    // the amount shows whatever is known and the ETA is omitted instead of being guessed.
    private void ShowDownload(UpdateTransfer? transfer, LocalizationService loc)
    {
        var calculating = loc["UpdateOperation.Progress.EtaCalculating"];
        TransferPercent.Visibility = Visibility.Collapsed;
        TransferPercent.Text = "";

        if (transfer is not { Total: > 0 } sample)
        {
            TransferProgress.IsIndeterminate = true;
            TransferProgress.Value = 0;
            TransferAmount.Text = transfer is { Bytes: > 0 } known
                ? StorageSize.Format(known.Bytes, loc.Culture) : "";
            TransferRate.Text = loc.Format("Splash.Update.Speed",
                MeasuredRate(transfer) is { } rate ? FormatRate(rate, loc) : calculating);
            TransferEta.Text = transfer is null ? loc.Format("Splash.Update.Eta", calculating) : "";
            return;
        }

        TransferProgress.IsIndeterminate = false;
        TransferProgress.Value = sample.Fraction;
        var percent = sample.Bytes >= sample.Total ? 100
            : Math.Min(99, (int)Math.Round(sample.Fraction * 100));
        TransferPercent.Text = loc.Format("UpdateOperation.Progress.ExactPercentage", percent);
        TransferPercent.Visibility = Visibility.Visible;
        TransferAmount.Text = StorageSize.FormatPair(sample.Bytes, sample.Total, loc.Culture);

        if (sample.Bytes >= sample.Total)
        {
            TransferRate.Text = TransferEta.Text = "";
            return;
        }

        if (MeasuredRate(sample) is { } bytesPerSecond)
        {
            TransferRate.Text = loc.Format("Splash.Update.Speed", FormatRate(bytesPerSecond, loc));
            TransferEta.Text = loc.Format("Splash.Update.Eta",
                FormatClock((sample.Total - sample.Bytes) / bytesPerSecond));
        }
        else
        {
            TransferRate.Text = loc.Format("Splash.Update.Speed", calculating);
            TransferEta.Text = loc.Format("Splash.Update.Eta", calculating);
        }
    }

    private static double? MeasuredRate(UpdateTransfer? sample) =>
        sample is { Bytes: > 0, Elapsed.TotalSeconds: >= 1 } measured
            ? measured.Bytes / measured.Elapsed.TotalSeconds : null;

    private static string FormatRate(double bytesPerSecond, LocalizationService loc) =>
        StorageSize.FormatRate((decimal)bytesPerSecond, loc.Culture, 1);

    private static string FormatClock(double seconds)
    {
        var total = (long)Math.Ceiling(Math.Max(0, seconds));
        return total >= 3600
            ? $"{total / 3600:00}:{total / 60 % 60:00}:{total % 60:00}"
            : $"{total / 60:00}:{total % 60:00}";
    }

    internal void ShowComponents(WinGetComponentProgress progress)
    {
        var loc = LocalizationService.Current;
        StatusText = loc[progress.Updating ? "Splash.Components.Updating" : "Splash.Components.Checking"];
        Version.Text = "v" + _installed;
        Loader.Visibility = Visibility.Collapsed;
        TransferProgress.IsIndeterminate = progress.Fraction is null;
        TransferProgress.Value = progress.Fraction ?? 0;
        TransferProgress.Visibility = Visibility.Visible;
        TransferPercent.Visibility = TransferMetrics.Visibility = Visibility.Collapsed;
        TransferDetails.Text = progress.Updating ? loc["Splash.Components.WinGet"] : "";
        TransferDetails.Visibility = progress.Updating ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(TransferProgress,
            progress.Updating ? TransferDetails.Text : StatusText);
    }

    protected override void OnClosed(EventArgs e)
    {
        _updateDecision?.TrySetResult(false);
        base.OnClosed(e);
        CancelStartupUpdate?.Invoke();
    }

    /// <summary>Esmaece e fecha. Sem animações no Windows, fecha na hora.</summary>
    internal void FadeAndClose()
    {
        Loader.Visibility = Visibility.Collapsed;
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
    private readonly ManualResetEventSlim _ready;
    private SplashWindow? _window;
    private int _closed;

    private SplashHost(Func<SplashWindow> create, ManualResetEventSlim ready)
    {
        _ready = ready;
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
                window.Closed += (_, _) =>
                {
                    Interlocked.Exchange(ref _closed, 1);
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                };
                _window = window;
                if (Volatile.Read(ref _closed) != 0) return;
                window.Show();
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
    internal bool IsAvailable => Volatile.Read(ref _closed) == 0 && Volatile.Read(ref _window) is { Dispatcher.HasShutdownStarted: false };

    /// <param name="wait">False: the caller works without WPF resources meanwhile and calls <see cref="WaitUntilShown"/> before using any.</param>
    internal static SplashHost Start(Func<SplashWindow> create, bool wait = true)
    {
        var host = new SplashHost(create, new ManualResetEventSlim());
        host._thread.Start();
        if (wait) host.WaitUntilShown();
        return host;
    }

    // Duas threads não carregam XAML e imagens ao mesmo tempo.
    internal void WaitUntilShown() => _ready.Wait(TimeSpan.FromSeconds(3));

    internal void Report(string status) => Post(window => window.StatusText = status);
    internal void ReportUpdate(StartupUpdateStatus update) => Post(window => window.ShowUpdate(update));
    internal Task<bool> ConfirmInstalledUpdateAsync(string version, CancellationToken token)
    {
        if (!IsAvailable || _window is not { } window) return Task.FromResult(false);
        return window.Dispatcher.InvokeAsync(() => window.ConfirmInstalledUpdateAsync(version, token),
            DispatcherPriority.Normal, token).Task.Unwrap().WaitAsync(token);
    }

    internal void ReportComponents(WinGetComponentProgress progress) => Post(window => window.ShowComponents(progress));
    // The Splash has no taskbar button; a relaunch must surface it while it waits for an update decision.
    internal void BringToForeground() => Post(WindowPlacement.BringToForeground);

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
