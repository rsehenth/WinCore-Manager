using System.IO;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.WindowsFeatures;

/// <summary>Permissão explícita de atividades em segundo plano, com os três estados que o
/// Windows distingue: gerenciado pelo Windows (padrão), permitido e bloqueado.</summary>
public enum BackgroundAppPermission
{
    ManagedByWindows = 0,
    Allowed = 1,
    Blocked = 2,
}

/// <summary>Estado observado de um aplicativo na seção de segundo plano. Distingue a permissão
/// configurada pelo usuário das decisões do Windows, de políticas externas e da ausência de
/// mecanismo de gerenciamento.</summary>
public enum BackgroundAppState
{
    /// <summary>Sem valor explícito: o Windows decide (otimização de energia).</summary>
    ManagedByWindows,
    /// <summary>Permissão explícita de permitir definida pelo usuário.</summary>
    Allowed,
    /// <summary>Permissão explícita de bloquear definida pelo usuário.</summary>
    Blocked,
    /// <summary>Política administrativa (GPO/MDM) força permitir; somente leitura.</summary>
    AllowedByPolicy,
    /// <summary>Política administrativa (GPO/MDM) força bloquear; somente leitura.</summary>
    BlockedByPolicy,
    /// <summary>Interruptor global do usuário desativado; somente leitura por aplicativo.</summary>
    BlockedGlobally,
    /// <summary>Componente essencial do Windows ou dependência de outro aplicativo.</summary>
    Protected,
    /// <summary>Programa Win32: o Windows não oferece permissão de segundo plano.</summary>
    NotManageable,
    /// <summary>Não foi possível ler o estado real.</summary>
    Unknown,
    /// <summary>A consulta falhou e pode ser repetida.</summary>
    Unavailable,
}

public enum BackgroundAppRuntime { Unverified, Uwp, PackagedDesktop }

/// <summary>Aplicativo do inventário de segundo plano (empacotado ou programa Win32).</summary>
public sealed record BackgroundAppInfo
{
    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    /// <summary>Package Family Name dos aplicativos empacotados; vazio para programas Win32.</summary>
    public string Family { get; init; } = "";
    public string FullName { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public required bool IsPackaged { get; init; }
    public BackgroundAppRuntime Runtime { get; init; }
    public required BackgroundAppState State { get; init; }
    /// <summary>Estado real de execução observado no momento da leitura, não a permissão.</summary>
    public bool IsRunning { get; init; }
    /// <summary>Programas Win32 com entrada correspondente na aba Inicializar.</summary>
    public bool HasStartupEntry { get; init; }
    /// <summary>Programa de origem do inventário, apenas para carregamento de ícone.</summary>
    public InstalledProgram? Program { get; init; }

    /// <summary>Chave de explicação quando o controle é bloqueado por ambiente gerenciado
    /// (domínio/MDM): a alteração local não pode ser comprovada como segura.</summary>
    public string? Restriction { get; init; }

    /// <summary>True quando a permissão pode ser alterada por esta versão.</summary>
    public bool CanChoose => Restriction is null &&
        State is BackgroundAppState.ManagedByWindows or BackgroundAppState.Allowed or BackgroundAppState.Blocked;

    public BackgroundAppPermission? Permission => State switch
    {
        BackgroundAppState.ManagedByWindows => BackgroundAppPermission.ManagedByWindows,
        BackgroundAppState.Allowed => BackgroundAppPermission.Allowed,
        BackgroundAppState.Blocked => BackgroundAppPermission.Blocked,
        _ => null,
    };
}

/// <summary>Alteração de permissão de um aplicativo, registrada no journal para recuperação e desfazer.</summary>
public sealed record BackgroundAppsChange(string Family, string Name, BackgroundAppPermission Before, BackgroundAppPermission After)
{
    public bool Valid => Family is { Length: > 0 and <= 255 } && !Family.Contains('\\') && !Family.Contains('/')
        && Name is { Length: > 0 and <= 200 }
        && Enum.IsDefined(Before) && Enum.IsDefined(After) && Before != After;
}

public sealed record BackgroundAppsJournalState(IReadOnlyList<BackgroundAppsChange>? Last = null, IReadOnlyList<BackgroundAppsChange>? Pending = null);

public interface IBackgroundAppsJournal
{
    IDisposable Lock();

