using System.Runtime.InteropServices;
using static WinCoreManager.Services.Hardware.PdhNative;

namespace WinCoreManager.Services.Hardware;

/// <summary>
/// Serves the three WDDM GPU classes from PDH, the documented interface to the same counters that WMI exposes at a much higher
/// cost. Rows keep the WMI names and rounding. Every other class, and any GPU class PDH cannot open, still goes to WMI.
/// </summary>
internal sealed class PdhGpuCounters(IHardwareWmi wmi) : IHardwareWmi, IDisposable
{
    private const string ClassPrefix = "Win32_PerfFormattedData_GPUPerformanceCounters_";
    private static readonly TimeSpan RateSample = TimeSpan.FromMilliseconds(500);
    // A longer gap means the reading was suspended: averaging across it would describe the past.
    private static readonly TimeSpan MaxRateSpan = TimeSpan.FromSeconds(20);

    private readonly Dictionary<string, Set?> _sets = new(StringComparer.Ordinal);

    public WmiResult Read(string scope, string className, string columns, CancellationToken token, string? filter = null) =>
        (scope == HardwareWmi.Cim && filter is null ? Counters(className, token) : null) ?? wmi.Read(scope, className, columns, token, filter);

    public WmiResult Associated(string scope, string path, string association, string resultClass, string columns, CancellationToken token) =>
        wmi.Associated(scope, path, association, resultClass, columns, token);

    private WmiResult? Counters(string className, CancellationToken token)
    {
        if (!className.StartsWith(ClassPrefix, StringComparison.Ordinal)) return null;
        if (!_sets.TryGetValue(className, out var set))
            _sets[className] = set = className[ClassPrefix.Length..] switch
            {
                "GPUEngine" => Set.Open("GPU Engine", ("UtilizationPercentage", "Utilization Percentage")),
                "GPUAdapterMemory" => Set.Open("GPU Adapter Memory", ("DedicatedUsage", "Dedicated Usage"), ("SharedUsage", "Shared Usage")),
                "GPUProcessMemory" => Set.Open("GPU Process Memory", ("DedicatedUsage", "Dedicated Usage"), ("SharedUsage", "Shared Usage")),
                _ => null,
            };
        return set?.Read(token);
    }

    public void Dispose()
    {
        foreach (var set in _sets.Values) set?.Dispose();
        _sets.Clear();
    }

    /// <summary>Rows by instance. A value PDH does not vouch for is left out, never reported as zero.</summary>
    internal static WmiResult Rows(IEnumerable<(string Column, string Instance, double? Value)> values)
    {
        var rows = new List<WmiRow>();
        var byInstance = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var (column, instance, value) in values)
        {
            if (!byInstance.TryGetValue(instance, out var row))
            {
                // PDH numbers repeated instances ("name#1"); the reader rejects duplicates by their original name.
                var name = instance.IndexOf('#') is > 0 and var mark ? instance[..mark] : instance;
                byInstance[instance] = row = new(StringComparer.Ordinal) { ["Name"] = name };
                rows.Add(new(instance, row));
            }
            if (value is >= 0) row[column] = (ulong)Math.Round(value.Value);
        }
        return new(rows.Count > 0 ? ReadingState.Available : ReadingState.NoReading, rows);
    }

    private sealed class Set : IDisposable
    {
        private readonly nint _query;
        private readonly (string Column, nint Counter)[] _counters;
        private readonly bool _isRate;
        private long _collectedAt;

        private Set(nint query, (string, nint)[] counters, bool isRate) => (_query, _counters, _isRate) = (query, counters, isRate);

        public static Set? Open(string counterSet, params (string Column, string Counter)[] counters)
        {
            if (PdhOpenQueryW(0, 0, out var query) != 0) return null;
            var handles = new (string, nint)[counters.Length];
            for (var i = 0; i < counters.Length; i++)
            {
                if (PdhAddEnglishCounterW(query, $@"\{counterSet}(*)\{counters[i].Counter}", 0, out var handle) != 0)
                {
                    _ = PdhCloseQuery(query);
                    return null;
                }
                handles[i] = (counters[i].Column, handle);
            }
            return new(query, handles, counterSet == "GPU Engine");
        }

        public WmiResult? Read(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_isRate && (_collectedAt == 0 || TimeProvider.System.GetElapsedTime(_collectedAt) > MaxRateSpan))
            {
                if (PdhCollectQueryData(_query) != 0) return null;
                if (token.WaitHandle.WaitOne(RateSample)) token.ThrowIfCancellationRequested();
            }
            if (PdhCollectQueryData(_query) != 0) return null;
            _collectedAt = TimeProvider.System.GetTimestamp();
            var values = new List<(string, string, double?)>();
            foreach (var (column, counter) in _counters)
                if (!Append(column, counter, values)) return null;
            return Rows(values);
        }

        private static unsafe bool Append(string column, nint counter, List<(string, string, double?)> values)
        {
            uint size = 0;
            // Instances can appear between the two calls: ask again with the new size.
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var buffer = size == 0 ? 0 : Marshal.AllocHGlobal((int)size);
                try
                {
                    var status = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out var count, buffer);
                    if (status == MoreData) continue;
                    if (status != 0) return false;
                    foreach (var item in new ReadOnlySpan<CounterItem>((void*)buffer, (int)count))
                        values.Add((column, new string((char*)item.Name), item.Status is 0 or 1 ? item.Number : null));
                    return true;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            return false;
        }

        public void Dispose() => _ = PdhCloseQuery(_query);
    }
}

internal static class PdhNative
{
    internal const uint FormatDouble = 0x200;
    internal const int MoreData = unchecked((int)0x800007D2);

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W. Status 0 and 1 are the two valid-data codes.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct CounterItem
    {
        [FieldOffset(0)] public nint Name;
        [FieldOffset(8)] public uint Status;
        [FieldOffset(16)] public double Number;
    }

    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int PdhOpenQueryW(nint source, nint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int PdhCollectQueryData(nint query);
    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint items);
    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int PdhCloseQuery(nint query);
}
