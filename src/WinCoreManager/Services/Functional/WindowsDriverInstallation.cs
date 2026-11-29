using System.Diagnostics;
using System.Security;
using Microsoft.Win32;

namespace WinCoreManager.Services.Functional;

internal sealed partial class WindowsDriverPlatform
{
    private const string DriverCriteria = "IsInstalled=0 and IsHidden=0 and Type='Driver'";
    private const int WindowsUpdateServer = 2;

    private static object CreateSession(ComScope com, string client)
    {
        dynamic session = com.Create("Microsoft.Update.Session");
        session.ClientApplicationID = client;
        return session;
    }

    private static object CreateOfficialSearcher(object session, ComScope com, bool connected)
    {
        dynamic searcher = com.Own(((dynamic)session).CreateUpdateSearcher());
        searcher.CanAutomaticallyUpgradeService = false;
        searcher.ServerSelection = WindowsUpdateServer;
        searcher.Online = connected;
        searcher.IncludePotentiallySupersededUpdates = false;
        return searcher;
    }

    private static object SearchNative(object search, string criteria, ComScope com, CancellationToken token)
    {
        dynamic searcher = search;
        token.ThrowIfCancellationRequested();
        var callback = new DriverSearchCallback();
        dynamic job = com.Own(searcher.BeginSearch(criteria, callback, null));
        try
        {
            if (!WaitForJob(job, TimeSpan.FromMinutes(4), token))
            {
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Windows Update driver search timed out.");
            }
            token.ThrowIfCancellationRequested();
            return com.Own(searcher.EndSearch(job));
        }
        finally { CleanupJob(job, callback); }
    }

    internal DriverInstallItem InstallOfficial(Guid operation, DriverCandidate candidate, Func<bool> sameImpact,
        Action checkpoint, CancellationToken token)
    {
        if (!DriverUpdateService.InstallationEnabled || !Environment.IsPrivilegedProcess || !online)
            throw new InvalidOperationException("Driver installation requires an authorized elevated candidate.");
        if (operation == Guid.Empty || !DriverIdentity.Of(candidate).IsValid || candidate.SignatureVerified == false)
            return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.NotApplicable);

