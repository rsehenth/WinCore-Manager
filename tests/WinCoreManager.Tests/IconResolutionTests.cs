using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Resolução de ícones reais: seleção por Application Id em manifestos AppX, variantes de recursos,
// correlação de launchers de inicialização e prioridade da cadeia de exibição. Somente leitura.
public sealed class IconResolutionTests : IDisposable
{
    private readonly string _root;

    public IconResolutionTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "wincore-icon-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private string WritePng(string directory, string name, int size = 16, int height = 0)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        using var stream = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, height == 0 ? size : height, 96, 96,
            PixelFormats.Bgra32, null, new byte[size * (height == 0 ? size : height) * 4], size * 4)));
        encoder.Save(stream);
        return path;
    }

    private string WriteIco(string directory, string name, int size = 16)
    {
        Directory.CreateDirectory(directory);
        var png = File.ReadAllBytes(WritePng(directory, name + ".png", size));
        var path = Path.Combine(directory, name + ".ico");
        using var stream = File.Create(path);
        stream.Write([0, 0, 1, 0, 1, 0]); // ICONDIR: reservado, tipo ícone, 1 imagem
        stream.Write([(byte)size, (byte)size, 0, 0, 1, 0, 32, 0]);
        stream.Write(BitConverter.GetBytes(png.Length));
        stream.Write(BitConverter.GetBytes(22));
        stream.Write(png);
        return path;
    }

    private const string TwoAppsManifest = """
        <?xml version="1.0" encoding="utf-8"?>
        <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                 xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
          <Properties><DisplayName>Fixture</DisplayName><Logo>Assets\StoreLogo.png</Logo></Properties>
          <Applications>
            <Application Id="App">
              <uap:VisualElements DisplayName="Fixture App" Square150x150Logo="Assets\Main150.png"
                Square44x44Logo="Assets\Main44.png" Description="x" BackgroundColor="transparent">
                <uap:DefaultTile Wide310x150Logo="Assets\Wide.png"/>
              </uap:VisualElements>
            </Application>
            <Application Id="Helper">
              <uap:VisualElements DisplayName="Fixture Helper" Square150x150Logo="Images\Helper150.png"
                Square44x44Logo="Images\Helper44.png" Description="x" BackgroundColor="transparent"/>
            </Application>
          </Applications>
        </Package>
        """;

    private const string SingleAppManifest = """
        <?xml version="1.0" encoding="utf-8"?>
        <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                 xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
          <Properties><DisplayName>Fixture</DisplayName><Logo>Assets\StoreLogo.png</Logo></Properties>
          <Applications>
            <Application Id="App">
              <uap:VisualElements DisplayName="Fixture App" Square150x150Logo="Assets\Main150.png"
                Square44x44Logo="Assets\Main44.png" Description="x" BackgroundColor="transparent"/>
            </Application>
            <Application Id="Silent"/>
          </Applications>
        </Package>
        """;

    private string WritePackage(params (string Path, int Size, int Height)[] assets)
    {
        var root = Path.Combine(_root, "pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "AppxManifest.xml"), TwoAppsManifest);
        foreach (var (path, size, height) in assets)
            WritePng(Path.GetDirectoryName(Path.Combine(root, path))!, Path.GetFileName(path), size, height);
        return root;
    }

    private string WriteSingleAppPackage(params (string Path, int Size, int Height)[] assets)
    {
        var root = Path.Combine(_root, "pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "AppxManifest.xml"), SingleAppManifest);
        foreach (var (path, size, height) in assets)
            WritePng(Path.GetDirectoryName(Path.Combine(root, path))!, Path.GetFileName(path), size, height);
        return root;
    }

    [Fact]
    public async Task Package_icon_follows_the_requested_application_id()
    {
        // Logos com proporções distintas: o decodificador normaliza a largura em 96,
        // então a altura distingue qual VisualElements foi usado.
        var root = WritePackage(
            ("Assets/Main44.png", 48, 24), ("Assets/Main150.png", 16, 0),
            ("Images/Helper44.png", 24, 48), ("Images/Helper150.png", 16, 0));

        var app = await PackagedProgramIcon.ReadAsync(root, "App", CancellationToken.None);
        var helper = await PackagedProgramIcon.ReadAsync(root, "helper", CancellationToken.None);

        Assert.Equal(48, app!.PixelHeight);   // 48x24 → 96 de largura, 48 de altura
        Assert.Equal(192, helper!.PixelHeight); // 24x48 → 96 de largura, 192 de altura
    }

    [Fact]
    public async Task Package_manifest_with_several_visual_apps_is_not_guessed()
    {
        var root = WritePackage(("Assets/Main44.png", 32, 0), ("Images/Helper44.png", 32, 0));
        // Sem Application Id conhecido e com duas aplicações visuais: não há como escolher.
        Assert.Null(await PackagedProgramIcon.ReadAsync(root, null, CancellationToken.None));
    }

    [Fact]
    public async Task Package_logo_escaping_the_package_root_never_resolves()
    {
        var root = WritePackage();
        File.WriteAllText(Path.Combine(root, "AppxManifest.xml"), TwoAppsManifest.Replace(
            "Assets\\Main44.png", "..\\..\\evil.png"));
        Assert.Null(await PackagedProgramIcon.ReadAsync(root, "App", CancellationToken.None));
    }

    [Fact]
    public async Task Package_manifest_single_visual_app_resolves_without_id()
    {
        // Várias <Application> no manifesto, mas só uma com VisualElements: é ela, sem adivinhação.
        var root = WriteSingleAppPackage(("Assets/Main44.png", 32, 0));
        Assert.NotNull(await PackagedProgramIcon.ReadAsync(root, null, CancellationToken.None));
    }

    [Fact]
    public void Resource_variants_prefer_display_scale_then_target_size_and_avoid_contrast()
    {
        var folder = Path.Combine(_root, "variants");
        Directory.CreateDirectory(folder);
        foreach (var name in new[] { "Logo.png", "Logo.scale-100.png", "Logo.scale-200.png",
            "Logo.targetsize-48.png", "Logo.targetsize-256.png", "Logo.contrast-black.png", "Logo.lang-pt-br.png" })
            File.WriteAllText(Path.Combine(folder, name), "png");
        Assert.Equal([
            Path.Combine(folder, "Logo.scale-200.png"),
            Path.Combine(folder, "Logo.targetsize-48.png"),
            Path.Combine(folder, "Logo.scale-100.png"),
            Path.Combine(folder, "Logo.png"),
            Path.Combine(folder, "Logo.targetsize-256.png"),
            Path.Combine(folder, "Logo.lang-pt-br.png"),
            Path.Combine(folder, "Logo.contrast-black.png"),
        ], PackagedProgramIcon.Variants(folder, "Logo"));
        Assert.Equal("Logo", PackagedProgramIcon.ResourceBaseName("Logo.targetsize-24_altform-unplated"));
        Assert.Equal("Logo", PackagedProgramIcon.ResourceBaseName("Logo.scale-200"));
        Assert.Equal("Logo", PackagedProgramIcon.ResourceBaseName("Logo"));
    }

    [Theory]
    [InlineData(@"""C:\Users\a\AppData\Local\Discord\Update.exe"" --processStart Discord.exe",
        @"C:\Users\a\AppData\Local\Discord\Update.exe")]
    [InlineData("C:\\Tools\\app.exe /quiet", null)]
    [InlineData("%LocalAppData%\\Discord\\Update.exe --x", null)]
    public void Launcher_path_extracts_the_first_local_token(string command, string? expected)
    {
        Assert.Equal(expected, ProgramIconSource.LauncherPath(command, expand: expected is not null));
    }

    [Fact]
    public void Launcher_path_resolves_the_longest_existing_prefix_of_unquoted_commands()
    {
        // "C:\Program" é o primeiro token, mas o executável citado está mais adiante no comando.
        var folder = Path.Combine(_root, "Internet Download Manager");
        Directory.CreateDirectory(folder);
        var executable = Path.Combine(folder, "IDMan.exe");
        File.WriteAllText(executable, "exe");
        var launcher = ProgramIconSource.LauncherPath(
            executable + " /onboot", expand: false);
        Assert.Equal(executable, launcher);
    }

    [Fact]
    public void Launcher_path_expands_environment_variables_when_requested()
    {
        var variable = "WINCORE_ICON_TEST_" + Guid.NewGuid().ToString("N");
        var folder = Path.Combine(_root, "Local App Data", "Discord");
        Directory.CreateDirectory(folder);
        var executable = Path.Combine(folder, "Update.exe");
        File.WriteAllText(executable, "fixture");
        Environment.SetEnvironmentVariable(variable, Path.GetDirectoryName(folder));
        try
        {
            var command = $"%{variable}%\\Discord\\Update.exe --processStart Discord.exe";
            Assert.Null(ProgramIconSource.LauncherPath(command, expand: false));
            Assert.Equal(executable, ProgramIconSource.LauncherPath(command, expand: true));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Theory]
    [InlineData("--processStart Discord.exe --process-start-args \"--start-inactive\"", "Discord", "Discord.exe")]
    [InlineData("--type=renderer \"C:\\Program Files\\Vendor\\My App.exe\"", "My App", "My App.exe")]
    [InlineData("--silent", "Vendor", null)]
    public void Argument_executable_prefers_the_title_match(string arguments, string title, string? expected)
    {
        Assert.Equal(expected, ProgramIconSource.ArgumentExecutable(arguments, title));
    }

    [Fact]
    public void Find_executable_near_resolves_squirrel_layout_and_refuses_launchers()
    {
        var root = Path.Combine(_root, "discord");
        Directory.CreateDirectory(Path.Combine(root, "app-1.0.9261"));
        File.WriteAllText(Path.Combine(root, "Update.exe"), "exe");
        var app = Path.Combine(root, "app-1.0.9261", "Discord.exe");
        File.WriteAllText(app, "exe");

        Assert.Equal(app, ProgramIconSource.FindExecutableNear(root, "Discord", CancellationToken.None));

        Directory.Delete(Path.Combine(root, "app-1.0.9261"), recursive: true);
        Assert.Null(ProgramIconSource.FindExecutableNear(root, "Discord", CancellationToken.None));
    }

    [Fact]
    public void Find_executable_near_ignores_uninstallers_and_update_helpers()
    {
        var root = Path.Combine(_root, "vendor");
        Directory.CreateDirectory(root);
        foreach (var name in new[] { "Uninstall.exe", "updater.exe", "setup.exe" })
            File.WriteAllText(Path.Combine(root, name), "exe");
        Assert.Null(ProgramIconSource.FindExecutableNear(root, "Vendor", CancellationToken.None));
    }

    [Fact]
    public void Find_executable_near_reaches_winget_two_level_layout()
    {
        // WinGet instala como pacote\versão\bin\executável — dois níveis abaixo da pasta.
        var root = Path.Combine(_root, "pkg", "ffmpeg-9.1-full_build", "bin");
        Directory.CreateDirectory(root);
        var executable = Path.Combine(root, "ffmpeg.exe");
        File.WriteAllText(executable, "exe");
        Assert.Equal(executable, ProgramIconSource.FindExecutableNear(
            Path.Combine(_root, "pkg"), "FFmpeg", CancellationToken.None));
    }

    [Theory]
    [InlineData("C:\\x\\Update.exe", true)]
    [InlineData("C:\\x\\powershell.exe", true)]
    [InlineData("C:\\x\\unins000.exe", true)]
    [InlineData("C:\\x\\run.vbs", true)]
    [InlineData("C:\\x\\CurseForge.exe", false)]
    [InlineData(null, true)]
    public void Intermediaries_never_provide_the_application_icon(string? path, bool intermediary) =>
        Assert.Equal(intermediary, ProgramIconService.IsIntermediary(path));

    [Fact]
    public void Name_match_requires_a_unique_candidate()
    {
        InstalledProgram Program(string name) => new() { Name = name };
        InstalledProgram[] programs = [Program("Discord"), Program("Discord Updater"), Program("CurseForge")];
        Assert.Equal("Discord", ProgramIconService.UniqueNameMatch(programs, "discord")!.Name);
        Assert.Null(ProgramIconService.UniqueNameMatch(programs, "Disc")); // Discord e Discord Updater
        Assert.Equal("CurseForge", ProgramIconService.UniqueNameMatch(programs, "CurseForge 1.315.1")!.Name);
    }

    [Fact]
    public async Task Startup_entry_with_squirrel_launcher_resolves_the_real_application()
    {
        // cmd.exe tem ícone embutido e é a única forma determinística de fixture executável.
        var source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "cmd.exe");
        if (!File.Exists(source)) source = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Assert.True(File.Exists(source), "cmd.exe ausente para o fixture");
        var root = Path.Combine(_root, "app");
        Directory.CreateDirectory(Path.Combine(root, "app-1.0.1"));
        File.WriteAllText(Path.Combine(root, "Update.exe"), "launcher sem ícone");
        File.Copy(source, Path.Combine(root, "app-1.0.1", "Discord.exe"), overwrite: true);

        // Pelo executável citado nos argumentos...
        Assert.NotNull(await ProgramIconService.ForStartupAsync(
            Path.Combine(root, "Update.exe"), "--processStart Discord.exe", "Discord", CancellationToken.None));
        // ...e pelo título, quando os argumentos não citam nenhum executável.
        Assert.NotNull(await ProgramIconService.ForStartupAsync(
            Path.Combine(root, "Update.exe"), "--start-inactive", "Discord", CancellationToken.None));

        // Sem candidato citado nos argumentos nem inventário: iniciais, nunca ícone genérico.
        var empty = Path.Combine(_root, "empty");
        Directory.CreateDirectory(empty);
        File.WriteAllText(Path.Combine(empty, "Update.exe"), "launcher");
        ProgramIconService.DefaultInventory = null;
        try
        {
            Assert.Null(await ProgramIconService.ForStartupAsync(
                Path.Combine(empty, "Update.exe"), "--start-inactive", "Discord", CancellationToken.None));
        }
        finally { ProgramIconService.DefaultInventory = null; }
    }

    [Fact]
    public async Task Display_chain_prefers_product_icon_and_install_folder_over_uninstaller()
    {
        var iconFile = WriteIco(Path.Combine(_root, "msi"), "product");
        var folder = Path.Combine(_root, "installed");
        Directory.CreateDirectory(Path.Combine(folder, "app-2.0"));
        File.WriteAllText(Path.Combine(folder, "Update.exe"), "launcher");
        var source = File.Exists(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            ? Path.Combine(Environment.SystemDirectory, "cmd.exe")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "cmd.exe");
        File.Copy(source, Path.Combine(folder, "app-2.0", "Vendor.exe"), overwrite: true);

        var fromProduct = await AppCenterIcons.ReadForDisplayAsync(null, null, iconFile, null,
            null, null, null, null, null, "Vendor", CancellationToken.None);
        Assert.NotNull(fromProduct);

        var fromFolder = await AppCenterIcons.ReadForDisplayAsync(null, null, null, null,
            null, null, null, null, folder, "Vendor", CancellationToken.None);
        Assert.NotNull(fromFolder);

        // Desinstalador citado mas inexistente e sem outras fontes: o ícone genérico de aplicativo
        // substitui o monograma (semântica de icons.py quando havia um candidato oficial de ícone).
        Assert.NotNull(await AppCenterIcons.ReadForDisplayAsync(null, null, null,
            Path.Combine(folder, "missing.exe"), null, null, null, null, null, "Vendor", CancellationToken.None));
    }

    [Fact]
    public async Task Registered_icon_reads_local_ico_and_rejects_missing_files()
    {
        var ico = WriteIco(Path.Combine(_root, "reg"), "app");
        Assert.NotNull(await RegisteredProgramIcon.ReadAsync(ico, CancellationToken.None));
        Assert.Null(await RegisteredProgramIcon.ReadAsync(Path.Combine(_root, "reg", "absent.ico"), CancellationToken.None));
    }

    [Fact]
    public async Task Program_chain_with_self_referencing_inventory_terminates_without_recursion()
    {
        // Desinstalador + inventário padrão: o fallback de correlação não pode reentrar na cadeia
        // de programa (recursão infinita / stack overflow na página real).
        var program = new InstalledProgram { Name = "MysteryApp" };
        ProgramIconService.DefaultInventory = new FixedInventory(program);
        try
        {
            var icon = await ProgramIconService.ForProgramAsync(program, CancellationToken.None);
            Assert.Null(icon);
        }
        finally { ProgramIconService.DefaultInventory = null; }
    }

    [Fact]
    public async Task Startup_correlation_falls_back_to_unique_inventory_match()
    {
        var iconFile = WriteIco(Path.Combine(_root, "inv"), "discord");
        var folder = Path.Combine(_root, "launcher-only");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Update.exe"), "launcher sem ícone");
        var program = new InstalledProgram { Name = "Discord", DisplayIconRegistration = iconFile };
        ProgramIconService.DefaultInventory = new FixedInventory(program);
        try
        {
            var icon = await ProgramIconService.ForStartupAsync(
                Path.Combine(folder, "Update.exe"), "--start-inactive", "Discord", CancellationToken.None);
            Assert.NotNull(icon);
        }
        finally { ProgramIconService.DefaultInventory = null; }
    }

    private sealed class FixedInventory(params InstalledProgram[] programs) : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(programs);
    }

    [Fact]
    public void Store_task_row_exposes_the_application_id_from_the_entry()
    {
        var entry = new StartupEntry("store:33C30B79.HyperXNGenuity!App:AppStartupTask", "HyperX NGENUITY", null,
            StartupSource.StoreTask, StartupStatus.Enabled, "33C30B79.HyperXNGenuity", null, null, null)
        { PackageIconRoot = @"C:\Program Files\WindowsApps\33C30B79.HyperXNGenuity_5.39.0.0_x64__0a78dr3hq0pvt" };
        var row = new StartupRow(entry);
        Assert.Equal("App", row.PackageApplicationId);
        Assert.Equal(entry.PackageIconRoot, row.PackageIconRoot);

        var run = new StartupRow(new("userrun:discord", "Discord", null, StartupSource.UserRun,
            StartupStatus.Enabled, "HKCU Run · Discord", null, null, null));
        Assert.Null(run.PackageApplicationId);
    }
}
