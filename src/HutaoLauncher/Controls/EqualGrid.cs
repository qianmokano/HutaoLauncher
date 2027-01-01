using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace HutaoLauncher.Controls;

/// <summary>把子元素排成等宽的列，放不下时换行；同一行等高。</summary>
public sealed partial class EqualGrid : Panel
{
    /// <summary>为 0 时全部排在一行。</summary>
    public double MinItemWidth { get; set; }
    public double Spacing { get; set; }
    /// <summary>为 0 时不限制。</summary>
    public int MaxColumns { get; set; }
    /// <summary>减少列数，让每一行都排满，例如 6 个元素只会排成 6、3、2 或 1 列。</summary>
    public bool FillRows { get; set; }

    private int ColumnsFor(double width)
    {
        var columns = Children.Count;
        if (MinItemWidth > 0 && !double.IsInfinity(width))
            columns = Math.Min(columns, (int)((width + Spacing) / (MinItemWidth + Spacing)));
        if (MaxColumns > 0)
            columns = Math.Min(columns, MaxColumns);
        columns = Math.Max(1, columns);
        while (FillRows && Children.Count % columns != 0)
            columns--;
        return columns;
    }

    private double ItemWidth(double width, int columns) => Math.Max(0, (width - Spacing * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size available)
    {
        var columns = ColumnsFor(available.Width);
        var infinite = double.IsInfinity(available.Width);
        var slot = new Size(infinite ? double.PositiveInfinity : ItemWidth(available.Width, columns), double.PositiveInfinity);
        double height = 0, widest = 0;
        foreach (var row in Children.Chunk(columns))
        {
            double tallest = 0;
            foreach (var child in row)
            {
                child.Measure(slot);
                tallest = Math.Max(tallest, child.DesiredSize.Height);
                widest = Math.Max(widest, child.DesiredSize.Width);
            }
            height += tallest + (height > 0 ? Spacing : 0);
        }
        return new Size(infinite ? widest * columns + Spacing * (columns - 1) : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = ColumnsFor(final.Width);
        var width = ItemWidth(final.Width, columns);
        double y = 0;
        foreach (var row in Children.Chunk(columns))
        {
            var tallest = row.Max(x => x.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++)
                row[i].Arrange(new Rect(i * (width + Spacing), y, width, tallest));
            y += tallest + Spacing;
        }
        return final;
    }
}
