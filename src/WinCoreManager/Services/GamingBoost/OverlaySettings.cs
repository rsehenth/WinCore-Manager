using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinCoreManager.Services.GamingBoost;

public enum OverlayPreset { Performance, Minimal, Neon, Competitive, Hardware }

public enum OverlayMetric
{
    Fps, AverageFps, LowOne, LowPointOne, FrameTime, FpsGraph, FrameTimeGraph, Stutters,
    CpuUsage, CpuClock, CpuTemperature,
    GpuUsage, GpuClock, GpuTemperature, GpuPower, VideoMemory,
    Memory, Disk, SessionTime,
}

public enum OverlayAnchor { TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight, Custom }

public enum OverlayDensity { Compact, Normal, Comfortable }

/// <summary>
/// How the in-game overlay looks and where it sits. It is data: the global default in gaming-boost.json, or the
/// one of a profile. A value this version does not know falls back to its default instead of losing the file.
/// </summary>
public sealed record OverlaySettings
{
    public const double MinimumFont = 10, MaximumFont = 28, MinimumScale = 0.6, MaximumScale = 2;

    [JsonConverter(typeof(TolerantEnum<OverlayPreset>))] public OverlayPreset Preset { get; init; }
    public string Background { get; init; } = "#0B1020";
    public string Text { get; init; } = "#F4F7FF";
    public string Accent { get; init; } = "#57DCF5";
    public string Graph { get; init; } = "#8C7CFF";
    /// <summary>Opacity of the background only; text stays solid.</summary>
    public double Opacity { get; init; } = 0.82;
    public double FontSize { get; init; } = 14;
    public double Scale { get; init; } = 1;
    public double Spacing { get; init; } = 6;
    /// <summary>Distance to the edge of the screen.</summary>
    public double Margin { get; init; } = 16;
    public double Border { get; init; } = 1;
    public double Corner { get; init; } = 12;
    public bool Titles { get; init; } = true;
    public bool Units { get; init; } = true;
    public bool Graphs { get; init; } = true;
    public bool Bars { get; init; } = true;
    /// <summary>Shown metrics, in order.</summary>
    [JsonConverter(typeof(MetricList))] public IReadOnlyList<OverlayMetric> Metrics { get; init; } = [];
    public bool Horizontal { get; init; }
    [JsonConverter(typeof(TolerantEnum<OverlayDensity>))] public OverlayDensity Density { get; init; } = OverlayDensity.Normal;
    [JsonConverter(typeof(TolerantEnum<OverlayAnchor>))] public OverlayAnchor Anchor { get; init; }
    /// <summary>Position for <see cref="OverlayAnchor.Custom"/> as a share of the free space, so it survives resolution and scale changes.</summary>
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>Device name of the monitor; empty follows the game.</summary>
    public string Monitor { get; init; } = "";
    public bool OnlyOverGame { get; init; } = true;
    public bool ShowInSession { get; init; }
    /// <summary>Start measuring when the session starts. Off by default: measuring may ask for administrator permission.</summary>
    public bool MeasureInSession { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; init; }

    public bool Equals(OverlaySettings? other) => other is not null && Metrics.SequenceEqual(other.Metrics) &&
        EqualsIgnoringMetrics(other);

    private bool EqualsIgnoringMetrics(OverlaySettings o) =>
        (Preset, Background, Text, Accent, Graph, Opacity, FontSize, Scale) == (o.Preset, o.Background, o.Text, o.Accent, o.Graph, o.Opacity, o.FontSize, o.Scale) &&
        (Spacing, Margin, Border, Corner, Titles, Units, Graphs, Bars) == (o.Spacing, o.Margin, o.Border, o.Corner, o.Titles, o.Units, o.Graphs, o.Bars) &&
        (Horizontal, Density, Anchor, X, Y, Monitor, OnlyOverGame, ShowInSession) == (o.Horizontal, o.Density, o.Anchor, o.X, o.Y, o.Monitor, o.OnlyOverGame, o.ShowInSession) &&
        MeasureInSession == o.MeasureInSession;

    public override int GetHashCode() => HashCode.Combine(Preset, Scale, Metrics.Count, Anchor);

