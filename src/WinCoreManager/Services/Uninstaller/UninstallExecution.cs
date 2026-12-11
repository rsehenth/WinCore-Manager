/*
 * Adaptado de Bulk Crap Uninstaller (source/UninstallTools/Uninstaller/UninstallManager.cs)
 * Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/) — Apache License Version 2.0
 * http://www.apache.org/licenses/LICENSE-2.0
 * Alterações: execução direta do executável validado. HKLM solicita UAC no modo padrão
 * e usa o token atual no modo administrador; instalações por usuário executam na mesma
 * sessão (como no BCU), com o binário fixado por digest no consentimento e reverificado
 * no lançamento. O WinCore supervisiona o handle retornado pelo Windows. Cancelamento
 * NUNCA encerra um desinstalador ativo (aguarda a saída natural); mapeamento de códigos MSI;
 * lote estritamente sequencial com resultados preservados e histórico integrado.
 */

using WinCoreManager.Localization;

using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>Executa um plano de desinstalação aprovado pelo usuário.</summary>
public interface IUninstallExecutor
{
    Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken);
}

/// <summary>Entrada recusada no pré-consentimento, com o plano afetado e o motivo exato.</summary>
internal sealed record ConsentRefusal(UninstallPlan Plan, string Reason);

/// <summary>Executor real: inicia o desinstalador oficial e aguarda a saída natural.</summary>
public sealed class ProcessUninstallExecutor : IUninstallExecutor
{
    private readonly Func<UninstallPlan, bool> _matchesRegistration;
    private readonly Func<ProcessStartInfo, Process?> _startElevated;
    private readonly Func<InstalledProgram, bool?> _entryExists;
    private readonly (string Image, bool IsPrivileged)? _fixture;

    public ProcessUninstallExecutor() : this(MachineUninstallPolicy.MatchesRegistration,
        Process.Start, MachineUninstallPolicy.EntryExists) { }

    internal ProcessUninstallExecutor(Func<UninstallPlan, bool> matchesRegistration,
        Func<ProcessStartInfo, Process?> startElevated, Func<InstalledProgram, bool?> entryExists)
    {
        _matchesRegistration = matchesRegistration;
        _startElevated = startElevated;
        _entryExists = entryExists;
    }

    internal ProcessUninstallExecutor(string fixtureImage, string fixtureArguments, bool isPrivileged,
        Func<UninstallPlan, bool> matchesRegistration, Action<ProcessStartInfo> requestElevation,
        Func<InstalledProgram, bool?> entryExists)
        : this(matchesRegistration, request =>
        {
            requestElevation(request);
            return Process.Start(new ProcessStartInfo(fixtureImage, fixtureArguments)
            {
                UseShellExecute = true,
                Verb = "open",
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(fixtureImage)!,
            });
        }, entryExists)
    {
        _fixture = (fixtureImage, isPrivileged);
    }

    public Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
        ExecuteAsync(plan, onOutputLine, cancellationToken, null);

