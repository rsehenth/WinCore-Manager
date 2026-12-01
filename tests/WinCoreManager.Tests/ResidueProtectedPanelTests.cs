using System.Windows;
using System.Windows.Controls;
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
    private readonly ResidueTestEnvironment _env = new("protected-panel");
    private readonly FakeResidueRegistryReader _reader = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();
    private readonly FakeQuarantineService _memoryQuarantine = new();
    private readonly ResidueQuarantineService _quarantine;
    private readonly ResiduePathRules _rules;

    public ResidueProtectedPanelTests()
    {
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