    public static OverlaySettings For(OverlayPreset preset) => preset switch
    {
        OverlayPreset.Minimal => new()
        {
            Preset = preset, Opacity = 0.5, FontSize = 13, Spacing = 4, Border = 0, Corner = 8, Graphs = false, Bars = false,
            Horizontal = true, Density = OverlayDensity.Compact,
            Metrics = [OverlayMetric.Fps, OverlayMetric.FrameTime, OverlayMetric.CpuUsage, OverlayMetric.GpuUsage],
        },
        OverlayPreset.Neon => new()
        {
            Preset = preset, Background = "#07060F", Accent = "#FF4FD8", Graph = "#2FE6FF", Opacity = 0.84, Border = 1.5, Corner = 16,
            Metrics = [OverlayMetric.Fps, OverlayMetric.LowOne, OverlayMetric.FpsGraph, OverlayMetric.FrameTimeGraph,
                OverlayMetric.CpuUsage, OverlayMetric.GpuUsage, OverlayMetric.GpuTemperature],
        },
        OverlayPreset.Competitive => new()
        {
            Preset = preset, Background = "#000000", Text = "#FFFFFF", Accent = "#FFE14D", Opacity = 0.62, FontSize = 17, Spacing = 10,
            Border = 0, Corner = 6, Graphs = false, Bars = false, Horizontal = true, Anchor = OverlayAnchor.TopCenter, Margin = 8,
            Metrics = [OverlayMetric.Fps, OverlayMetric.LowOne, OverlayMetric.FrameTime],
        },
        OverlayPreset.Hardware => new()
        {
            Preset = preset, Background = "#0E1424", Accent = "#4CC9F0", Graph = "#4CC9F0", Opacity = 0.88, FontSize = 13, Graphs = false,
            Metrics = [OverlayMetric.Fps, OverlayMetric.CpuUsage, OverlayMetric.CpuClock, OverlayMetric.CpuTemperature,
                OverlayMetric.GpuUsage, OverlayMetric.GpuClock, OverlayMetric.GpuTemperature, OverlayMetric.GpuPower, OverlayMetric.VideoMemory,
                OverlayMetric.Memory, OverlayMetric.Disk],
        },
        _ => new()
        {
            Preset = OverlayPreset.Performance,
            Metrics = [OverlayMetric.Fps, OverlayMetric.AverageFps, OverlayMetric.LowOne, OverlayMetric.FrameTime, OverlayMetric.FrameTimeGraph,
                OverlayMetric.CpuUsage, OverlayMetric.GpuUsage, OverlayMetric.GpuTemperature, OverlayMetric.Memory, OverlayMetric.VideoMemory,
                OverlayMetric.SessionTime],
        },
    };

    /// <summary>The look of another preset (or the original of this one). Position and session choices are the user's and stay.</summary>
    public OverlaySettings WithPreset(OverlayPreset preset) => For(preset) with
    {
        Anchor = Anchor, X = X, Y = Y, Monitor = Monitor, Margin = Margin, Scale = Scale,
        OnlyOverGame = OnlyOverGame, ShowInSession = ShowInSession, MeasureInSession = MeasureInSession,
    };

    /// <summary>Every value inside its range. A file edited by hand or written by a later version stays usable.</summary>
    public OverlaySettings Normalized()
    {
        var preset = Enum.IsDefined(Preset) ? Preset : OverlayPreset.Performance;
        var fallback = For(preset);
        var metrics = (Metrics ?? []).Where(Enum.IsDefined).Distinct().ToArray();
        return this with
        {
            Preset = preset,
            Background = Color(Background, fallback.Background), Text = Color(Text, fallback.Text),
            Accent = Color(Accent, fallback.Accent), Graph = Color(Graph, fallback.Graph),
            Opacity = Within(Opacity, 0, 1, fallback.Opacity),
            FontSize = Within(FontSize, MinimumFont, MaximumFont, fallback.FontSize),
            Scale = Within(Scale, MinimumScale, MaximumScale, 1),
            Spacing = Within(Spacing, 0, 24, fallback.Spacing),
            Margin = Within(Margin, 0, 200, fallback.Margin),
            Border = Within(Border, 0, 4, fallback.Border),
            Corner = Within(Corner, 0, 24, fallback.Corner),
            Metrics = metrics.Length == 0 ? fallback.Metrics : metrics,
            Density = Enum.IsDefined(Density) ? Density : OverlayDensity.Normal,
            Anchor = Enum.IsDefined(Anchor) ? Anchor : OverlayAnchor.TopLeft,
            X = Within(X, 0, 1, 0), Y = Within(Y, 0, 1, 0),
            Monitor = Monitor is { Length: <= 64 } && !Monitor.Any(char.IsControl) ? Monitor : "",
        };
    }

    /// <summary>"#RRGGBB" in capitals, or the fallback.</summary>
    public static string Color(string? value, string fallback)
    {
        var text = value?.Trim().TrimStart('#') ?? "";
        return text.Length == 6 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)
            ? "#" + text.ToUpperInvariant() : fallback;
    }

    private static double Within(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;

    private sealed class TolerantEnum<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var value) && Enum.IsDefined(value))
                return value;
            reader.Skip();
            return default;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }

    private sealed class MetricList : JsonConverter<IReadOnlyList<OverlayMetric>>
    {
        public override IReadOnlyList<OverlayMetric> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            var metrics = new List<OverlayMetric>();
            foreach (var item in document.RootElement.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && Enum.TryParse<OverlayMetric>(item.GetString(), ignoreCase: true, out var metric)) metrics.Add(metric);
            return metrics;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<OverlayMetric> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var metric in value) writer.WriteStringValue(metric.ToString());
            writer.WriteEndArray();
        }
    }
}