    internal async Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine,
        CancellationToken cancellationToken, PackageChangeReservation? reservation, Action<string>? onTechnicalOutput = null,
        Action<UninstallProgressStage>? onStage = null)
    {
        var machine = MachineUninstallPolicy.IsMachine(plan.Program);
        var policy = ProgramClassifier.Evaluate(plan.Program).Policy;
        var planner = new UninstallPlanner();
        if (!plan.IsExecutable || policy == RemovalPolicy.Blocked
            || (policy == RemovalPolicy.RequiresReview && !plan.ReviewConfirmed)
            || (NeedsImageConsent(plan) && (!plan.PreparedForConsent || !plan.ConsentGranted))
            || (!Matches(planner.CreatePlan(plan.Program, silentPreferred: false), plan)
                && (!plan.Program.HasQuietUninstall || !Matches(planner.CreatePlan(plan.Program, silentPreferred: true), plan))))
        {
            return new UninstallExecutionResult
            {
                Program = plan.Program,
                Outcome = UninstallOutcome.NotExecutable,
                Message = plan.NotExecutableReason ?? LocalizationService.Source("Message.UninstallIsUnsupportedForThisEntry"),
            };
        }

        if (GetLaunchRestriction(plan) is { } restriction)
            return Unavailable(plan, restriction);

        if (plan.Method == UninstallMethod.CurrentUserAppx)
        {
            if (!plan.ConsentGranted || reservation is null) return Unavailable(plan, LocalizationService.Source("Message.ReviewRequired"));
            return await ExecuteAppxAsync(plan, onOutputLine, cancellationToken, reservation, onStage).ConfigureAwait(false);
        }

        var needsUac = machine && !IsPrivilegedSession;
        var needsStandardToken = !machine && IsPrivilegedSession && _fixture is null;
        var startInfo = new ProcessStartInfo
        {
            FileName = plan.ExecutablePath,
            Arguments = plan.Arguments,
            UseShellExecute = needsUac,
            Verb = needsUac ? "runas" : string.Empty,
            WorkingDirectory = Path.GetDirectoryName(plan.ExecutablePath) ?? Environment.SystemDirectory,
        };

        ProcessRunResult result;
        var launched = false;
        WinGetProcessControl? control = null;
        using var directoryPins = new WindowsStartupFileMove.DirectoryPins();
        try
        {
            directoryPins.Pin(startInfo.WorkingDirectory);
            using var executable = WindowsStartupFileMove.OpenVerifiedFileForRead(startInfo.FileName);
            if (plan.OptionalWin32 && (!plan.ConsentGranted || !OptionalWindowsApps.IsOneDrive(plan.Program)
                || StartupSignature.VerifiedPublisher(startInfo.FileName) != "Microsoft Corporation"))
                return Unavailable(plan, LocalizationService.Source("Optional.Win32Unverified"));
            if (RequiresProtectedImage(plan) && !MachineUninstallPolicy.IsProtectedUninstallImage(startInfo.FileName))
                return Unavailable(plan, LocalizationService.Source("Uninstaller.UnprotectedImage"));
            if (NeedsImageConsent(plan) && (plan.ApprovedImage is null ||
                MachineUninstallPolicy.ReadImage(executable, startInfo.FileName) != plan.ApprovedImage))
                return Unavailable(plan, LocalizationService.Source("Message.Uninstaller.ImageChanged"));
            if (_fixture is null && !_matchesRegistration(plan))
                return Unavailable(plan, LocalizationService.Source("Message.Uninstaller.UntrustedMachineCommand"));

            void OnStarted()
            {
                launched = true;
                executable.Dispose();
                directoryPins.Dispose();
                onStage?.Invoke(UninstallProgressStage.Running);
                onOutputLine?.Invoke(LocalizationService.Source("Message.Uninstaller.Running", plan.Program.Name));
            }

            control = reservation?.Control ?? new WinGetProcessControl();
            cancellationToken.ThrowIfCancellationRequested();
            reservation?.MarkUninstallLaunchPending(plan.Program.Name);
            if (machine || needsStandardToken)
            {
                if (needsUac)
                {
                    onStage?.Invoke(UninstallProgressStage.AwaitingUac);
                    onOutputLine?.Invoke(LocalizationService.Source("Message.Uninstaller.AwaitingUac", plan.Program.Name));
                }
                result = await LaunchObservedAsync(startInfo, plan, OnStarted, control, cancellationToken,
                    needsStandardToken, () => onStage?.Invoke(UninstallProgressStage.WaitingDelegated)).ConfigureAwait(false);
            }
            else
                result = await ProcessRunner.RunObservedAsync(startInfo, onTechnicalOutput ?? onOutputLine,
                    onTechnicalOutput ?? onOutputLine, cancellationToken,
                    terminateOnCancellation: false, observation: ProcessObservationPolicy.Uninstall,
                    onStarted: OnStarted, control: control,
                    onDelegatedWait: () => onStage?.Invoke(UninstallProgressStage.WaitingDelegated)).ConfigureAwait(false);
        }
        catch (Exception ex) when (MachineUninstallPolicy.IsValidationError(ex) || ex is InvalidOperationException)
        {
            DiagnosticTrace.Operation("uninstall.launch", ex, launched ? "process may remain" : "nothing started");
            result = new ProcessRunResult { StartFailed = !launched, Interrupted = launched, HasExitCode = false,
                StartError = ex.Message, StartErrorCode = (ex as System.ComponentModel.Win32Exception)?.NativeErrorCode };
        }

        if (result.StartFailed)
        {
            var refused = result.StartErrorCode == 1223;
            return new UninstallExecutionResult
            {
                Program = plan.Program,
                Outcome = refused || result.Cancelled ? UninstallOutcome.Cancelled : UninstallOutcome.Failure,
                DurationMs = result.DurationMs,
                Message = result.StartErrorCode == 740
                    ? LocalizationService.Source("Message.Safety.PrivilegedUninstallUnavailable")
                    : refused ? LocalizationService.Source("Message.AdministratorApprovalWasCanceled")
                    : LocalizationService.Source("Message.CouldNotStartTheUninstaller0", result.StartError),
            };
        }

        var outcomePersisted = reservation?.RecordUninstallOutcome(result) ?? true;
        if (!outcomePersisted || result.Interrupted || !result.HasExitCode || !result.Observation.IsConclusive ||
            reservation is not null && !reservation.CanAdvance(result))
            return new UninstallExecutionResult
            {
                Program = plan.Program,
                Outcome = UninstallOutcome.Interrupted,
                DurationMs = result.DurationMs,
                ExitCode = result.HasExitCode ? result.ExitCode : null,
                Message = result.HasExitCode && WingetExitCodes.RequiresReboot(result.ExitCode)
                    ? DescribeExit(result.ExitCode, plan.Method).Item2
                    : LocalizationService.Source("UpdateOperation.PendingEvidence"),
            };

        var (outcome, message) = DescribeExit(result.ExitCode, plan.Method);
        if (outcome is UninstallOutcome.Success or UninstallOutcome.SuccessRebootRequired)
        {
            onStage?.Invoke(UninstallProgressStage.ConfirmingResult);
            bool? stillInstalled;
            try { stillInstalled = _entryExists(plan.Program); }
            catch (Exception ex) when (MachineUninstallPolicy.IsValidationError(ex)) { stillInstalled = null; }
            (outcome, message) = stillInstalled switch
            {
                true when outcome == UninstallOutcome.SuccessRebootRequired =>
                    (UninstallOutcome.Interrupted, LocalizationService.Source("Uninstaller.RebootPending")),
                true => (UninstallOutcome.Failure, LocalizationService.Source("Message.Uninstaller.StillListed", plan.Program.Name)),
                false => (outcome, message),
                null => (UninstallOutcome.Interrupted, outcome == UninstallOutcome.SuccessRebootRequired
                    ? LocalizationService.Source("Uninstaller.RebootPending")
                    : LocalizationService.Source("Message.Uninstaller.InventoryUnverified", plan.Program.Name)),
            };
        }
        return new UninstallExecutionResult
        {
            Program = plan.Program,
            Outcome = outcome,
            ExitCode = result.ExitCode,
            DurationMs = result.DurationMs,
            Message = message,
        };
    }

    private static async Task<UninstallExecutionResult> ExecuteAppxAsync(UninstallPlan plan, Action<string>? onOutput,
        CancellationToken token, PackageChangeReservation reservation, Action<UninstallProgressStage>? onStage = null)
    {
        token.ThrowIfCancellationRequested();
        var start = OfficialAppx.Removal(plan.Program, plan.AppxScope, plan.ApprovedAppxTargets);
        reservation.MarkUninstallLaunchPending(plan.Program.Name);
        var run = await ProcessRunner.RunObservedAsync(start, null, null, token,
            terminateOnCancellation: false, observation: ProcessObservationPolicy.Uninstall,
            onStarted: () =>
            {
                onStage?.Invoke(UninstallProgressStage.Running);
                onOutput?.Invoke(LocalizationService.Source("Message.Uninstaller.Running", plan.Program.Name));
            },
            control: reservation.Control,
            onDelegatedWait: () => onStage?.Invoke(UninstallProgressStage.WaitingDelegated)).ConfigureAwait(false);
        var persisted = reservation.RecordUninstallOutcome(run);
        var exit = run.HasExitCode ? run.ExitCode : -1;
        var outcome = run.StartFailed && persisted ? (run.Cancelled ? UninstallOutcome.Cancelled : UninstallOutcome.Failure)
            : !persisted || run.Interrupted || !run.Observation.IsConclusive ||
                !reservation.CanAdvance(run) ? UninstallOutcome.Interrupted
            : exit switch
            {
                0 => UninstallOutcome.Success,
                10 or 22 or 23 or 25 or 26 => UninstallOutcome.NotExecutable,
                20 or 27 or 29 => UninstallOutcome.Failure,
                31 => UninstallOutcome.Cancelled,
                _ => UninstallOutcome.Interrupted,
            };
        var status = outcome == UninstallOutcome.Interrupted ? "Unverified" : run.StartFailed
            ? (run.Cancelled ? "Cancelled" : run.StartErrorCode == 5 ? "Permission" : "Failed")
            : exit switch
            {
                0 => "Removed",
                10 => "Changed",
                22 => "Protected",
                23 => "Permission",
                25 => "Missing",
                26 => "Dependency",
                27 => "Partial",
                29 => "Inventory",
                31 => "Cancelled",
                _ => "Failed",
            };
        var details = string.Join(Environment.NewLine, new[] { run.StartError }.Concat(run.Errors.Take(8))
            .Where(line => !string.IsNullOrWhiteSpace(line)));
        return new()
        {
            Program = plan.Program,
            Outcome = outcome,
            ExitCode = run.HasExitCode && !run.StartFailed ? exit : null,
            DurationMs = run.DurationMs,
            Message = LocalizationService.Source($"Functional.AppxResult.{status}"),
            TechnicalDetails = $"{LocalizationService.Source($"Functional.AppxScope.{plan.AppxScope}")} {details[..Math.Min(details.Length, 3000)]}".TrimEnd(),
        };
    }

    private bool IsPrivilegedSession => _fixture?.IsPrivileged ?? WindowsSessionCapabilities.IsAdministrator;

    internal string? GetLaunchRestriction(UninstallPlan plan)
    {
        // The fixture substitutes its image for machine MSI and uses only that image for executable plans.
        if (_fixture is { } fixture &&
            !(plan.Method == UninstallMethod.Executable && plan.ExecutablePath == fixture.Image ||
              plan.Method == UninstallMethod.Msi && MachineUninstallPolicy.IsMachine(plan.Program)))
            return LocalizationService.Source("Message.UninstallIsUnsupportedForThisEntry");
        if (plan.Method == UninstallMethod.CurrentUserAppx)
            return plan.AppxScope != WindowsAppScope.CurrentUser && !IsPrivilegedSession
                ? LocalizationService.Source("Functional.AppxResult.Permission") : null;
        var machine = MachineUninstallPolicy.IsMachine(plan.Program);
        if (_fixture is not null && !machine) return null;
        if (_fixture is null && !machine && IsPrivilegedSession && !WindowsSessionCapabilities.CanUseDesktopUser())
            return LocalizationService.Source("Uninstaller.StandardUserUnavailable");
        try
        {
            // A seleção aplica a mesma política do pré-consentimento: a imagem protegida é
            // avaliada aqui, e não apenas no consentimento, para que a elegibilidade exibida
            // e a execução jamais divirjam sobre as mesmas ACLs.
            if (_matchesRegistration(plan))
            {
                if (RequiresProtectedImage(plan) && !MachineUninstallPolicy.IsProtectedUninstallImage(plan.ExecutablePath))
                    return LocalizationService.Source("Uninstaller.UnprotectedImage");
                return null;
            }
        }
        catch (Exception ex) when (MachineUninstallPolicy.IsValidationError(ex)) { }
        return LocalizationService.Source(plan.Method == UninstallMethod.Msi ? "Uninstaller.MsiContextUnverified"
            : "Message.Uninstaller.UntrustedMachineCommand");
    }

    internal static bool IsMachineExecutable(UninstallPlan plan) => plan.Method == UninstallMethod.Executable
        && MachineUninstallPolicy.IsMachine(plan.Program);

    private bool NeedsImageConsent(UninstallPlan plan) => plan.Method is UninstallMethod.Executable or UninstallMethod.Msi &&
        (_fixture is null || MachineUninstallPolicy.IsMachine(plan.Program));

    private bool RequiresProtectedImage(UninstallPlan plan) =>
        _fixture is null && (plan.Method == UninstallMethod.Msi || IsMachineExecutable(plan));

    internal string? PrepareForConsent(UninstallPlan plan)
    {
        if (GetLaunchRestriction(plan) is { } restriction) return restriction;
        if (!NeedsImageConsent(plan)) return null;
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(Path.GetDirectoryName(plan.ExecutablePath)!);
            using var executable = WindowsStartupFileMove.OpenVerifiedFileForRead(plan.ExecutablePath);
            if (RequiresProtectedImage(plan) && !MachineUninstallPolicy.IsProtectedUninstallImage(plan.ExecutablePath))
                return LocalizationService.Source("Uninstaller.UnprotectedImage");
            plan.ApprovedImage = MachineUninstallPolicy.ReadImage(executable, plan.ExecutablePath);
            if (plan.ApprovedImage is null) return LocalizationService.Source("Message.Uninstaller.UntrustedMachineCommand");
            plan.PreparedForConsent = true;
            return null;
        }
        catch (Exception ex) when (MachineUninstallPolicy.IsValidationError(ex))
        {
            return LocalizationService.Source("Message.Uninstaller.UntrustedMachineCommand");
        }
    }

    private async Task<ProcessRunResult> LaunchObservedAsync(ProcessStartInfo startInfo, UninstallPlan plan, Action onStarted,
        WinGetProcessControl control, CancellationToken token, bool standardToken, Action? onDelegatedWait = null)
    {
        var clock = Stopwatch.StartNew();
        Process? started;
        try
        {
            // UAC can keep ShellExecuteEx pending. Keep the pins and reservation until
            // Windows answers, since abandoning this call could allow a late launch.
            started = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!_matchesRegistration(plan))
                    throw new IOException(LocalizationService.Source("Message.Uninstaller.UntrustedMachineCommand"));
                if (RequiresProtectedImage(plan) && !MachineUninstallPolicy.IsProtectedUninstallImage(startInfo.FileName))
                    throw new IOException(LocalizationService.Source("Uninstaller.UnprotectedImage"));
                token.ThrowIfCancellationRequested();
                return standardToken
                    ? WindowsSessionCapabilities.LaunchStandardProcess(startInfo.FileName, startInfo.Arguments, startInfo.WorkingDirectory)
                    : _startElevated(startInfo);
            }).ConfigureAwait(false);
        }
        catch (Win32Exception ex)
        {
            return new ProcessRunResult { StartFailed = true, HasExitCode = false, StartErrorCode = ex.NativeErrorCode,
                StartError = ex.Message, DurationMs = clock.ElapsedMilliseconds };
        }

        if (started is null)
            return new ProcessRunResult { Interrupted = true, HasExitCode = false, DurationMs = clock.ElapsedMilliseconds };
        using var process = started;
        onStarted();
        control.CaptureRoot(process);
        var observed = await ProcessRunner.ObserveExitAsync(process, ProcessObservationPolicy.Uninstall, token,
            control: control, settleInstallerWork: true, onDelegatedWait: onDelegatedWait).ConfigureAwait(false);
        return new ProcessRunResult
        {
            ExitCode = observed.Exited ? process.ExitCode : -1,
            HasExitCode = observed.Exited,
            Interrupted = !observed.Exited || control.RootIdentity is null || observed.DelegateActive ||
                WinGetNative.WindowsInstallerBusy(),
            Observation = new(observed.Exited ? ControlledProcessState.Exited : ControlledProcessState.Active,
                observed.DelegateActive ? DelegatedProcessState.KnownActive : DelegatedProcessState.Possible),
            DurationMs = clock.ElapsedMilliseconds,
        };
    }

    private static UninstallExecutionResult Unavailable(UninstallPlan plan, string reason) => new()
    {
        Program = plan.Program,
        Outcome = UninstallOutcome.NotExecutable,
        Message = reason,
    };

    private static bool Matches(UninstallPlan validated, UninstallPlan requested) =>
        validated.IsExecutable && validated.Method == requested.Method
        && string.Equals(validated.ExecutablePath, requested.ExecutablePath, StringComparison.OrdinalIgnoreCase)
        && string.Equals(validated.Arguments, requested.Arguments, StringComparison.Ordinal);

    private static (UninstallOutcome, string) DescribeExit(int exitCode, UninstallMethod method)
    {
        // Códigos MSI (winerror.h / msi.h) também usados por instaladores em cadeia.
        return exitCode switch
        {
            0 => (UninstallOutcome.Success, LocalizationService.Source("Message.Complete")),
            3010 => (UninstallOutcome.SuccessRebootRequired, LocalizationService.Source("Message.CompleteRestartingWindowsIsRecommended")),
            1641 => (UninstallOutcome.SuccessRebootRequired, LocalizationService.Source("Message.CompleteTheInstallerRequestedARestart")),
            1602 or 1223 => (UninstallOutcome.Cancelled, LocalizationService.Source("Message.TheUserCanceledTheUninstallInTheInstaller")),
            1605 => (UninstallOutcome.Failure, LocalizationService.Source("Message.WindowsInstallerCouldNotFindTheRegisteredProduct")),
            1618 => (UninstallOutcome.Failure, LocalizationService.Source("Message.AnotherWindowsInstallerOperationIsInProgressTry")),
            1622 => (UninstallOutcome.Failure, LocalizationService.Source("Message.CouldNotOpenTheInstallationLog")),
            1638 => (UninstallOutcome.Failure, LocalizationService.Source("Message.AnotherVersionOfThisProductIsAlreadyInstalled")),
            _ => (UninstallOutcome.Failure, method == UninstallMethod.Msi
                ? LocalizationService.Source("Message.MsiexecReturnedCode0", exitCode)
                : LocalizationService.Source("Message.TheUninstallerReturnedCode0", exitCode)),
        };
    }
}

