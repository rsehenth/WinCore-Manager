// Uso interativo:  NebulaFeaturesHarness [--theme Dark|Light] [--lang pt-BR|en-US] [--page apps|startup|privacy|windows|drivers]
// Capturas:        NebulaFeaturesHarness --out <pasta>
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NebulaFeatures.Views;
using WinCoreManager.Models;
using UninstallConfirmDialog = WinCoreManager.Views.UninstallConfirmDialog;

namespace NebulaFeatures;

public static class Program
{
    public static readonly string[] Pages = ["apps", "startup", "privacy", "windows", "drivers"];

    [STAThread]
    public static int Main(string[] argv)
    {
        var args = new Dictionary<string, string>();
        for (var i = 0; i < argv.Length - 1; i += 2) args[argv[i].TrimStart('-')] = argv[i + 1];
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exit = 0;
        app.Startup += async (_, _) =>
        {
            try
            {
                if (args.TryGetValue("out", out var output)) await Capture(app, Path.GetFullPath(output));
                else
                {
                    Use(app, args.GetValueOrDefault("theme", "Dark"), args.GetValueOrDefault("lang", "pt-BR"));
                    Interactive(args.GetValueOrDefault("page", "apps")).ShowDialog();
                }
            }
            catch (Exception ex)
            {
                exit = 1;
                var log = Path.Combine(args.GetValueOrDefault("out", Path.GetTempPath()), "harness-error.txt");
                File.WriteAllText(log, ex.ToString());
            }
            app.Shutdown(exit);
        };
        return app.Run();
    }

