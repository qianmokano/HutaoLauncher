using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Controls;

/// <summary>启动页的背景，铺满整个窗口，包括标题栏和侧栏下面。</summary>
public sealed partial class HomeBackdrop : UserControl
{
    public NewsViewModel News => App.News;

    public HomeBackdrop()
    {
        InitializeComponent();
        News.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(News.Background) && News.Background is null)
                Fallback.Visibility = Visibility.Visible;
        };
    }

    /// <summary>图片显示后隐藏下面的背景，否则上面的玻璃可能一直使用它的颜色。</summary>
    private void Image_Opened(object sender, RoutedEventArgs e) => Fallback.Visibility = Visibility.Collapsed;

    private void Image_Failed(object sender, ExceptionRoutedEventArgs e) => Fallback.Visibility = Visibility.Visible;

    /// <summary>侧栏现在的宽度，它下面的背景要调暗或调亮，图标才看得清。</summary>
    public double PaneWidth
    {
        set
        {
            PaneScrim.Width = value;
            TitleScrim.Margin = new Thickness(value, 0, 0, 0);
        }
    }
}
