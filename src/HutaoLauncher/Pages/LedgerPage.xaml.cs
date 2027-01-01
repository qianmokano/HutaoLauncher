using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;

namespace HutaoLauncher.Pages;

public sealed partial class LedgerPage : Page
{
    public LedgerViewModel ViewModel => App.Ledger;

    public LedgerPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.OpenAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Owner_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is RecordOwner owner)
            await ViewModel.SelectAsync(owner);
    }

    private void Currency_Click(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        ViewModel.ShowMora = (string)button.Tag == "Mora";
        // 点击已选中的一项时会被取消选中，需要恢复
        button.IsChecked = true;
    }

    private void Bar_Changed(object sender, SelectionChangedEventArgs e)
    {
        var list = (ListView)sender;
        // 替换列表时会短暂清空选择，不用处理
        if (list.SelectedItem is not LedgerBar bar)
            return;
        ViewModel.Bar = bar;
        // 存档较多时最近的月份在右侧，默认看不到
        list.ScrollIntoView(bar);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private void Login_Click(object sender, RoutedEventArgs e) => App.Window.Open("Note");

    private bool? IsPrimogem(bool showMora) => !showMora;

    private bool? IsMora(bool showMora) => showMora;
}
