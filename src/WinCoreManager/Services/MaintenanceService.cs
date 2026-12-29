using WinCoreManager.Localization;
using System.Diagnostics;
using System.IO;
using WinCoreManager.Helpers;
using WinCoreManager.Models;

namespace WinCoreManager.Services;

public sealed class MaintenanceOutcome
{
    public MaintenanceToolDef Tool { get; init; } = null!;

    public MaintenanceStatus Status { get; init; }

    public int? ExitCode { get; init; }

    public long DurationMs { get; init; }

    public string Message { get; init; } = string.Empty;

    internal string? Arguments { get; set; }
    internal ProcessRunResult? Process { get; set; }

    /// <summary>
    /// Verdadeiro quando a execução terminou de forma conclusiva (saída observada, nenhum
    /// descendente conhecido ativo). Nesse caso o recibo de mudança de pacotes pode — e deve —
    /// ser liberado imediatamente, inclusive em falhas e cancelamentos.
    /// </summary>
    internal bool ExitObserved { get; set; }
}

/// <summary>
/// Executa ferramentas oficiais de manutenção do Windows a partir de uma
/// allowlist fechada: executáveis de System32 com caminho absoluto e
/// argumentos fixos. A interface nunca fornece comandos ou argumentos —
/// apenas seleciona uma definição já conhecida (e, no CHKDSK, uma letra de
/// unidade validada contra os discos fixos do sistema).
/// </summary>
public sealed class MaintenanceService
{
    public const string WmiVerifyRepositoryKey = "wmi_verifyrepository";
    public const string DismAnalyzeComponentStoreKey = "dism_analyzecomponentstore";
    public const string DismStartComponentCleanupKey = "dism_startcomponentcleanup";
    public const string DismRestoreHealthLocalKey = "dism_restorehealth_local";
    public const string WinsockResetKey = "winsock_reset";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IHistoryService _history;

    public MaintenanceService(IHistoryService history)
    {
        _history = history;
    }

    internal Task RecordNativeLaunchAsync(string name, string executable, NativeLaunchStatus status, string message) =>
        _history.AddAsync(new HistoryRecord
        {
            Type = HistoryType.Maintenance,
            Target = name,
            Details = executable,
            Status = status switch
            {
                NativeLaunchStatus.Opened => HistoryStatus.Interrupted,
                NativeLaunchStatus.Cancelled => HistoryStatus.Cancelled,
                _ => HistoryStatus.Failure,
            },
            Message = message,
        });

    internal Task RecordShellActionAsync(string name, string executable, HistoryStatus status, string message) =>
        _history.AddAsync(new HistoryRecord
        {
            Type = HistoryType.Maintenance,
            Target = name,
            Details = executable,
            Status = status,
            Message = message,
        });

    public event Action<MaintenanceStatus, string>? StatusChanged;

    public bool IsBusy { get; private set; }

    /// <summary>
    /// Ponto de extensão usado pelos testes automatizados para simular a
    /// execução (nenhum comando real de manutenção é executado nos testes).
    /// Recebe (caminho do executável, argumentos, token) e devolve o resultado.
    /// </summary>
    internal Func<string, string, CancellationToken, Task<ProcessRunResult>>? ExecutorOverride { get; set; }

    public static IReadOnlyList<MaintenanceToolDef> Tools { get; } = BuildCatalog();

