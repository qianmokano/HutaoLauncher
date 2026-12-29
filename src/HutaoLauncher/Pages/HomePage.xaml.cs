using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;

namespace HutaoLauncher.Pages;

public sealed partial class HomePage : Page
{
    public MainViewModel ViewModel => App.ViewModel;
    public HomeViewModel Overview => App.Home;
    public UpdateViewModel Update => App.Update;

    public HomePage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await Overview.RefreshAsync();

    private void Warning_Close(InfoBar sender, object args) => ViewModel.ClearWarning();

    private async void BrowseGame_Click(object sender, RoutedEventArgs e)
        => await ExePicker.PickAsync(this, ViewModel.AddGame, "请选择 YuanShen.exe（国服、B 服）或 GenshinImpact.exe（国际服）。");

    private void Glance_Click(object sender, RoutedEventArgs e) => App.Window.Open((string)((Button)sender).Tag);

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        ViewModel.TargetFps = double.Parse((string)button.Content);
        // 点击已选中的档位时会被取消选中，需要恢复
        button.IsChecked = true;
    }

    private bool? IsPreset(double fps, double preset) => fps == preset;

    private Visibility Not(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
