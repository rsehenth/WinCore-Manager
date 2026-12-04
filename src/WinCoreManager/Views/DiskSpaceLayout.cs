using System.Windows;
using WinCoreManager.Services.DiskSpace;

namespace WinCoreManager.Views;

internal static class DiskSpaceLayout
{
    public const int MapLimit = 32;

    public static DiskMapItem[] Items(DiskDirectory directory, IReadOnlyList<DiskFile> ranking)
    {
        var candidates = directory.Children.Take(MapLimit)
            .Select(child => new DiskMapItem(child, null, child.LogicalBytes))
            .Concat(ranking.Where(file => file.Directory == directory).Take(MapLimit)
                .Select(file => new DiskMapItem(null, file, file.LogicalBytes)))
            .Where(item => item.Bytes > 0)
            .OrderByDescending(item => item.Bytes)
            .Take(MapLimit - 1)
            .ToList();

        var rest = Math.Max(0, directory.LogicalBytes);
        foreach (var item in candidates)
            rest = Math.Max(0, rest - item.Bytes);
        if (rest > 0)
            candidates.Add(new(null, null, rest));

        return candidates.OrderByDescending(item => item.Bytes).ToArray();
    }

    public static Rect[] Arrange(IReadOnlyList<DiskMapItem> items, Rect bounds)
    {
        var rectangles = new Rect[items.Count];
        if (items.Count > 0)
            Place(0, items.Count, items.Sum(item => (double)item.Bytes), bounds);
        return rectangles;

        void Place(int start, int end, double sum, Rect area)
        {
            if (sum <= 0)
                return;
            if (end - start == 1)
            {
                rectangles[start] = area;
                return;
            }

            double first = items[start].Bytes;
            var split = start + 1;
            while (split < end - 1 && first + items[split].Bytes / 2d < sum / 2d)
                first += items[split++].Bytes;

            // Sum the smaller side independently so very small items survive floating-point rounding.
            var second = 0d;
            for (var index = split; index < end; index++)
                second += items[index].Bytes;
            var firstFraction = first / sum;
            var secondFraction = second / sum;
            if (area.Width >= area.Height)
            {
                var width = first <= second ? area.Width * firstFraction : area.Width - area.Width * secondFraction;
                var remainder = first <= second ? area.Width - width : area.Width * secondFraction;
                Place(start, split, first, new(area.X, area.Y, width, area.Height));
                Place(split, end, second, new(area.X + width, area.Y, remainder, area.Height));
            }
            else
            {
                var height = first <= second ? area.Height * firstFraction : area.Height - area.Height * secondFraction;
                var remainder = first <= second ? area.Height - height : area.Height * secondFraction;
                Place(start, split, first, new(area.X, area.Y, area.Width, height));
                Place(split, end, second, new(area.X, area.Y + height, area.Width, remainder));
            }
        }
    }

    public static IEnumerable<DiskFile> FilterFiles(IEnumerable<DiskFile> files, string name, string extension)
    {
        name = name.Trim();
        extension = extension.Trim().TrimStart('.');
        return files.Where(file => (file.Name.Contains(name, StringComparison.OrdinalIgnoreCase) || file.Path.Contains(name, StringComparison.OrdinalIgnoreCase))
            && (extension.Length == 0 || file.Extension.AsSpan().TrimStart('.').Equals(extension, StringComparison.OrdinalIgnoreCase)));
    }
}

internal sealed record DiskMapItem(DiskDirectory? Folder, DiskFile? File, long Bytes)
{
    public object? Target => (object?)Folder ?? File;
    public string? Name => Folder?.Name ?? File?.Name;
    public string? Path => Folder?.Path ?? File?.Path;
}

internal readonly struct DiskMapScale(long smallest, long largest)
{
    private static readonly string[] Keys =
        ["DiskMapDarkOrangeBrush", "DiskMapOrangeBrush", "DiskMapAmberBrush", "DiskMapGreenBrush", "DiskMapTealBrush", "DiskMapBlueBrush"];

    public static ReadOnlySpan<string> BrushKeys => Keys;
    private readonly long minimum = Math.Max(1, smallest);

    public int Band(long bytes)
    {
        if (bytes <= 0)
            return Keys.Length - 1;
        if (bytes >= largest)
            return 0;
        if (bytes <= minimum)
            return Keys.Length - 1;

        // A log scale resolves skewed sizes. Near-equal sizes use relative linear distances
        // to preserve distinctions even between adjacent byte counts near long.MaxValue.
        var span = largest - minimum;
        var offset = bytes - minimum;
        var position = span < minimum
            ? (double)offset / span
            : Math.Log(1 + (double)offset / minimum) / Math.Log(1 + (double)span / minimum);
        return Keys.Length - 1 - Math.Min(Keys.Length - 1, (int)(position * Keys.Length));
    }
}
