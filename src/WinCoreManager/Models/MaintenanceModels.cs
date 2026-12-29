using System.IO;
using WinCoreManager.Localization;

namespace WinCoreManager.Models;

public enum MaintenanceStatus
{
    Pending = 0,
    Running = 1,
    Success = 2,
    Failed = 3,
    Cancelled = 4,
    Interrupted = 5,
}

/// <summary>
/// Definição imutável de uma ferramenta de manutenção permitida.
/// O executável é sempre um caminho absoluto em C:\Windows\System32
/// e os argumentos são fixos — nada vindo da interface é executado.
/// </summary>
public sealed class MaintenanceToolDef
{
    public override string ToString() => Localization.PresentationText.Translate(DisplayName, Localization.LocalizationService.Current.Culture);

    public MaintenanceToolDef(
        string key,
        string displayName,
        string systemExecutable,
        string arguments,
        bool requiresElevation,
        string description,
        string possibleEffects,
        string typicalDuration)
    {
        Key = key;
        DisplayName = displayName;
        SystemExecutable = systemExecutable;
        Arguments = arguments;
        RequiresElevation = requiresElevation;
        Description = description;
        PossibleEffects = possibleEffects;
        TypicalDuration = typicalDuration;
    }

    public string Key { get; }

    public string IconKey => Key switch
    {
        "flushdns" or "winsock_reset" => "Art.dns_refresh",
        "chkdsk_scan" => "Art.drive_check",
        "dism_restorehealth" or "dism_restorehealth_local" or "dism_startcomponentcleanup" => "Art.restore_health",
        "dism_checkhealth" or "dism_scanhealth" or "dism_analyzecomponentstore" => "Art.health_scan",
        _ => "Art.verification",
    };

    public string ActionLabel => LocalizationService.Source(Key switch
    {
        "dism_restorehealth" or "dism_restorehealth_local" or "sfc_scannow" => "Maintenance.StartRepair",
        "dism_startcomponentcleanup" => "Maintenance.StartCleanup",
        "flushdns" => "Maintenance.FlushDns",
        "winsock_reset" => "Maintenance.Winsock.Action",
        _ => "Maintenance.RunCheck",
    });

    public string CardDescription => Key switch
    {
        "sfc_verifyonly" => LocalizationService.Source("Maintenance.VerifyDescription"),
        "dism_restorehealth" => LocalizationService.Source("Maintenance.RepairDescription"),
        _ => Description,
    };

    public string DisplayName { get; }

    /// <summary>Caminho absoluto do executável (C:\Windows\System32).</summary>
    public string SystemExecutable { get; }

    public string Arguments { get; }

    public bool RequiresElevation { get; }

    // Maintenance resource compatibility:
    // - SFC and DISM open servicing sessions, so they exclude other servicing users (WindowsServicingGate).
    // - Only repairs and component store cleanup rewrite/remove protected Windows components; an arbitrary
    //   installer or uninstaller may replace shared components meanwhile, so those alone hold the package-change reservation.
    // - CHKDSK /scan self-heals NTFS metadata online, which NTFS coordinates with live I/O, and Flush DNS /
    //   Winsock reset touch only network resolver/catalog state: none shares a resource with application operations.
    public bool UsesServicingStack => Key.StartsWith("sfc_", StringComparison.Ordinal) || Key.StartsWith("dism_", StringComparison.Ordinal);

    public bool SharesPackageChangeResources => Key is "sfc_scannow" or "dism_restorehealth" or "dism_restorehealth_local" or "dism_startcomponentcleanup";

    // Só verificações que não alteram o Windows podem ter o processo encerrado
    // automaticamente pelo cancelamento interno do sistema.
    internal bool SafeToTerminate => Key is "sfc_verifyonly" or "dism_checkhealth" or "dism_scanhealth" or "dism_analyzecomponentstore" or "wmi_verifyrepository";

    // Reparos e limpeza de componentes alteram o Windows, por isso o encerramento nunca é automático:
    // só acontece quando a própria pessoa confirma o cancelamento explícito, assumindo que a operação
    // pode ficar pela metade e deve ser executada novamente. O processo encerrado é sempre
    // exatamente aquele que este aplicativo iniciou (identidade capturada no spawn).
    internal bool UserCancellable => SafeToTerminate || Key is "sfc_scannow" or "dism_restorehealth" or "dism_restorehealth_local" or "dism_startcomponentcleanup";

    /// <summary>Operações que alteram o Windows cujo encerramento manual exige confirmação com aviso de consequência.</summary>
    internal bool ConfirmTermination => Key is "sfc_scannow" or "dism_restorehealth" or "dism_restorehealth_local" or "dism_startcomponentcleanup";

    /// <summary>Indica uma ação avançada exibida com destaque explícito de cautela na interface.</summary>
    public bool IsAdvanced => Key is "dism_restorehealth_local" or "winsock_reset";

    public string Description { get; }

    public string PossibleEffects { get; }

    public string TypicalDuration { get; }

    public string ExecutableName => Path.GetFileName(SystemExecutable);

    /// <summary>Texto do comando exibido ao usuário antes da execução.</summary>
    public string DisplayCommand => ExecutableName + " " + Arguments;
}
