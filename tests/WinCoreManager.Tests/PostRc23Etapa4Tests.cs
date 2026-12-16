using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using WinCoreManager.Components;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class PostRc23Etapa4Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.Etapa4." + Guid.NewGuid().ToString("N"));

    public PostRc23Etapa4Tests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task ProcessRunner_direct_policy_preserves_large_single_line_json_for_appx_inventory()
    {
        var payload = new string('x', 65_000);
        var psi = new ProcessStartInfo("cmd.exe", $"/c powershell -NoProfile -Command \"Write-Output ('{{\\\"k\\\":\\\"' + ('x' * 65000) + '\\\"}}')\"")
        {
            CreateNoWindow = true,
        };
        var result = await ProcessRunner.RunAsync(psi, observation: ProcessObservationPolicy.Direct);
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Output.Count >= 1);
        Assert.Contains(payload, result.Output[0]);
    }

    [Fact]
    public async Task Registered_icon_reads_extensionless_msi_product_icon_and_rejects_invalid_extensionless_files()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "msi-cache")).FullName;
        var extensionlessIco = Path.Combine(dir, "ProductIcon");
        File.WriteAllBytes(extensionlessIco, BuildPngWrappedIco(48, 48));

        var bogusExtensionless = Path.Combine(dir, "ReadmeIcon");
        File.WriteAllText(bogusExtensionless, "NOT_AN_ICON_HEADER_0123456789_PADDING");

        Assert.False(RegisteredProgramIcon.TryParse(extensionlessIco, out _, out _));
        Assert.True(RegisteredProgramIcon.TryParseReadable(extensionlessIco, out var parsedPath, out var index, out var extensionless));
        Assert.True(extensionless);
        Assert.Equal(0, index);
        Assert.Equal(extensionlessIco, parsedPath);
        Assert.True(RegisteredProgramIcon.CanServeAsFallbackCandidate(extensionlessIco));
        Assert.False(RegisteredProgramIcon.CanServeAsFallbackCandidate(bogusExtensionless));

        var image = await RegisteredProgramIcon.ReadAsync(extensionlessIco, CancellationToken.None);
        Assert.NotNull(image);
        Assert.True(image.IsFrozen);
        Assert.Null(await RegisteredProgramIcon.ReadAsync(bogusExtensionless, CancellationToken.None));
    }

    [Fact]
    public void Packaged_icon_variants_follow_dark_and_light_theme_contrast()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "pkg-theme")).FullName;
        var unplated = Path.Combine(folder, "Square44x44Logo.targetsize-48_altform-unplated.png");
        var lightUnplated = Path.Combine(folder, "Square44x44Logo.targetsize-48_altform-lightunplated.png");
        var plated = Path.Combine(folder, "Square44x44Logo.targetsize-48.png");
        File.WriteAllBytes(unplated, [1]);
        File.WriteAllBytes(lightUnplated, [1]);
        File.WriteAllBytes(plated, [1]);

        var darkOrder = PackagedProgramIcon.Variants(folder, "Square44x44Logo", darkTheme: true);
        var lightOrder = PackagedProgramIcon.Variants(folder, "Square44x44Logo", darkTheme: false);

        Assert.Equal(unplated, darkOrder[0]);
        Assert.Equal(plated, darkOrder[1]);
        Assert.Equal(lightUnplated, darkOrder[2]);

        Assert.Equal(lightUnplated, lightOrder[0]);
        Assert.Equal(plated, lightOrder[1]);
        Assert.Equal(unplated, lightOrder[2]);
    }

    [Fact]
    public void Packaged_icon_disambiguates_primary_app_when_helper_has_applistentry_none()
    {
        var doc = XDocument.Parse("""
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                     xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
              <Applications>
                <Application Id="MainApp">
                  <uap:VisualElements Square44x44Logo="Assets\Main44.png" />
                </Application>
                <Application Id="IdentityHelper">
                  <uap:VisualElements AppListEntry="none" Square44x44Logo="Assets\Helper44.png" />
                </Application>
              </Applications>
            </Package>
            """);

        Assert.Equal("MainApp", PackagedProgramIcon.SelectedApplicationId(doc, null));
        Assert.Equal(["Assets\\Main44.png"], PackagedProgramIcon.LogoCandidates(doc, null).ToArray());
        Assert.Equal("IdentityHelper", PackagedProgramIcon.SelectedApplicationId(doc, "IdentityHelper"));
    }

    [Fact]
    public void WindowsAppIcon_aumid_validation_accepts_store_startup_ids_and_rejects_traversal()
    {
        Assert.True(WindowsAppIcon.TryBuildAumid("Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe", "IdentityHelper", out var aumid));
        Assert.Equal("Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe!IdentityHelper", aumid);
        Assert.False(WindowsAppIcon.TryBuildAumid(@"..\Evil_8wekyb3d8bbwe", "App", out _));
        Assert.False(WindowsAppIcon.TryBuildAumid("Microsoft.Paint_8wekyb3d8bbwe", "..\\shell", out _));
        Assert.False(WindowsAppIcon.TryBuildAumid("InvalidFamily", "App", out _));
    }

    [Fact]
    public async Task Install_folder_tries_multiple_executables_when_largest_binary_has_no_icon()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "Ultimate Vocal Remover")).FullName;
        // Larger helper PE stub with 0 embedded icons
        var bigZeroIcon = Path.Combine(dir, "ffmpeg.exe");
        var stub = new byte[16 * 1024];
        stub[0] = (byte)'M';
        stub[1] = (byte)'Z';
        File.WriteAllBytes(bigZeroIcon, stub);

        // Smaller main GUI app executable copied from local host exe with real icon resource
        var guiExe = Path.Combine(dir, "UVR.exe");
        File.Copy(SystemExePath(), guiExe, overwrite: true);

        var candidates = ProgramIconSource.BestExecutables(dir, "Ultimate Vocal Remover version 5.6.0");
        Assert.Equal(guiExe, candidates[0]);

        // Even when preference ties, Display chain skips 0-icon binaries and resolves the next executable
        var noHintCandidates = ProgramIconSource.BestExecutables(dir, "Completely Different Name");
        Assert.Equal(2, noHintCandidates.Count);
        var resolved = await AppCenterIcons.ResolveWithKindAsync(null, null, null, null, null, null,
            null, null, null, dir, "Completely Different Name", allowGenericFallback: true, CancellationToken.None);
        Assert.Equal(AppCenterIcons.IconResolutionKind.Original, resolved.Kind);
        Assert.Equal("PastaInstalacao", resolved.SourceStage);
        Assert.NotNull(resolved.Image);
    }

    [Fact]
    public async Task Indirect_host_startup_command_resolves_target_argument_outside_system32()
    {
        var appDir = Directory.CreateDirectory(Path.Combine(_root, "VendorSuite")).FullName;
        var targetDllOrExe = Path.Combine(appDir, "trayhost.exe");
        File.Copy(SystemExePath(), targetDllOrExe, overwrite: true);
        var scriptPath = Path.Combine(appDir, "launch.vbs");
        File.WriteAllText(scriptPath, "' non-executed script fixture");

        var system32 = Environment.SystemDirectory;
        var fromDirectArg = await ProgramIconService.ForStartupAsync(
            Path.Combine(system32, "cmd.exe"),
            $"/c start \"\" \"{targetDllOrExe}\" --tray",
            "Vendor Suite",
            CancellationToken.None);
        Assert.NotNull(fromDirectArg);

        var fromScriptDir = await ProgramIconService.ForStartupAsync(
            Path.Combine(system32, "wscript.exe"),
            $"\"{scriptPath}\"",
            "trayhost",
            CancellationToken.None);
        Assert.NotNull(fromScriptDir);
    }

    [Fact]
    public void Start_menu_anchored_matching_resolves_same_app_and_rejects_unrelated_sibling_plugin()
    {
        var mgsDir = @"F:\Games\METAL GEAR SOLID 4 Guns of the Patriots Master Collection Version";
        var obsDir = @"C:\Program Files\obs-studio";
        StartMenuShortcutIcon.ShortcutEntry[] entries =
        [
            new("metalgearsolid4gunsofthepatriotsmastercollectionversion",
                Path.Combine(mgsDir, "Launcher", "launcher.exe"), null, null, null),
            new("uninstallmetalgearsolid4",
                Path.Combine(mgsDir, "unins000.exe"), null, null, null),
            new("obsstudio",
                Path.Combine(obsDir, "bin", "64bit", "obs64.exe"), null, null, null),
        ];

        // Anchored check directly validates identity compatibility:
        Assert.True(StartMenuShortcutIcon.MatchesAnchoredIdentity(
            entries[0], "METAL GEAR SOLID 4 Guns of the Patriots Master Collection Version",
            ProgramIconSource.Normalize("METAL GEAR SOLID 4 Guns of the Patriots Master Collection Version")));
        Assert.False(StartMenuShortcutIcon.MatchesAnchoredIdentity(
            entries[2], "source-clone version 0.2.3",
            ProgramIconSource.Normalize("source-clone version 0.2.3")));
    }

    [Fact]
    public void Startup_shortcut_reader_reads_icon_location_without_breaking_indirect_target()
    {
        var lnkPath = Path.Combine(_root, "Ollama.lnk");
        var iconPath = Path.Combine(_root, "app.ico");
        var exePath = Path.Combine(_root, "cmd.exe");
        File.WriteAllBytes(iconPath, BuildPngWrappedIco(32, 32));
        File.Copy(SystemExePath(), exePath, overwrite: true);

        CreateShortcut(lnkPath, exePath, "/c echo hi", $"{iconPath},0");

        var target = new WindowsStartupShortcutReader().Read(lnkPath);
        Assert.Null(target.Path);
        Assert.Equal($"{iconPath},0", target.IconLocation);
        // Windows may return the physical casing of TEMP (D:\temp versus D:\Temp).
        Assert.Equal(exePath, target.RawTargetPath, ignoreCase: true);
    }

    [Fact]
    public async Task AppCenterIcons_respects_allowGenericFallback_false_and_skips_redundant_folder_scan()
    {
        var zeroIconExe = Path.Combine(_root, "helper.exe");
        var stub = new byte[1024];
        stub[0] = (byte)'M';
        stub[1] = (byte)'Z';
        File.WriteAllBytes(zeroIconExe, stub);

        var withoutFallback = await AppCenterIcons.ResolveWithKindAsync(null, zeroIconExe, null, null,
            null, null, null, null, null, null, "RtkAudUService", allowGenericFallback: false, CancellationToken.None);
        Assert.Null(withoutFallback.Image);
        Assert.Equal(AppCenterIcons.IconResolutionKind.None, withoutFallback.Kind);

        var withFallback = await AppCenterIcons.ResolveWithKindAsync(null, zeroIconExe, null, null,
            null, null, null, null, null, null, "CLI Tool", allowGenericFallback: true, CancellationToken.None);
        Assert.NotNull(withFallback.Image);
        Assert.Equal(AppCenterIcons.IconResolutionKind.GenericFallback, withFallback.Kind);
    }

    [Fact]
    public Task AppIcon_scales_padding_by_control_width_and_keeps_sync_monogram_and_geometry() => WpfTestThread.Run(() =>
    {
        var small = new AppIcon { Width = 24, Height = 24, Title = "NVIDIA Nsight" };
        var medium = new AppIcon { Width = 32, Height = 32, Title = "Copilot" };
        var cat = new AppIcon { Width = 40, Height = 40, Title = "Browser", FallbackGeometry = Geometry.Parse("M0,0 L10,10") };

        var smallPic = Assert.IsType<Image>(small.FindName("Picture"));
        var smallMono = Assert.IsType<TextBlock>(small.FindName("Monogram"));
        Assert.Equal(new Thickness(2), smallPic.Margin);
        Assert.Equal(10, smallMono.FontSize);
        Assert.Equal("NN", smallMono.Text);

        var medPic = Assert.IsType<Image>(medium.FindName("Picture"));
        var medMono = Assert.IsType<TextBlock>(medium.FindName("Monogram"));
        Assert.Equal(new Thickness(3), medPic.Margin);
        Assert.Equal(12, medMono.FontSize);

        var catPath = Assert.IsType<System.Windows.Shapes.Path>(cat.FindName("CategoryIcon"));
        Assert.Equal(Visibility.Visible, catPath.Visibility);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task AppCenterIcons_lru_cache_is_bounded_and_deduplicates_concurrent_loads()
    {
        AppCenterIcons.ClearLocalCache();
        var ico = Path.Combine(_root, "shared.ico");
        File.WriteAllBytes(ico, BuildPngWrappedIco(32, 32));

        var tasks = Enumerable.Range(0, 12)
            .Select(_ => AppCenterIcons.ReadForDisplayAsync(null, ico, null, null, null, null,
                null, null, null, "Shared App", CancellationToken.None))
            .ToArray();
        var icons = await Task.WhenAll(tasks);
        Assert.All(icons, icon => Assert.NotNull(icon));
        for (var i = 1; i < icons.Length; i++)
            Assert.Same(icons[0], icons[i]);
        Assert.True(AppCenterIcons.LocalCacheCount <= 512);
    }

    private static string SystemExePath()
    {
        var candidate = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        return File.Exists(candidate)
            ? candidate
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "cmd.exe");
    }

    private static byte[] BuildPngWrappedIco(int width, int height)
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96,
            PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4)));
        encoder.Save(png);
        var pngBytes = png.ToArray();

        using var ico = new MemoryStream();
        using var writer = new BinaryWriter(ico, Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write((byte)(width >= 256 ? 0 : width));
        writer.Write((byte)(height >= 256 ? 0 : height));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(pngBytes.Length);
        writer.Write(22);
        writer.Write(pngBytes);
        writer.Flush();
        return ico.ToArray();
    }

    private static void CreateShortcut(string lnkPath, string targetPath, string arguments, string iconLocation)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            try
            {
                shortcut.TargetPath = targetPath;
                shortcut.Arguments = arguments;
                shortcut.IconLocation = iconLocation;
                shortcut.Save();
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut); }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }
}
