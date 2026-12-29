using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Controls;

/// <summary>一个数值卡片：标签、大号数值和单位，可以带进度条和说明。</summary>
public sealed partial class StatTile : UserControl
{
    /// <summary><see cref="Percent"/> 为负数时不显示进度条。</summary>
    public const double NoPercent = -1;

    public static readonly DependencyProperty LabelProperty = Text(nameof(Label));
    public static readonly DependencyProperty ValueProperty = Text(nameof(Value));
    public static readonly DependencyProperty UnitProperty = Text(nameof(Unit));
    public static readonly DependencyProperty DetailProperty = Text(nameof(Detail));
    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(double), typeof(StatTile), new PropertyMetadata(NoPercent));

    public static readonly DependencyProperty ValueSizeProperty =
        DependencyProperty.Register(nameof(ValueSize), typeof(double), typeof(StatTile), new PropertyMetadata(22.0));

    public StatTile() => InitializeComponent();

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    /// <summary>数值的字号。</summary>
    public double ValueSize
    {
        get => (double)GetValue(ValueSizeProperty);
        set => SetValue(ValueSizeProperty, value);
    }

    private Visibility HasPercent(double percent) => percent < 0 ? Visibility.Collapsed : Visibility.Visible;

    private Visibility HasText(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    private static DependencyProperty Text(string name)
        => DependencyProperty.Register(name, typeof(string), typeof(StatTile), new PropertyMetadata(""));
}
