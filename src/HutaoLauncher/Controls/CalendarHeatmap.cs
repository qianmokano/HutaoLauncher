using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace HutaoLauncher.Controls;

/// <param name="Level">0 表示没有，1–4 由浅到深。</param>
public sealed record HeatDay(DateOnly Date, int Level, string Text);

/// <summary>日历热力图：每列一周，从周日开始，下方标出月份。</summary>
public sealed partial class CalendarHeatmap : Panel
{
    private const double Gap = 2;
    private const double LabelWidth = 18;
    private const double MonthHeight = 18;

    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(nameof(Days), typeof(IReadOnlyList<HeatDay>),
        typeof(CalendarHeatmap), new PropertyMetadata(null, (x, _) => ((CalendarHeatmap)x).Rebuild()));

    /// <summary>连续的日期，第一天必须是周日。</summary>
    public IReadOnlyList<HeatDay>? Days
    {
        get => (IReadOnlyList<HeatDay>?)GetValue(DaysProperty);
        set => SetValue(DaysProperty, value);
    }

    private readonly List<(FrameworkElement Element, int Row)> _weekdays = [];
    private readonly List<(FrameworkElement Element, int Column)> _months = [];
    private readonly List<FrameworkElement> _cells = [];

    private int Columns => Math.Max(1, (_cells.Count + 6) / 7);

    private void Rebuild()
    {
        Children.Clear();
        _weekdays.Clear();
        _months.Clear();
        _cells.Clear();
        if (Days is not { Count: > 0 } days)
            return;

        foreach (var (text, row) in new[] { ("一", 1), ("三", 3), ("五", 5) })
            _weekdays.Add((Label(text), row));
        for (var i = 0; i < days.Count; i++)
        {
            var day = days[i];
            var cell = new Rectangle
            {
                Style = Find(day.Level == 0 ? "HeatEmptyStyle" : "HeatStyle"),
                Opacity = day.Level == 0 ? 1 : day.Level / 4.0,
            };
            ToolTipService.SetToolTip(cell, day.Text);
            AutomationProperties.SetName(cell, day.Text);
            _cells.Add(cell);
            Children.Add(cell);

            // 月份标在包含当月 1 日的那一周；离上一个太近时换掉上一个，只会出现在最左边
            if (i % 7 != 0 || (i > 0 && day.Date.Day > 7))
                continue;
            if (_months.Count > 0 && i / 7 - _months[^1].Column < 3)
            {
                Children.Remove(_months[^1].Element);
                _months.RemoveAt(_months.Count - 1);
            }
            _months.Add((Label($"{day.Date.Month} 月"), i / 7));
        }

        TextBlock Label(string text)
        {
            var label = new TextBlock { Text = text, FontSize = 10, Style = Find("TileLabelStyle"), TextWrapping = TextWrapping.NoWrap };
            Children.Add(label);
            return label;
        }

        static Style Find(string key) => (Style)Application.Current.Resources[key];
    }

    private double CellSize(double width) => Math.Clamp((width - LabelWidth + Gap) / Columns - Gap, 2, 20);

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 600 : available.Width;
        if (_cells.Count == 0)
            return new Size(width, 0);
        var size = CellSize(width);
        foreach (var cell in _cells)
            cell.Measure(new Size(size, size));
        foreach (var (label, _) in _weekdays.Concat(_months))
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(width, 7 * (size + Gap) + MonthHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (_cells.Count == 0)
            return final;
        var size = CellSize(final.Width);
        var pitch = size + Gap;
        for (var i = 0; i < _cells.Count; i++)
            _cells[i].Arrange(new Rect(LabelWidth + i / 7 * pitch, i % 7 * pitch, size, size));
        foreach (var (label, row) in _weekdays)
            label.Arrange(new Rect(0, row * pitch + (size - label.DesiredSize.Height) / 2, LabelWidth, label.DesiredSize.Height));
        foreach (var (label, column) in _months)
            label.Arrange(new Rect(LabelWidth + column * pitch, 7 * pitch + 2, label.DesiredSize.Width, label.DesiredSize.Height));
        return final;
    }
}
