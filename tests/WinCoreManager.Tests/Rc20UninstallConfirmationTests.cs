using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed class Rc20UninstallConfirmationTests
{
    [Fact]
    public void Executable_details_keep_original_arguments_and_known_scope()
    {
        var program = new InstalledProgram
        {
            Name = "Suite for shared workstations with a long display name",
            DisplayVersion = "2.4.1", Publisher = "Orchard",
            Kind = ProgramKind.Executable, Origin = LocalizationService.Source("Message.Registry64Bit"),
            RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Orchard", Is64Bit = true,
        };
        var plan = new UninstallPlan
        {
            Program = program, Method = UninstallMethod.Executable,
            ExecutablePath = @"C:\Program Files\Orchard\Remove.exe", Arguments = "/original /log \"D:\\Test Folder\\remove.log\"",
        };
        var request = Request(plan);
        var entry = Assert.Single(request.Entries);
        Assert.Contains("2.4.1", request.Title);
        Assert.Contains(entry.Summary, field => field.Value == LocalizationService.Source("Uninstaller.ScopeMachine"));
        Assert.Contains(entry.Technical, field => field.Value == plan.Arguments);
        Assert.Contains(entry.Technical, field => field.Value == $"\"{plan.ExecutablePath}\" {plan.Arguments}");
        Assert.Contains(entry.Technical, field => field.Value == program.RegistryPath);
        Assert.True(request.HasWarnings);
        Assert.DoesNotContain(entry.Summary, field => field.Value == program.RegistryPath);
    }

    [Fact]
    public void Missing_program_metadata_does_not_invent_a_scope_or_publisher()
    {
        var request = Request(new UninstallPlan
        {
            Program = new InstalledProgram { Name = "Orchard" },
            Method = UninstallMethod.Executable, ExecutablePath = @"D:\Orchard\Uninstall.exe",
        });
        var entry = Assert.Single(request.Entries);
        Assert.Empty(entry.Summary);
        Assert.DoesNotContain(entry.Technical, field =>
            field.Label == LocalizationService.Source("Uninstaller.Confirm.RegistryView"));
    }

    [Theory]
    [InlineData(0, "Remove-AppxPackage", "-Package 'App_fixture'")]
    [InlineData(1, "Remove-AppxPackage", "-Package $target -AllUsers")]
    [InlineData(2, "Remove-AppxProvisionedPackage", "-Online -PackageName $target")]
    public void Appx_uses_the_approved_scope_and_targets(int scope, string cmdlet, string arguments)
    {
        var plan = new UninstallPlan
        {
            Program = new InstalledProgram { Name = "App", Kind = ProgramKind.StoreApp, OptionalPackageFullName = "App_fixture" },
            Method = UninstallMethod.CurrentUserAppx, AppxScope = (WindowsAppScope)scope, ApprovedAppxTargets = ["App_fixture"],
        };
        var entry = Assert.Single(Request(plan).Entries);
        Assert.Contains(entry.Summary, field => field.Value == LocalizationService.Source($"Functional.AppxScope.{plan.AppxScope}"));
        Assert.Contains(entry.Technical, field => field.Value == cmdlet);
        Assert.Contains(entry.Technical, field => field.Value.StartsWith(arguments, StringComparison.Ordinal));
        Assert.Contains(entry.Technical, field => field.Value == "App_fixture");
    }

    private static UninstallConfirmationRequest Request(UninstallPlan plan) => new()
    {
        Title = UninstallConfirmationRequest.DescribeTitle([plan]), Description = "", Effects = "",
        Programs = [plan.Program], Plans = [plan], Warnings = ["fixture"], ItemCount = 1,
    };
}
