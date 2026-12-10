using WinCoreManager.Localization;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public enum UninstallRowStatus
{
    Idle = 0,
    Queued = 1,
    Running = 2,
    Success = 3,
    SuccessRebootRequired = 4,
    Failed = 5,
    Cancelled = 6,
    NotExecutable = 7,
    Interrupted = 8,
}

/// <summary>Linha da lista de programas instalados: empacota InstalledProgram com estado de UI.</summary>
public partial class UninstallerItemRow : ObservableObject
{
    public override string ToString() => Name;

    public UninstallerItemRow(InstalledProgram program)
    {
        Program = program;
        Classification = ProgramClassifier.Evaluate(program);
        UninstallerIcon = !program.IsMsi &&
            UninstallCommandSplitter.TrySeparate(program.UninstallString, out var command) ? command.FileName : null;
    }

    public InstalledProgram Program { get; }

    /// <summary>Classificação calculada a partir do inventário (categoria + política + motivos).</summary>
    public ProgramClassification Classification { get; }

    public string Name => Program.Name;

    public string DisplayVersion => Program.DisplayVersion;
    private bool _productIconResolved;
    private string? _productIcon;
    private bool _programInstallLocationResolved;
    private string? _programInstallLocation;

    public string? RegisteredIcon => Program.DisplayIconRegistration is { Length: > 0 } registration ? registration : null;
    // MSI: o ícone oficial do produto vem do Windows Installer (ProductIcon); cacheado por linha
    // para evitar chamadas síncronas à thread da UI durante virtualização/rolagem da lista.
    public string? ProductIcon
    {
        get
        {
            if (_productIconResolved) return _productIcon;
            _productIcon = Program.IsMsi && Program.MsiProductCode != Guid.Empty
                ? WindowsMsiInventory.ReadProductProperty(Program.MsiProductCode, "ProductIcon") : null;
            _productIconResolved = true;
            return _productIcon;
        }
    }
    // Demais: o executável do comando de desinstalação — usado depois do executável do próprio programa.
    public string? UninstallerIcon { get; }
    public string? PackageIconRoot => Program.Kind == ProgramKind.StoreApp ? Program.InstallLocation : null;
    public string? ProgramInstallLocation
    {
        get
        {
            if (_programInstallLocationResolved) return _programInstallLocation;
            _programInstallLocation = Program.InstallLocation is { Length: > 0 } location ? location
                : Program.IsMsi && Program.MsiProductCode != Guid.Empty
                    ? WindowsMsiInventory.ReadProductProperty(Program.MsiProductCode, "InstallLocation") : null;
            _programInstallLocationResolved = true;
            return _programInstallLocation;
        }
    }

    internal void WarmIconSources()
    {
        _ = ProductIcon;
        _ = ProgramInstallLocation;
    }

    public string Publisher => Program.Publisher;
    public string CommandSummary => Program.UninstallString.Length <= 2048
        ? Program.UninstallString : Program.UninstallString[..2048] + "…";

    public string Origin => Program.Origin;

    public string KindLabel => Program.KindLabel;

    public string CategoryLabel => ProgramClassificationLabels.Category(Classification.Category);

    public DateTime? InstallDate => Program.InstallDate;
    public bool HasInstallDate => InstallDate.HasValue;
    public string InstallDateText => InstallDate is not { } date ? "—" : Program.IsMsi
        ? LocalizationService.Source("Uninstaller.MsiServiceDate", date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
        : date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public string EstimatedSizeText => Program.EstimatedSizeKb is long kb && kb > 0
        ? StorageSize.Format((decimal)kb * StorageSize.Kibibyte, LocalizationService.SourceCulture)
        : "—";

    /// <summary>Itens fora da lista principal: componentes/dependências técnicas ou entradas
    /// protegidas pelo fabricante (visíveis apenas no filtro avançado, para diagnóstico).</summary>
    public bool IsTechnical => Classification.Category
            is ProgramCategory.SystemComponent or ProgramCategory.SharedDependency
        || Classification.Policy is RemovalPolicy.Blocked;

    /// <summary>Motivos da proteção/bloqueio (vazio quando a remoção é permitida com confirmação).</summary>
    public string ProtectionInfo => Classification.Policy == RemovalPolicy.AllowedWithConfirmation
        ? string.Empty
        : string.Join(" ", Classification.Reasons);

    public string? UnavailableReason { get; internal set; }
    internal bool NeedsWindowsUninstall { get; set; }

    /// <summary>Marcada quando o pré-consentimento recusa a entrada após a seleção: o motivo passa
    /// a desabilitar a caixa de seleção até a próxima revalidação do inventário.</summary>
    internal void MarkUnavailable(string reason)
    {
        UnavailableReason = reason;
        OnPropertyChanged(nameof(UnavailableReason));
        OnPropertyChanged(nameof(SelectionHelp));
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(IsBatchSelectable));
    }

    public string? SelectionHelp => UnavailableReason
        ?? (Classification.Policy == RemovalPolicy.Blocked ? ProtectionInfo : null);

    /// <summary>Elegibilidade individual, independente do foco da grade e da trava global.</summary>
    public bool CanSelect => Classification.Policy is not RemovalPolicy.Blocked
                             && UnavailableReason is null
                             && Status is not (UninstallRowStatus.Success or UninstallRowStatus.SuccessRebootRequired);

    /// <summary>Entrada em lote: somente itens com remoção permitida por confirmação simples.</summary>
    public bool IsBatchSelectable => !IsTechnical && Classification.Policy is RemovalPolicy.AllowedWithConfirmation && CanSelect;

    /// <summary>Nunca executável nesta versão (listado apenas como referência).</summary>
    public bool IsUnsupportedKind => Program.Kind is
        ProgramKind.PowerShell or ProgramKind.SdbInst or ProgramKind.Steam
        or ProgramKind.StoreApp or ProgramKind.WindowsFeature or ProgramKind.WindowsUpdate;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(StatusBrush))]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private UninstallRowStatus _status = UninstallRowStatus.Idle;

    public string StatusText => Status switch
    {
        UninstallRowStatus.Idle => "—",
        UninstallRowStatus.Queued => LocalizationService.Source("Message.Queued"),
        UninstallRowStatus.Running => LocalizationService.Source("Message.Uninstalling"),
        UninstallRowStatus.Success => LocalizationService.Source("Message.Success"),
        UninstallRowStatus.SuccessRebootRequired => LocalizationService.Source("Message.SuccessRestartRecommended"),
        UninstallRowStatus.Failed => LocalizationService.Source("Message.Failed"),
        UninstallRowStatus.Cancelled => LocalizationService.Source("Message.Canceled"),
        UninstallRowStatus.Interrupted => LocalizationService.Source("UpdateOperation.Interrupted"),
        UninstallRowStatus.NotExecutable => LocalizationService.Source("Message.Unsupported"),
        _ => "—",
    };

    public Brush StatusBrush => Status switch
    {
        UninstallRowStatus.Success or UninstallRowStatus.SuccessRebootRequired => BrushExtensions.SolidSuccess,
        UninstallRowStatus.Failed => BrushExtensions.SolidDanger,
        UninstallRowStatus.Running => BrushExtensions.SolidAccent,
        UninstallRowStatus.NotExecutable or UninstallRowStatus.Interrupted => BrushExtensions.SolidWarning,
        _ => BrushExtensions.SolidSecondary,
    };
}
