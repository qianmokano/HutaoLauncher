using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace HutaoLauncher.Pages;

public sealed partial class HomePage : Page
{
    public MainViewModel ViewModel => App.ViewModel;

    public HomePage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.RefreshPlayTimeAsync();

    private void Warning_Close(InfoBar sender, object args) => ViewModel.ClearWarning();

    private async void BrowseGame_Click(object sender, RoutedEventArgs e)
        => await BrowseAsync(ViewModel.AddGame, "请选择 YuanShen.exe（国服、B 服）或 GenshinImpact.exe（国际服）。");

    private async void BrowseBetterGi_Click(object sender, RoutedEventArgs e)
        => await BrowseAsync(ViewModel.SetBetterGi, "请选择 BetterGI 安装目录中的 BetterGI.exe。");

    private async Task BrowseAsync(Func<string, bool> accept, string hint)
    {
        // Windows App SDK 的选择器支持以管理员身份运行的程序
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { FileTypeFilter = { ".exe" } };
        var file = await picker.PickSingleFileAsync();
        if (file is null || accept(file.Path))
            return;
        await new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "不是正确的程序",
            Content = hint,
            CloseButtonText = "好",
        }.ShowAsync();
    }
}
