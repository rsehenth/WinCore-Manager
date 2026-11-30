using System.Diagnostics;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>Testes da lógica portada do StellarHub (commit b06b84b5a55f82d1e78fdf18640dd835d957fe30):
/// casamento de IDs de hardware do updater de drivers, rota de fallback elevado do WinGet e
/// verificação de produtos MSI pelo serviço oficial do Windows Installer.</summary>
public sealed class FunctionalPortTests
{
    // ---------------------------------------------------------------- drivers (port de drivers.py _match/_id_prefix)
    [Theory]
    [InlineData("PCI\\VEN_14C3&DEV_0130", "PCI\\VEN_14C3&DEV_0130", true)]
    [InlineData("PCI\\VEN_14C3&DEV_0130", "PCI\\VEN_14C3&DEV_0130&SUBSYS_1028_0A3C", true)]
    [InlineData("PCI\\VEN_14C3&DEV_0130", "PCI\\VEN_14C3&DEV_0130&REV_01", true)]
    [InlineData("PCI\\VEN_14C3&DEV_0130&REV_01", "PCI\\VEN_14C3&DEV_0130", true)]
    [InlineData("ACPI\\INT340", "ACPI\\INT3400", false)]
    [InlineData("PCI\\VEN_14C3&DEV_0130", "PCI\\VEN_14C3&DEV_0131", false)]
    [InlineData("usb\\vid_1234&pid_5678", "USB\\VID_1234&PID_5678", true)]
    public void Offered_hardware_id_matches_the_device_id_at_separator_boundaries(string offered, string device, bool expected) =>
        Assert.Equal(expected, DriverUpdateService.SameDevice(offered, device));

    [Fact]
    public void Windows_Update_multi_string_hardware_ids_are_offered_individually()
    {
        var ids = DriverUpdateService.OfferedHardwareIds("USB\\VID_14C3&PID_7902;PCI\\VEN_14C3&DEV_7902&REV_00");
        Assert.Equal(["USB\\VID_14C3&PID_7902", "PCI\\VEN_14C3&DEV_7902&REV_00"], ids);
    }

    [Fact]
    public void Offer_matches_a_present_device_through_any_of_its_pnp_ids()
    {
        var candidate = Driver(offer: "PCI\\VEN_14C3&DEV_0130");
        var driver = new InstalledDriver("PCI\\VEN_14C3&DEV_0130&SUBSYS_1&2", "MediaTek Wi-Fi 7", "MediaTek", "MediaTek",
            "1.2.3.0", "oem12.inf", "PCI\\VEN_14C3&DEV_0130&REV_01", true, "MediaTek", Present: true,
            PnpHardwareIds: "PCI\\VEN_14C3&DEV_0130&REV_01\nPCI\\VEN_14C3&DEV_0130&SUBSYS_1028_0A3C");
        Assert.True(DriverUpdateService.Matches(candidate, driver));
        Assert.True(DriverUpdateService.IsEligible(candidate, [driver]));
    }

    [Fact]
    public void Offer_for_an_absent_device_stays_ineligible()
    {
        var candidate = Driver(offer: "PCI\\VEN_14C3&DEV_0130");
        var ghost = new InstalledDriver("PCI\\VEN_10DE&DEV_0000", "Ghost", "Ghost", "Ghost", "1.0.0.0", "oem1.inf",
            "PCI\\VEN_10DE&DEV_0000", true, "Ghost", Present: false);
        Assert.False(DriverUpdateService.Matches(candidate, ghost));
        Assert.False(DriverUpdateService.IsEligible(candidate, [ghost]));
    }

