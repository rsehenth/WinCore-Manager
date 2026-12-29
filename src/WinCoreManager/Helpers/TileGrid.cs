using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Helpers;

/// <summary>Grade fluida: quantas colunas iguais couberem com ao menos <see cref="MinItemWidth"/>; sem sobras órfãs largas.</summary>
public sealed class TileGrid : Panel
{
    public double MinItemWidth { get; set; } = 240;
    public bool FillLastRow { get; set; }
    /// <summary>Com uma coluna a menos quando sobraria um único item na última linha (5 itens: 3 + 2 em vez de 4 + 1).</summary>
    public bool NoOrphan { get; set; }
    /// <summary>Cada item entra na coluna mais baixa, sem o vão das linhas de alturas diferentes.</summary>
    public bool Masonry { get; set; }
    /// <summary>Few items keep the width of a column instead of stretching over the whole row.</summary>
    public bool KeepColumns { get; set; }

    // Coluna de cada item: só é refeita quando mudam os itens ou o número de colunas, para um cartão não saltar
    // de lugar a cada amostra.
    private UIElement[] _placed = [];
    private int[] _slots = [];

    private Size Stack(Size available, double width, bool arrange)
    {
        var columns = Columns(width);
        var cell = width / columns;
        var visible = InternalChildren.Cast<UIElement>().Where(child => child.Visibility != Visibility.Collapsed).ToArray();
        if (!arrange)
            foreach (var child in visible) child.Measure(new(cell, double.PositiveInfinity));
        var heights = new double[columns];
        var keep = _slots.Length == visible.Length && _placed.SequenceEqual(visible) && _slots.All(slot => slot < columns) &&
            _slots.Distinct().Count() == Math.Min(columns, visible.Length);
        var slots = keep ? _slots : new int[visible.Length];
        for (var i = 0; i < visible.Length; i++)
        {
            if (!keep) slots[i] = Array.IndexOf(heights, heights.Min());
            var height = visible[i].DesiredSize.Height;
            if (arrange) visible[i].Arrange(new(slots[i] * cell, heights[slots[i]], cell, height));
            heights[slots[i]] += height;
        }
        (_placed, _slots) = (visible, slots);
        return arrange ? available : new(width, heights.Max());
    }

    private int Columns(double width)
    {
        if (KeepColumns) return Math.Max(1, (int)(width / MinItemWidth));
        var visible = InternalChildren.Cast<UIElement>().Count(child => child.Visibility != Visibility.Collapsed);
        var columns = Math.Clamp((int)(width / MinItemWidth), 1, Math.Max(1, visible));
        // 4 itens em 3 colunas deixariam um sozinho: prefira 2 x 2.
        if (NoOrphan && columns > 2 && visible % columns == 1) return columns - 1;
        return visible == 4 && columns == 3 ? 2 : columns;
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? MinItemWidth * InternalChildren.Count : available.Width;
        if (Masonry) return Stack(available, width, arrange: false);
        var columns = Columns(width);
        var visible = InternalChildren.Cast<UIElement>().Count(child => child.Visibility != Visibility.Collapsed);
        double height = 0, row = 0;
        var index = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var rowSlots = FillLastRow ? Math.Min(columns, visible - index / columns * columns) : columns;
            child.Measure(new(width / rowSlots, double.PositiveInfinity));
            row = Math.Max(row, child.DesiredSize.Height);
            if (++index % columns == 0) { height += row; row = 0; }
        }
        return new(width, height + row);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Masonry) return Stack(final, final.Width, arrange: true);
        var columns = Columns(final.Width);
        var visible = InternalChildren.Cast<UIElement>().Where(child => child.Visibility != Visibility.Collapsed).ToArray();
        double top = 0;
        foreach (var row in visible.Chunk(columns))
        {
            var cell = final.Width / (FillLastRow ? row.Length : columns);
            var height = row.Max(child => child.DesiredSize.Height);
            for (var column = 0; column < row.Length; column++)
                row[column].Arrange(new(column * cell, top, cell, height));
            top += height;
        }
        return final;
    }
}
