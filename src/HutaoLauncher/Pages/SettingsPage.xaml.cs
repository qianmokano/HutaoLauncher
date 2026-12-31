using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Pages;

public sealed partial class SettingsPage : Page
{
    public MainViewModel ViewModel => App.ViewModel;
    public UpdateViewModel Update => App.Update;

    public SettingsPage() => InitializeComponent();

    private Visibility HasText(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void CreateShortcut_Click(object sender, RoutedEventArgs e) => ViewModel.CreateShortcut();

    private async void BrowseBetterGi_Click(object sender, RoutedEventArgs e)
        => await ExePicker.PickAsync(this, ViewModel.SetBetterGi, "请选择 BetterGI 安装目录中的 BetterGI.exe。");
}