    BackgroundAppsJournalState Read();

    void Save(BackgroundAppsJournalState state);
}

/// <summary>Evidência do ambiente de gestão do computador, classificada por fontes confiáveis
/// do Windows (dsregcmd /status, PolicyManager). Sufixo DNS nunca é evidência de gestão.</summary>
public enum BackgroundManagedEnvironment
{
    /// <summary>Computador pessoal: sem domínio, Entra ID ou MDM.</summary>
    Personal = 0,
    /// <summary>Conta corporativa cadastrada (registrada no Entra sem gestão do dispositivo).</summary>
    WorkplaceAccount = 1,
    /// <summary>Dispositivo ingressado em domínio Active Directory (GPO possível).</summary>
    DomainJoined = 2,
    /// <summary>Dispositivo registrado ou ingressado no Microsoft Entra ID.</summary>
    EntraJoined = 3,
    /// <summary>Dispositivo efetivamente gerenciado por MDM (Intune ou equivalente).</summary>
    MdmManaged = 4,
    /// <summary>Não foi possível comprovar a autoridade de gerenciamento.</summary>
    Unknown = 5,
}

/// <summary>Políticas externas lidas do computador: GPO (AppPrivacy), MDM (PolicyManager) e
/// classificação do ambiente de gestão (domínio, Entra, MDM).</summary>
public sealed record BackgroundAppsPolicy(
    bool GlobalDisabled,
    int? LetAppsRunInBackground,
    IReadOnlySet<string> ForceAllow,
    IReadOnlySet<string> ForceDeny,
    int? MdmLetAppsRunInBackground,
    BackgroundManagedEnvironment ManagedEnvironment)
{
    internal IReadOnlySet<string> UserInControl { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public static BackgroundAppsPolicy Default { get; } = new(false, null,
        new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        null, BackgroundManagedEnvironment.Personal);
}

/// <summary>Pacote principal Appx/MSIX com a classificação de proteção do próprio Windows.</summary>
public sealed record PackagedBackgroundApp(string Family, string FullName, string Publisher, string? Protection, string InstallLocation)
{
    public BackgroundAppRuntime Runtime { get; init; }
}

/// <summary>Processo de usuário observado: diretório e nome do executável em execução.</summary>
public sealed record BackgroundRunningProcess(string Directory, string FileName);

/// <summary>Estado de execução observado: pacotes com processo ativo e processos de usuário ativos.</summary>
public sealed record BackgroundRunningState(IReadOnlySet<string> PackageFullNames, IReadOnlyList<BackgroundRunningProcess> Processes)
{
    public static BackgroundRunningState Empty { get; } =
        new(new HashSet<string>(StringComparer.OrdinalIgnoreCase), []);
}

public interface IBackgroundAppsPlatform
{
    bool SupportsDirectPreference => true;
    /// <summary>Pacotes principais com classificação de proteção; null quando o inventário empacotado não está disponível.</summary>
    Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token);

    /// <summary>Consulta somente leitura dos processos em execução (estado observado, não permissão).</summary>
    BackgroundRunningState ReadRunningState();

    BackgroundAppsPolicy ReadPolicy(CancellationToken token = default);

    /// <summary>Permissão explícita do usuário; null quando o Windows gerencia (sem valor gravado).</summary>
    BackgroundAppPermission? ReadPermission(string family);

    /// <summary>Grava a permissão e revalida relendo; false quando o resultado não pôde ser confirmado.</summary>
    bool WritePermission(string family, BackgroundAppPermission permission);
}

public sealed record BackgroundAppsSnapshot(
    IReadOnlyList<BackgroundAppInfo> Apps,
    IReadOnlyList<BackgroundAppsChange>? Undo,
    IReadOnlyList<string> StatusKeys,
    bool IsComplete = true)
{
    public static BackgroundAppsSnapshot Empty { get; } = new([], null, []);
}

/// <summary>
/// Inventário e gerenciamento real de atividades em segundo plano, com a mesma disciplina de
/// journal do TweakService: pendência gravada antes de escrever, revalidação depois de escrever
/// e resolução do registro pendente na leitura seguinte. Programas Win32 nunca recebem uma
/// permissão emprestada dos aplicativos Store: são apresentados como não gerenciáveis.
/// </summary>
public sealed class BackgroundAppsService(
    IBackgroundAppsPlatform platform,
    IBackgroundAppsJournal journal,
    IHistoryService history)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    internal bool SupportsDirectPreference => platform.SupportsDirectPreference;

