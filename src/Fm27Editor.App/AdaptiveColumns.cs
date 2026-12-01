using Avalonia;
using Avalonia.Controls;

namespace Fm27Editor.App;

/// <summary>Reflows existing editors without rebuilding or dropping their drafts.</summary>
internal sealed class AdaptiveColumns : Panel
{
    public double MinimumColumnWidth { get; init; } = 260;
    public int MaximumColumns { get; init; } = 3;
    public double Gap { get; init; } = 12;
    Control[] VisibleItems() => Children.Where(c => c.IsVisible && (c is not Panel panel || panel.Children.Count > 0)).ToArray();
    int Columns(double width, int count) => Math.Min(Math.Max(1, count), double.IsFinite(width)
        ? Math.Clamp((int)Math.Floor((width + Gap) / (MinimumColumnWidth + Gap)), 1, MaximumColumns) : MaximumColumns);
    protected override Size MeasureOverride(Size available)
    {
        var visible = VisibleItems();
        int columns = Columns(available.Width, visible.Length);
        double width = double.IsFinite(available.Width) ? Math.Max(0, (available.Width - Gap * (columns - 1)) / columns) : MinimumColumnWidth;
        double height = 0;
        for (int row = 0; row < visible.Length; row += columns)
        {
            double rowHeight = 0;
            foreach (var child in visible.Skip(row).Take(columns)) { child.Measure(new Size(width, double.PositiveInfinity)); rowHeight = Math.Max(rowHeight, child.DesiredSize.Height); }
            height += rowHeight + (row == 0 ? 0 : Gap);
        }
        return new Size(double.IsFinite(available.Width) ? available.Width : columns * width + (columns - 1) * Gap, height);
    }
    protected override Size ArrangeOverride(Size final)
    {
        var visible = VisibleItems();
        int columns = Columns(final.Width, visible.Length);
        double width = Math.Max(0, (final.Width - Gap * (columns - 1)) / columns), y = 0;
        for (int row = 0; row < visible.Length; row += columns)
        {
            var items = visible.Skip(row).Take(columns).ToArray(); double height = items.Max(c => c.DesiredSize.Height);
            for (int col = 0; col < items.Length; col++) items[col].Arrange(new Rect(col * (width + Gap), y, width, height));
            y += height + Gap;
        }
        return final;
    }
}
