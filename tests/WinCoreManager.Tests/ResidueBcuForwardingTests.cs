using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Integração externa com o Bulk Crap Uninstaller: detecção de instalação (somente leitura),
/// painel de encaminhamento para resíduos protegidos de máquina e confirmação antes de abrir.
/// Nenhum processo externo é iniciado e nenhuma limpeza real é executada nos testes.
/// </summary>
public class ResidueBcuForwardingTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("bcu");
    private readonly FakeResidueRegistryReader _reader = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();
    private readonly FakeQuarantineService _memoryQuarantine = new();
    private readonly ResidueQuarantineService _quarantine;
    private readonly ResiduePathRules _rules;

    public ResidueBcuForwardingTests()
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

    [Fact]
    public void SameNameIsInsufficientAndUnapprovedPathsNeverStart()
    {
        var approved = FixtureInstall(out var hashes);
        var other = Path.Combine(_env.ProgramFilesX86, "BCUninstaller");
        Directory.CreateDirectory(other);
        File.Copy(Path.Combine(approved, "BCUninstaller.exe"), Path.Combine(other, "BCUninstaller.exe"));

        var starts = new List<ProcessStartInfo>();
        var bcu = Integration(approved, hashes, starts);
        Assert.False(bcu.Launch(Path.Combine(other, "BCUninstaller.exe")));
        File.WriteAllText(Path.Combine(approved, "BCUninstaller.exe"), "unverified fixture");
        Assert.Null(bcu.FindInstallation());
        Assert.False(bcu.Launch(Path.Combine(approved, "BCUninstaller.exe")));
        Assert.Empty(starts);
    }

    [Fact]
    public void VerifiedStartupHasNoArgumentsAndRevalidatesAfterDetection()
    {
        var approved = FixtureInstall(out var hashes);
        var starts = new List<ProcessStartInfo>();
        var bcu = Integration(approved, hashes, starts);
        var install = Assert.IsType<BcuInstallation>(bcu.FindInstallation());
        Assert.Empty(starts);
        Assert.True(bcu.Launch(install.ExecutablePath));

        var start = Assert.Single(starts);
        Assert.Equal(install.ExecutablePath, start.FileName);
        Assert.Equal(approved, start.WorkingDirectory);
        Assert.Empty(start.Arguments);
        Assert.Empty(start.ArgumentList);
        Assert.Empty(start.Verb);

        File.AppendAllText(Path.Combine(approved, "BCUninstaller.dll"), "changed");
        Assert.False(bcu.Launch(install.ExecutablePath));
        Assert.Single(starts);
    }

    [Fact]
    public void ElevatedWinCoreDoesNotStartBcu()
    {
        var approved = FixtureInstall(out var hashes);
        var starts = new List<ProcessStartInfo>();
        var bcu = Integration(approved, hashes, starts, elevated: true);
        Assert.Null(bcu.FindInstallation());
        Assert.False(bcu.Launch(Path.Combine(approved, "BCUninstaller.exe")));
        Assert.Empty(starts);
    }

    [Fact]
    public void DirectoryJunctionIsRejectedBeforeReadingItsAcl()
    {
        var physical = FixtureInstall(out var hashes);
        var junction = Path.Combine(_env.ProgramFilesX86, "BCUninstaller");
        var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{junction}\" \"{physical}\"") { UseShellExecute = false, CreateNoWindow = true };
        using var linkProcess = Process.Start(command)!;
        Assert.True(linkProcess.WaitForExit(5000));
        Assert.Equal(0, linkProcess.ExitCode);
        try
        {
            var bcu = new BcuIntegration([junction], hashes, (item, _) =>
            {
                Assert.NotEqual(junction, item.FullName);
                return true;
            }, _ => throw new InvalidOperationException("Unexpected launch"), () => false);
            Assert.Null(bcu.FindInstallation());
            Assert.False(bcu.Launch(Path.Combine(junction, "BCUninstaller.exe")));
        }
        finally { Directory.Delete(junction); }
    }

    [Theory]
    [InlineData("O:BAG:BAD:(A;;FA;;;BA)(A;;FRFX;;;BU)", false, true)]
    [InlineData("O:BAG:BAD:(A;OICIIO;GA;;;CO)(A;;FA;;;SY)(A;;FRFX;;;BU)", false, true)]
    [InlineData("O:BAG:BAD:(A;;GA;;;AU)", false, false)]
    [InlineData("O:BAG:BAD:(A;;GW;;;AU)", false, false)]
    [InlineData("O:BUG:BAD:(A;;FRFX;;;BU)", false, false)]
    [InlineData("O:BAG:BAD:(A;;LC;;;AU)", false, false)]
    [InlineData("O:BAG:BAD:(A;;LC;;;AU)", true, true)]
    [InlineData("O:BAG:BAD:(A;;0x40;;;AU)", true, false)]
    [InlineData("O:BAG:BA", false, false)]
    public void AccessPolicyEvaluatesOwnershipAndMutationRights(string sddl, bool ancestor, bool expected) =>
        Assert.Equal(expected, BcuIntegration.HasTrustedAcl(new RawSecurityDescriptor(sddl), ancestor));

    private string FixtureInstall(out IReadOnlyDictionary<string, string> hashes)
    {
        var path = Path.Combine(_env.ProgramFiles, "BCUninstaller");
        Directory.CreateDirectory(path);
        var expected = new Dictionary<string, string>();
        foreach (var name in new[] { "BCUninstaller.exe", "BCUninstaller.dll", "BCUninstaller.deps.json", "BCUninstaller.runtimeconfig.json" })
        {
            var data = System.Text.Encoding.UTF8.GetBytes(name);
            File.WriteAllBytes(Path.Combine(path, name), data);
            expected.Add(name, Convert.ToHexString(SHA256.HashData(data)));
        }
        hashes = expected;
        return path;
    }

    private static BcuIntegration Integration(string path, IReadOnlyDictionary<string, string> hashes,
        List<ProcessStartInfo> starts, bool elevated = false) =>
        new([path], hashes, (_, _) => true, start => { starts.Add(start); return true; }, () => elevated);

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
        IReadOnlyList<ResidueItem> items,
        IBcuIntegration? bcu = null,
        IExternalNavigation? navigation = null)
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
            bcuIntegration: bcu,
            pathRules: _rules,
            externalNavigation: navigation);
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
        Assert.True(viewModel.ShowBcuPanel);
        Assert.False(viewModel.BcuDetected);
        Assert.False(viewModel.OpenBcuCommand.CanExecute(null));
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
        Assert.True(viewModel.ShowBcuPanel);
    }

    [Fact]
    public async Task ChaveHklmContaNoPainelChaveHkcuNao()
    {
        var machineKey = Item(ResidueCategory.RegistryKey, @"HKEY_LOCAL_MACHINE\SOFTWARE\Exemplo App", ResidueConfidence.Protected);
        var userKey = Item(ResidueCategory.RegistryKey, @"HKEY_CURRENT_USER\SOFTWARE\Exemplo App", ResidueConfidence.High);
        var viewModel = CreateViewModel([machineKey, userKey]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(1, viewModel.ProtectedMachineCount);
        Assert.True(viewModel.ShowBcuPanel);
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
        Assert.False(viewModel.ShowBcuPanel);
    }

    [Fact]
    public async Task SemResiduoDeMaquinaNaoExibePainel()
    {
        var userFolder = Item(ResidueCategory.Folder, Path.Combine(_env.Local, "Exemplo App"), ResidueConfidence.High);
        var viewModel = CreateViewModel([userFolder]);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.Equal(0, viewModel.ProtectedMachineCount);
        Assert.False(viewModel.ShowBcuPanel);
    }

    [Fact]
    public async Task AntesDaVarreduraPainelPermaneceOculto()
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
            ResidueConfidence.High);
        var viewModel = CreateViewModel([machineFolder]);

        Assert.False(viewModel.ShowBcuPanel);
    }

    [Fact]
    public async Task BcuAusenteDesabilitaAbrirEOfereceSiteOficial()
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
            ResidueConfidence.High);
        var navigation = new FakeExternalNavigation();
        var viewModel = CreateViewModel([machineFolder], bcu: null, navigation: navigation);

        await viewModel.ScanCommand.ExecuteAsync(null);

        Assert.False(viewModel.BcuDetected);
        Assert.False(viewModel.OpenBcuCommand.CanExecute(null));

        viewModel.OpenBcuSiteCommand.Execute(null);

        var opened = Assert.Single(navigation.Opened);
        Assert.Equal(BcuIntegration.OfficialSite, opened.AbsoluteUri);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbrirBcuExigeConfirmacaoENaoIniciaSemEla(bool hasHandler)
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
            ResidueConfidence.High);
        var bcu = new FakeBcuIntegration { Installation = new BcuInstallation(@"C:\BCU\BCUninstaller.exe") };
        var viewModel = CreateViewModel([machineFolder], bcu: bcu);
        if (hasHandler) viewModel.ConfirmBcuHandler = _ => Task.FromResult(false);

        await viewModel.ScanCommand.ExecuteAsync(null);
        Assert.True(viewModel.OpenBcuCommand.CanExecute(null));

        await viewModel.OpenBcuCommand.ExecuteAsync(null);

        Assert.Empty(bcu.LaunchCalls);
        Assert.Contains(LocalizationService.Source("ResidueAdvanced.Bcu.Declined"), viewModel.LogLines);
    }

    [Fact]
    public async Task ConfirmacaoAbreBcuUmaUnicaVezComExecutavelValidado()
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
            ResidueConfidence.High);
        var bcu = new FakeBcuIntegration { Installation = new BcuInstallation(@"C:\BCU\BCUninstaller.exe") };
        var viewModel = CreateViewModel([machineFolder], bcu: bcu);
        viewModel.ConfirmBcuHandler = _ => Task.FromResult(true);

        await viewModel.ScanCommand.ExecuteAsync(null);
        await viewModel.OpenBcuCommand.ExecuteAsync(null);

        var launch = Assert.Single(bcu.LaunchCalls);
        Assert.Equal(@"C:\BCU\BCUninstaller.exe", launch);
        Assert.Contains(viewModel.LogLines, line => line.Contains("aberto", StringComparison.OrdinalIgnoreCase)
                                                    || line.Contains("opened", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FalhaNaAberturaERegistradaNoLog()
    {
        var machineFolder = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Exemplo App"),
            ResidueConfidence.High);
        var bcu = new FakeBcuIntegration
        {
            Installation = new BcuInstallation(@"C:\BCU\BCUninstaller.exe"),
            LaunchResult = false,
        };
        var viewModel = CreateViewModel([machineFolder], bcu: bcu);
        viewModel.ConfirmBcuHandler = _ => Task.FromResult(true);

        await viewModel.ScanCommand.ExecuteAsync(null);
        await viewModel.OpenBcuCommand.ExecuteAsync(null);

        Assert.Contains(viewModel.LogLines, line => line.Contains("Não foi possível", StringComparison.OrdinalIgnoreCase)
                                                    || line.Contains("Could not open", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(AppTheme.Dark, "pt-BR", true)]
    [InlineData(AppTheme.Dark, "pt-BR", false)]
    [InlineData(AppTheme.Light, "en-US", true)]
    [InlineData(AppTheme.Light, "en-US", false)]
    public Task PanelAndConfirmationAreAccessible(AppTheme theme, string language, bool available) =>
        WpfTestThread.Run(async () =>
        {
            var previousTheme = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            var locale = LocalizationService.Current;
            locale.Apply(language);
            var item = Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "VS Revo Group", "Revo Uninstaller Pro"),
                ResidueConfidence.Protected);
            var bcu = new FakeBcuIntegration
            {
                Installation = available ? new BcuInstallation(@"C:\Program Files\BCUninstaller\BCUninstaller.exe") : null,
            };
            var model = CreateViewModel([item], bcu, new FakeExternalNavigation());
            var window = new ResidueScanWindow(model) { Width = 400, Height = 460, ShowInTaskbar = false };
            try
            {
                window.Show();
                for (var i = 0; i < 100 && !model.ShowBcuPanel; i++) await Task.Delay(20);
                window.UpdateLayout();
                var panel = Assert.IsType<Border>(window.FindName("BcuPanel"));
                var open = Assert.IsType<Button>(window.FindName("OpenBcuButton"));
                var site = Assert.IsType<Button>(window.FindName("OpenBcuSiteButton"));
                var unavailable = Assert.IsType<TextBlock>(window.FindName("BcuUnavailable"));
                Assert.True(panel.IsVisible);
                Assert.Equal(available, open.IsVisible);
                Assert.Equal(!available, site.IsVisible);
                Assert.Equal(!available, unavailable.IsVisible);
                var action = available ? open : site;
                Assert.Equal(locale[available ? "ResidueAdvanced.Bcu.OpenBcu" : "ResidueAdvanced.Bcu.OpenSite"], AutomationProperties.GetName(action));
                Assert.True(action.IsEnabled && action.Focusable && action.IsTabStop);
                Assert.True(action.Focus());
                action.BringIntoView();
                window.UpdateLayout();
                var viewport = Assert.IsType<ScrollViewer>(window.FindName("ResidueViewport"));
                var bottom = action.TranslatePoint(new Point(0, action.ActualHeight), viewport).Y;
                Assert.InRange(bottom, action.ActualHeight, viewport.ViewportHeight);
                var close = Assert.IsType<Button>(window.FindName("CloseButton"));
                Assert.True(action.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                Assert.Same(close, Keyboard.FocusedElement);
                var title = Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(panel.Child).Children[0]);
                Assert.Equal(locale.Format("ResidueAdvanced.Bcu.Panel0", 1), title.Text);
                Assert.IsAssignableFrom<System.Windows.Media.Brush>(panel.Background);
                if (!available) return;

                (string Title, string Message, bool CancelIsDefault, bool AcceptIsDefault)? confirmation = null;
                _ = window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var dialog = window.OwnedWindows.OfType<LocalizedDialog>().SingleOrDefault();
                    if (dialog is null) return;
                    var text = (TextBlock)((ScrollViewer)((DockPanel)dialog.Content).Children[1]).Content;
                    var cancel = (Button)dialog.FindName("CancelButton");
                    var accept = (Button)dialog.FindName("AcceptButton");
                    confirmation = (dialog.Title, text.Text, cancel.IsCancel && cancel.IsDefault, accept.IsDefault);
                    dialog.DialogResult = false;
                });
                await model.OpenBcuCommand.ExecuteAsync(null);
                Assert.NotNull(confirmation);
                Assert.Equal(locale["ResidueAdvanced.Bcu.ConfirmTitle"], confirmation.Value.Title);
                Assert.Equal(locale.Format("ResidueAdvanced.Bcu.ConfirmBody0", bcu.Installation!.ExecutablePath), confirmation.Value.Message);
                Assert.True(confirmation.Value.CancelIsDefault);
                Assert.False(confirmation.Value.AcceptIsDefault);
                Assert.Empty(bcu.LaunchCalls);
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, previousTheme);
            }
        });

    private sealed class FakeBcuIntegration : IBcuIntegration
    {
        public BcuInstallation? Installation { get; init; }

        public List<string> LaunchCalls { get; } = [];

        public bool LaunchResult { get; init; } = true;

        public BcuInstallation? FindInstallation() => Installation;

        public bool Launch(string executablePath)
        {
            LaunchCalls.Add(executablePath);
            return LaunchResult;
        }
    }

    private sealed class FakeExternalNavigation : IExternalNavigation
    {
        public List<Uri> Opened { get; } = [];

        public bool OpenWeb(Uri uri)
        {
            Opened.Add(uri);
            return true;
        }

        public bool OpenFileLocation(string path) => false;
    }
}
