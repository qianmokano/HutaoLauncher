using HutaoLauncher.Controls;
using HutaoLauncher.Core.Cultivation;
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
        TabBar.SelectedItem = TabBar.Items[ViewModel.Tab];
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.OpenAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private void CultivationMessage_Close(InfoBar sender, object args) => ViewModel.Cultivation.ClearMessage();

    private async void Tab_Changed(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) is >= 0 and var index)
            await ViewModel.SelectTabAsync(index);
    }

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

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshTabAsync();

    private async void Verify_Click(object sender, RoutedEventArgs e) => await ViewModel.VerifyAsync(x => CaptchaDialog.ShowAsync(this.DialogRoot(), x));

    private void Login_Click(object sender, RoutedEventArgs e) => App.Window.Open("Note");

    // ---- 养成 ----
    private async void EnableSync_Click(object sender, RoutedEventArgs e) => await ViewModel.Cultivation.EnableSyncAsync();

    private void Choose_Click(object sender, RoutedEventArgs e) => TabBar.SelectedItem = TabBar.Items[0];

    private async void EditSelected_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } item)
            await EditAsync(item.Character.Id);
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is GoalItem goal && ViewModel.Cultivation.Goals.Contains(goal))
            await EditAsync(goal.Plan.AvatarId);
    }

    private Task EditAsync(int avatarId) => ViewModel.Cultivation.EditAsync(avatarId, (avatar, plan) => GoalDialog.ShowAsync(this.DialogRoot(), avatar, plan));

    private async void Toggle_Click(object sender, RoutedEventArgs e) => await ViewModel.Cultivation.ToggleAsync(PlanOf(sender));

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var goal = (GoalItem)((FrameworkElement)sender).Tag;
        if (this.DialogRoot() is not { } root)
            return;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = $"删除{goal.Name}的养成目标？",
            Content = new TextBlock { Text = "只想暂时不计算它的材料时，可以改用“暂不计入”。", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowInTurnAsync() == ContentDialogResult.Primary)
            await ViewModel.Cultivation.DeleteAsync(goal.Plan);
    }

    private static CultivationPlan PlanOf(object sender) => ((GoalItem)((FrameworkElement)sender).Tag).Plan;

    // ---- 绑定 ----
    private string Pick(int tab, string first, string second) => tab == 0 ? first : second;

    private bool Both(bool x, bool y) => x && y;

    private bool Either(bool x, bool y) => x || y;

    private Visibility IsNot(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    private Visibility IsTab(bool hasRole, int tab, int expected) => hasRole && tab == expected ? Visibility.Visible : Visibility.Collapsed;

    private Visibility HasText(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
}