/// <summary>Executor simulado: não inicia nenhum processo. Para testes e homologação controlada.</summary>
public sealed class SimulatedUninstallExecutor : IUninstallExecutor
{
    public Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onOutputLine?.Invoke($"[Simulado] {plan.DescribeCommand()}");
        return Task.FromResult(new UninstallExecutionResult
        {
            Program = plan.Program,
            Outcome = UninstallOutcome.Success,
            ExitCode = 0,
            Message = LocalizationService.Source("Message.SimulatedUninstallNoProcessWasStarted"),
        });
    }
}

/// <summary>
/// Desinstalação em lote: estritamente sequencial, erros tratados por programa,
/// resultados anteriores preservados e próximas operações canceladas sob demanda.
/// Nenhum desinstalador ativo é forçado a encerrar.
/// </summary>
public sealed class UninstallBatchRunner(IUninstallPlanner planner, IUninstallExecutor executor, IHistoryService history)
{
    internal string? GetLaunchRestriction(UninstallPlan plan) =>
        executor is ProcessUninstallExecutor process ? process.GetLaunchRestriction(plan) : null;

    internal Task<List<ConsentRefusal>> CheckConsentPlansAsync(IReadOnlyList<UninstallPlan> plans)
    {
        List<ConsentRefusal> CheckPlans() => plans
            .Select(plan => (Plan: plan, Reason: plan.IsExecutable
                ? (executor as ProcessUninstallExecutor)?.PrepareForConsent(plan)
                : plan.NotExecutableReason ?? LocalizationService.Source("Message.Unsupported")))
            .Where(entry => entry.Reason is not null)
            .Select(entry => new ConsentRefusal(entry.Plan, entry.Reason!))
            .ToList();

        return executor is ProcessUninstallExecutor ? Task.Run(CheckPlans) : Task.FromResult(CheckPlans());
    }

