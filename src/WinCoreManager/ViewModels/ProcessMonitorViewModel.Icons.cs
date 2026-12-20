using System.Windows.Media;
using System.Windows.Threading;

namespace WinCoreManager.ViewModels;

public sealed partial class ProcessMonitorViewModel
{
    private const int IconBatchSize = 12;
    private readonly HashSet<ProcessRow> _visibleIconRows = [];
    private Task _readingIcons = Task.CompletedTask;
    private CancellationTokenSource? _iconReads;

    internal async Task WaitForIconsAsync()
    {
        while (true)
        {
            var task = _readingIcons;
            await task;
            if (ReferenceEquals(task, _readingIcons)) return;
        }
    }

    private bool NeedsIcons => _active && Tab is 0 or 1 or 2;

    private IEnumerable<ProcessRow> IconRows() => Tab switch
    {
        0 => _highlights.Select(card => card.Row).OfType<ProcessRow>(),
        1 => CurrentRows,
        2 => _recommendations.Select(card => card.Row).OfType<ProcessRow>(),
        _ => []
    };

    internal void PrioritizeIcon(ProcessRow row)
    {
        if (!NeedsIcons || Tab != 1 || row.IconAttempted || _visibleIconRows.Count >= 128) return;
        _visibleIconRows.Add(row);
        RequestIcons();
    }

    private void UpdateIconDemand()
    {
        _visibleIconRows.Clear();
        _iconReads?.Cancel();
        RequestIcons();
    }

    private void RequestIcons()
    {
        if (_closed || !NeedsIcons || _iconReads is not null) return;
        var rows = IconRows();
        if (!rows.Any(CanLoadIcon)) return;
        var reads = new CancellationTokenSource();
        _iconReads = reads;
        _readingIcons = LoadIconsAsync(_readingIcons, reads);
    }

    private static bool CanLoadIcon(ProcessRow row) =>
        !row.Exited && !row.IconAttempted && row.Sample.Id.Verified && row.Sample.Path is not null;

    private async Task LoadIconsAsync(Task previous, CancellationTokenSource reads)
    {
        var token = reads.Token;
        try
        {
            await previous;
            token.ThrowIfCancellationRequested();
            // Let the virtualizing table realize the first viewport before reading the first batch.
            await Dispatcher.Yield(DispatcherPriority.Background);
            var rows = IconRows();
            var pending = rows.Where(CanLoadIcon).GroupBy(row => row.Sample.Path!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var paths = _visibleIconRows.Where(CanLoadIcon).Select(row => row.Sample.Path!)
                    .Concat(pending.Keys).Where(pending.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(IconBatchSize).ToArray();
                _visibleIconRows.RemoveWhere(row => !CanLoadIcon(row) || paths.Contains(row.Sample.Path!, StringComparer.OrdinalIgnoreCase));
                var icons = await Task.Run(() => ReadIcons(paths, token), token);
                token.ThrowIfCancellationRequested();
                for (var i = 0; i < paths.Length; i++)
                {
                    var path = paths[i];
                    foreach (var row in pending[path])
                    {
                        if (!CanLoadIcon(row) || !string.Equals(row.Sample.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                        row.IconAttempted = true;
                        row.Icon = icons[i];
                    }
                    pending.Remove(path);
                }
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_iconReads, reads)) _iconReads = null;
            reads.Dispose();
            if (!_closed && NeedsIcons) RequestIcons();
        }
    }

    private ImageSource?[] ReadIcons(string[] paths, CancellationToken token)
    {
        var icons = new ImageSource?[paths.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            try { icons[i] = _metadata.ReadProcessIcon(paths[i], token); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException)
            {
                // The row retains its neutral fallback.
            }
        }
        return icons;
    }
}
