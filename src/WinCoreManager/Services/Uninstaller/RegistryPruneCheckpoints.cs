using System.ComponentModel;
using System.IO;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

// A follow-up may use only the original handle retained by the value removal.
// Journal stamps alone cannot distinguish recreation of an empty key after restart.
internal sealed class RegistryPruneCheckpoints
{
    private sealed record Entry(Guid ReceiptId, long LastWrite, SafeRegistryHandle Handle, DateTimeOffset Until);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    internal void Save(string physical, Guid receiptId, long stamp, SafeRegistryHandle handle)
    {
        lock (_entries)
        {
            RemoveExpired();
            RemoveAt(physical);
            if (_entries.Count >= 8) RemoveAt(_entries.MinBy(entry => entry.Value.Until).Key);
            _entries.Add(physical, new(receiptId, stamp, handle, DateTimeOffset.UtcNow.AddMinutes(15)));
        }
    }

    internal Guid? Match(string physical, long stamp)
    {
        lock (_entries)
        {
            RemoveExpired();
            if (!_entries.TryGetValue(physical, out var entry) || entry.LastWrite != stamp) return null;
            try
            {
                if (string.Equals(WindowsStartupRunRegistry.KeyPath(entry.Handle), physical, StringComparison.OrdinalIgnoreCase) &&
                    WindowsResidueRegistry.QueryLeafInfo(entry.Handle, out var children, out var values) == stamp &&
                    children == 0 && values == 0)
                {
                    ResidueRegistryMutation.ReadReconstructibleSecurity(entry.Handle);
                    return entry.ReceiptId;
                }
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException) { }
            RemoveAt(physical);
            return null;
        }
    }

    internal void Forget(string physical)
    {
        lock (_entries) RemoveAt(physical);
    }

    internal void Clear()
    {
        lock (_entries)
        {
            foreach (var entry in _entries.Values) entry.Handle.Dispose();
            _entries.Clear();
        }
    }

    private void RemoveExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var path in _entries.Where(entry => entry.Value.Until <= now).Select(entry => entry.Key).ToArray())
            RemoveAt(path);
    }

    private void RemoveAt(string physical)
    {
        if (_entries.Remove(physical, out var entry)) entry.Handle.Dispose();
    }
}