    public static IReadOnlyList<string> GetFixedDriveLetters()
    {
        return DriveInfo.GetDrives()
            .Where(IsScanDrive)
            .Select(d => d.Name[0].ToString())
            .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsScanDrive(DriveInfo drive)
    {
        try
        {
            return drive.DriveType == DriveType.Fixed && drive.IsReady &&
                   drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A unidade pode desaparecer ou ficar indisponível entre a enumeração e a leitura.
            return false;
        }
    }

    public static bool IsValidDriveLetter(string? driveLetter)
    {
        if (string.IsNullOrWhiteSpace(driveLetter) || driveLetter.Length != 1 || !char.IsAsciiLetter(driveLetter[0]))
        {
            return false;
        }

        return GetFixedDriveLetters().Contains(driveLetter.ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);
    }

    public Task<MaintenanceOutcome> RunAsync(
        MaintenanceToolDef tool,
        string? driveLetter,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken) => RunAsync(tool, driveLetter, onOutputLine, cancellationToken, null);

    internal async Task<MaintenanceOutcome> RunAsync(MaintenanceToolDef tool, string? driveLetter,
        Action<string>? onOutputLine, CancellationToken cancellationToken, PackageChangeReservation? reservation,
        Action<string>? onNotice = null, Action<MaintenanceToolDef>? onAwaitingAuthorization = null,
        Action<MaintenanceToolDef>? onStarted = null, DismLocalSourceSelection? localSource = null)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (!Tools.Contains(tool))
        {
            return Rejected(tool, LocalizationService.Source("Message.TheToolIsNotInTheMaintenanceCatalog"));
        }

        if (!await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            return Busy(tool);
        }

        IsBusy = true;
        try
        {
            return await RunStepAsync(tool, driveLetter, onOutputLine, cancellationToken, reservation, onNotice,
                onAwaitingAuthorization: onAwaitingAuthorization, onStarted: onStarted, localSource: localSource).ConfigureAwait(false);
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    /// <summary>
    /// Reparo completo: DISM RestoreHealth seguido de SFC Scannow, sempre
    /// sequencial e com histórico individual.
    /// </summary>
    public Task<IReadOnlyList<MaintenanceOutcome>> RunFullRepairAsync(
        Action<string>? onOutputLine,
        CancellationToken cancellationToken) => RunFullRepairAsync(onOutputLine, cancellationToken, null);

    internal async Task<IReadOnlyList<MaintenanceOutcome>> RunFullRepairAsync(Action<string>? onOutputLine,
        CancellationToken cancellationToken, PackageChangeReservation? reservation, Action<string>? onNotice = null,
        Action<MaintenanceToolDef>? onStepStarting = null, Action<MaintenanceToolDef>? onAwaitingAuthorization = null,
        Action<MaintenanceToolDef>? onStepStarted = null)
    {
        var dism = Tools.First(t => t.Key == "dism_restorehealth");
        var sfc = Tools.First(t => t.Key == "sfc_scannow");
        if (!await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            return [Busy(dism)];
        }

        IsBusy = true;
        try
        {
            onStepStarting?.Invoke(dism);
            var dismOutcome = await RunStepAsync(dism, null, onOutputLine, cancellationToken, reservation, onNotice,
                onAwaitingAuthorization: onAwaitingAuthorization, onStarted: onStepStarted).ConfigureAwait(false);
            if (dismOutcome.Status != MaintenanceStatus.Success)
            {
                return [dismOutcome];
            }

            onStepStarting?.Invoke(sfc);
            var sfcOutcome = await RunStepAsync(sfc, null, onOutputLine, cancellationToken, reservation, onNotice,
                subsequentStep: true, onAwaitingAuthorization: onAwaitingAuthorization, onStarted: onStepStarted).ConfigureAwait(false);
            return [dismOutcome, sfcOutcome];
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    private async Task<MaintenanceOutcome> RunStepAsync(
        MaintenanceToolDef tool, string? driveLetter, Action<string>? onOutputLine, CancellationToken cancellationToken,
        PackageChangeReservation? reservation, Action<string>? onNotice, bool subsequentStep = false,
        Action<MaintenanceToolDef>? onAwaitingAuthorization = null, Action<MaintenanceToolDef>? onStarted = null,
        DismLocalSourceSelection? localSource = null)
    {
        var arguments = tool.Arguments;
        MaintenanceOutcome outcome;
        using var sourcePin = tool.Key == DismRestoreHealthLocalKey
            ? DismLocalSourceValidator.Pin(localSource, WindowsInstallationTarget.ReadCurrent()) : null;
        if (tool.Key == "chkdsk_scan" && !IsValidDriveLetter(driveLetter))
        {
            outcome = Rejected(tool, LocalizationService.Source("Message.InvalidDriveSelectAnAvailableFixedNTFSDrive"));
            outcome.ExitObserved = true; // Validation rejected the request before any process could start.
        }
        else if (tool.Key == DismRestoreHealthLocalKey &&
                 (sourcePin is null || !DismLocalSourceValidator.TryBuildRestoreHealthArguments(localSource, out arguments)))
        {
            outcome = Rejected(tool, LocalizationService.Source("Maintenance.DismLocal.InvalidSource"));
            outcome.ExitObserved = true;
        }
        else
        {
            if (tool.Key == "chkdsk_scan")
            {
                arguments = $"{driveLetter!.ToUpperInvariant()}: {arguments}";
            }

            ProcessRunResult result;
            var stepPrepared = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                reservation?.PrepareMaintenanceStep(subsequentStep);
                stepPrepared = true;
                var requiresUac = ExecutorOverride is null && tool.RequiresElevation && !IsCurrentProcessElevated();
                if (!requiresUac)
                {
                    StatusChanged?.Invoke(MaintenanceStatus.Running, tool.DisplayName);
                }
                result = await ExecuteAsync(tool, arguments, onOutputLine, onNotice, cancellationToken, reservation?.Control,
                    () => onAwaitingAuthorization?.Invoke(tool),
                    () =>
                    {
                        if (requiresUac) StatusChanged?.Invoke(MaintenanceStatus.Running, tool.DisplayName);
                        onStarted?.Invoke(tool);
                    }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                result = new ProcessRunResult { Cancelled = true, StartFailed = true, StartError = LocalizationService.Source("Message.OperationCanceledByTheUser") };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                result = new ProcessRunResult { StartFailed = reservation is null, Interrupted = reservation is not null,
                    HasExitCode = false, StartError = ex.Message };
            }

            // Fixed Windows maintenance commands have a synchronous tool-result contract.
            // A surviving observed descendant or an unverified launch overrides that result.
            var canAdvance = reservation is not null && (reservation.CanAdvance(result) ||
                !stepPrepared && result is { StartFailed: true, Cancelled: true });
            if (stepPrepared && !canAdvance && reservation is not null)
                reservation.RecordOutcome(result);
            if (canAdvance)
            {
                outcome = MapOutcome(tool, result);
                outcome.ExitObserved = true;
            }
            else
            {
                outcome = reservation is not null
                    ? new MaintenanceOutcome { Tool = tool, Status = MaintenanceStatus.Interrupted,
                        ExitCode = result.HasExitCode && !result.StartFailed ? result.ExitCode : null,
                        DurationMs = result.DurationMs, Message = LocalizationService.Source("UpdateOperation.PendingEvidence") }
                    : MapOutcome(tool, result);
            }
            outcome.Process = result;
            outcome.Arguments = arguments;
        }

        if (!await RecordHistoryAsync(tool, arguments, outcome, driveLetter).ConfigureAwait(false))
        {
            (onNotice ?? onOutputLine)?.Invoke(LocalizationService.Source("Message.CouldNotSaveTheResultToHistory"));
        }

        StatusChanged?.Invoke(outcome.Status, tool.DisplayName);
        return outcome;
    }

    private async Task<ProcessRunResult> ExecuteAsync(
        MaintenanceToolDef tool, string arguments, Action<string>? onOutputLine, Action<string>? onNotice,
        CancellationToken cancellationToken, WinGetProcessControl? control,
        Action? onAwaitingAuthorization, Action? onStarted)
    {
        if (ExecutorOverride is not null)
        {
            onStarted?.Invoke();
            var fixture = await ExecutorOverride(tool.SystemExecutable, arguments, cancellationToken).ConfigureAwait(false);
            foreach (var line in fixture.Output.Concat(fixture.Errors))
                onOutputLine?.Invoke(line);
            return fixture;
        }

        if (!File.Exists(tool.SystemExecutable))
        {
            return new ProcessRunResult
            {
                StartFailed = true,
                StartError = LocalizationService.Source("Message.TheExecutable0WasNotFoundOnThis", tool.SystemExecutable),
            };
        }

        var encoding = OutputEncoding(tool);
        if (tool.RequiresElevation && !IsCurrentProcessElevated())
        {
            var result = await ElevatedMaintenanceRunner.RunAsync(tool.SystemExecutable, arguments, encoding, onOutputLine,
                cancellationToken, control, onAwaitingAuthorization, onStarted).ConfigureAwait(false);
            foreach (var line in result.Errors)
            {
                (onNotice ?? onOutputLine)?.Invoke(line);
            }

            return result;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = tool.SystemExecutable,
            WorkingDirectory = Environment.SystemDirectory,
            Arguments = arguments,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        return await ProcessRunner.RunObservedAsync(startInfo, onOutputLine, onOutputLine, cancellationToken,
            terminateOnCancellation: tool.UserCancellable, onStarted: onStarted,
            observation: tool.UsesServicingStack ? ProcessObservationPolicy.Servicing : ProcessObservationPolicy.Maintenance, control: control,
            usePseudoConsole: UsesPseudoConsole(tool)).ConfigureAwait(false);
    }

    internal static bool UsesPseudoConsole(MaintenanceToolDef tool) =>
        tool.UserCancellable && (tool.Key.StartsWith("sfc_", StringComparison.Ordinal) ||
                                 tool.Key.StartsWith("dism_", StringComparison.Ordinal));

    internal static System.Text.Encoding OutputEncoding(MaintenanceToolDef tool) =>
        tool.Key is "sfc_scannow" or "sfc_verifyonly" ? System.Text.Encoding.Unicode : NativeMethods.OemEncoding;

    private static MaintenanceOutcome Busy(MaintenanceToolDef tool) =>
        Rejected(tool, LocalizationService.Source("Message.AMaintenanceOperationIsAlreadyRunningWaitFor"));

    private static MaintenanceOutcome Rejected(MaintenanceToolDef tool, string message) =>
        new() { Tool = tool, Status = MaintenanceStatus.Failed, Message = message };

    private static MaintenanceOutcome MapOutcome(MaintenanceToolDef tool, ProcessRunResult result)
    {
        if (result.StartFailed)
        {
            return new MaintenanceOutcome
            {
                Tool = tool,
                Status = result.Cancelled ? MaintenanceStatus.Cancelled : MaintenanceStatus.Failed,
                ExitCode = null,
                DurationMs = result.DurationMs,
                Message = result.StartError ?? LocalizationService.Source("Message.TheProcessCouldNotBeStarted"),
            };
        }

        if (result.Interrupted || !result.HasExitCode)
            return new MaintenanceOutcome
            {
                Tool = tool,
                Status = MaintenanceStatus.Interrupted,
                DurationMs = result.DurationMs,
                Message = LocalizationService.Source("Message.ExternalProcessObservationEnded"),
            };

        if (result.Cancelled)
        {
            return new MaintenanceOutcome
            {
                Tool = tool,
                Status = MaintenanceStatus.Cancelled,
                ExitCode = result.ExitCode,
                DurationMs = result.DurationMs,
                Message = LocalizationService.Source("Message.OperationCanceledByTheUser"),
            };
        }

        if (result.ExitCode == 0 || (tool.Key == "chkdsk_scan" && result.ExitCode is 1 or 2))
        {
            return new MaintenanceOutcome
            {
                Tool = tool,
                Status = MaintenanceStatus.Success,
                ExitCode = result.ExitCode,
                DurationMs = result.DurationMs,
                Message = result.ExitCode switch
                {
                    1 => LocalizationService.Source("Message.CHKDSKFoundAndRepairedErrors"),
                    2 => LocalizationService.Source("Message.CHKDSKReviewCleanupOutput"),
                    _ => LocalizationService.Source("Message.OperationCompletedSuccessfully"),
                },
            };
        }

        return new MaintenanceOutcome
        {
            Tool = tool,
            Status = MaintenanceStatus.Failed,
            ExitCode = result.ExitCode,
            DurationMs = result.DurationMs,
            Message = LocalizationService.Source("Message.TheToolReturnedCode00x1X", result.ExitCode, unchecked((uint)result.ExitCode)),
        };
    }

    private async Task<bool> RecordHistoryAsync(MaintenanceToolDef tool, string arguments, MaintenanceOutcome outcome, string? driveLetter)
    {
        try
        {
            await _history.AddAsync(new HistoryRecord
            {
                Type = HistoryType.Maintenance,
                Target = tool.DisplayName,
                Details = driveLetter is null ? $"{tool.ExecutableName} {arguments}" :
                    LocalizationService.Source("Message.MaintenanceCommandForDrive", $"{tool.ExecutableName} {arguments}", driveLetter.ToUpperInvariant()),
                Status = outcome.Status switch
                {
                    MaintenanceStatus.Success => HistoryStatus.Success,
                    MaintenanceStatus.Cancelled => HistoryStatus.Cancelled,
                    MaintenanceStatus.Interrupted => HistoryStatus.Interrupted,
                    _ => HistoryStatus.Failure,
                },
                ExitCode = outcome.ExitCode,
                Message = outcome.Message,
                DurationMs = outcome.DurationMs,
            }).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsCurrentProcessElevated() => WindowsSessionCapabilities.IsAdministrator;

    private static IReadOnlyList<MaintenanceToolDef> BuildCatalog()
    {
        var systemDirectory = Environment.SystemDirectory;
        string Exe(string name) => Path.Combine(systemDirectory, name);
        string Wbem(string name) => Path.Combine(systemDirectory, "wbem", name);

        return new List<MaintenanceToolDef>
        {
            new(
                "sfc_verifyonly",
                "SFC VerifyOnly",
                Exe("sfc.exe"),
                "/verifyonly",
                true,
                LocalizationService.Source("Message.ChecksTheIntegrityOfAllProtectedSystemFiles"),
                LocalizationService.Source("Message.ReadOnlyTheFullReportIsInWINDIR"),
                LocalizationService.Source("Message.10To30Minutes")),
            new(
                "sfc_scannow",
                "SFC Scannow",
                Exe("sfc.exe"),
                "/scannow",
                true,
                LocalizationService.Source("Message.ChecksForCorruptedSystemFilesAndRepairsThem"),
                LocalizationService.Source("Message.MayReplaceCorruptedSystemFilesWindowsMayAsk"),
                LocalizationService.Source("Message.10To30Minutes")),
            new(
                "dism_checkhealth",
                "DISM CheckHealth",
                Exe("Dism.exe"),
                "/Online /Cleanup-Image /CheckHealth",
                true,
                LocalizationService.Source("Message.QuicklyChecksWhetherTheWindowsComponentStoreHas"),
                LocalizationService.Source("Message.QuickReadOnlyCheck"),
                LocalizationService.Source("Message.AFewSeconds")),
            new(
                "dism_scanhealth",
                "DISM ScanHealth",
                Exe("Dism.exe"),
                "/Online /Cleanup-Image /ScanHealth",
                true,
                LocalizationService.Source("Message.ScansTheWindowsImageForCorruption"),
                LocalizationService.Source("Message.ReadOnlyScanThisCanTakeAWhile"),
                LocalizationService.Source("Message.10To20Minutes")),
            new(
                DismAnalyzeComponentStoreKey,
                "DISM AnalyzeComponentStore",
                Exe("Dism.exe"),
                "/Online /Cleanup-Image /AnalyzeComponentStore",
                true,
                LocalizationService.Source("Maintenance.DismAnalyze.Description"),
                LocalizationService.Source("Maintenance.DismAnalyze.Effects"),
                LocalizationService.Source("Maintenance.DismAnalyze.Duration")),
            new(
                "dism_restorehealth",
                "DISM RestoreHealth",
                Exe("Dism.exe"),
                "/Online /Cleanup-Image /RestoreHealth",
                true,
                LocalizationService.Source("Message.RepairsTheWindowsComponentStoreDownloadingHealthyComponents"),
                LocalizationService.Source("Message.ReplacesWindowsImageComponentsItMayConnectTo"),
                LocalizationService.Source("Message.15To40Minutes")),
            new(
                DismRestoreHealthLocalKey,
                LocalizationService.Source("Maintenance.DismLocal.Title"),
                Exe("Dism.exe"),
                "/Online /Cleanup-Image /RestoreHealth",
                true,
                LocalizationService.Source("Maintenance.DismLocal.Description"),
                LocalizationService.Source("Maintenance.DismLocal.Effects"),
                LocalizationService.Source("Message.15To40Minutes")),
            new(
                DismStartComponentCleanupKey,
                "DISM StartComponentCleanup",
                Exe("Dism.exe"),
                "/Online /Cleanup-Image /StartComponentCleanup",
                true,
                LocalizationService.Source("Maintenance.DismCleanup.Description"),
                LocalizationService.Source("Maintenance.DismCleanup.Effects"),
                LocalizationService.Source("Maintenance.DismCleanup.Duration")),
            new(
                "chkdsk_scan",
                "CHKDSK /scan",
                Exe("chkdsk.exe"),
                "/scan",
                true,
                LocalizationService.Source("Message.ChecksTheFileSystemOnAFixedNTFS"),
                LocalizationService.Source("Message.CHKDSKMayFixErrorsDuringTheOnlineScan"),
                LocalizationService.Source("Message.MinutesToHoursDependingOnDriveSize")),
            new(
                "flushdns",
                "Flush DNS",
                Exe("ipconfig.exe"),
                "/flushdns",
                true,
                LocalizationService.Source("Message.ClearsTheWindowsDNSResolverCache"),
                LocalizationService.Source("Message.ClearsTheLocalDNSCacheWithoutRemovingUser"),
                LocalizationService.Source("Message.Seconds")),
            new(
                WinsockResetKey,
                LocalizationService.Source("Maintenance.Winsock.Title"),
                Exe("netsh.exe"),
                "winsock reset",
                true,
                LocalizationService.Source("Maintenance.Winsock.Description"),
                LocalizationService.Source("Maintenance.Winsock.Effects"),
                LocalizationService.Source("Message.Seconds")),
            new(
                WmiVerifyRepositoryKey,
                LocalizationService.Source("Maintenance.WmiReport.Title"),
                Wbem("winmgmt.exe"),
                "/verifyrepository",
                true,
                LocalizationService.Source("Maintenance.WmiReport.Description"),
                LocalizationService.Source("Maintenance.WmiReport.Effects"),
                LocalizationService.Source("Maintenance.WmiReport.Duration")),
        }.AsReadOnly();
    }
}
