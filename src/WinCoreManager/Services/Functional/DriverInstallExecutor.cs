using System.IO;
using System.Management;
using System.Text.Json;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Functional;

public enum DriverInstallState { NotStarted, Rejected, Installing, Succeeded, Partial, Failed, Cancelled, Indeterminate, TrustRejected }
public enum DriverInstallDetail { ImpactChanged, NotApplicable, LicenseNotAccepted, UnattendedUnsupported, RestartPending,
    AgentUnavailable, DownloadFailed, InstallFailed, PreviousAttemptUnresolved, ManagedPolicy, DownloadCancelled,
    BackupFailed, VerificationAfterRestart, VersionUnconfirmed }
public enum DriverInstallPhase { Protection, Downloading, Installing, Verifying }
public sealed record DriverInstallProgress(string Title, DriverInstallPhase Phase, int? Percentage = null);

internal sealed record DriverInstallItem(DriverIdentity Identity, string Title, DriverInstallState State,
    int ResultCode = 0, int HResult = 0, bool? RestartRequired = null, DriverInstallDetail? Detail = null,
    bool? RestoreRequested = null)
{
    internal static DriverInstallItem For(DriverCandidate candidate, DriverInstallState state,
        DriverInstallDetail? detail = null, int hresult = 0) =>
        new(DriverIdentity.Of(candidate), candidate.Title, state, HResult: hresult, Detail: detail);

    internal bool NeedsReview => State is DriverInstallState.Installing or DriverInstallState.Indeterminate;
}

internal sealed record DriverInstallAttempt(Guid OperationId, DateTime StartedAt, DriverInstallItem[] Items);
internal delegate DriverInstallItem DriverInstallStep(Guid operation, DriverCandidate candidate, Action checkpoint,
    CancellationToken token);

internal sealed class DriverInstallExecutor(FunctionalStateStore journal)
{
    private const string Key = "driver-install-attempts";
    private const int HistoryLimit = 64;
    internal const string ClientPrefix = "WinCore Manager Driver ";
    internal static string ClientId(Guid attempt) => ClientPrefix + attempt.ToString("N");

    internal DriverInstallAttempt? Run(DriverInstallPlan plan, IReadOnlyList<InstalledDriver> live,
        Func<DriverInstallPlan, bool> confirm, DriverInstallStep execute,
        Func<IReadOnlyList<DriverHistoryEntry>> readNativeHistory, CancellationToken token)
    {
        if (!HasSameImpact(plan, live)) return null;
        token.ThrowIfCancellationRequested();
        if (!confirm(plan)) return null;
        using var held = journal.Lock();
        token.ThrowIfCancellationRequested();
        var history = Read();
        if (history.Any(attempt => attempt.Items.Any(item => item.NeedsReview)))
        {
            var evidence = readNativeHistory();
            history = history.Select(attempt => attempt with
            {
                Items = attempt.Items.Select(item => item.NeedsReview && FindEvidence(evidence, attempt, item) is { } row
                    ? Reconciled(item, row) : item).ToArray()
            }).ToArray();
            if (history.Any(attempt => attempt.Items.Any(item => item.NeedsReview)))
                return new(Guid.Empty, DateTime.UtcNow, plan.Candidates.Select(candidate =>
                    DriverInstallItem.For(candidate, DriverInstallState.NotStarted, DriverInstallDetail.PreviousAttemptUnresolved)).ToArray());
        }

        var receipt = new DriverInstallAttempt(Guid.NewGuid(), DateTime.UtcNow, plan.Candidates.Select(candidate =>
            DriverInstallItem.For(candidate, DriverInstallState.NotStarted)).ToArray());
        Persist();
        for (var index = 0; index < plan.Candidates.Count && !token.IsCancellationRequested; index++)
        {
            var candidate = plan.Candidates[index];
            var outcome = execute(receipt.OperationId, candidate, () =>
            {
                token.ThrowIfCancellationRequested();
                receipt.Items[index] = DriverInstallItem.For(candidate, DriverInstallState.Installing);
                Persist();
            }, token);
            if (outcome.Identity != DriverIdentity.Of(candidate))
                throw new InvalidDataException("The WUA result does not match the requested driver identity.");
            receipt.Items[index] = outcome;
            Persist();
            if (outcome.State != DriverInstallState.Succeeded || outcome.RestartRequired != false) break;
        }
        return receipt;

        void Persist() => journal.Save(Key, history.Prepend(receipt).Take(HistoryLimit).ToArray(), replace: true);
    }

    internal IReadOnlyList<DriverInstallAttempt> Read()
    {
        var attempts = journal.Read<DriverInstallAttempt[]>(Key, maximumBytes: 16 * 1024 * 1024) ?? [];
        if (attempts.Length > HistoryLimit || attempts.Any(attempt => attempt is null ||
            attempt.OperationId == Guid.Empty || attempt.StartedAt <= DateTime.UnixEpoch ||
            attempt.Items is not { Length: > 0 and <= 100 } ||
            attempt.Items.Any(item => item is null || !item.Identity.IsValid || item.Title is not { Length: > 0 and <= 1024 } ||
                !Enum.IsDefined(item.State) || item.Detail is { } detail && !Enum.IsDefined(detail)) ||
            attempt.Items.Select(item => item.Identity).Distinct().Count() != attempt.Items.Length) ||
            attempts.Select(attempt => attempt.OperationId).Distinct().Count() != attempts.Length)
            throw new InvalidDataException("Invalid driver installation journal.");
        return attempts;
    }