    public Task<UninstallBatchReport> RunAsync(
        IReadOnlyList<InstalledProgram> programs,
        Action<string>? onLog = null,
        Action<UninstallExecutionResult>? onItemCompleted = null,
        CancellationToken cancellationToken = default,
        bool reviewConfirmed = false) =>
        RunAsync(programs, onLog, onItemCompleted, cancellationToken, reviewConfirmed, null);

    internal async Task<UninstallBatchReport> RunAsync(IReadOnlyList<InstalledProgram> programs, Action<string>? onLog,
        Action<UninstallExecutionResult>? onItemCompleted, CancellationToken cancellationToken, bool reviewConfirmed,
        PackageChangeReservation? reservation, IReadOnlyList<UninstallPlan>? confirmedPlans = null,
        Action<InstalledProgram>? onItemStarted = null, Action<string>? onTechnicalOutput = null,
        Action<UninstallProgressUpdate>? onProgress = null, IReadOnlyDictionary<InstalledProgram, Guid>? residueSnapshots = null)
    {
        var results = new List<UninstallExecutionResult>(programs.Count);
        var cancelledByUser = false;

        for (var i = 0; i < programs.Count; i++)
        {
            var program = programs[i];
            if (cancellationToken.IsCancellationRequested)
            {
                cancelledByUser = true;
                break;
            }

            var itemIndex = i + 1;
            UninstallExecutionResult result;
            onItemStarted?.Invoke(program);
            onProgress?.Invoke(new UninstallProgressUpdate(program, itemIndex, programs.Count, UninstallProgressStage.Starting));
            try
            {
                // Revalidação da política com o inventário atual — a interface não pode contornar.
                var classification = ProgramClassifier.Evaluate(program);
                if (classification.Policy == RemovalPolicy.Blocked)
                {
                    result = new UninstallExecutionResult
                    {
                        Program = program,
                        Outcome = UninstallOutcome.NotExecutable,
                        Message = LocalizationService.Source("Message.BlockedByProtectionPolicy")
                            + $"({ProgramClassificationLabels.Category(classification.Category)}): "
                            + string.Join(" ", classification.Reasons),
                    };
                }
                else if (classification.Policy == RemovalPolicy.RequiresReview && (programs.Count > 1 || !reviewConfirmed))
                {
                    result = new UninstallExecutionResult
                    {
                        Program = program,
                        Outcome = UninstallOutcome.NotExecutable,
                        Message = programs.Count > 1
                            ? LocalizationService.Source("Message.ProtectedItemThatRequiresReviewUninstallItIndividually")
                            : LocalizationService.Source("Message.ReviewRequired"),
                    };
                }
                else
                {
                    var plan = confirmedPlans?[results.Count] ?? planner.CreatePlan(program, silentPreferred: false);
                    if (!ReferenceEquals(plan.Program, program) || !plan.IsExecutable)
                    {
                        result = new UninstallExecutionResult
                        {
                            Program = program,
                            Outcome = UninstallOutcome.NotExecutable,
                            Message = plan.NotExecutableReason ?? LocalizationService.Source("Message.UninstallIsUnsupportedForThisEntry"),
                        };
                    }
                    else
                    {
                        plan.ReviewConfirmed = classification.Policy == RemovalPolicy.RequiresReview && reviewConfirmed;
                        onLog?.Invoke(LocalizationService.Source("Message.Uninstalling0", program.Name));
                        result = executor is ProcessUninstallExecutor processExecutor
                            ? await processExecutor.ExecuteAsync(plan, onLog, cancellationToken, reservation, onTechnicalOutput,
                                stage => onProgress?.Invoke(new UninstallProgressUpdate(program, itemIndex, programs.Count, stage))).ConfigureAwait(true)
                            : await executor.ExecuteAsync(plan, onTechnicalOutput ?? onLog, cancellationToken).ConfigureAwait(true);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelledByUser = true;
                result = new UninstallExecutionResult
                {
                    Program = program,
                    Outcome = UninstallOutcome.Cancelled,
                    Message = LocalizationService.Source("Message.TheUserCanceledBeforeCompletion"),
                };
            }

            results.Add(result);
            var loc = LocalizationService.Current;
            var message = PresentationText.Translate(result.Message, loc.Culture);
            onLog?.Invoke($"'{program.Name}': {loc[result.OutcomeLabelKey]}. {message}".TrimEnd());
            onItemCompleted?.Invoke(result);
            Guid? snapshotId = residueSnapshots?.TryGetValue(program, out var id) == true ? id : null;
            await RecordHistoryAsync(result, snapshotId).ConfigureAwait(true);

            if (result.Outcome == UninstallOutcome.Interrupted) break;
            if (result.Outcome is UninstallOutcome.Cancelled)
            {
                cancelledByUser = true;
                break;
            }
        }

        var appxBatch = confirmedPlans?.All(plan => plan.Method == UninstallMethod.CurrentUserAppx) == true;
        if (cancelledByUser || appxBatch && results.LastOrDefault()?.Outcome == UninstallOutcome.Interrupted)
        {
            foreach (var remaining in programs.Skip(results.Count))
            {
                var skipped = new UninstallExecutionResult
                {
                    Program = remaining,
                    Outcome = UninstallOutcome.Cancelled,
                    Message = LocalizationService.Source(cancelledByUser ? "Message.SkippedBecauseTheUserCanceledTheRemainingOperations"
                        : "Functional.AppxResult.Skipped"),
                };
                results.Add(skipped);
                onItemCompleted?.Invoke(skipped);
                if (appxBatch) await RecordHistoryAsync(skipped).ConfigureAwait(true);
            }
        }

        return new UninstallBatchReport
        {
            Results = results,
            SuccessCount = results.Count(r => r.Outcome is UninstallOutcome.Success or UninstallOutcome.SuccessRebootRequired),
            FailureCount = results.Count(r => r.Outcome == UninstallOutcome.Failure),
            CancelledCount = results.Count(r => r.Outcome == UninstallOutcome.Cancelled),
            NotExecutableCount = results.Count(r => r.Outcome == UninstallOutcome.NotExecutable),
            WasCancelledByUser = cancelledByUser,
        };
    }

    private async Task RecordHistoryAsync(UninstallExecutionResult result, Guid? snapshotId = null)
    {
        try
        {
            await history.AddAsync(new HistoryRecord
            {
                Timestamp = DateTimeOffset.Now,
                Type = HistoryType.Uninstall,
                ResidueSnapshotId = snapshotId,
                Target = result.Program.Name,
                Details = $"{result.Program.KindLabel} · {result.Program.Origin}" +
                    (result.TechnicalDetails is { Length: > 0 } details ? $" · {details}" : ""),
                Status = result.Outcome switch
                {
                    UninstallOutcome.Success or UninstallOutcome.SuccessRebootRequired => HistoryStatus.Success,
                    UninstallOutcome.Failure => HistoryStatus.Failure,
                    UninstallOutcome.NotExecutable => HistoryStatus.NotExecutable,
                    UninstallOutcome.Interrupted => HistoryStatus.Interrupted,
                    _ => HistoryStatus.Cancelled,
                },
                ExitCode = result.ExitCode,
                Message = result.Message,
                DurationMs = result.DurationMs,
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Falha de histórico não deve interromper o lote nem afetar o resultado.
            Debug.WriteLine(LocalizationService.Source("Message.CouldNotRecordTheUninstallInHistory0", ex.Message));
        }
    }
}