    // A leitura de InstallationBehavior que falha não pode mais tornar a oferta inesselecionável:
    // o plano já trata "not Never" como pode reiniciar.
    [Fact]
    public void Offer_with_unknown_restart_behavior_is_selectable_when_the_device_matches()
    {
        var candidate = Driver(offer: "PCI\\VEN_14C3&DEV_0130") with { Restart = DriverRebootBehavior.Unknown };
        var driver = new InstalledDriver("PCI\\VEN_14C3&DEV_0130", "MediaTek Wi-Fi 7", "MediaTek", "MediaTek", "1.2.3.0",
            "oem12.inf", "PCI\\VEN_14C3&DEV_0130&REV_01", true, "MediaTek",
            PnpHardwareIds: "PCI\\VEN_14C3&DEV_0130&REV_01");
        Assert.True(DriverUpdateService.IsEligible(candidate, [driver]));
        var plan = DriverUpdateService.PrepareExact(new DriverSearch([candidate], false, false, OfficialWindowsUpdate: true),
            [new DriverIdentity(candidate.Id, candidate.Revision)], [driver]);
        Assert.True(plan.ExecutorEnabled);
    }

    private static DriverCandidate Driver(string offer) => new(Guid.NewGuid(), 1, "MediaTek Wi-Fi 7 Driver 1.2.3.0",
        "MediaTek", "MediaTek", offer, "1.2.3.0", new DateTime(2026, 1, 1), DriverRebootBehavior.MayRequire);

    // ---------------------------------------------------------------- winget (rota de fallback elevado)
    private static ProcessRunResult StandardContextUnavailable() => new()
    {
        StartFailed = true, HasExitCode = false,
        StartError = LocalizationService.Source("UpdateOperation.StandardUserContextUnavailable"),
    };

    [Fact]
    public void Only_an_unestablished_standard_context_triggers_the_elevated_fallback()
    {
        Assert.True(WinGetService.NeedsElevatedFallback(StandardContextUnavailable()));
        Assert.False(WinGetService.NeedsElevatedFallback(new ProcessRunResult { HasExitCode = true, ExitCode = 0 }));
        Assert.False(WinGetService.NeedsElevatedFallback(new ProcessRunResult
        {
            StartFailed = true,
            StartError = LocalizationService.Source("UpdateOperation.UntrustedAppInstaller"),
        }));
        Assert.False(WinGetService.NeedsElevatedFallback(new()
        {
            Interrupted = true,
            StartError = LocalizationService.Source("UpdateOperation.StandardUserContextUnavailable"),
        }));
    }

    [Fact]
    public async Task Standard_session_runs_winget_directly_without_the_worker()
    {
        var start = StartInfo();
        string? verifiedFile = null;
        var result = await WinGetService.RunInUserContextAsync(start, null, CancellationToken.None, null, false,
            isAdministrator: false,
            (_, _, _, _, _) => throw new InvalidOperationException("the worker must not run in a standard session"),
            () => throw new InvalidOperationException("the alias is not resolved in a standard session"),
            (info, _, _, _, _) => { verifiedFile = info.FileName; return Task.FromResult(new ProcessRunResult { HasExitCode = true, ExitCode = 0 }); });
        Assert.True(result.HasExitCode);
        Assert.Equal(StandardWinGetWorker.AliasMarker, verifiedFile);
    }

    [Fact]
    public async Task Elevated_session_falls_back_to_the_desktop_account_context_when_the_worker_cannot_launch()
    {
        var start = StartInfo();
        var workerSawMarker = false;
        string? verifiedFile = null;
        var workerCalls = 0;
        var result = await WinGetService.RunInUserContextAsync(start, null, CancellationToken.None, null, false,
            isAdministrator: true,
            (info, _, _, _, _) =>
            {
                workerCalls++;
                workerSawMarker = info.FileName == StandardWinGetWorker.AliasMarker;
                return Task.FromResult(StandardContextUnavailable());
            },
            () => @"C:\Program Files\WindowsApps\winget.exe",
            (info, _, _, _, _) => { verifiedFile = info.FileName; return Task.FromResult(new ProcessRunResult { HasExitCode = true, ExitCode = 0 }); });
        Assert.Equal(1, workerCalls);
        Assert.True(workerSawMarker);
        Assert.True(result.HasExitCode);
        Assert.Equal(@"C:\Program Files\WindowsApps\winget.exe", verifiedFile);
    }