    internal static bool HasSameImpact(DriverInstallPlan plan, IReadOnlyList<InstalledDriver> live, DriverCandidate? only = null)
    {
        if (!plan.ImpactVerified || plan.Candidates.Count is < 1 or > 100 ||
            plan.Candidates.Select(option => option.Id).Distinct().Count() != plan.Candidates.Count) return false;
        var candidates = only is null ? plan.Candidates : [only];
        return candidates.All(candidate =>
        {
            if (!DriverIdentity.Of(candidate).IsValid || !DriverUpdateService.IsEligible(candidate, live)) return false;
            var expected = plan.MatchingDrivers.Where(item => DriverUpdateService.Matches(candidate, item))
                .OrderBy(item => item.DeviceId, StringComparer.OrdinalIgnoreCase).ToArray();
            return expected.Length > 0 &&
                expected.Select(item => item.DeviceId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == expected.Length &&
                expected.SequenceEqual(live.Where(item => DriverUpdateService.Matches(candidate, item))
                    .OrderBy(item => item.DeviceId, StringComparer.OrdinalIgnoreCase));
        });
    }

    internal static bool HasExpectedVersion(DriverCandidate candidate, IReadOnlyList<InstalledDriver> before,
        IReadOnlyList<InstalledDriver> after)
    {
        if (!Version.TryParse(candidate.Version, out var expected)) return false;
        var affected = before.Where(device => DriverUpdateService.Matches(candidate, device)).ToArray();
        return affected.Length > 0 && affected.All(previous =>
            after.Where(device => string.Equals(device.DeviceId, previous.DeviceId, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is [var current] && DriverUpdateService.Matches(candidate, current) &&
            current.IsSigned == true && Version.TryParse(current.Version, out var actual) && actual.Equals(expected) &&
            (!Version.TryParse(previous.Version, out var oldVersion) || !oldVersion.Equals(expected) ||
                !string.Equals(previous.Inf, current.Inf, StringComparison.OrdinalIgnoreCase)));
    }

    internal static IReadOnlyList<DriverHistoryEntry> MergeHistory(IReadOnlyList<DriverHistoryEntry> native,
        IReadOnlyList<DriverInstallAttempt> local)
    {
        var matched = new HashSet<DriverHistoryEntry>();
        var receipts = local.SelectMany(attempt => attempt.Items.Select(item =>
        {
            var related = FindEvidence(native, attempt, item);
            if (related is not null) matched.Add(related);
            var result = item.NeedsReview && related is not null ? Reconciled(item, related) : item;
            return new DriverHistoryEntry(item.Identity.Id, item.Identity.Revision, item.Title,
                related?.Date ?? attempt.StartedAt, 1, result.ResultCode, result.HResult,
                ClientId(attempt.OperationId), result.State, result.RestartRequired, result.Detail, OfficialWindowsUpdate: true,
                RestoreRequested: result.RestoreRequested);
        })).ToArray();
        return receipts.Concat(native.Where(row => !matched.Contains(row))).OrderByDescending(row => row.Date).ToArray();
    }

    private static DriverHistoryEntry? FindEvidence(IEnumerable<DriverHistoryEntry> native, DriverInstallAttempt attempt,
        DriverInstallItem item)
    {
        if (item.State is DriverInstallState.NotStarted or DriverInstallState.Rejected) return null;
        var expectedClient = ClientId(attempt.OperationId);
        // Conflicting results are deliberately left unresolved.
        var matches = native.Where(row => row.OfficialWindowsUpdate && row.ClientApplicationId == expectedClient && row.Operation == 1 &&
            row.Date >= attempt.StartedAt.AddSeconds(-2) &&
            row.Id == item.Identity.Id && row.Revision == item.Identity.Revision && row.Result is >= 2 and <= 5);
        return matches.Distinct().Take(2).ToArray() is [var match] ? match : null;
    }

    private static DriverInstallItem Reconciled(DriverInstallItem item, DriverHistoryEntry row) => item with
    {
        State = row is { Result: 2, HResult: 0 } ? DriverInstallState.Partial :
            WindowsDriverPlatform.ClassifyResult(row.Result, row.HResult),
        ResultCode = row.Result,
        HResult = row.HResult,
        Detail = row is { Result: 2, HResult: 0 } ? DriverInstallDetail.VersionUnconfirmed : null,
    };

    internal static bool Expected(Exception ex) => StartupErrors.Expected(ex) ||
        ex is ManagementException or InvalidOperationException or InvalidDataException or TimeoutException or JsonException or
            ArgumentException or TypeLoadException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
}