    /// <summary>Mesmos dicionários do aplicativo (tokens da skin + Controls.xaml) e idioma dos textos.</summary>
    public static void Use(Application app, string theme, string language)
    {
        Text.Culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Text.Culture;
        const string root = "pack://application:,,,/WinCoreManager;component/Themes/";
        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"{root}Tokens.{theme}.xaml") });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(root + "Controls.xaml") });
    }

    public static FrameworkElement Create(string page, Scenario scenario = Scenario.Normal)
    {
        switch (page)
        {
            case "apps": return new AppHubView { DataContext = SampleData.AppHub(scenario) };
            case "startup": return new StartupView { DataContext = SampleData.Startup(scenario) };
            case "privacy": return new PrivacyView { DataContext = SampleData.Privacy(scenario) };
            case "drivers": return new DriversView { DataContext = SampleData.Drivers(scenario) };
            case "windows":
                var view = new WindowsAppsView();
                view.Load(SampleData.WindowsApps(scenario));
                view.RemoveRequested += rows => UninstallConfirmDialog.Show(Window.GetWindow(view)!, Confirmation(rows));
                return view;
            default: throw new ArgumentException("Página desconhecida: " + page);
        }
    }

    private static UninstallConfirmationRequest Confirmation(IReadOnlyList<WindowsAppRow> rows) => new()
    {
        Title = Text.Get("Optional.Title"),
        Description = string.Join(", ", rows.Select(row => row.Name)),
        CommandText = string.Join(Environment.NewLine, rows.Select(row => row.Identity)),
        Effects = string.Join(Environment.NewLine, rows.Select(row => $"{row.Name}: {row.Impact}")),
        Warnings = [Text.Get("Harness.Banner")],
        ItemCount = rows.Count,
    };

    /// <summary>Moldura do protótipo: faixa "dados sintéticos" + a página. Não imita a sidebar do aplicativo.</summary>
    private static Border Frame(FrameworkElement page)
    {
        var banner = new TextBlock { Text = Text.Get("Harness.Banner"), Margin = new(12, 4, 12, 4), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        banner.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var strip = new Border { Child = banner };
        strip.SetResourceReference(Border.BackgroundProperty, "WarningSubtleBrush");
        var panel = new DockPanel();
        DockPanel.SetDock(strip, Dock.Top);
        panel.Children.Add(strip);
        panel.Children.Add(page);
        var frame = new Border { Child = panel };
        frame.SetResourceReference(Border.BackgroundProperty, "PageGradientBrush");
        return frame;
    }

    private static Window NewWindow(FrameworkElement content, double width, double height)
    {
        var window = new Window { Content = content, Width = width, Height = height, Title = "Nebula features — harness" };
        window.SetResourceReference(Control.BackgroundProperty, "WindowBgBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        window.SetResourceReference(Control.FontFamilyProperty, "FontUi");
        window.FontSize = 14;
        return window;
    }

    private static Window Interactive(string page)
    {
        var tabs = new TabControl();
        foreach (var name in Pages)
            tabs.Items.Add(new TabItem { Header = name, Content = Create(name), Tag = name });
        tabs.SelectedIndex = Math.Max(0, Array.IndexOf(Pages, page));
        return NewWindow(Frame(tabs), 1180, 800);
    }

    // ───────────── capturas ─────────────

    private static async Task Capture(Application app, string output)
    {
        Directory.CreateDirectory(output);
        // Área de conteúdo (janela menos a sidebar): 1280×820 → 1032×790; 1440×900 → 1160×870; mínima 840×420 → 628×390.
        foreach (var theme in new[] { "Dark", "Light" })
        foreach (var language in new[] { "pt-BR", "en-US" })
        {
            Use(app, theme, language);
            foreach (var page in Pages)
                await Shot(Create(page), 1160, 860, 1, Path.Combine(output, $"{page}-{theme}-{language}.png"));
        }

        Use(app, "Dark", "pt-BR");
        foreach (var page in Pages)
        {
            await Shot(Create(page), 628, 600, 1, Path.Combine(output, $"{page}-narrow.png"));
            await Shot(Create(page), 900, 640, 2, Path.Combine(output, $"{page}-dpi200.png"));
            foreach (var scenario in new[] { Scenario.Empty, Scenario.Loading, Scenario.Error })
            {
                if (page == "windows" && scenario != Scenario.Empty) continue;
                await Shot(Create(page, scenario), 1000, 700, 1, Path.Combine(output, $"{page}-state-{scenario}.png"));
            }
        }

        // Abas secundárias.
        foreach (var (page, count) in new[] { ("apps", 4), ("privacy", 5), ("drivers", 4) })
            for (var tab = 1; tab < count; tab++)
            {
                var view = Create(page);
                switch (view.DataContext)
                {
                    case AppHubViewModel hub: hub.SelectedTab = tab; break;
                    case PrivacyViewModel privacy: privacy.SelectedTab = tab; break;
                    case DriversViewModel drivers: drivers.SelectedTab = tab; break;
                }
                await Shot(view, 1160, 860, 1, Path.Combine(output, $"{page}-tab{tab}.png"));
            }

        // Instalação bloqueada no motor: a tela explica e não oferece instalar.
        var full = SampleData.Drivers();
        var locked = new DriversView
        {
            DataContext = new DriversViewModel(full.Devices, full.Updates, full.Backups, full.History)
            { InstallationEnabled = false, LastSearchText = full.LastSearchText },
        };
        await Shot(locked, 1160, 860, 1, Path.Combine(output, "drivers-install-locked.png"));

        // Progresso: um download com percentual e uma instalação sem percentual.
        DriverUpdate Running(string device, string stage, double? percent) => new()
        {
            Device = device, Manufacturer = "Contoso", Class = Text.Of("Sistema", "System"), InstalledVersion = "1.0",
            AvailableVersion = "1.1", Signature = full.Updates[0].Signature, SizeBytes = 8_000_000, RequiresRestart = null,
            Stage = new(stage, Tone.Info), IsActive = true, Percent = percent, CanSelect = false,
        };
        var running = new DriversView
        {
            DataContext = new DriversViewModel(full.Devices,
                [Running("Sample Chipset", Text.Of("Baixando", "Downloading"), 35), Running("Sample USB Host", Text.Of("Instalando", "Installing"), null)],
                full.Backups, full.History) { LastSearchText = full.LastSearchText },
        };
        await Shot(running, 1160, 860, 1, Path.Combine(output, "drivers-progress.png"));

        // Seleções: linha protegida em Inicializar e confirmação supervisionada existente.
        var startup = (StartupView)Create("startup");
        var model = (StartupViewModelContract)startup.DataContext;
        model.SelectedRow = model.Rows[1];
        await Shot(startup, 1160, 860, 1, Path.Combine(output, "startup-protected-selected.png"));

        var dialog = new UninstallConfirmDialog(Confirmation(SampleData.WindowsApps().Where(row => row.Eligible).Take(2).ToArray()))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false,
        };
        dialog.Show();
        await Settle();
        Save((FrameworkElement)dialog.Content, 1, Path.Combine(output, "windows-confirm.png"));
        dialog.Close();
    }

    private static Task Settle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static async Task Shot(FrameworkElement view, double width, double height, double scale, string path)
    {
        var frame = Frame(view);
        // Conteúdo no tamanho pedido, em janela fora da tela (não depende do tamanho do monitor).
        frame.Width = width;
        frame.Height = height;
        var window = NewWindow(frame, width, height);
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Left = -4000;
        window.Top = 0;
        window.Show();
        await Settle();
        await Task.Delay(150);
        await Settle();
        Save(frame, scale, path);
        window.Close();
    }

    private static void Save(FrameworkElement element, double scale, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var context = background.RenderOpen())
            context.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null,
                new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        bitmap.Render(background);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
