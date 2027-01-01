using HutaoLauncher.Controls;
using HutaoLauncher.Core.Records;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;

namespace HutaoLauncher.Pages;

public sealed partial class RecordPage : Page
{
    public RecordViewModel ViewModel => App.Record;

    public RecordPage()
    {
        InitializeComponent();
        KindBar.SelectedItem = KindBar.Items[(int)ViewModel.Kind];
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.OpenAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Owner_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is RecordOwner owner)
            await ViewModel.SelectAsync(owner);
    }

    private async void Kind_Changed(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) is >= 0 and var index)
            await ViewModel.SelectAsync((BattleKind)index);
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        ViewModel.ShowCoop = (string)button.Tag == "Coop";
        // 点击已选中的一项时会被取消选中，需要恢复
        button.IsChecked = true;
    }

    private void Period_Changed(object sender, SelectionChangedEventArgs e)
    {
        // 替换列表时会短暂清空选择，不用处理
        if (((ListView)sender).SelectedItem is RecordPeriod period)
            ViewModel.Period = period;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Verify_Click(object sender, RoutedEventArgs e) => await ViewModel.VerifyAsync(x => CaptchaDialog.ShowAsync(this.DialogRoot(), x));

    private void Login_Click(object sender, RoutedEventArgs e) => App.Window.Open("Note");

    private bool? IsSingle(bool showCoop) => !showCoop;

    private bool? IsCoop(bool showCoop) => showCoop;

    private Visibility IsNot(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
