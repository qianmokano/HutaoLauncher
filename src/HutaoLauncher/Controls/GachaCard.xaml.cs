using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace HutaoLauncher.Controls;

/// <summary>一个卡池的统计，以及可以切换的五星、四星列表。</summary>
public sealed partial class GachaCard : UserControl
{
    public static readonly DependencyProperty PoolProperty =
        DependencyProperty.Register(nameof(Pool), typeof(GachaPoolCard), typeof(GachaCard), new PropertyMetadata(null));

    public static readonly DependencyProperty ShowFourStarsProperty =
        DependencyProperty.Register(nameof(ShowFourStars), typeof(bool), typeof(GachaCard), new PropertyMetadata(false));

    public GachaCard() => InitializeComponent();

    public GachaPoolCard? Pool
    {
        get => (GachaPoolCard?)GetValue(PoolProperty);
        set => SetValue(PoolProperty, value);
    }

    public bool ShowFourStars
    {
        get => (bool)GetValue(ShowFourStarsProperty);
        set => SetValue(ShowFourStarsProperty, value);
    }

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        ShowFourStars = (string)button.Tag == "4";
        // 点击已选中的一项时会被取消选中，需要恢复
        button.IsChecked = true;
    }

    private void Row_Entered(object sender, PointerRoutedEventArgs e) => App.Gacha.Highlight((string)((FrameworkElement)sender).Tag);

    private void Row_Exited(object sender, PointerRoutedEventArgs e) => App.Gacha.Highlight(null);

    private bool? IsFive(bool showFourStars) => !showFourStars;

    private bool? IsFour(bool showFourStars) => showFourStars;

    private Visibility Not(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
