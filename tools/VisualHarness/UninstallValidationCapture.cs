using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace VisualHarness;

// Sonda somente leitura da validação de elevação do desinstalador: inventário real,
// classificação, plano e cada etapa da política de máquina. Não inicia processos.
internal static partial class Program
{
    private static int ProbeUninstallValidation(string path)
    {
        using var view = new WindowsUninstallRegistryView();
        var scanner = new RegistryProgramScanner(view, includeWindowsInstaller: true);
        var programs = scanner.GetInstalledProgramsAsync(default).GetAwaiter().GetResult();
        var planner = new UninstallPlanner();
        var executor = new ProcessUninstallExecutor();
        var rows = new List<object>(programs.Count);

        foreach (var program in programs)
        {
            var classification = ProgramClassifier.Evaluate(program);
            var plan = planner.CreatePlan(program, silentPreferred: false);
            var machine = MachineUninstallPolicy.IsMachine(program);
            string? restriction = null;
            string? consentRestriction = null;
            bool consentImageVerified = false;
            Exception? validationError = null;
            object? detail = null;
            if (plan.IsExecutable)
            {
                try { restriction = executor.GetLaunchRestriction(plan); }
                catch (Exception ex) { validationError = ex; }
                // Compara a triagem e o pré-consentimento também para os planos recusados.
                if (machine)
                {
                    consentRestriction = executor.PrepareForConsent(plan);
                    consentImageVerified = plan.ApprovedImage is not null;
                }
                if (restriction is not null || validationError is not null)
                    detail = DescribeMachineValidation(program, plan);
            }

            rows.Add(new
            {
                ElevatedSession = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),
                program.Name, program.DisplayVersion, program.Publisher, Kind = program.Kind.ToString(),
                Scope = machine ? "Machine" : "User", Policy = classification.Policy.ToString(),
                Category = classification.Category.ToString(),
                PlanMethod = plan.Method.ToString(), plan.ExecutablePath,
                MsiProductCode = program.MsiProductCode == Guid.Empty ? null : program.MsiProductCode.ToString("B"),
                program.RegistryPath, program.RegistryKeyName, program.Is64Bit,
                program.IsProtected, program.IsSystemComponent, program.IsUpdate,
                UninstallString = Truncate(program.UninstallString, 300),
                QuietUninstallString = Truncate(program.QuietUninstallString, 300),
                SelectionBlocked = restriction is not null,
                ConsentRestriction = consentRestriction,
                ConsentImageVerified = consentImageVerified,
                Restriction = restriction,
                ValidationError = validationError?.GetType().Name + ": " + validationError?.Message,
                Detail = detail,
            });
        }

        var file = Path.Combine(path, "uninstall-validation.json");
        Directory.CreateDirectory(path);
        File.WriteAllText(file, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        var blocked = rows.Count(row => (bool)(row.GetType().GetProperty("SelectionBlocked")!.GetValue(row)!));
        Console.WriteLine($"Programs: {rows.Count}; machine-scope selection blocked: {blocked}");
        Console.WriteLine($"Evidence: {file}");
        return 0;
    }

    private static string? Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "…";

