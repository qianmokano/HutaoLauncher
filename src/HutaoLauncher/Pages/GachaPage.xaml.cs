using HutaoLauncher.Controls;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace HutaoLauncher.Pages;

public sealed partial class GachaPage : Page
{
    // 离开页面后同步仍会继续，所以共用一个实例，回来时能看到进度
    public GachaViewModel ViewModel => App.Gacha;

    public GachaPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.RefreshAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Sync_Click(object sender, RoutedEventArgs e) => await ViewModel.SyncAsync(full: false);

    private async void FullSync_Click(object sender, RoutedEventArgs e) => await ViewModel.SyncAsync(full: true);

    private async void CacheSync_Click(object sender, RoutedEventArgs e) => await ViewModel.SyncFromCacheAsync(full: false);

    private async void Share_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { Uid: { } uid, HasPools: true })
            await GachaShareDialog.ShowAsync(XamlRoot, uid, ViewModel.Pools);
    }

    private async void Uigf_Click(object sender, RoutedEventArgs e)
        => await Windows.System.Launcher.LaunchUriAsync(new Uri("https://uigf.org"));

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { FileTypeFilter = { ".json" } };
        if (await picker.PickSingleFileAsync() is { } file)
            await ViewModel.ImportAsync(file.Path);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Uid is not { } uid)
            return;
        var picker = new FileSavePicker(App.Window.AppWindow.Id)
        {
            SuggestedFileName = $"UIGF_{uid}_{DateTime.Now:yyyyMMdd}",
            DefaultFileExtension = ".json",
            FileTypeChoices = { ["UIGF"] = [".json"] },
        };
        if (await picker.PickSaveFileAsync() is { } file)
            await ViewModel.ExportAsync(uid, file.Path);
    }
}
