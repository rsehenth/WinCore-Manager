using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services;

internal readonly record struct WinGetDownloadSample(double Downloaded, double Total, double? BytesPerSecond)
{
    internal double Percent => 100 * Downloaded / Total;
    internal double? RemainingSeconds => BytesPerSecond is > 0 && Downloaded < Total
        ? (Total - Downloaded) / BytesPerSecond : null;
}

// WinGet's console reporter abbreviates binary sizes. A line represents one transfer,
// and its rounded values are only suitable for presentation.
internal sealed partial class WinGetDownloadProgress
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StaleInterval = TimeSpan.FromSeconds(5);
    private static readonly NumberFormatInfo DecimalComma = new() { NumberDecimalSeparator = "," };
    private (double Bytes, long Time)? _anchor;
    private double? _rate;
    private int _intervals;
    private long _lastAdvance;
    private WinGetDownloadSample? _sample;

    internal static string StripControls(string line) => TerminalControls().Replace(line, string.Empty).Trim();
    internal static bool IsByteProgress(string line) => ByteProgress().IsMatch(line);
    internal static bool IsUnmeasuredFrame(string line) => UnmeasuredFrame().IsMatch(line);

    internal bool Observe(string line, long now)
    {
        var match = ByteProgress().Match(line);
        if (!match.Success) return false;

        var downloaded = Bytes(match.Groups[1].ValueSpan, match.Groups[2].ValueSpan);
        var total = Bytes(match.Groups[3].ValueSpan, match.Groups[4].ValueSpan);
        if (total is <= 0 or >= ulong.MaxValue || downloaded < 0 || downloaded > total)
        {
            Reset();
            return true;
        }

        if (_sample is not { } previous || previous.Total != total || downloaded < previous.Downloaded ||
            Stopwatch.GetElapsedTime(_lastAdvance, now) > StaleInterval)
        {
            _anchor = (downloaded, now);
            _lastAdvance = now;
            _rate = null;
            _intervals = 0;
        }
        else if (downloaded > previous.Downloaded)
        {
            var anchor = _anchor!.Value;
            var elapsed = Stopwatch.GetElapsedTime(anchor.Time, now);
            if (elapsed >= SampleInterval)
            {
                var instant = (downloaded - anchor.Bytes) / elapsed.TotalSeconds;
                _rate = _rate is { } rate ? rate + 0.3 * (instant - rate) : instant;
                if (_intervals < 2) _intervals++;
                _anchor = (downloaded, now);
            }
            _lastAdvance = now;
        }

        _sample = new(downloaded, total, _intervals >= 2 && downloaded < total ? _rate : null);
        return true;
    }

    internal WinGetDownloadSample? Read(long now) => _sample is { } sample &&
        Stopwatch.GetElapsedTime(_lastAdvance, now) > StaleInterval
            ? sample with { BytesPerSecond = null } : _sample;

    internal void Reset()
    {
        _sample = null;
        _anchor = null;
        _rate = null;
        _intervals = 0;
    }

    private static double Bytes(ReadOnlySpan<char> value, ReadOnlySpan<char> unit)
    {
        var scale = char.ToUpperInvariant(unit[0]) switch
        {
            'E' => 60, 'P' => 50, 'T' => 40, 'G' => 30, 'M' => 20, 'K' => 10, _ => 0,
        };
        return double.Parse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            value.Contains(',') ? DecimalComma : NumberFormatInfo.InvariantInfo) * (1L << scale);
    }

    [GeneratedRegex(@"\x1b\[[0-?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]", RegexOptions.CultureInvariant)]
    private static partial Regex TerminalControls();

    [GeneratedRegex(@"\A[\s\u2580-\u259f]*(-?[0-9]{1,15}(?:[.,][0-9]{1,2})?)\s+([KMGTPE]i?B|B)\s*/\s*(-?[0-9]{1,15}(?:[.,][0-9]{1,2})?)\s+([KMGTPE]i?B|B)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ByteProgress();

    [GeneratedRegex(@"\A[\s\u2580-\u259f]*(?:\[?[0-9]{1,3}(?:[.,][0-9]{1,2})?\s*%\]?|[0-9]{1,15}(?:[.,][0-9]{1,2})?\s+(?:[KMGTPE]i?B|B))\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UnmeasuredFrame();

    // The URL follows the exact, localized CLI download prefix. Accepting arbitrary
    // installer messages like "Downloading component" would enable false progress.
    internal static string? FindUpdatePhase(string line)
    {
        if (DownloadStart().IsMatch(line)) return "UpdateOperation.Downloading";
        if (line.StartsWith("Installer hash does not match", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("O hash do instalador não corresponde", StringComparison.OrdinalIgnoreCase))
            return "UpdateOperation.Progress.HashMismatch";
        if (line == Localization.LocalizationService.Source("UpdateOperation.WaitingForExternalInstaller"))
            return "UpdateOperation.Progress.WaitingForInstaller";
        return line switch
        {
            "Successfully verified installer hash" or "Hash do instalador verificado com êxito" => "UpdateOperation.Progress.HashVerified",
            "Starting package install..." or "Iniciando a instalação do pacote..." => "UpdateOperation.Installing",
            "Successfully installed" or "Instalado com êxito" => "UpdateOperation.Progress.Processing",
            "Installing dependencies:" or "Instalando dependências:" => "UpdateOperation.Progress.Dependencies",
            _ => null,
        };
    }

    [GeneratedRegex(@"\A(?:Downloading|Baixando) https?://\S+\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DownloadStart();
}
