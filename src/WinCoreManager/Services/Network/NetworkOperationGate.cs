using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network;

public interface INetworkOperationGate
{
    bool IsBusy { get; }
    string? CurrentOperation { get; }
    IDisposable? TryAcquire(string operation);
}

public sealed class NetworkOperationGate : INetworkOperationGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _state = new();
    private string? _current;
    private int _busy;

    public bool IsBusy => Volatile.Read(ref _busy) == 1;

    public string? CurrentOperation
    {
        get
        {
            lock (_state) return _current;
        }
    }

    public IDisposable? TryAcquire(string operation)
    {
        if (!_gate.Wait(0)) return null;
        lock (_state) _current = operation;
        Volatile.Write(ref _busy, 1);
        return new Lease(this);
    }

    private void Release()
    {
        lock (_state)
        {
            _current = null;
            Volatile.Write(ref _busy, 0);
        }
        _gate.Release();
    }

    private sealed class Lease(NetworkOperationGate owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.Release();
        }
    }
}

public sealed class NetworkSocketGate
{
    private readonly SemaphoreSlim _semaphore;
    private int _active;

    public NetworkSocketGate(int limit = NetworkScanOptions.MaxSocketOperations)
    {
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        Limit = limit;
        _semaphore = new SemaphoreSlim(limit, limit);
    }

    public int Limit { get; }
    public int ActiveCount => Volatile.Read(ref _active);

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _active);
        return new Lease(this);
    }

    private void Release()
    {
        Interlocked.Decrement(ref _active);
        _semaphore.Release();
    }

    private sealed class Lease(NetworkSocketGate owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.Release();
        }
    }
}
