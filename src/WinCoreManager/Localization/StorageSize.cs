using System.Globalization;
using System.Text.RegularExpressions;

namespace WinCoreManager.Localization;

internal static partial class StorageSize
{
    internal const long Kilobyte = 1_000;
    internal const long Megabyte = 1_000_000;
    internal const long Gigabyte = 1_000_000_000;
    internal const int Kibibyte = 1 << 10;
    internal const int Mebibyte = 1 << 20;
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];
    private static readonly string[] MemoryUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    internal static decimal Megabytes(decimal bytes) => bytes / Megabyte;
    internal static decimal Gigabytes(decimal bytes) => bytes / Gigabyte;
    internal static double BinaryMegabytesToDecimal(double value) => value * Mebibyte / Megabyte;

    internal static string Format(decimal bytes, CultureInfo? culture = null, int decimals = 2) =>
        FormatCore(bytes, culture, decimals, Units.Length - 1);

    // RAM, video memory and cache are sized in binary multiples; disks, files and transfers stay decimal.
    internal static string FormatMemory(decimal bytes, CultureInfo? culture = null, int decimals = 2) =>
        FormatCore(bytes, culture, decimals, MemoryUnits.Length - 1, MemoryUnits, Kibibyte);

    internal static string FormatRate(decimal bytesPerSecond, CultureInfo? culture = null, int decimals = 2) =>
        FormatCore(bytesPerSecond, culture, decimals, 4) + "/s";

    private static string FormatCore(decimal bytes, CultureInfo? culture, int decimals, int maximumUnit,
        string[]? units = null, int step = (int)Kilobyte)
    {
        culture ??= LocalizationService.Current.Culture;
        var index = 0;
        while (index < maximumUnit && Math.Abs(decimal.Round(bytes, decimals)) >= step)
        {
            bytes /= step;
            index++;
        }
        var format = decimals == 0 ? "0" : "0." + new string('#', decimals);
        return $"{bytes.ToString(format, culture)} {(units ?? Units)[index]}";
    }

    // Both values share the unit chosen by the total. The downloaded value is truncated so it never
    // reaches the total before the last byte arrives.
    internal static string FormatPair(decimal downloaded, decimal total, CultureInfo? culture = null)
    {
        culture ??= LocalizationService.Current.Culture;
        var index = 0;
        decimal scale = 1;
        while (index < Units.Length - 1 && total / scale >= Kilobyte)
        {
            scale *= Kilobyte;
            index++;
        }
        var unitValue = total / scale;
        var decimals = index > 0 && unitValue < 10 ? 1 : 0;
        var format = decimals == 0 ? "N0" : "N1";
        var done = decimal.Round(downloaded / scale, decimals, MidpointRounding.ToZero);
        return $"{done.ToString(format, culture)} / {unitValue.ToString(format, culture)} {Units[index]}";
    }

    // Older history may contain explicit binary sizes in either supported locale.
    // Convert the value printed in the record without changing the stored text.
    internal static string ConvertLegacyHistory(string text, CultureInfo culture) =>
        LegacySize().Replace(text, match =>
        {
            var number = match.Groups[1].Value;
            if (!decimal.TryParse(number.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var value))
                return match.Value;
            var power = "KMGTPE".IndexOf(match.Groups[2].Value[0]) + 1;
            return Format(value * (1L << (power * 10)), culture) + match.Groups[3].Value;
        });

    [GeneratedRegex(@"(?<![\w.,/\\])([0-9]{1,9}(?:[.,][0-9]{1,6})?) ([KMGTPE])iB(/s)?(?=$|\s|[,;:).](?![\w/\\]))",
        RegexOptions.CultureInvariant)]
    private static partial Regex LegacySize();
}