    [Fact]
    public async Task Elevated_session_without_a_resolvable_alias_keeps_the_worker_diagnosis()
    {
        var start = StartInfo();
        var workerCalls = 0;
        var result = await WinGetService.RunInUserContextAsync(start, null, CancellationToken.None, null, false,
            isAdministrator: true,
            (_, _, _, _, _) => { workerCalls++; return Task.FromResult(StandardContextUnavailable()); },
            () => null,
            (_, _, _, _, _) => throw new InvalidOperationException("no alias means no direct run"));
        Assert.Equal(1, workerCalls);
        Assert.True(result.StartFailed);
        Assert.Equal(LocalizationService.Source("UpdateOperation.StandardUserContextUnavailable"), result.StartError);
    }

    [Fact]
    public async Task Elevated_session_does_not_reroute_an_allowlist_refusal()
    {
        var start = StartInfo();
        var result = await WinGetService.RunInUserContextAsync(start, null, CancellationToken.None, null, false,
            isAdministrator: true,
            (_, _, _, _, _) => Task.FromResult(new ProcessRunResult
            {
                StartFailed = true,
                StartError = LocalizationService.Source("UpdateOperation.UntrustedAppInstaller"),
            }),
            () => @"C:\Program Files\WindowsApps\winget.exe",
            (_, _, _, _, _) => throw new InvalidOperationException("an allowlist refusal is never rerouted"));
        Assert.True(result.StartFailed);
        Assert.Equal(LocalizationService.Source("UpdateOperation.UntrustedAppInstaller"), result.StartError);
    }

    [Fact]
    public async Task Elevated_session_with_a_healthy_worker_has_no_fallback()
    {
        var start = StartInfo();
        var result = await WinGetService.RunInUserContextAsync(start, null, CancellationToken.None, null, false,
            isAdministrator: true,
            (_, _, _, _, _) => Task.FromResult(new ProcessRunResult { HasExitCode = true, ExitCode = 0 }),
            () => throw new InvalidOperationException("the alias is only resolved for the fallback"),
            (_, _, _, _, _) => throw new InvalidOperationException("the fallback must not run"));
        Assert.True(result.HasExitCode);
    }

    private static ProcessStartInfo StartInfo()
    {
        var start = new ProcessStartInfo(StandardWinGetWorker.AliasMarker);
        foreach (var value in new[] { "--version" }) start.ArgumentList.Add(value);
        return start;
    }

    // ---------------------------------------------------------------- desinstalador (verificação MSI nativa)
    [Fact]
    public void Msi_product_without_installation_context_is_not_verified()
    {
        var program = new InstalledProgram
        {
            Name = "Fixture MSI", Kind = ProgramKind.Msi, MsiProductCode = Guid.NewGuid(),
            Origin = "Windows Installer", MsiContext = WindowsMsiInventory.Machine,
        };
        var plan = new UninstallPlan { Program = program, Method = UninstallMethod.Msi };
        Assert.False(MachineUninstallPolicy.MatchesRegistration(plan));
    }

    [Fact]
    public void Msi_product_enumerated_only_by_the_installer_is_machine_scoped_by_its_context()
    {
        var machine = new InstalledProgram
        {
            Name = "Fixture MSI", Kind = ProgramKind.Msi, MsiProductCode = Guid.NewGuid(),
            RegistryPath = "", MsiContext = WindowsMsiInventory.Machine,
        };
        var user = new InstalledProgram
        {
            Name = "Fixture MSI", Kind = ProgramKind.Msi, MsiProductCode = machine.MsiProductCode,
            RegistryPath = "", MsiContext = 2,
        };
        Assert.True(MachineUninstallPolicy.IsMachine(machine));
        Assert.False(MachineUninstallPolicy.IsMachine(user));
    }

    [Fact]
    public void Real_installer_products_are_reported_by_the_windows_installer_service()
    {
        // Somente leitura: o serviço do Windows Installer confirma o estado de cada produto real desta máquina.
        var products = WindowsMsiInventory.IncludeMissing([], CancellationToken.None)
            .Where(program => program.Kind == ProgramKind.Msi && program.MsiProductCode != Guid.Empty).ToArray();
        foreach (var program in products)
        {
            Assert.True(WindowsMsiInventory.IsProductInstalled(program.MsiProductCode, program.MsiContext) == true);
            Assert.Equal(program.MsiContext == WindowsMsiInventory.Machine, MachineUninstallPolicy.IsMachine(program));
        }
    }
}
