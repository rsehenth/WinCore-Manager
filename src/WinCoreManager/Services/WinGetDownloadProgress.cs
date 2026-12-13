using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services;

internal readonly record struct WinGetDownloadSample(
    double Downloaded,
    double Total,
    double? BytesPerSecond,
    double? ReportedPercent = null,
    double? EstimatedRemainingSeconds = null,
    bool IsMeasuringEta = false)
{
    internal bool HasSizes => Total > 0;
    internal double Percent => HasSizes ? 100 * Downloaded / Total : (ReportedPercent ?? 0);
    internal double? RemainingSeconds => EstimatedRemainingSeconds ?? (HasSizes && BytesPerSecond is > 0 && Downloaded < Total
        ? (Total - Downloaded) / BytesPerSecond : null);
}

internal enum WinGetProgressObservation { None, Measured, Indeterminate, UnmeasuredSize }

// WinGet's console reporter abbreviates binary sizes. A line represents one transfer,
// and its rounded values are only suitable for presentation.
internal sealed partial class WinGetDownloadProgress
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StaleInterval = TimeSpan.FromSeconds(5);
    private static readonly NumberFormatInfo DecimalComma = new() { NumberDecimalSeparator = "," };
    private (double Bytes, long Time)? _anchor;
    private (double Percent, long Time)? _percentAnchor;
    private double? _rate;
    private double? _percentRate;
    private int _intervals;
    private long _lastAdvance;
    private WinGetDownloadSample? _sample;

    internal static string StripControls(string line) => TerminalControls().Replace(line, string.Empty).Trim();
    internal static bool IsByteProgress(string line) => ByteProgress().IsMatch(line);
    internal static double? ReadPercent(string line)
    {
        var match = PercentProgress().Match(line);
        return match.Success && double.TryParse(match.Groups[1].ValueSpan, NumberStyles.AllowDecimalPoint,
            line.Contains(',') ? DecimalComma : CultureInfo.InvariantCulture, out var percent) && percent is >= 0 and <= 100
            ? percent : null;
    }

    internal static bool IsUnmeasuredFrame(string line) => UnmeasuredFrame().IsMatch(line);
    internal static bool IsUnmeasuredSizeFrame(string line) => UnmeasuredSizeFrame().IsMatch(line);

    internal static IReadOnlyList<string> SplitTerminalFrames(string rawLine) =>
        rawLine.Contains('\x1b') ? CursorFrameBoundary().Split(rawLine) : [rawLine];

    internal static bool TryReadOscProgress(string rawLine, out int state, out double percent)
    {
        state = 0;
        percent = 0;
        if (!rawLine.Contains('\x1b')) return false;
        var matches = OscProgress().Matches(rawLine);
        if (matches.Count == 0) return false;
        var last = matches[^1];
        state = int.Parse(last.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
        if (last.Groups[2].Success && int.TryParse(last.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            percent = Math.Clamp(value, 0, 100);
        return true;
    }

    internal static bool IsTransientFrame(string cleanLine)
    {
        var trimmed = cleanLine.Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed is "-" or "\\" or "|" or "/") return true;
        if (IsByteProgress(trimmed) || ReadPercent(trimmed) is not null || IsUnmeasuredSizeFrame(trimmed)) return true;
        var compact = trimmed.Replace(" ", string.Empty);
        return compact.Any(ch => ch is >= '\u2580' and <= '\u259f') &&
               compact.All(ch => char.IsAsciiDigit(ch) || ch is >= '\u2580' and <= '\u259f' or '[' or ']' or '%' or '.' or ',' or '=' or '-');
    }

    internal static bool TryReadInstallProgress(string rawLine, string cleanLine, out double? percent)
    {
        if (ReadPercent(cleanLine) is { } textPercent)
        {
            percent = textPercent;
            return true;
        }
        if (IsTransientFrame(cleanLine) && TryReadOscProgress(rawLine, out var state, out var oscPercent))
        {
            if (state == 1)
            {
                percent = oscPercent;
                return true;
            }
            if (state == 3)
            {
                percent = null;
                return true;
            }
        }
        if (IsUnmeasuredSizeFrame(cleanLine))
        {
            percent = null;
            return true;
        }
        percent = null;
        return false;
    }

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

        if (_sample is not { HasSizes: true } previous || previous.Total != total || downloaded < previous.Downloaded)
        {
            _anchor = (downloaded, now);
            _lastAdvance = now;
            _rate = null;
            _percentAnchor = null;
            _percentRate = null;
            _intervals = 0;
        }
        else if (Stopwatch.GetElapsedTime(_lastAdvance, now) > StaleInterval)
        {
            _anchor = (downloaded, now);
            _rate = null;
            _intervals = 0;
            if (downloaded > previous.Downloaded) _lastAdvance = now;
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

        var measuring = _intervals < 2 && downloaded < total && Stopwatch.GetElapsedTime(_lastAdvance, now) <= StaleInterval;
        _sample = new(downloaded, total, _intervals >= 2 && downloaded < total ? _rate : null, IsMeasuringEta: measuring);
        return true;
    }

    internal WinGetProgressObservation ObserveProgress(string rawLine, string cleanLine, long now)
    {
        if (Observe(cleanLine, now)) return WinGetProgressObservation.Measured;

        if (ReadPercent(cleanLine) is { } textPercent)
        {
            ObservePercent(textPercent, now);
            return WinGetProgressObservation.Measured;
        }

        if (_sample is not { HasSizes: true } && IsTransientFrame(cleanLine) &&
            TryReadOscProgress(rawLine, out var state, out var oscPercent))
        {
            if (state == 1)
            {
                ObservePercent(oscPercent, now);
                return WinGetProgressObservation.Measured;
            }
            if (state == 3)
            {
                Reset();
                return WinGetProgressObservation.Indeterminate;
            }
        }

        if (IsUnmeasuredSizeFrame(cleanLine))
        {
            Reset();
            return WinGetProgressObservation.UnmeasuredSize;
        }

        if (IsTransientFrame(cleanLine))
            return WinGetProgressObservation.Indeterminate;

        return WinGetProgressObservation.None;
    }

    private void ObservePercent(double percent, long now)
    {
        if (_sample is not { HasSizes: false, ReportedPercent: { } previous } || percent < previous)
        {
            _percentAnchor = (percent, now);
            _lastAdvance = now;
            _percentRate = null;
            _anchor = null;
            _rate = null;
            _intervals = 0;
        }
        else if (Stopwatch.GetElapsedTime(_lastAdvance, now) > StaleInterval)
        {
            _percentAnchor = (percent, now);
            _percentRate = null;
            _intervals = 0;
            if (percent > previous) _lastAdvance = now;
        }
        else if (percent > previous)
        {
            var anchor = _percentAnchor!.Value;
            var elapsed = Stopwatch.GetElapsedTime(anchor.Time, now);
            if (elapsed >= SampleInterval)
            {
                var instant = (percent - anchor.Percent) / elapsed.TotalSeconds;
                _percentRate = _percentRate is { } rate ? rate + 0.3 * (instant - rate) : instant;
                if (_intervals < 2) _intervals++;
                _percentAnchor = (percent, now);
            }
            _lastAdvance = now;
        }

        var remaining = _intervals >= 2 && percent < 100 && _percentRate is > 0
            ? (100 - percent) / _percentRate.Value : (double?)null;
        var measuring = _intervals < 2 && percent < 100 && Stopwatch.GetElapsedTime(_lastAdvance, now) <= StaleInterval;
        _sample = new(0, 0, null, ReportedPercent: percent, EstimatedRemainingSeconds: remaining, IsMeasuringEta: measuring);
    }

    internal WinGetDownloadSample? Read(long now)
    {
        if (_sample is not { } sample) return null;
        if (Stopwatch.GetElapsedTime(_lastAdvance, now) > StaleInterval)
            return sample with { BytesPerSecond = null, EstimatedRemainingSeconds = null, IsMeasuringEta = false };
        return sample;
    }

    internal void Reset()
    {
        _sample = null;
        _anchor = null;
        _percentAnchor = null;
        _rate = null;
        _percentRate = null;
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

    [GeneratedRegex(@"\x1b\[[0-?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b[@-Z\\-_=>]|[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]", RegexOptions.CultureInvariant)]
    private static partial Regex TerminalControls();

    [GeneratedRegex(@"\x1b\[(?:[0-9]+(?:;[0-9]+)?[Hf]|(?:1)?G|2[JK])", RegexOptions.CultureInvariant)]
    private static partial Regex CursorFrameBoundary();

    [GeneratedRegex(@"\x1b\]9;4;([0-4])(?:;([0-9]{1,3}))?(?:\x07|\x1b\\)", RegexOptions.CultureInvariant)]
    private static partial Regex OscProgress();

    [GeneratedRegex(@"\A[\s\u2580-\u259f]*(-?[0-9]{1,15}(?:[.,][0-9]{1,2})?)\s+([KMGTPE]i?B|B)\s*/\s*(-?[0-9]{1,15}(?:[.,][0-9]{1,2})?)\s+([KMGTPE]i?B|B)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ByteProgress();

    [GeneratedRegex(@"\A[\s\u2580-\u259f\[]*([0-9]{1,3}(?:[.,][0-9]{1,2})?)\s*%\]?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PercentProgress();

    [GeneratedRegex(@"\A[\s\u2580-\u259f]*(?:\[?[0-9]{1,3}(?:[.,][0-9]{1,2})?\s*%\]?|[0-9]{1,15}(?:[.,][0-9]{1,2})?\s+(?:[KMGTPE]i?B|B))\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UnmeasuredFrame();

    [GeneratedRegex(@"\A[\s\u2580-\u259f]*[0-9]{1,15}(?:[.,][0-9]{1,2})?\s+(?:[KMGTPE]i?B|B)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UnmeasuredSizeFrame();

    // The URL follows the exact, localized CLI download prefix. Accepting arbitrary
    // installer messages like "Downloading component" would enable false progress.
    internal static string? FindUpdatePhase(string line)
    {
        if (DownloadStart().IsMatch(line)) return "UpdateOperation.Downloading";
        if (line.StartsWith("Installer hash does not match", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("O hash do instalador não corresponde", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("Hash del instalador no coincide", StringComparison.OrdinalIgnoreCase))
            return "UpdateOperation.Progress.HashMismatch";
        if (line == Localization.LocalizationService.Source("UpdateOperation.WaitingForExternalInstaller"))
            return "UpdateOperation.Progress.WaitingForInstaller";
        return line switch
        {
            "Successfully verified installer hash" or "Hash do instalador verificado com êxito" or
                "Hash del instalador verificado correctamente" or "Hash del instalador comprobado correctamente" => "UpdateOperation.Progress.HashVerified",
            "Starting package install..." or "Iniciando a instalação do pacote..." or
                "Iniciando la instalación del paquete..." => "UpdateOperation.Installing",
            "Successfully installed" or "Instalado com êxito" or "Instalado correctamente" or
                "La instalación se completó correctamente" => "UpdateOperation.Progress.Processing",
            "Installing dependencies:" or "Instalando dependências:" or "Instalando dependencias:" => "UpdateOperation.Progress.Dependencies",
            _ => null,
        };
    }

    [GeneratedRegex(@"\A(?:Downloading|Baixando|Descargando) https?://\S+\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DownloadStart();
}
