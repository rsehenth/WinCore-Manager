using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.WindowsFeatures;

internal sealed record HibernationConfiguration(bool S4, bool FilePresent, byte FileType, bool HibernateAllowed,
    bool FastStartupAvailable, int? Enabled, int? ConfiguredSize, int? FastStartupPreference, int? MenuPreference)
{
    // A full, explicitly enabled OS-sized file is the sole configuration this operation can reproduce with powercfg.
    internal bool CanSuspend => S4 && FilePresent && FileType == 2 && HibernateAllowed && Enabled == 1 && ConfiguredSize == 0;
    internal bool IsOff => !FilePresent && FileType == 0 && !HibernateAllowed && Enabled == 0;
}

internal interface IHibernationPlatform
{
    OperationAccess Access();
    string UserSid();
    HibernationConfiguration Read();
    Task<bool> SetEnabledAsync(bool enabled);
}

internal sealed record HibernationControls(HibernationConfiguration? Current, OperationAccess Access,
    bool CanDisable = false, bool CanRestore = false, bool Review = false, bool RequiresElevationForChange = false,
    bool HasReceipt = false);

internal sealed class HibernationService(IHibernationPlatform platform, FunctionalStateStore store, IHistoryService history)
{
    private const string Key = "hibernation";
    private sealed record Receipt(int Version, string Owner, HibernationConfiguration Before,
        HibernationConfiguration? After = null, bool Restoring = false);

    internal Task<HibernationControls> ReadAsync(CancellationToken token) => Task.Run(() =>
    {
        try
        {
            var current = platform.Read();
            token.ThrowIfCancellationRequested();
            var access = platform.Access();
            var receipt = ReadReceipt();
            if (receipt is null) return new HibernationControls(current, access,
                CanDisable: access == OperationAccess.Available && current.CanSuspend,
                RequiresElevationForChange: access == OperationAccess.RequiresElevation && current.CanSuspend);
            var owned = string.Equals(receipt.Owner, platform.UserSid(), StringComparison.Ordinal);
            var verified = owned && !receipt.Restoring && receipt.After == current;
            return new HibernationControls(current, access, CanRestore: access == OperationAccess.Available && verified,
                Review: !verified, RequiresElevationForChange: access == OperationAccess.RequiresElevation && verified, HasReceipt: true);
        }
        catch (Exception error) when (Expected(error)) { return new HibernationControls(null, OperationAccess.Unsupported, Review: true); }
    }, token);

