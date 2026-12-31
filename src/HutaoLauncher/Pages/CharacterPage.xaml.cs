using HutaoLauncher.Controls;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace HutaoLauncher.Pages;

public sealed partial class CharacterPage : Page
{
    public CharacterViewModel ViewModel => App.Character;

    public CharacterPage()
    {
        InitializeComponent();
        // 这时绑定还没有生效，要直接设置，否则没有可以选中的项
        ElementBox.ItemsSource = ViewModel.Elements;
        ElementBox.SelectedIndex = ViewModel.ElementIndex;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.OpenAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Role_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is GameRole role)
            await ViewModel.SelectAsync(role);
    }

    private void Element_Changed(object sender, SelectionChangedEventArgs e) => ViewModel.SelectElement(((ComboBox)sender).SelectedIndex);

    private void Character_Changed(object sender, SelectionChangedEventArgs e)
    {
        // 替换列表时会短暂清空选择，不用处理
        if (((GridView)sender).SelectedItem is not CharacterItem item || item == ViewModel.Selected)
            return;
        ViewModel.Selected = item;
        DetailView.ChangeView(null, 0, null, disableAnimation: true);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Verify_Click(object sender, RoutedEventArgs e) => await ViewModel.VerifyAsync(x => CaptchaDialog.ShowAsync(XamlRoot, x));

    private void Login_Click(object sender, RoutedEventArgs e) => App.Window.Open("Note");

    private Visibility HasText(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
}
