namespace WinCoreManager.Services.ProcessMonitor;

internal enum CpuPattern { Insufficient, Normal, Spike, Persistent }

internal sealed class CpuWindow
{
    private const int Capacity = 20;
    private readonly double?[] _values = new double?[Capacity];
    private int _next, _count, _valid, _elevated;
    private double _sum;

    internal void Push(double? rate)
    {
        if (_values[_next] is { } expired)
        {
            _sum -= expired;
            _valid--;
            if (expired >= 15) _elevated--;
        }
        _values[_next] = rate is >= 0 and <= 100 ? rate : null;
        if (_values[_next] is { } added)
        {
            _sum += added;
            _valid++;
            if (added >= 15) _elevated++;
        }
        _next = (_next + 1) % Capacity;
        _count = Math.Min(_count + 1, Capacity);
    }

    internal int Count => _count;

    internal double? Average => _count >= 10 && _valid >= _count - 2 ? _sum / _valid : null;

    internal CpuPattern Pattern => Average switch
    {
        null => CpuPattern.Insufficient,
        >= 20 when _elevated >= _count * 0.8 => CpuPattern.Persistent,
        _ when _values[(_next + Capacity - 1) % Capacity] is >= 20 => CpuPattern.Spike,
        _ => CpuPattern.Normal
    };

    internal double?[] Copy() => Enumerable.Range(0, _count)
        .Select(i => _values[(_next - _count + Capacity + i) % Capacity]).ToArray();

    internal void Reset()
    {
        Array.Clear(_values);
        _next = _count = _valid = _elevated = 0;
        _sum = 0;
    }
}
