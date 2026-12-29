using WinCoreManager.Services;
using Xunit;

namespace WinCoreManager.Tests;

public sealed partial class AppCenterInventoryTests
{
    [Fact]
    public void SeparatesDesktopRuntimeFromCoreAndKeepsArchitecture()
    {
        var result = EssentialInstallationService.Evaluate(new EssentialInventory(
            [], true, true, [new("Microsoft.NETCore.App", "10.0.8", "x64"), new("Microsoft.WindowsDesktop.App", "8.0.14", "x86")],
            true, [], EssentialState.NotInstalled, []));
        Assert.Equal(EssentialState.NotInstalled, result["desktop10"].State);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "8.0.14 (x86)"), result["desktop8"]);
        Assert.Equal(EssentialState.NotVerified, result["directx"].State);
    }

    [Fact]
    public void Page_only_apps_are_detected_by_the_name_their_own_installer_registers()
    {
        var result = EssentialInstallationService.Evaluate(new EssentialInventory(
            [new("rustyfiles", "1.3.3", "Özer Güzel"), new("frame-rust", "2.5.0", "frame-rust Contributors"),
             new("Markdown Rust", "0.5.3", null), new("Markdown Core", "1.0.0", "Markdown Core Contributors"), new("Arke", "0.14.2", "Arke contributors"),
             new("Prism", "1.4.3", "Prism"), new("RustyRAR", "0.3.9", "Sujalx7"),
             new("Paperbat", "1.1.4", "paperbat"), new("Madify", "1.2.2", "Madify"), new("RSCode 1.151.0.5", "1.151.0.5", "RSCode"),
             new("Image Viewer", "2.8.0", "DragonOfMercy")],
            true, true, [], true, [], EssentialState.NotInstalled, []));
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "1.3.3"), result["rustyfiles"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "2.5.0"), result["framerust"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "0.5.3"), result["markdown-rust"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "1.0.0"), result["markdown-core"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "0.14.2"), result["arke"]);
        Assert.Equal(EssentialState.NotVerified, result["prism"].State);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "0.3.9"), result["rustyrar"]);
        Assert.Equal(EssentialState.NotInstalled, result["winrar"].State);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "1.1.4"), result["paperbat"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "1.2.2"), result["madify"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "1.151.0.5"), result["rscode"]);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "2.8.0"), result["image-viewer"]);

        // The same name from another publisher is another product.
        var others = EssentialInstallationService.Evaluate(new EssentialInventory(
            [new("Markdown Rust", "9.0", "Contoso"), new("Arke", "9.0", "Arke Systems LLC"),
             new("RustyRAR", "9.0", "Contoso"), new("Madify", "9.0", "Contoso"), new("RSCode Helper", "9.0", "RSCode"), new("Image Viewer", "9.0", "Contoso"), new("WinRAR 7.13 (64-bit)", "7.13.0", "win.rar GmbH")],
            true, true, [], true, [], EssentialState.NotInstalled, []));
        Assert.Equal(EssentialState.NotVerified, others["markdown-rust"].State);
        Assert.Equal(EssentialState.NotVerified, others["arke"].State);
        Assert.Equal(EssentialState.NotVerified, others["rustyrar"].State);
        Assert.Equal(EssentialState.NotVerified, others["madify"].State);
        Assert.Equal(EssentialState.NotVerified, others["rscode"].State);
        Assert.Equal(EssentialState.NotVerified, others["image-viewer"].State);
    }

    [Fact]
    public void PositiveEvidenceSurvivesPartialInventoryWithoutFalseAbsence()
    {
        var result = EssentialInstallationService.Evaluate(new EssentialInventory(
            [new("WinRAR 7.0 (64-bit)", "7.0", "win.rar GmbH")], false, false, [], false, [], EssentialState.NotVerified, []));
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "7.0"), result["winrar"]);
        Assert.Equal(EssentialState.NotVerified, result["vscode"].State);
        Assert.Equal(EssentialState.NotVerified, result["framework35"].State);
    }

    [Fact]
    public void BundleRequiresLegacyComponentsForEachArchitecture()
    {
        VcRuntime[] modern = [new("v14", "x64", "14.44.1"), new("v14", "x86", "14.44.1")];
        var inventory = new EssentialInventory([], true, true, [], true, modern, EssentialState.NotInstalled, []);
        var result = EssentialInstallationService.Evaluate(inventory);
        Assert.Equal(EssentialState.Installed, result["vc-redist"].State);
        Assert.Equal(EssentialState.NotInstalled, result["vc-aio"].State);
        Assert.Equal(EssentialState.NotVerified, result["orca"].State);
    }
}