    public async Task<BackgroundAppsSnapshot> ReadAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // The policy probe, process enumeration and journal/registry reads are synchronous.
            return await Task.Run(() => ReadSnapshotAsync(token), token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<BackgroundAppsSnapshot> ReadSnapshotAsync(CancellationToken token)
    {
        var policyTask = Task.Run(() =>
        {
            try { return (Policy: TryReadPolicy(out var failed, token), Failed: failed); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            { return (Policy: BackgroundAppsPolicy.Default, Failed: false); }
        }, token);
        IReadOnlyList<PackagedBackgroundApp>? packaged;
        try { packaged = await ReadPackagedAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            try { await policyTask.ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            throw;
        }
        var (policy, policyFailed) = await policyTask.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        List<BackgroundAppInfo> apps = [];
        List<string> status = [];
        if (policyFailed) status.Add("Message.BackgroundPolicyUnavailable");
        if (packaged is null)
        {
            status.Add("Message.BackgroundInventoryUnavailable");
        }
        else
        {
            var eligible = packaged.GroupBy(app => app.Family, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1).Select(group => group.First()).Where(IsCatalogBackgroundApp).ToArray();
            var running = eligible.Length == 0 ? BackgroundRunningState.Empty
                : TryRead(platform.ReadRunningState, BackgroundRunningState.Empty);
            foreach (var row in eligible)
            {
                token.ThrowIfCancellationRequested();
                var (state, restriction) = Observe(row, policy, policyFailed);
                apps.Add(new()
                {
                    Name = OptionalWindowsApps.Find(row.Family)!.DisplayName,
                    Publisher = FormatPublisher(row.Publisher),
                    Family = row.Family,
                    FullName = row.FullName,
                    InstallLocation = row.InstallLocation,
                    IsPackaged = true,
                    Runtime = row.Runtime,
                    State = state,
                    IsRunning = running.PackageFullNames.Contains(row.FullName),
                    Program = SyntheticPackaged(row),
                    Restriction = restriction,
                });
            }
        }

        token.ThrowIfCancellationRequested();
        if (policy.GlobalDisabled && packaged is not null) status.Add("Message.BackgroundGloballyDisabled");
        var (undo, conflict) = platform.SupportsDirectPreference ? ResolveUndo() : (null, false);
        if (!platform.SupportsDirectPreference && !policyFailed && HasLegacyBackup()) status.Add("Optimization.BackgroundLegacy");
        if (conflict) status.Add("Message.APreviousChangeNeedsReviewItsRecoveryRecord");

        token.ThrowIfCancellationRequested();
        var complete = packaged is not null && !policyFailed;
        return new([.. apps.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)],
            complete && !conflict ? undo : null, status, complete);
    }

    public Task<WindowsActionResult> ApplyAsync(IReadOnlyList<BackgroundAppsChange> changes, bool confirmed) =>
        ChangeAsync(changes, confirmed, undo: false);

    public Task<WindowsActionResult> UndoAsync(IReadOnlyList<BackgroundAppsChange> changes, bool confirmed) =>
        ChangeAsync(changes, confirmed, undo: true);

    private async Task<WindowsActionResult> ChangeAsync(IReadOnlyList<BackgroundAppsChange> changes, bool confirmed, bool undo)
    {
        if (!confirmed) return new(false, LocalizationService.Source("Message.ChangeCanceled"));
        if (!platform.SupportsDirectPreference) return new(false, LocalizationService.Source("Optimization.BackgroundNative"));
        if (changes is not { Count: > 0 } || changes.Any(change => !change.Valid))
            return new(false, LocalizationService.Source("Message.InvalidSettingOrValue"));

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var (result, verified) = await Task.Run(() => Change(changes, undo)).ConfigureAwait(false);
            var historyOk = true;
            try
            {
                for (var index = 0; index < changes.Count; index++)
                {
                    await history.AddAsync(new HistoryRecord
                    {
                        Type = HistoryType.BackgroundApps,
                        Target = changes[index].Name,
                        Details = LocalizationService.Source(undo ? "Message.UndoChange" : "Message.ApplyChange"),
                        Status = verified[index] ? HistoryStatus.Success : HistoryStatus.Failure,
                        Message = result.Message,
                    }).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (Expected(ex) || ex is Microsoft.Data.Sqlite.SqliteException)
            { historyOk = false; }
            return historyOk ? result : result with { Message = result.Message + LocalizationService.Source("Message.HistoryUnavailable") };
        }
        finally { _gate.Release(); }
    }

    private (WindowsActionResult Result, List<bool> Verified) Change(IReadOnlyList<BackgroundAppsChange> changes, bool undo)
    {
        try
        {
            using var operation = journal.Lock();
            var (last, conflict) = Resolve(journal.Read());
            if (conflict) return Uncertain(LocalizationService.Source("Message.APreviousWriteHasAnUncertainResultCheck"), changes.Count);
            if (undo && !SameBatch(changes, Invert(last))) return Uncertain(StaleMessage(), changes.Count);
            foreach (var change in changes)
            {
                if (CurrentPermission(change.Family) != change.Before)
                    return Uncertain(StaleMessage(), changes.Count);
            }
            // Ambiente com gestão administrativa real (domínio/Entra/MDM): novas gravações locais
            // não são comprováveis como seguras — exceto quando a política explicitamente devolve
            // o controle ao usuário (0). Conta corporativa cadastrada e computador pessoal seguem
            // editáveis. A restauração também exige essa verificação e revalida a política atual.
            var currentPolicy = TryReadPolicy(out var policyFailed);
            if (policyFailed || currentPolicy.ManagedEnvironment == BackgroundManagedEnvironment.Unknown)
                return Uncertain(LocalizationService.Source("Message.BackgroundRestrictedByManagedEnvironment"), changes.Count);
            var packages = ReadPackagedAsync(CancellationToken.None).GetAwaiter().GetResult();
            if (packages is null || changes.Any(change =>
                packages.Count(row => string.Equals(row.Family, change.Family, StringComparison.OrdinalIgnoreCase)) != 1 ||
                !packages.Any(row => string.Equals(row.Family, change.Family, StringComparison.OrdinalIgnoreCase) &&
                    IsAppPackage(row) && string.IsNullOrEmpty(row.Protection) &&
                    row.Runtime != BackgroundAppRuntime.PackagedDesktop && (undo || IsCatalogBackgroundApp(row)))))
                return Uncertain(LocalizationService.Source("Message.TheSettingOrOptionChangedSinceTheLast"), changes.Count);
            if (ManagedControl(currentPolicy.ManagedEnvironment) &&
                currentPolicy.LetAppsRunInBackground is not 0 && currentPolicy.MdmLetAppsRunInBackground is not 0)
                return Uncertain(LocalizationService.Source("Message.BackgroundRestrictedByManagedEnvironment"), changes.Count);
            if (!undo)
            {
                var policy = currentPolicy;
                if (policy.GlobalDisabled || changes.Any(change => PolicyStateFor(change.Family, policy) is not null))
                    return Uncertain(LocalizationService.Source("Message.WindowsPolicyManagesThisSetting"), changes.Count);
            }
            journal.Save(new(last, changes));
            List<BackgroundAppsChange> verified = [], failed = [];
            List<bool> verifiedFlags = [];
            if (undo)
            {
                // Revalidação da restauração contra a política ATUAL: um valor anterior que hoje
                // seria imposto ou bloqueado por política não pode ser regravado por aqui.
                var policy = currentPolicy;
                foreach (var change in changes)
                {
                    if (PolicyStateFor(change.Family, policy) is { })
                    {
                        failed.Add(change);
                    }
                }
            }
            foreach (var change in changes)
            {
                if (failed.Contains(change))
                {
                    verifiedFlags.Add(false);
                    continue;
                }
                var ok = TryWrite(change);
                (ok ? verified : failed).Add(change);
                verifiedFlags.Add(ok);
            }

            IReadOnlyList<BackgroundAppsChange>? committed = undo ? null : [.. last ?? [], .. verified];
            var pending = failed.Count == 0 ? null : failed;
            journal.Save(new(committed is { Count: > 0 } ? committed : null, pending));

            if (failed.Count == changes.Count)
                return (new(false, LocalizationService.Source("Message.BackgroundChangesNotConfirmed")), FullFalse(changes.Count));
            if (failed.Count > 0)
                return (new(false, LocalizationService.Source("Message.BackgroundPartiallyConfirmed")), verifiedFlags);
            return (new(true, LocalizationService.Source(undo
                ? "Message.BackgroundRestoredAndVerified" : "Message.BackgroundAppliedAndVerified")), verifiedFlags);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return (new(false, ex switch
            {
                UnauthorizedAccessException or System.ComponentModel.Win32Exception { NativeErrorCode: 5 } =>
                    LocalizationService.Source("Message.YouDoNotHavePermissionToChangeThis"),
                System.ComponentModel.Win32Exception { NativeErrorCode: 1260 } =>
                    LocalizationService.Source("Message.WindowsPolicyManagesThisSetting"),
                _ => LocalizationService.Source("Message.TheOperationFailedOrCouldNotBeVerified"),
            }), FullFalse(changes.Count));
        }
    }

    private static string StaleMessage() => LocalizationService.Source("Message.TheSettingOrOptionChangedSinceTheLast");

    private static (WindowsActionResult Result, List<bool> Verified) Uncertain(string message, int count) =>
        (new(false, message), FullFalse(count));

    private static List<bool> FullFalse(int count)
    {
        List<bool> flags = [];
        for (var index = 0; index < count; index++) flags.Add(false);
        return flags;
    }

    private bool TryWrite(BackgroundAppsChange change)
    {
        // Falhas de verificação comum viram pendência; acesso negado e política propagam para a
        // mensagem específica, como no TweakService.
        try { return platform.WritePermission(change.Family, change.After); }
        catch (Exception ex) when (Expected(ex) && ex is not (UnauthorizedAccessException
            or System.ComponentModel.Win32Exception)) { return false; }
    }

    /// <summary>Leitura sem valor explícito significa "gerenciado pelo Windows"; erros viram
    /// desconhecido e, na verificação, recusam a alteração como desatualizada.</summary>
    private BackgroundAppPermission CurrentPermission(string family) =>
        platform.ReadPermission(family) ?? BackgroundAppPermission.ManagedByWindows;

    /// <summary>Resolve o journal: pendências que valem viram parte do último lote; pendências
    /// contraditórias marcam o registro como incerto para revisão, como no TweakService.</summary>
    private (IReadOnlyList<BackgroundAppsChange>? Undo, bool Conflict) ResolveUndo()
    {
        try
        {
            var (last, conflict) = Resolve(journal.Read());
            return (conflict ? null : ValidBatch(last), conflict);
        }
        catch (Exception ex) when (Expected(ex) || ex is JsonException)
        {
            return (null, true);
        }
    }

    private bool HasLegacyBackup()
    {
        try { return journal.Read() is { Last.Count: > 0 } or { Pending.Count: > 0 }; }
        catch (Exception ex) when (Expected(ex) || ex is JsonException) { return true; }
    }

    private (IReadOnlyList<BackgroundAppsChange>? Last, bool Conflict) Resolve(BackgroundAppsJournalState saved)
    {
        if (saved.Pending is not { Count: > 0 }) return (ValidBatch(saved.Last), false);
        List<BackgroundAppsChange> applied = [.. saved.Last ?? []];
        foreach (var pending in saved.Pending)
        {
            var actual = CurrentPermission(pending.Family);
            if (actual == pending.Before) continue;
            if (actual == pending.After) { applied.Add(pending); continue; }
            return (null, true);
        }
        return (applied, false);
    }

    private (BackgroundAppState State, string? Restriction) Observe(
        PackagedBackgroundApp row, BackgroundAppsPolicy policy, bool policyFailed)
    {
        if (row.Protection is { Length: > 0 }) return (BackgroundAppState.Protected, null);
        if (row.Runtime == BackgroundAppRuntime.PackagedDesktop)
            return (BackgroundAppState.NotManageable, "Message.BackgroundExplainPackagedDesktop");
        if (policyFailed) return (BackgroundAppState.Unavailable, "Message.BackgroundPolicyUnavailable");
        if (PolicyStateFor(row.Family, policy) is { } imposed)
            return (imposed, imposed == BackgroundAppState.Unknown ? "Message.BackgroundPolicyUnresolved" : null);
        if (policy.GlobalDisabled) return (BackgroundAppState.BlockedGlobally, null);
        if (!platform.SupportsDirectPreference) return (BackgroundAppState.Unknown, "Message.BackgroundPreferenceUnverified");
        try
        {
            var state = platform.ReadPermission(row.Family) switch
            {
                BackgroundAppPermission.Allowed => BackgroundAppState.Allowed,
                BackgroundAppPermission.Blocked => BackgroundAppState.Blocked,
                null or BackgroundAppPermission.ManagedByWindows => BackgroundAppState.ManagedByWindows,
                _ => BackgroundAppState.Unknown,
            };
            var restricted = ManagedControl(policy.ManagedEnvironment) &&
                (policy.ManagedEnvironment == BackgroundManagedEnvironment.Unknown ||
                    policy.LetAppsRunInBackground is not 0 && policy.MdmLetAppsRunInBackground is not 0);
            return (state, restricted ? "Message.BackgroundRestrictedByManagedEnvironment" : null);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return (BackgroundAppState.Unavailable, "Message.BackgroundPreferenceReadFailed");
        }
    }

    /// <summary>Estado imposto por política externa para o pacote; null quando a política devolve
    /// o controle ao usuário. Precedência: listas por pacote, depois
    /// o valor padrão. Conflitos sem precedência comprovada permanecem desconhecidos.</summary>
    private BackgroundAppState? PolicyStateFor(string family, BackgroundAppsPolicy policy)
    {
        if (NotUserControl(policy.LetAppsRunInBackground) || NotUserControl(policy.MdmLetAppsRunInBackground)) return BackgroundAppState.Unknown;
        if (policy.LetAppsRunInBackground is int gpo && policy.MdmLetAppsRunInBackground is int mdm && gpo != mdm)
            return BackgroundAppState.Unknown;
        if (policy.UserInControl.Contains(family))
            return policy.ForceAllow.Contains(family) || policy.ForceDeny.Contains(family) ? BackgroundAppState.Unknown : null;
        if (policy.ForceDeny.Contains(family) && policy.ForceAllow.Contains(family)) return BackgroundAppState.Unknown;
        if (policy.ForceDeny.Contains(family)) return BackgroundAppState.BlockedByPolicy;
        if (policy.ForceAllow.Contains(family)) return BackgroundAppState.AllowedByPolicy;
        if (policy.LetAppsRunInBackground is 2) return BackgroundAppState.BlockedByPolicy;
        if (policy.LetAppsRunInBackground is 1) return BackgroundAppState.AllowedByPolicy;
        if (policy.MdmLetAppsRunInBackground is 2) return BackgroundAppState.BlockedByPolicy;
        if (policy.MdmLetAppsRunInBackground is 1) return BackgroundAppState.AllowedByPolicy;
        return null;
    }

    /// <summary>Valor de política presente e diferente de "usuário no controle" (0): ou força um
    /// efeito conhecido (1/2, tratado adiante) ou é desconhecido; null e 0 devolvem controle.</summary>
    private static bool NotUserControl(int? policyValue) => policyValue is not (null or 0 or 1 or 2);

    /// <summary>Ambientes com gestão administrativa real sobre o dispositivo: domínio, Entra e
    /// MDM. Conta corporativa apenas cadastrada e computador pessoal não restringem o controle.</summary>
    private static bool ManagedControl(BackgroundManagedEnvironment environment) =>
        environment is BackgroundManagedEnvironment.DomainJoined
            or BackgroundManagedEnvironment.EntraJoined
            or BackgroundManagedEnvironment.MdmManaged
            or BackgroundManagedEnvironment.Unknown;

    internal static readonly HashSet<string> BackgroundAppFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsCamera_8wekyb3d8bbwe", "Microsoft.WindowsCalculator_8wekyb3d8bbwe",
        "Microsoft.BingWeather_8wekyb3d8bbwe", "Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe",
        "Microsoft.Windows.Photos_8wekyb3d8bbwe", "Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe",
        "Microsoft.WindowsMaps_8wekyb3d8bbwe", "Microsoft.Paint_8wekyb3d8bbwe",
        "Microsoft.BingNews_8wekyb3d8bbwe",
    };

    private static bool IsCatalogBackgroundApp(PackagedBackgroundApp row) =>
        IsAppPackage(row) && BackgroundAppFamilies.Contains(row.Family) && OptionalWindowsApps.Find(row.Family) is not null &&
        OptionalWindowsApps.MatchesFullName(row.Family, row.FullName) &&
        string.Equals(row.Publisher, "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", StringComparison.OrdinalIgnoreCase);

    /// <summary>Programas desktop tradicionais: a relevância é avaliada por evidência
    /// (categoria, processo ou inicialização), não apenas pela categoria.</summary>
    private static bool IsDesktopProgram(InstalledProgram program) =>
        program.Kind is not (ProgramKind.StoreApp or ProgramKind.WindowsUpdate) && !program.IsUpdate;

    /// <summary>Frameworks, recursos e bundles não são aplicativos: ficam fora da lista. Pacotes
    /// principais entram, protegidos ou não (o estado diferencia).</summary>
    private static bool IsAppPackage(PackagedBackgroundApp row) =>
        row.Protection is not ("Framework" or "Resource" or "Bundle" or "NonMain");

    /// <summary>Evidência de execução do próprio programa agora: processo não intermediário, em
    /// pasta de usuário, a partir da pasta de instalação ou com o executável citado no registro.</summary>
    private bool RunningEvidence(InstalledProgram program, IReadOnlyList<BackgroundRunningProcess> processes)
    {
        var location = program.InstallLocation;
        if (location.Length > 3 &&
            processes.Any(process => UnderDirectory(process.Directory, location) && IsRelevantProcess(process)))
        {
            return true;
        }
        if (DesktopExecutableName(program) is not { Length: > 0 } registered) return false;
        return processes.Any(process => !IsCriticalDirectory(process.Directory) &&
            string.Equals(process.FileName, registered, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Entrada de inicialização correspondente ao programa (qualquer status).</summary>
    private static StartupEntry? MatchedStartup(InstalledProgram program, IReadOnlyList<StartupEntry>? entries)
    {
        if (entries is not { Count: > 0 }) return null;
        var normalized = ProgramIconSource.Normalize(program.Name);
        foreach (var entry in entries)
        {
            if (program.InstallLocation.Length > 3 && UnderDirectory(entry.FilePath, program.InstallLocation)) return entry;
            if (normalized.Length > 0 && ProgramIconSource.Normalize(entry.Name) == normalized) return entry;
        }
        return null;
    }

    /// <summary>Executável citado pelo próprio registro do programa (DisplayIcon ou desinstalador).</summary>
    private static string? DesktopExecutableName(InstalledProgram program)
    {
        if (program.DisplayIconRegistration is { Length: > 0 } display) return ExecutableName(display);
        return UninstallCommandSplitter.TrySeparate(program.UninstallString, out var command) &&
            !command.FileName.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)
            ? ExecutableName(command.FileName) : null;
    }

    private static string? ExecutableName(string reference)
    {
        var path = reference.Split(',')[0];
        return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(path) is { Length: > 0 } name && name.IndexOfAny(['\\', '/']) < 0 ? name : null;
    }

    /// <summary>Processos de pastas do Windows (System32, WinSxS…) nunca evidenciam um programa de usuário.</summary>
    private static bool IsCriticalDirectory(string directory) =>
        UnderDirectory(directory, Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    /// <summary>Somente processos que representam o aplicativo: desinstaladores, atualizadores e
    /// hosts de script (subprocessos redundantes) não contam.</summary>
    private static bool IsRelevantProcess(BackgroundRunningProcess process) =>
        !IsCriticalDirectory(process.Directory) && !ProgramIconService.IsIntermediary(process.FileName);

    /// <summary>Prefixo de diretório com fronteira de separador; vazio nunca corresponde.</summary>
    internal static bool UnderDirectory(string? candidate, string directory)
    {
        if (string.IsNullOrEmpty(candidate)) return false;
        var trimmed = directory.TrimEnd('\\', '/');
        if (trimmed.Length < 3 || !candidate.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) return false;
        return candidate.Length == trimmed.Length || candidate[trimmed.Length] is '\\' or '/';
    }

    /// <summary>Pacote sem entrada no inventário de desinstalação: identidade mínima apenas para
    /// a cadeia de ícones ler o manifesto (nunca executa nada).</summary>
    private static InstalledProgram SyntheticPackaged(PackagedBackgroundApp row) => new()
    {
        Name = row.Family,
        Kind = ProgramKind.StoreApp,
        InstallLocation = row.InstallLocation,
        OptionalPackageFamily = row.Family,
    };

    private static string TechnicalName(string family)
    {
        var separator = family.LastIndexOf('_');
        return separator > 0 ? family[..separator] : family;
    }

    /// <summary>O publicador do pacote é o assunto do certificado ("CN=..., O=..."): mostra só o CN.</summary>
    private static string FormatPublisher(string subject)
    {
        if (subject.Length == 0) return "";
        var commonName = subject;
        if (subject.StartsWith("CN=", StringComparison.OrdinalIgnoreCase)) commonName = subject[3..];
        var separator = commonName.IndexOf(',');
        return separator > 0 ? commonName[..separator].Trim() : commonName.Trim();
    }

    private static bool SameBatch(IReadOnlyList<BackgroundAppsChange> changes, IReadOnlyList<BackgroundAppsChange>? other)
    {
        if (other is null || other.Count != changes.Count) return false;
        var expected = other.OrderBy(change => change.Family, StringComparer.OrdinalIgnoreCase).ToArray();
        var actual = changes.OrderBy(change => change.Family, StringComparer.OrdinalIgnoreCase).ToArray();
        return expected.SequenceEqual(actual);
    }

    private static IReadOnlyList<BackgroundAppsChange>? Invert(IReadOnlyList<BackgroundAppsChange>? changes) =>
        changes is not { Count: > 0 } ? null : [.. changes.Select(change => change with { Before = change.After, After = change.Before })];

    private static IReadOnlyList<BackgroundAppsChange>? ValidBatch(IReadOnlyList<BackgroundAppsChange>? changes) =>
        changes is { Count: > 0 } && changes.All(change => change.Valid) ? changes : null;

    private BackgroundAppsPolicy TryReadPolicy(out bool failed, CancellationToken token = default)
    {
        try { failed = false; return platform.ReadPolicy(token); }
        catch (Exception ex) when (Expected(ex)) { failed = true; return BackgroundAppsPolicy.Default; }
    }

    private async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAsync(CancellationToken token)
    {
        try { return await platform.ReadPackagedAppsAsync(token).ConfigureAwait(false); }
        catch (Exception ex) when (Expected(ex) || ex is OperationCanceledException && !token.IsCancellationRequested) { return null; }
    }

    private T TryRead<T>(Func<T> read, T fallback)
    {
        try { return read(); }
        catch (Exception ex) when (Expected(ex)) { return fallback; }
    }

    private static bool Expected(Exception ex) => StartupErrors.Expected(ex)
        || ex is InvalidDataException or EntryPointNotFoundException;
}
