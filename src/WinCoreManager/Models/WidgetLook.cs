namespace WinCoreManager.Models;

/// <summary>Cards is the look the widget always had, so it stays the default.</summary>
public enum WidgetLayout { Cards, Compact, Orbit }

/// <summary>Theme colours, never free values: each theme already gives them readable contrast.</summary>
public enum WidgetColor { Components, Blue, Teal, Violet, Amber, Rose, Neutral }

[Flags]
public enum WidgetItems { Cpu = 1, Gpu = 2, Ram = 4, Volume = 8, Components = 15, Temperature = 16, Graphs = 32, All = 63 }

/// <summary>Everything the user chooses about how the widget looks.</summary>
public sealed record WidgetLook(WidgetLayout Layout, WidgetItems Items, WidgetColor Color, int Size, int Opacity)
{
    internal const int MinimumSize = 80, MaximumSize = 150;
    internal static readonly WidgetLook Default = new(WidgetLayout.Cards, WidgetItems.All, WidgetColor.Components, 100, AppSettings.DefaultWidgetOpacity);

    internal static WidgetLook From(AppSettings settings) => new(Named(settings.WidgetLayout, WidgetLayout.Cards),
        // A widget with no component would be an empty window.
        (settings.WidgetItems & (int)WidgetItems.Components) == 0 ? WidgetItems.All : (WidgetItems)settings.WidgetItems & WidgetItems.All,
        Named(settings.WidgetColor, WidgetColor.Components), Math.Clamp(settings.WidgetSize, MinimumSize, MaximumSize), settings.WidgetOpacity);

    internal void SaveTo(AppSettings settings) => (settings.WidgetLayout, settings.WidgetItems, settings.WidgetColor, settings.WidgetSize, settings.WidgetOpacity) =
        (Layout.ToString(), (int)Items, Color.ToString(), Size, Opacity);

    internal string Brush(string component) => Color switch
    {
        WidgetColor.Blue => "WidgetCpuBrush",
        WidgetColor.Teal => "WidgetGpuBrush",
        WidgetColor.Violet => "WidgetRamBrush",
        WidgetColor.Amber => "WidgetDiskBrush",
        WidgetColor.Rose => "WidgetNetBrush",
        WidgetColor.Neutral => "TextPrimaryBrush",
        _ => component,
    };

    private static T Named<T>(string? name, T fallback) where T : struct, Enum =>
        Enum.TryParse<T>(name, out var value) && Enum.IsDefined(value) ? value : fallback;
}