        var installationStarted = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (ManagedDriverSource())
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.ManagedPolicy);
            using var com = new ComScope();
            dynamic session = CreateSession(com, DriverInstallExecutor.ClientId(operation));
            var searcher = CreateOfficialSearcher((object)session, com, connected: true);
            dynamic result = SearchNative(searcher,
                $"{DriverCriteria} and UpdateID='{candidate.Id:D}' and RevisionNumber={candidate.Revision}", com, token);
            dynamic offered = com.Own(result.Updates);
            if ((int)result.ResultCode != 2 || (int)offered.Count != 1)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.NotApplicable);

            dynamic update = com.Own(offered.Item(0));
            dynamic identity = com.Own(update.Identity);
            dynamic nested = com.Own(update.BundledUpdates);
            var restart = ReadRestart(update, com);
            if (!Guid.TryParse((string)identity.UpdateID, out Guid actual) || actual != candidate.Id ||
                (int)identity.RevisionNumber != candidate.Revision || (int)update.Type != 2 ||
                (bool)update.IsInstalled || (bool)update.IsHidden || (bool)update.IsBeta || (int)nested.Count != 0 ||
                !string.Equals((string)update.Title, candidate.Title, StringComparison.Ordinal) ||
                !string.Equals((string)update.DriverHardwareID, candidate.HardwareId, StringComparison.OrdinalIgnoreCase) ||
                restart == DriverRebootBehavior.Unknown || restart != candidate.Restart)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.NotApplicable);
            if (!(bool)update.EulaAccepted)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.LicenseNotAccepted);
            dynamic behavior = com.Own(update.InstallationBehavior);
            if ((bool)behavior.CanRequestUserInput || (bool)update.CanRequireSource)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.UnattendedUnsupported);

            dynamic installer = com.Own(session.CreateUpdateInstaller());
            installer.ClientApplicationID = DriverInstallExecutor.ClientId(operation);
            if (ReadPendingRestart(com) != false || (bool)installer.RebootRequiredBeforeInstallation)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.RestartPending);
            if ((bool)installer.IsBusy)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.AgentUnavailable);

            dynamic updates = com.Create("Microsoft.Update.UpdateColl");
            _ = updates.Add(update);
            // WUA validates the official payload's signature and hashes. Do not import cache files or force installation.
            if (Download((object)session, (object)updates, candidate, com, token) is { } failure) return failure;
            if (!(bool)update.IsDownloaded)
                return DriverInstallItem.For(candidate, DriverInstallState.Failed, DriverInstallDetail.DownloadFailed);
            token.ThrowIfCancellationRequested();
            if (!sameImpact())
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.ImpactChanged);
            if (ReadPendingRestart(com) != false || (bool)installer.RebootRequiredBeforeInstallation)
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.RestartPending);
            if ((bool)installer.IsBusy || ManagedDriverSource())
                return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.AgentUnavailable);

            installer.Updates = updates;
            installer.AllowSourcePrompts = false;
            installer.ForceQuiet = true;
            installer.IsForced = false;
            var callback = new DriverJobCallback();
            checkpoint();
            token.ThrowIfCancellationRequested();
            installationStarted = true;
            dynamic job = com.Own(installer.BeginInstall(callback, callback, null));
            try
            {
                if (!WaitForJob(job, TimeSpan.FromMinutes(30), token))
                    return DriverInstallItem.For(candidate, DriverInstallState.Indeterminate, DriverInstallDetail.InstallFailed);
                dynamic installed = com.Own(installer.EndInstall(job));
                dynamic item = com.Own(installed.GetUpdateResult(0));
                var (code, hresult) = ReadNativeResult((object)installed, (object)item);
                return new(DriverIdentity.Of(candidate), candidate.Title, ClassifyResult(code, hresult), code, hresult,
                    (bool)installed.RebootRequired || (bool)item.RebootRequired);
            }
            finally { CleanupJob(job, callback); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !installationStarted)
        { return DriverInstallItem.For(candidate, DriverInstallState.Cancelled); }
        catch (Exception ex) when (DriverInstallExecutor.Expected(ex) || ex is SecurityException)
        {
            var state = IsTrustFailure(ex.HResult) ? DriverInstallState.TrustRejected
                : installationStarted ? DriverInstallState.Indeterminate : DriverInstallState.Failed;
            return DriverInstallItem.For(candidate, state,
                installationStarted ? DriverInstallDetail.InstallFailed : DriverInstallDetail.AgentUnavailable, ex.HResult);
        }
    }

    private static DriverInstallItem? Download(object session, object updates, DriverCandidate candidate, ComScope com,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        dynamic downloader = com.Own(((dynamic)session).CreateUpdateDownloader());
        downloader.Updates = updates;
        downloader.IsForced = false;
        var callback = new DriverJobCallback();
        dynamic job = com.Own(downloader.BeginDownload(callback, callback, null));
        try
        {
            if (!WaitForJob(job, TimeSpan.FromMinutes(15), token))
                return DriverInstallItem.For(candidate, token.IsCancellationRequested ? DriverInstallState.Cancelled : DriverInstallState.Failed,
                    token.IsCancellationRequested ? DriverInstallDetail.DownloadCancelled : DriverInstallDetail.DownloadFailed);
            dynamic download = com.Own(downloader.EndDownload(job));
            dynamic item = com.Own(download.GetUpdateResult(0));
            var (code, hresult) = ReadNativeResult((object)download, (object)item);
            const int alreadyDownloaded = 0x00240008; // WU_S_ALREADY_DOWNLOADED
            if (code == 2 && hresult == alreadyDownloaded) return null;
            var state = ClassifyResult(code, hresult);
            return state == DriverInstallState.Succeeded ? null
                : new(DriverIdentity.Of(candidate), candidate.Title, state == DriverInstallState.Indeterminate
                    ? DriverInstallState.Failed : state, code, hresult, Detail: DriverInstallDetail.DownloadFailed);
        }
        finally { CleanupJob(job, callback); }
    }

    private static (int Code, int HResult) ReadNativeResult(object aggregate, object updateResult)
    {
        dynamic result = aggregate, item = updateResult;
        int overallCode = result.ResultCode, overallError = result.HResult;
        int itemCode = item.ResultCode, itemError = item.HResult;
        if (IsTrustFailure(itemError)) return (itemCode, itemError);
        if (IsTrustFailure(overallError)) return (overallCode, overallError);
        if (itemCode != 2 || itemError != 0) return (itemCode, itemError);
        return (overallCode, overallError);
    }

    internal static DriverInstallState ClassifyResult(int code, int hresult) => IsTrustFailure(hresult)
        ? DriverInstallState.TrustRejected
        : code switch
        {
            2 when hresult == 0 => DriverInstallState.Succeeded,
            2 => DriverInstallState.Failed,
            3 => DriverInstallState.Partial,
            4 => DriverInstallState.Failed,
            5 => DriverInstallState.Cancelled,
            _ => DriverInstallState.Indeterminate,
        };

    private static bool IsTrustFailure(int value) => unchecked((uint)value) is
        0x80096001 or 0x80096002 or 0x80096003 or 0x80096004 or 0x80096010 or
        >= 0x800B0001 and <= 0x800B0004 or >= 0x800B0100 and <= 0x800B0114 or
        0x80240061 or 0x80242019 or 0x80246002 or >= 0x80247150 and <= 0x80247183 or
        >= 0x8024B301 and <= 0x8024B304;

    private static bool ManagedDriverSource()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var update = machine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate");
        using var automatic = update?.OpenSubKey("AU");
        return update?.GetValue("DoNotConnectToWindowsUpdateInternetLocations") is 1 ||
            update?.GetValue("SetPolicyDrivenUpdateSourceForDriverUpdates") is 1 ||
            update?.GetValue("ExcludeWUDriversInQualityUpdate") is 1 || automatic?.GetValue("UseWUServer") is 1;
    }

    private static bool IsDriverClient(string? client) => client?.StartsWith(DriverInstallExecutor.ClientPrefix,
        StringComparison.Ordinal) == true &&
        Guid.TryParseExact(client.AsSpan(DriverInstallExecutor.ClientPrefix.Length), "N", out _);

    private static bool WaitForJob(dynamic job, TimeSpan limit, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        while (!(bool)job.IsCompleted)
        {
            if (elapsed.Elapsed >= limit || token.WaitHandle.WaitOne(150))
            {
                try { job.RequestAbort(); }
                catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { }
                elapsed.Restart();
                while (!(bool)job.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(15))
                    Thread.Sleep(150);
                return (bool)job.IsCompleted;
            }
        }
        return true;
    }

    private static void CleanupJob(dynamic job, object callback)
    {
        try { if ((bool)job.IsCompleted) job.CleanUp(); }
        catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { }
        GC.KeepAlive(callback);
    }
}