    /// <summary>Reproduce cada etapa de MachineUninstallPolicy.MatchesRegistration para o motivo exato.</summary>
    private static object DescribeMachineValidation(InstalledProgram program, UninstallPlan plan)
    {
        var steps = new List<string>();
        if (plan.Method == UninstallMethod.Msi)
        {
            if (program.MsiProductCode == Guid.Empty) steps.Add("FAIL: MsiProductCode empty");
            var fromRegistry = TryOpenKey(program, out var hive, out var view, out var key);
            steps.Add($"registration lookup: found={fromRegistry} hive={hive} view={view}");
            if (fromRegistry && hive != RegistryHive.LocalMachine) steps.Add("FAIL: registry origin is not HKLM");
            if (!fromRegistry && program.RegistryPath.Length > 0) steps.Add("FAIL: no registration and RegistryPath set");
            if (fromRegistry)
            {
                if (key is null) steps.Add("FAIL: key did not open");
                else
                {
                    DumpAcl("leaf", key, steps);
                    using (key)
                    {
                        var registered = RegistryProgramScanner.TryCreateFromRegistry(
                            new WindowsUninstallRegistryView.RegistryUninstallKey(key, program.RegistryKeyName, program.Is64Bit));
                        steps.Add(registered is null
                            ? "FAIL: TryCreateFromRegistry returned null"
                            : $"registered.MsiProductCode={registered.MsiProductCode:B} expected={program.MsiProductCode:B} match={registered.MsiProductCode == program.MsiProductCode}");
                    }
                }
            }
            else if (program.MsiContext is not (WindowsMsiInventory.Machine or 1u or 2u))
                steps.Add($"FAIL: MsiContext={program.MsiContext}");
            var machineCheck = WindowsMsiInventory.IsProductInstalled(program.MsiProductCode, program.MsiContext);
            steps.Add($"IsProductInstalled(context {program.MsiContext})={machineCheck?.ToString() ?? "null"}");
            if (machineCheck != true) steps.Add("FAIL: product not installed per the Windows Installer service");
        }
        else
        {
            var fromRegistry = TryOpenKey(program, out var hive, out var view, out var key);
            steps.Add($"registration lookup: found={fromRegistry} hive={hive} view={view} keyNull={key is null}");
            if (!fromRegistry || key is null)
            {
                steps.Add("FAIL: registration not found");
            }
            else
            {
                using var root = GetRootKey(view);
                if (root is not null) DumpAcl("root", root, steps);
                DumpAcl("leaf", key, steps);
                using (key)
                {
                    var current = RegistryProgramScanner.TryCreateFromRegistry(
                        new WindowsUninstallRegistryView.RegistryUninstallKey(key, program.RegistryKeyName, program.Is64Bit));
                    if (current is null) steps.Add("FAIL: TryCreateFromRegistry null");
                    else
                        foreach (var (label, equal) in new (string, bool)[]
                        {
                            ("Name", current.Name == program.Name),
                            ("Publisher", current.Publisher == program.Publisher),
                            ("DisplayVersion", current.DisplayVersion == program.DisplayVersion),
                            ("InstallLocation", current.InstallLocation == program.InstallLocation),
                            ("Kind", current.Kind == program.Kind),
                            ("MsiProductCode", current.MsiProductCode == program.MsiProductCode),
                            ("IsProtected", current.IsProtected == program.IsProtected),
                            ("IsSystemComponent", current.IsSystemComponent == program.IsSystemComponent),
                            ("IsUpdate", current.IsUpdate == program.IsUpdate),
                            ("UninstallString", current.UninstallString == program.UninstallString),
                            ("QuietUninstallString", current.QuietUninstallString == program.QuietUninstallString),
                        })
                            if (!equal) steps.Add($"FAIL field {label}: current='{label switch
                            {
                                "Name" => current.Name, "Publisher" => current.Publisher,
                                "DisplayVersion" => current.DisplayVersion, "InstallLocation" => current.InstallLocation,
                                "Kind" => current.Kind.ToString(), "MsiProductCode" => current.MsiProductCode.ToString("B"),
                                "IsProtected" => current.IsProtected.ToString(), "IsSystemComponent" => current.IsSystemComponent.ToString(),
                                "IsUpdate" => current.IsUpdate.ToString(), "UninstallString" => Truncate(current.UninstallString, 200),
                                _ => Truncate(current.QuietUninstallString, 200),
                            }}'");

                    var raw = key.GetValue("UninstallString", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    var explicitOk = raw is not null && MachineUninstallPolicy.IsExplicitCommand(raw, plan.ExecutablePath, plan.Arguments);
                    steps.Add($"IsExplicitCommand={explicitOk} raw='{Truncate(raw ?? string.Empty, 200)}' plan='{plan.ExecutablePath}' args='{plan.Arguments}'");
                    if (!explicitOk) steps.Add("FAIL: IsExplicitCommand");
                }
            }
            if (plan.Method == UninstallMethod.Executable)
            {
                steps.Add($"image '{plan.ExecutablePath}' exists={File.Exists(plan.ExecutablePath)}");
                DumpFileAcl(plan.ExecutablePath, steps);
            }
        }
        return steps;
    }

    private static RegistryKey? GetRootKey(RegistryView view)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        var root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", writable: false);
        if (root is not null) return root;
        baseKey.Dispose();
        return null;
    }

    private static bool TryOpenKey(InstalledProgram program, out RegistryHive hive, out RegistryView view, out RegistryKey? key)
    {
        hive = RegistryHive.LocalMachine;
        view = program.Is64Bit ? RegistryView.Registry64 : RegistryView.Registry32;
        key = null;
        var path = program.RegistryPath;
        if (path.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.CurrentUser;
            path = path["HKEY_CURRENT_USER\\".Length..];
        }
        else if (path.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
        {
            path = path["HKEY_LOCAL_MACHINE\\".Length..];
        }
        else return false;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            key = baseKey.OpenSubKey(path, writable: false);
            return key is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void DumpFileAcl(string path, List<string> steps)
    {
        try
        {
            const uint writeMask = 0x500D0000 | 0x116;
            var descriptor = MachineUninstallAcl.ReadFile(path);
            var ownerTrusted = descriptor.Owner is { } owner &&
                owner.Value is "S-1-5-18" or "S-1-5-32-544" or "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
            steps.Add($"FileACL '{path}' owner={descriptor.Owner?.Value ?? "null"} ownerTrusted={ownerTrusted}");
            if (descriptor.DiscretionaryAcl is null) return;
            foreach (CommonAce ace in descriptor.DiscretionaryAcl.OfType<CommonAce>())
            {
                var writes = ((uint)ace.AccessMask & writeMask) != 0;
                steps.Add($"FileACL {(ace.AceType == AceType.AccessDenied ? "DENY" : "ALLOW")} sid={ace.SecurityIdentifier.Value} mask=0x{ace.AccessMask:X8} flags={ace.AceFlags} writes={writes}");
            }
        }
        catch (Exception ex)
        {
            steps.Add($"FileACL error {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void DumpAcl(string label, RegistryKey key, List<string> steps)
    {
        try
        {
            var security = key.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            var descriptor = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
            steps.Add($"ACL[{label} '{key.Name}'] owner={descriptor.Owner?.Value ?? "null"}");
            if (descriptor.DiscretionaryAcl is null) return;
            foreach (CommonAce ace in descriptor.DiscretionaryAcl.OfType<CommonAce>())
                steps.Add($"ACL[{label}] {(ace.AceType == AceType.AccessDenied ? "DENY" : "ALLOW")} sid={ace.SecurityIdentifier.Value} mask=0x{ace.AccessMask:X8} flags={ace.AceFlags}");
        }
        catch (Exception ex)
        {
            steps.Add($"ACL[{label}] error {ex.GetType().Name}: {ex.Message}");
        }
    }
}
