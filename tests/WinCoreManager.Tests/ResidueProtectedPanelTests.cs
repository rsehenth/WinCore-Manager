using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using Xunit.Abstractions;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class ResidueProtectedPanelTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly ResidueTestEnvironment _env = new("protected-panel");
    private readonly FakeResidueRegistryReader _reader = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();
    private readonly FakeQuarantineService _memoryQuarantine = new();
    private readonly ResidueQuarantineService _quarantine;
    private readonly ResiduePathRules _rules;

    public ResidueProtectedPanelTests(ITestOutputHelper output)
    {
        _output = output;
        // As regras do aplicativo bloqueiam a limpeza de máquina; o teste reproduz essa configuração.
        _rules = new ResiduePathRules
        {
            WindowsDirectory = _env.WindowsDir,
            ProgramFiles = _env.ProgramFiles,
            ProgramFilesX86 = _env.ProgramFilesX86,
            ProgramData = _env.ProgramData,
            UserProfile = Path.Combine(_env.Root, "Users", "atual"),
            AppDataRoaming = _env.Roaming,
            AppDataLocal = _env.Local,
            AppBaseDirectory = _env.AppBase,
            BlockMachineCleanup = true,
        };
        _quarantine = new ResidueQuarantineService(
            Path.Combine(_env.Root, "quarantine"), _reader, _writer, _rules);
    }

    public void Dispose() => _env.Dispose();

    private static InstalledProgram Program(string installLocation = "") => new()
    {
        Name = "Exemplo App",
        RegistryKeyName = "ExemploApp",
        RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ExemploApp",
        Is64Bit = true,
        InstallLocation = installLocation,
    };

    private static ResidueItem Item(ResidueCategory category, string location, ResidueConfidence confidence) => new()
    {
        Id = Guid.NewGuid(),
        Category = category,
        Location = location,
        Confidence = confidence,
        Justifications = ["teste"],
        SizeBytes = 1024,
    };

    private ResidueScanViewModel CreateViewModel(
        IReadOnlyList<ResidueItem> items)
    {
        var analysis = new FakeResidueAnalysisService
        {
            Result = new ResidueScanResult { Program = Program(), Items = items },
        };
        return new ResidueScanViewModel(
            Program(), [Program()], analysis,
            new ResidueCleanupPlanner(analysis),
            new ResidueCleanupExecutor(_memoryQuarantine, _reader, _writer, _history),
            _quarantine,
            new ImmediateSynchronizationContext(),
            pathRules: _rules);
    }

    [Fact]
    public Task Stage13C_ReviewUsesRowAutomationNamesAndVirtualizesGroupedResults() => WpfTestThread.Run(async () =>
    {
        var before = await Measure(groupVirtualization: false, count: 250);
        var after = await Measure(groupVirtualization: true, count: 4500);
        _output.WriteLine($"Grouped Review realized {before}/250 rows without grouping virtualization, {after}/4500 with it.");
        Assert.True(before > after);
        Assert.InRange(after, 1, 100);

        async Task<int> Measure(bool groupVirtualization, int count)
        {
            var items = Enumerable.Range(0, count).Select(index =>
                Item(index % 2 == 0 ? ResidueCategory.File : ResidueCategory.Folder,
                    Path.Combine(_env.Local, $"fixture-{index:D4}"), ResidueConfidence.High)).ToArray();
            var model = CreateViewModel(items);
            var target = new PostUninstallTarget(Program());
            var review = new PostUninstallReview(target, items);
            model.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
            var window = new ResidueScanWindow(model) { Width = 850, Height = 650, ShowInTaskbar = false };
            var grid = Assert.IsType<DataGrid>(window.FindName("FileResults"));
            if (!groupVirtualization) VirtualizingPanel.SetIsVirtualizingWhenGrouping(grid, false);
            try
            {
                window.Show();
                await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                var rows = Descendants<DataGridRow>(grid).ToArray();
                Assert.NotEmpty(rows);
                if (groupVirtualization)
                {
                    var first = rows.First();
                    var item = Assert.IsType<ResidueItemRow>(first.DataContext);
                    var check = Descendants<CheckBox>(first).First();
                    var peer = new CheckBoxAutomationPeer(check);
                    Assert.Contains(item.ProgramName, peer.GetName());
                    Assert.Contains(item.Location, peer.GetName());
                    LocalizationService.Current.Apply("en-US");
                    Assert.StartsWith("Select leftover for cleanup", peer.GetName());
                    grid.SelectedItem = item;
                    check.Focus();
                    item.IsSelected = true;
                    Assert.Same(item, grid.SelectedItem);
                    Assert.True(check.IsChecked);
                    Assert.Same(check, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(check)));
                }
                return rows.Length;
            }
            finally { window.Close(); }
        }
    });

    // 1.2.0 crash (0x80131509): the second click put the shared list view in an edit transaction, and opening the folder refreshed it.
    [Fact]
    public Task DoubleClickingThePartialFolderCheckboxOpensItsContentsWithoutThrowing() => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateDirectory(Path.Combine(_env.Local, "frame-fixture")).FullName;
        File.WriteAllText(Path.Combine(root, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(root, "invoice.pdf"), "keep");
        Directory.CreateDirectory(Path.Combine(_env.Roaming, "frame-fixture"));
        var program = new InstalledProgram
        {
            Name = "frame-fixture", Publisher = "Vendor", RegistryKeyName = "frame-fixture", Is64Bit = true,
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\frame-fixture",
        };
        var scanner = new PostUninstallResidues(_env.Rules, _reader, _memoryQuarantine, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        var model = CreateViewModel([]);
        model.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        var window = new ResidueScanWindow(model) { Width = 1100, Height = 750, ShowInTaskbar = false };
        try
        {
            window.Show();
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var folder = Assert.Single(model.Rows, row => row.Location.Equals(root, StringComparison.OrdinalIgnoreCase));
            Assert.True(folder.IsPartialMixedFolder);

            foreach (var name in new[] { "FileResults", "RegistryResults" })
            {
                var grid = Assert.IsType<DataGrid>(window.FindName(name));
                grid.CurrentCell = new DataGridCellInfo(folder, grid.Columns[0]);
                grid.BeginEdit();
            }
            var files = Assert.IsType<DataGrid>(window.FindName("FileResults"));
            var cell = Descendants<DataGridCell>(files).First(item => ReferenceEquals(item.DataContext, folder));
            var doubleClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent };
            typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(doubleClick, 2);
            cell.RaiseEvent(doubleClick);

            Assert.True(model.HasDirectoryFilter);
            Assert.Equal(3, files.Items.Count);
            Assert.All(files.Items.Cast<ResidueItemRow>(), row => Assert.StartsWith(root, row.Location, StringComparison.OrdinalIgnoreCase));
            Assert.True(model.CanSelectFilteredFolderEligible);
            model.ReviewStatusFilterIndex = 1;
            model.ReviewStatusFilterIndex = 0;
            model.ClearFolderFilterCommand.Execute(null);

            // The checkbox works by itself: it selects the eligible items, and quick clicks on it do not open the folder.
            window.UpdateLayout();
            model.ConfirmFolderEligibleConsent = (_, _, _, _) => true;
            var check = Descendants<CheckBox>(files).Single(item => ReferenceEquals(item.DataContext, folder));
            Assert.True(check.IsEnabled);
            var toggle = Assert.IsAssignableFrom<System.Windows.Automation.Provider.IToggleProvider>(new CheckBoxAutomationPeer(check));
            toggle.Toggle();
            Assert.Null(check.IsChecked);
            Assert.True(model.Rows.Single(row => row.ItemName == "settings.json").IsSelected);
            toggle.Toggle();
            Assert.False(check.IsChecked);
            Assert.DoesNotContain(model.Rows, row => row.IsSelected);
            doubleClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent };
            typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(doubleClick, 2);
            check.RaiseEvent(doubleClick);
            Assert.False(model.HasDirectoryFilter);
        }
        finally { window.Close(); }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T selected) yield return selected;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    [Fact]
    public async Task ResiduoDeMaquinaProtegidoAlimentaPainelENaoESelecionavel()
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "VS Revo Group", "Revo Uninstaller Pro"),
            ResidueConfidence.High);
        var userFolder = Item(ResidueCategory.Folder, Path.Combine(_env.Local, "Exemplo App"), ResidueConfidence.High);
        var viewModel = CreateViewModel([machineFolder, userFolder]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        var machineRow = Assert.Single(viewModel.Rows, row => ReferenceEquals(row.Item, machineFolder));
        Assert.False(machineRow.CanSelect);
        Assert.Equal(1, viewModel.ProtectedMachineCount);
        Assert.True(viewModel.ShowProtectedResiduesPanel);
        var userRow = Assert.Single(viewModel.Rows, row => ReferenceEquals(row.Item, userFolder));
        Assert.True(userRow.CanSelect);
    }

    [Fact]
    public async Task PastaProtegidaEmProgramFilesTambemConta()
    {
        var protectedFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramFiles, "Exemplo App"), ResidueConfidence.Protected);
        var viewModel = CreateViewModel([protectedFolder]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(1, viewModel.ProtectedMachineCount);
        Assert.True(viewModel.ShowProtectedResiduesPanel);
    }

    [Fact]
    public async Task ChaveHklmContaNoPainelChaveHkcuNao()
    {
        var machineKey = Item(ResidueCategory.RegistryKey, @"HKEY_LOCAL_MACHINE\SOFTWARE\Exemplo App", ResidueConfidence.Protected);
        var userKey = Item(ResidueCategory.RegistryKey, @"HKEY_CURRENT_USER\SOFTWARE\Exemplo App", ResidueConfidence.High);
        var viewModel = CreateViewModel([machineKey, userKey]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(1, viewModel.ProtectedMachineCount);
        Assert.True(viewModel.ShowProtectedResiduesPanel);
        var userRow = Assert.Single(viewModel.Rows, row => row.Item.Location.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase));
        Assert.True(userRow.CanSelect);
    }

    [Fact]
    public async Task ValorSomenteEvidenciaNaoContaNoPainel()
    {
        var value = Item(ResidueCategory.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Exemplo App", ResidueConfidence.Protected);
        var viewModel = CreateViewModel([value]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(0, viewModel.ProtectedMachineCount);
        Assert.False(viewModel.ShowProtectedResiduesPanel);
    }

    [Fact]
    public async Task SemResiduoDeMaquinaNaoExibePainel()
    {
        var userFolder = Item(ResidueCategory.Folder, Path.Combine(_env.Local, "Exemplo App"), ResidueConfidence.High);
        var viewModel = CreateViewModel([userFolder]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(0, viewModel.ProtectedMachineCount);
        Assert.False(viewModel.ShowProtectedResiduesPanel);
    }

    [Fact]
    public void AntesDaVarreduraPainelPermaneceOculto()
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
            ResidueConfidence.High);
        var viewModel = CreateViewModel([machineFolder]);

        Assert.False(viewModel.ShowProtectedResiduesPanel);
    }

    [Theory]
    [InlineData(AppTheme.Dark, "pt-BR", "Resíduos protegidos (1)",
        "Alguns resíduos foram encontrados em áreas protegidas do Windows.\n\n"
        + "Para preservar a integridade do sistema, a remoção automática desses itens não está disponível. Você pode consultar os detalhes e realizar uma análise manual.")]
    [InlineData(AppTheme.Light, "en-US", "Protected leftovers (1)",
        "Some leftovers were found in protected areas of Windows.\n\n"
        + "To protect system integrity, automatic removal of these items is unavailable. You can view the details and review them manually.")]
    public Task PanelShowsOnlyLocalizedInformation(AppTheme theme, string language, string title, string description) =>
        WpfTestThread.Run(async () =>
        {
            var previousTheme = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            LocalizationService.Current.Apply(language);
            var item = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
                ResidueConfidence.Protected);
            var model = CreateViewModel([item]);
            var window = new ResidueScanWindow(model) { Width = 400, Height = 460, ShowInTaskbar = false };

            try
            {
                window.Show();
                for (var i = 0; i < 100 && !model.ShowProtectedResiduesPanel; i++) await Task.Delay(20);
                var panel = Assert.IsType<Border>(window.FindName("ProtectedResiduesPanel"));
                Assert.True(panel.IsVisible);
                Assert.IsAssignableFrom<Brush>(panel.Background);
                Assert.Collection(Assert.IsType<StackPanel>(panel.Child).Children.Cast<UIElement>(),
                    child => Assert.Equal(title, Assert.IsType<TextBlock>(child).Text),
                    child => Assert.Equal(description, Assert.IsType<TextBlock>(child).Text));

                panel.BringIntoView();
                window.UpdateLayout();
                var viewport = Assert.IsType<ScrollViewer>(window.FindName("ResidueViewport"));
                var bottom = panel.TranslatePoint(new Point(0, panel.ActualHeight), viewport).Y;
                Assert.InRange(bottom, panel.ActualHeight, viewport.ViewportHeight);

                var row = Assert.Single(model.Rows);
                Assert.Same(item, row.Item);
                Assert.Equal(LocalizationService.Source("ResidueAdvanced.Confidence.Protected"), row.ConfidenceLabel);
                Assert.False(row.CanSelect);
                Assert.False(model.CleanupSelectedCommand.CanExecute(null));
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, previousTheme);
            }
        });
}
