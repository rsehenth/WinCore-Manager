namespace WinCoreManager.Services.WindowsFeatures;

// A single bounded slot. Caller cancellation releases interest in the flight, not the result of another reader.
internal sealed class SessionQuery<T>(Func<CancellationToken, Task<T>> read, bool cancelWhenUnused)
{
    private readonly object _gate = new();
    private Flight? _current;
    private bool _closed;

    internal async Task<T> ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Flight flight;
        lock (_gate)
        {
            if (_closed) throw new OperationCanceledException();
            if (_current is null || _current.Task.IsFaulted || _current.Task.IsCanceled ||
                (_current.Cancelled && _current.Task.IsCompleted))
            {
                if (_current is { } previous) Retire(previous);
                var source = new CancellationTokenSource();
                var lifetime = source.Token;
                _current = new(source, Task.Run(() => read(lifetime), lifetime));
            }
            flight = _current;
            flight.Waiters++;
        }
        try
        {
            if (flight.Cancelled)
            {
                try { await flight.Task.WaitAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                return await ReadAsync(token).ConfigureAwait(false);
            }
            var result = await flight.Task.WaitAsync(token).ConfigureAwait(false);
            lock (_gate)
            {
                if (!ReferenceEquals(_current, flight) || flight.Cancelled)
                    throw new OperationCanceledException();
                return result;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (--flight.Waiters == 0 && cancelWhenUnused && !flight.Task.IsCompleted) Retire(flight);
            }
        }
    }

    internal void Invalidate(bool onlyCompleted = false, bool close = false)
    {
        lock (_gate)
        {
            _closed |= close;
            if (onlyCompleted && _current?.Task.IsCompleted == false) return;
            if (_current is { } flight) Retire(flight);
            _current = null;
        }
    }

    private static void Retire(Flight flight)
    {
        if (flight.Cancelled) return;
        flight.Cancelled = true;
        _ = DisposeFlightAsync(flight, flight.Source.CancelAsync());
    }

    private static async Task DisposeFlightAsync(Flight flight, Task cancellation)
    {
        try { await Task.WhenAll(flight.Task, cancellation).ConfigureAwait(false); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        finally { flight.Source.Dispose(); }
    }

    private sealed record Flight(CancellationTokenSource Source, Task<T> Task)
    {
        internal int Waiters;
        internal bool Cancelled;
    }
}
