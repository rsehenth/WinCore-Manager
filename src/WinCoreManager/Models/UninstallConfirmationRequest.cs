using WinCoreManager.Localization;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Models;

/// <summary>
/// Dados exibidos no diálogo de confirmação antes de executar desinstalações.
/// Nada aqui é convertido em linha de comando — apenas orienta o usuário.
/// </summary>
public sealed class UninstallConfirmationRequest
{
    public required string Title { get; init; }

    public required string Description { get; init; }

    /// <summary>Comando único que será executado (quando houver exatamente 1 programa executável).</summary>
    public string? CommandText { get; init; }

    public required string Effects { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    public required int ItemCount { get; init; }
    public IReadOnlyList<InstalledProgram> Programs { get; init; } = [];
    internal IReadOnlyList<UninstallPlan> Plans { get; init; } = [];

    public string ConfirmButtonText { get; init; } = LocalizationService.Current["Uninstaller.ConfirmAction"];

    public bool HasWarnings => Warnings.Count > 0;

    public bool IsBatch => Programs.Count > 1;

    public IReadOnlyList<UninstallConfirmationEntry> Entries => Programs.Select((program, index) =>
        new UninstallConfirmationEntry(program, index < Plans.Count ? Plans[index] : null, IsBatch)).ToArray();

    internal static string DescribeTitle(IReadOnlyList<UninstallPlan> plans) => plans.Count == 1
        ? LocalizationService.Source("Message.Uninstall0", DisplayName(plans[0].Program))
        : LocalizationService.Source("Message.Uninstall0Apps", plans.Count);

    internal static string DisplayName(InstalledProgram program) =>
        string.IsNullOrWhiteSpace(program.DisplayVersion) ||
        program.Name.EndsWith(" " + program.DisplayVersion, StringComparison.OrdinalIgnoreCase)
            ? program.Name : $"{program.Name} {program.DisplayVersion}";
}

public sealed class UninstallConfirmationEntry
{
    internal UninstallConfirmationEntry(InstalledProgram program, UninstallPlan? plan, bool batch)
    {
        Name = batch ? UninstallConfirmationRequest.DisplayName(program) : null;
        var appx = plan?.Method == UninstallMethod.CurrentUserAppx;
        var registered = ResiduePathRules.TryParseRegistryPath(program.RegistryPath, out var hive, out _);
        var machine = hive == ResidueRegistryHive.LocalMachine || program.MsiContext == WindowsMsiInventory.Machine;
        var knownScope = registered || program.MsiContext != 0;
        Summary = Fields(
            ("Uninstaller.Confirm.Publisher", program.Publisher),
            ("Uninstaller.Confirm.Type", appx ? "AppX / MSIX" :
                !string.IsNullOrWhiteSpace(program.Origin) ? program.Origin :
                program.Kind == ProgramKind.Unknown ? null : program.KindLabel),
            ("Uninstaller.Confirm.Availability", appx ? LocalizationService.Source($"Functional.AppxScope.{plan!.AppxScope}")
                : knownScope ? LocalizationService.Source(machine ? "Uninstaller.ScopeMachine" : "Uninstaller.ScopeUser") : null));

        var method = plan?.Method switch
        {
            UninstallMethod.Msi => "MSI (Windows Installer)",
            UninstallMethod.Executable => LocalizationService.Source("Message.Executable"),
            UninstallMethod.CurrentUserAppx => "AppX / MSIX (PowerShell)",
            _ => null,
        };
        var (command, arguments) = appx ? DescribeAppxCommand(plan!) : (DescribeProcessCommand(plan), plan?.Arguments);
        Technical = Fields(
            ("Uninstaller.Confirm.Method", method),
            ("Uninstaller.Confirm.Command", command),
            ("Uninstaller.Confirm.Arguments", arguments),
            ("Uninstaller.Confirm.ProductCode", program.MsiProductCode == Guid.Empty ? null : program.MsiProductCode.ToString("B")),
            ("Uninstaller.Confirm.RegistryKey", program.RegistryPath),
            ("Uninstaller.Confirm.RegistryView", registered ? LocalizationService.Source(program.Is64Bit
                ? "Message.Registry64Bit" : "Message.Registry32Bit") : null),
            ("Uninstaller.Confirm.Location", program.InstallLocation),
            ("Uninstaller.Confirm.Source", program.InstallSource),
            ("Uninstaller.Confirm.Package", program.OptionalPackageFullName),
            ("Uninstaller.Confirm.ApprovedTargets", appx && plan!.ApprovedAppxTargets is { Count: > 0 } targets
                ? string.Join(Environment.NewLine, targets) : null),
            ("Uninstaller.Confirm.Elevation", plan is null ? null : machine || appx && plan.AppxScope != WindowsAppScope.CurrentUser
                ? LocalizationService.Source("Uninstaller.Confirm.ElevationRequired")
                : LocalizationService.Source("Uninstaller.Confirm.UserSession")));
    }

    public string? Name { get; }
    public IReadOnlyList<UninstallConfirmationField> Summary { get; }
    public IReadOnlyList<UninstallConfirmationField> Technical { get; }

    private static IReadOnlyList<UninstallConfirmationField> Fields(params (string Key, string? Value)[] fields) =>
        fields.Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .Select(field => new UninstallConfirmationField(LocalizationService.Source(field.Key), field.Value!)).ToArray();

    private static string? DescribeProcessCommand(UninstallPlan? plan)
    {
        if (plan is null || string.IsNullOrWhiteSpace(plan.ExecutablePath)) return null;
        var image = plan.ExecutablePath.Any(char.IsWhiteSpace) ? $"\"{plan.ExecutablePath}\"" : plan.ExecutablePath;
        return plan.Arguments.Length == 0 ? image : $"{image} {plan.Arguments}";
    }

    private static (string Command, string Arguments) DescribeAppxCommand(UninstallPlan plan)
    {
        if (plan.AppxScope == WindowsAppScope.Provisioning)
            return ("Remove-AppxProvisionedPackage", "-Online -PackageName $target -ErrorAction Stop");

        var target = plan.AppxScope == WindowsAppScope.AllUsers ? "$target -AllUsers" : $"'{plan.Program.OptionalPackageFullName}'";
        return ("Remove-AppxPackage", $"-Package {target} -ErrorAction Stop -Confirm:$false");
    }
}

public sealed record UninstallConfirmationField(string Label, string Value);
