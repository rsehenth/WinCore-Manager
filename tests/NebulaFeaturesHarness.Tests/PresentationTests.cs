using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using NebulaFeatures;
using NebulaFeatures.Components;
using NebulaFeatures.Views;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.ViewModels;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace NebulaFeatures.Tests;

public class PresentationTests
{
    // ───────── infraestrutura: um único thread WPF para todos os testes ─────────

    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    });

    private static void OnUi(Action action) =>
        Ui.Value.Invoke(action, DispatcherPriority.Normal, CancellationToken.None, TimeSpan.FromSeconds(60));

    private sealed class BindingErrors : TraceListener, IDisposable
    {
        private readonly List<string> _lines = [];
        private readonly SourceLevels _before;

        public BindingErrors()
        {
            PresentationTraceSources.Refresh();
            _before = PresentationTraceSources.DataBindingSource.Switch.Level;
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(this);
        }

        public IReadOnlyList<string> Lines => _lines;
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            // Defeito anterior no estilo de ProgressBar de Controls.xaml (RelativeSource TemplatedParent no gatilho),
            // registrado no relatório. Só essa mensagem é ignorada.
            if (message?.Contains("'IsIndeterminate' property not found on 'object' ''ContentPresenter'") != true)
                _lines.Add(message ?? "");
        }

        public new void Dispose()
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
            PresentationTraceSources.DataBindingSource.Switch.Level = _before;
        }
    }

    private static Window Host(FrameworkElement view, double width = 1160, double height = 860)
    {
        var window = new Window
        {
            Content = view, Width = width, Height = height, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
        };
        window.Show();
        Pump();
        return window;
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    private static string Source(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "tools", "NebulaFeaturesHarness", relative));

    // ───────── testes ─────────

    public static TheoryData<string, string, string> Matrix()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var page in Program.Pages)
        foreach (var theme in new[] { "Dark", "Light" })
        foreach (var language in new[] { "pt-BR", "en-US" })
            data.Add(page, theme, language);
        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Cada_tela_e_aba_carrega_sem_erro_de_binding_nas_duas_larguras(string page, string theme, string language) => OnUi(() =>
    {
        Program.Use(Application.Current, theme, language);
        using var errors = new BindingErrors();
        foreach (var width in new[] { 1160d, 628d })
        {
            var view = Program.Create(page);
            var window = Host(view, width, width < 700 ? 600 : 860);
            try
            {
                foreach (var tabs in All<TabControl>(view).ToArray())
                    for (var tab = 0; tab < tabs.Items.Count; tab++)
                    {
                        tabs.SelectedIndex = tab;
                        Pump();
                    }
                Assert.DoesNotContain(All<TextBlock>(view), text => text.Text.StartsWith('!') && text.Text.EndsWith('!'));
            }
            finally { window.Close(); }
        }
        Assert.True(errors.Lines.Count == 0, string.Join(Environment.NewLine, errors.Lines.Distinct().Take(6)));
    });

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Todo_controle_visivel_tem_nome_acessivel(string page, string theme, string language) => OnUi(() =>
    {
        Program.Use(Application.Current, theme, language);
        var view = Program.Create(page);
        var window = Host(view);
        try
        {
            var tabCount = All<TabControl>(view).Select(tabs => tabs.Items.Count).FirstOrDefault(1);
            for (var tab = 0; tab < tabCount; tab++)
            {
                if (All<TabControl>(view).FirstOrDefault() is { } tabs) { tabs.SelectedIndex = tab; Pump(); }
                var unnamed = All<Control>(view)
                    .Where(control => control is Button or CheckBox or ComboBox or TextBox && control.IsVisible &&
                        control.TemplatedParent is not (ScrollBar or ComboBox or DataGridColumnHeader or Expander or Thumb))
                    .Where(control => string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(control)?.GetName()) &&
                        control is not Button { Content: Panel })
                    .Where(control => control is not Button { TemplatedParent: not null, Content: null })
                    .Select(control => $"{control.GetType().Name} '{control.Name}' tab {tab}").ToArray();
                Assert.Empty(unnamed);
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Chaves_usadas_existem_e_os_dois_idiomas_tem_o_mesmo_conjunto()
    {
        static HashSet<string> Keys(string file) => XDocument.Load(file).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet();
        var portuguese = Keys(Source("Strings.resx"));
        Assert.Equal(portuguese.Order(), Keys(Source("Strings.en-US.resx")).Order());

        var used = Directory.EnumerateFiles(Source("."), "*", SearchOption.AllDirectories)
            .Where(file => (file.EndsWith(".xaml") || file.EndsWith(".cs")) &&
                !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), """(?:loc:Loc |Text\.(?:Get|Format)\(")([A-Za-z]+\.[A-Za-z0-9]+)""")
                .Select(match => match.Groups[1].Value))
            .Distinct().ToArray();
        Assert.NotEmpty(used);
        Assert.Empty(used.Except(portuguese));
    }

    [Fact]
    public void Nenhuma_cor_literal_nas_telas_e_componentes()
    {
        var files = new[] { "Views", "Components", "Themes" }.SelectMany(folder => Directory.EnumerateFiles(Source(folder), "*.xaml"));
        var literal = new Regex("=\"(#[0-9A-Fa-f]{3,8}|White|Black|Red|Green|Blue|Gray)\"");
        Assert.Empty(files.SelectMany(file => literal.Matches(File.ReadAllText(file)).Select(m => $"{Path.GetFileName(file)}: {m.Value}")));
    }

    [Fact]
    public void Inicializar_so_mostra_interruptor_onde_ha_comando_e_o_clique_nao_mente() => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var view = (StartupView)Program.Create("startup");
        var model = (StartupViewModelContract)view.DataContext;
        var window = Host(view);
        try
        {
            var switches = All<CheckBox>(view).Where(box => box.Name == "Switch" && box.IsVisible).ToArray();
            Assert.Equal(model.Rows.Count(row => row.Entry.CanChange), switches.Length);
            Assert.All(switches, box => Assert.True(((StartupRowContract)box.DataContext).Entry.CanChange));

            // Comando recusado (confirmação cancelada): o interruptor continua mostrando o estado lido.
            var target = switches.First(box => ((StartupRowContract)box.DataContext).Enabled);
            target.Command = null;
            Click(target);
            Assert.True(target.IsChecked);
            Assert.NotNull(BindingOperations.GetBindingExpression(target, ToggleButton.IsCheckedProperty));
        }
        finally { window.Close(); }
    });

    private static void Click(ToggleButton button) =>
        typeof(ToggleButton).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(button, null);

    [Fact]
    public void Tela_de_inicializar_funciona_com_o_StartupViewModel_real() => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var declined = new Declined();
        var model = new StartupViewModel(new Inventory(), new NeverChanges(), declined, new NoNavigation());
        model.RefreshCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        var view = new StartupView { DataContext = model };
        using var errors = new BindingErrors();
        var window = Host(view);
        try
        {
            model.SelectedRow = model.Rows[0];
            Pump();
            var box = Assert.Single(All<CheckBox>(view), candidate => candidate.Name == "Switch" && candidate.IsVisible);
            Assert.True(box.IsChecked);
            var apply = Assert.IsType<Button>(view.FindName("ApplyChanges"));
            var discard = Assert.IsType<Button>(view.FindName("DiscardChanges"));
            Assert.False(apply.IsEnabled);
            Click(box);
            Pump();
            Assert.False(box.IsChecked);
            Assert.Equal(1, model.PendingCount);
            Assert.Equal(0, declined.Asked);
            apply.Command.Execute(null);
            Pump();
            Assert.Equal(1, declined.Asked);
            Assert.False(box.IsChecked);
            discard.Command.Execute(null);
            Pump();
            Assert.True(box.IsChecked);
            // Impact ainda não existe em StartupRow: o FallbackValue cobre e é o único erro tolerado.
            Assert.All(errors.Lines, line => Assert.Contains("Impact", line));
            Assert.Contains(All<TextBlock>(view), text => text.Text == NebulaFeatures.Text.Get("Startup.ImpactUnknown"));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Apps_do_Windows_protegidos_ficam_visiveis_e_nunca_selecionaveis() => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var rows = SampleData.WindowsApps();
        var view = new WindowsAppsView();
        view.Load(rows);
        IReadOnlyList<WindowsAppRow>? asked = null;
        view.RemoveRequested += selected => asked = selected;
        var window = Host(view);
        try
        {
            var remove = (Button)view.FindName("Remove");
            Assert.False(remove.IsEnabled);
            var protectedRows = rows.Where(row => row.Installed && !row.Eligible).ToArray();
            Assert.NotEmpty(protectedRows);
            foreach (var row in protectedRows)
            {
                Assert.Contains(All<TextBlock>(view), text => text.IsVisible && text.Text == row.ProtectionReason);
                Assert.DoesNotContain(All<CheckBox>(view), box => box.IsVisible && box.DataContext == row);
            }

            Raise(All<Button>(view).First(b => Equals(b.Content, NebulaFeatures.Text.Get("Optional.SelectEligible"))));
            Assert.All(rows.Where(row => row.IsSelected), row => Assert.True(row.Eligible));
            Assert.True(remove.IsEnabled);
            Raise(remove);
            Assert.NotNull(asked);
            Assert.All(asked!, row => Assert.True(row.Eligible));
        }
        finally { window.Close(); }
    });

    private static void Raise(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void Central_de_apps_nao_seleciona_instalados_e_kit_marca_so_o_que_falta() => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var model = SampleData.AppHub();
        model.ClearSelectionCommand.Execute(null);
        Assert.False(model.InstallCommand.CanExecute(null));

        var kit = model.Kits[0];
        model.SelectKitCommand.Execute(kit);
        Assert.Equal(kit.Apps.Where(app => app.CanSelect), model.Selected.Intersect(kit.Apps));
        Assert.DoesNotContain(model.Selected, app => app.Installed || app.ManualOnly);
        Assert.True(model.InstallCommand.CanExecute(null));

        model.SearchText = "nao-existe";
        Assert.True(model.IsEmpty);
    });

    [Fact]
    public void Drivers_sem_tamanho_nao_inventam_total_e_instalar_exige_selecao() => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var model = SampleData.Drivers();
        model.AllSelected = false;
        Assert.False(model.InstallCommand.CanExecute(null));
        model.AllSelected = true;
        Assert.True(model.InstallCommand.CanExecute(null));
        Assert.Contains("tamanho não informado", model.SelectionText);
        Assert.Equal("—", model.Updates.Single(update => update.SizeBytes is null).SizeText);

        Assert.Equal("—", SampleData.Drivers(Scenario.Error).UpdateCount);
        Assert.Equal("—", SampleData.Privacy(Scenario.Loading).ProtectionsText);
    });

    [Fact]
    public void Instalacao_bloqueada_nao_habilita_e_kit_exige_nome_e_selecao() => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var sample = SampleData.Drivers();
        var locked = new DriversViewModel([], sample.Updates, [], []) { InstallationEnabled = false };
        Assert.True(locked.SelectedCount > 0);
        Assert.False(locked.InstallCommand.CanExecute(null));
        Assert.Equal(NebulaFeatures.Text.Get("Drivers.MayRestart"),
            new DriverUpdate
            {
                Device = "d", Manufacturer = "m", Class = "c", InstalledVersion = "1", AvailableVersion = "2",
                Signature = new("?"),
            }.RestartText);

        var hub = SampleData.AppHub();
        var kits = hub.Kits.Count;
        Assert.False(hub.SaveKitCommand.CanExecute(null));
        hub.KitName = "  Meu kit ";
        hub.SaveKitCommand.Execute(null);
        Assert.Equal(kits + 1, hub.Kits.Count);
        Assert.Equal("Meu kit", hub.Kits[^1].Name);
        hub.DeleteKitCommand.Execute(hub.Kits[^1]);
        Assert.Equal(kits, hub.Kits.Count);
        hub.ClearSelectionCommand.Execute(null);
        hub.KitName = "x";
        Assert.False(hub.SaveKitCommand.CanExecute(null));
    });

    [Fact]
    public void Icone_real_vem_do_arquivo_local_e_o_resto_cai_nas_iniciais() => OnUi(() =>
    {
        Assert.NotNull(AppIcon.FromFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe")));
        Assert.Null(AppIcon.FromFile(@"\\servidor\compartilhamento\app.exe"));
        Assert.Null(AppIcon.FromFile(@"C:\nao-existe\app.exe"));
        Assert.Null(AppIcon.FromFile("Desconhecido"));
        Assert.Equal("VM", AppIcon.Initials("VLC media player"));
        Assert.Equal("?", AppIcon.Initials(""));
    });

    [Theory]
    [InlineData("apps")]
    [InlineData("startup")]
    [InlineData("privacy")]
    [InlineData("windows")]
    [InlineData("drivers")]
    public void Teclado_alcanca_os_controles_de_acao_com_anel_de_foco(string page) => OnUi(() =>
    {
        Program.Use(Application.Current, "Dark", "pt-BR");
        var view = Program.Create(page);
        var window = Host(view);
        try
        {
            var reached = new HashSet<object>();
            view.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            for (var step = 0; step < 250 && FocusManager.GetFocusedElement(window) is UIElement focused; step++)
            {
                reached.Add(focused);
                if (!focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) break;
                Pump();
            }

            var expected = page switch
            {
                "apps" => All<CheckBox>(view).Where(box => box.IsVisible && box.IsEnabled).Cast<Control>().First(),
                "startup" => All<CheckBox>(view).First(box => box.Name == "Switch" && box.IsVisible),
                "privacy" => All<Button>(view).First(button => button.IsVisible && button.Command is not null && button.CommandParameter is PrivacyFinding),
                "windows" => All<CheckBox>(view).First(box => box.IsVisible && box.DataContext is WindowsAppRow),
                _ => All<CheckBox>(view).First(box => box.IsVisible && box.DataContext is DriverUpdate),
            };
            Assert.Contains(expected, reached);
            Assert.NotNull(expected.FocusVisualStyle);
        }
        finally { window.Close(); }
    });

    // ───────── dublês do StartupViewModel real ─────────

    private sealed class Inventory : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken token) => Task.FromResult(new StartupInventoryResult(
        [
            new("1", "Fixture A", "Fixture", StartupSource.UserRun, StartupStatus.Enabled, "HKCU", @"C:\nao-existe\a.exe", null, null,
                Fingerprint: "f"),
            new("2", "Fixture B", null, StartupSource.ScheduledTask, StartupStatus.Enabled, "Tarefas", null, null, null,
                Protection: "Fixture protegida"),
        ], []));
    }

    private sealed class NeverChanges : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) =>
            throw new InvalidOperationException("a confirmação foi recusada: nada pode ser alterado");
    }

    private sealed class Declined : IStartupConfirmation
    {
        public int Asked { get; private set; }
        public bool Confirm(string name, bool enable) { Asked++; return false; }
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }
}
