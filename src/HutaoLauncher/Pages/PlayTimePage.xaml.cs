using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace HutaoLauncher.Pages;

public sealed partial class PlayTimePage : Page
{
    public PlayTimeViewModel ViewModel { get; } = new(App.PlayTime);

    public PlayTimePage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.RefreshAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var file = StarwardImporter.FindDatabase();
        if (file is null)
        {
            // 便携版 Starward 不写注册表，请用户选择数据库文件
            var picker = new FileOpenPicker(App.Window.AppWindow.Id) { FileTypeFilter = { ".db" } };
            file = (await picker.PickSingleFileAsync())?.Path;
        }
        if (file is not null)
            await ViewModel.ImportAsync(file);
    }
}
