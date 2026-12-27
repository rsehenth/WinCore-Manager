using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.Services.Tools;

/// <summary>Asks a program to close with the checks of Process Monitor: same user, never Windows, security or WinCore programs, and never by force.</summary>
internal static class LockingProcessCloser
{
    /// <summary>Null when the process that was shown no longer exists.</summary>
    internal static Task<ProcessOutcome?> CloseAsync(LockingProcess process, CancellationToken token) => Task.Run(async () =>
    {
        var inventory = new WindowsProcessInventory();
        if (inventory.Read(token, includeWindows: false).Samples.FirstOrDefault(sample => sample.Id == process.Id) is not { } target) return (ProcessOutcome?)null;
        var actions = new ProcessActions(inventory, new ProcessMetadata());
        var prepared = actions.Prepare(target, ProcessAction.Close, token);
        return prepared.Plan is null ? prepared.Outcome
            : (await actions.ExecuteAsync(prepared.Plan, request => Task.FromResult(request()), () => true, token).ConfigureAwait(false))[0].Outcome;
    }, token);
}