    internal async Task<WindowsActionResult> ChangeAsync(HibernationControls observed, bool restore, bool confirmed)
    {
        if (!confirmed) return Failure("Message.ChangeCanceled");
        var result = await Task.Run(() => ChangeCoreAsync(observed, restore)).ConfigureAwait(false);
        try
        {
            await history.AddAsync(new HistoryRecord
            {
                Type = HistoryType.Tweak, Target = LocalizationService.Source("Optimization.Hibernation"),
                Details = LocalizationService.Source(restore ? "Optimization.RestorePrevious" : "Optimization.DisableHibernation"),
                Status = result.Success ? HistoryStatus.Success : HistoryStatus.Failure, Message = result.Message,
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (Expected(error) || error is Microsoft.Data.Sqlite.SqliteException)
        { return result with { Message = result.Message + LocalizationService.Source("Message.HistoryUnavailable") }; }
        return result;
    }

    private async Task<WindowsActionResult> ChangeCoreAsync(HibernationControls observed, bool restore)
    {
        var journalled = false;
        try
        {
            if (platform.Access() != OperationAccess.Available) return Failure("Optimization.HibernationBlocked");
            using var operation = store.Lock();
            var receipt = ReadReceipt();
            var owner = platform.UserSid();
            var current = platform.Read();
            if (current != observed.Current) return Failure("Message.TheSettingOrOptionChangedSinceTheLast");
            if (restore)
            {
                if (receipt is null || receipt.Owner != owner || receipt.Restoring || receipt.After != current)
                    return Failure("Message.TheSettingOrOptionChangedSinceTheLast");
                receipt = receipt with { Restoring = true };
            }
            else
            {
                if (receipt is not null || !current.CanSuspend) return Failure("Optimization.HibernationBlocked");
                receipt = new(1, owner, current);
            }

            store.Save(Key, receipt, replace: restore);
            journalled = true;
            if (platform.Access() != OperationAccess.Available || platform.Read() != current ||
                !string.Equals(platform.UserSid(), owner, StringComparison.Ordinal))
            {
                if (restore) store.Save(Key, receipt with { Restoring = false }, replace: true);
                else store.Delete(Key);
                return Failure("Message.TheSettingOrOptionChangedSinceTheLast");
            }
            if (!await platform.SetEnabledAsync(restore).ConfigureAwait(false))
                return Failure("Message.CouldNotVerifyTheRequestedSettingTheRecovery");

            var after = platform.Read();
            if (platform.Access() != OperationAccess.Available || (restore
                ? after != receipt.Before
                : !after.IsOff || !SameRelatedSettings(receipt.Before, after)))
                return Failure("Message.CouldNotVerifyTheRequestedSettingTheRecovery");

            if (restore) store.Delete(Key);
            else store.Save(Key, receipt with { After = after }, replace: true);
            return new(true, LocalizationService.Source(restore
                ? "Message.PreviousSettingRestoredAndVerified" : "Message.ChangeAppliedAndVerified"));
        }
        catch (Exception error) when (Expected(error))
        {
            return Failure(journalled ? "Message.CouldNotVerifyTheRequestedSettingTheRecovery"
                : error is UnauthorizedAccessException ? "Message.YouDoNotHavePermissionToChangeThis" : "Optimization.HibernationBlocked");
        }
    }

    private static bool SameRelatedSettings(HibernationConfiguration before, HibernationConfiguration after) =>
        before.FastStartupPreference == after.FastStartupPreference && before.MenuPreference == after.MenuPreference
        && after.ConfiguredSize is null or 0;

    private Receipt? ReadReceipt()
    {
        var receipt = store.Read<Receipt>(Key);
        if (receipt is not null && (receipt.Version != 1 || string.IsNullOrEmpty(receipt.Owner)
            || receipt.Before?.CanSuspend != true || (receipt.Restoring && receipt.After is null)
            || receipt.After is { } after && (!after.IsOff || !SameRelatedSettings(receipt.Before, after))))
            throw new InvalidDataException("Invalid hibernation recovery state.");
        return receipt;
    }

    private static WindowsActionResult Failure(string key) => new(false, LocalizationService.Source(key));
    private static bool Expected(Exception error) => StartupErrors.Expected(error) || error is InvalidDataException or JsonException;
}

internal sealed class WindowsHibernationPlatform : IHibernationPlatform
{
    public OperationAccess Access()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) return OperationAccess.Unsupported;
        if (!WindowsOptimizationPlatform.MatchesInteractiveUser()) return OperationAccess.WrongUser;
        using var version = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        // HORM/UWF are available on Enterprise, Education and IoT. Use native administration on those editions.
        if (!SupportedEdition(version?.GetValue("EditionID") as string)) return OperationAccess.Unsupported;
        if (WindowsManagementAuthority.Read() != ManagementAuthority.Local || HasPolicy()) return OperationAccess.PolicyManaged;
        return WindowsSessionCapabilities.AdministratorAccess;
    }

    internal static bool SupportedEdition(string? edition) => edition is
        "Core" or "CoreN" or "CoreSingleLanguage" or "CoreCountrySpecific" or "Professional" or "ProfessionalN";

    private static bool HasPolicy()
    {
        using var power = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Power\PowerSettings");
        using var system = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\System");
        using var explorer = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\Explorer");
        using var mdm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\PolicyManager\current\device\Power");
        using var start = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\PolicyManager\current\device\Start");
        return power is not null && (power.SubKeyCount != 0 || power.ValueCount != 0)
            || system?.GetValue("HiberbootEnabled") is not null
            || explorer?.GetValue("ShowHibernateOption") is not null
            || mdm?.GetValue("AllowHibernate_ProviderSet") is 1
            || start?.GetValue("HideHibernate_ProviderSet") is 1;
    }

    public string UserSid() => WindowsSessionCapabilities.CurrentUserSid();
    public HibernationConfiguration Read() => WindowsOptimizationProbes.ReadHibernationConfiguration();

    public async Task<bool> SetEnabledAsync(bool enabled)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"))
        {
            WorkingDirectory = Environment.SystemDirectory,
        };
        start.ArgumentList.Add("/hibernate");
        start.ArgumentList.Add(enabled ? "on" : "off");
        // An operation already started by powercfg may continue in the OS. Hold the recovery lock until it exits.
        var result = await ProcessRunner.RunAsync(start, terminateOnCancellation: false).ConfigureAwait(false);
        return !result.StartFailed && result.HasExitCode && result.ExitCode == 0;
    }
}
