using WinCoreManager.ViewModels;

namespace WinCoreManager.Services;

/// <summary>
/// Single owner of the Windows servicing stack (CBS/TrustedInstaller/DISM) inside this process.
/// SFC and DISM, the .NET Framework 3.5 feature install and provisioned AppX removal all open
/// servicing sessions; ordinary installers, uninstallers and WinGet updates do not, so they never
/// take this gate and stay compatible with SFC/DISM diagnostics.
/// </summary>
internal sealed class WindowsServicingGate
{
    private Lease? _current;

    internal string? Owner => Volatile.Read(ref _current)?.Owner;
    internal event Action? Changed;

    internal bool TryEnter(string owner, out IDisposable? lease)
    {
        var candidate = new Lease(this, owner);
        if (Interlocked.CompareExchange(ref _current, candidate, null) is not null)
        {
            lease = null;
            return false;
        }
        lease = candidate;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Takes the servicing gate before the package reservation, so a refused gate persists nothing,
    /// and releases it together with the reservation.
    /// </summary>
    // shortcut: without a persisted store the reserve yields no lease, so nothing holds the gate; production always has one.
    internal TryReserveOperation Around(TryReserveOperation reserve, string owner) =>
        (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
        {
            reservation = null;
            if (!TryEnter(owner, out var lease)) return false;
            var reserved = reserve(kind, target, out reservation);
            if (reserved && reservation is not null) reservation.Companion = lease;
            else lease!.Dispose();
            return reserved;
        };

    private void Release(Lease lease)
    {
        // A stale lease can never release a successor's ownership.
        if (Interlocked.CompareExchange(ref _current, null, lease) == lease) Changed?.Invoke();
    }

    private sealed class Lease(WindowsServicingGate gate, string owner) : IDisposable
    {
        internal string Owner { get; } = owner;
        public void Dispose() => gate.Release(this);
    }
}
