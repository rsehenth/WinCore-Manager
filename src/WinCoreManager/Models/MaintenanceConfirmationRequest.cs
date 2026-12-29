using CommunityToolkit.Mvvm.ComponentModel;

namespace WinCoreManager.Models;

/// <summary>
/// Dados exibidos no diálogo de confirmação antes de executar uma
/// ferramenta de manutenção. Nada aqui é convertido em linha de comando —
/// apenas orienta o usuário.
/// </summary>
public sealed partial class MaintenanceConfirmationRequest : ObservableObject
{
    private string _commandText = string.Empty;
    private string? _targetLabel;
    private string? _warningNotice;

    public required string Title { get; init; }

    /// <summary>WcSymbol kind that identifies the operation (subject and intent).</summary>
    public string Symbol { get; init; } = "question";

    public required string Description { get; init; }

    public string? TargetLabel
    {
        get => DriveTargetPreview?.Invoke(SelectedDrive) ?? _targetLabel;
        init => _targetLabel = value;
    }
    internal Func<string?, string?>? DriveTargetPreview { get; init; }

    public string? SourceLabel { get; init; }

    public string? WarningNotice
    {
        get => DriveWarningPreview?.Invoke(SelectedDrive) ?? _warningNotice;
        init => _warningNotice = value;
    }
    internal Func<string?, string?>? DriveWarningPreview { get; init; }

    public required string CommandText
    {
        get => DriveCommandPreview?.Invoke(SelectedDrive) ?? _commandText;
        init => _commandText = value;
    }
    internal Func<string?, string>? DriveCommandPreview { get; init; }

    public required string Effects { get; init; }

    public required string TypicalDuration { get; init; }

    public string? WindowTitleKey { get; init; }

    public string? ConfirmLabelKey { get; init; }

    public bool RequiresElevation { get; init; }

    /// <summary>Quando verdadeiro, o diálogo oferece a lista de unidades fixas (CHKDSK).</summary>
    public bool DriveSelection { get; init; }

    public IReadOnlyList<string> DriveLetters { get; init; } = Array.Empty<string>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommandText))]
    [NotifyPropertyChangedFor(nameof(TargetLabel))]
    [NotifyPropertyChangedFor(nameof(WarningNotice))]
    private string? _selectedDrive;
}
