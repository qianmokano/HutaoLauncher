using System.Runtime.InteropServices;
using HutaoLauncher.Core.Accounts;
using HutaoLauncher.Core.Events;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace HutaoLauncher.Pages;

public sealed partial class HomePage : Page
{
    public MainViewModel ViewModel => App.ViewModel;
    public HomeViewModel Overview => App.Home;
    public AccountViewModel Account => App.Account;
    public EventViewModel Events => App.Events;
    public LiveCodeViewModel Codes => App.Codes;
    public TodayMaterialViewModel Today => App.Today;
    public UpdateViewModel Update => App.Update;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };

    public HomePage()
    {
        InitializeComponent();
        _timer.Tick += (_, _) =>
        {
            Events.Tick();
            Today.Tick();
            _ = Codes.RefreshAsync();
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _timer.Start();
        await Overview.RefreshAsync();
        await Today.RefreshAsync();
        _ = Codes.RefreshAsync();
        await Events.RefreshAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _timer.Stop();

    private void Warning_Close(InfoBar sender, object args) => ViewModel.ClearWarning();

    private async void BrowseGame_Click(object sender, RoutedEventArgs e)
        => await ExePicker.PickAsync(this, ViewModel.AddGame, "请选择 YuanShen.exe（国服、B 服）或 GenshinImpact.exe（国际服）。");

    /// <summary>每次打开时重新读取，用户可能刚在游戏里换了账号。</summary>
    private void Accounts_Opening(object sender, object e)
    {
        Account.Refresh(ViewModel.SelectedGame);
        var items = ((MenuFlyout)sender).Items;
        items.Clear();
        foreach (var account in Account.Accounts)
        {
            var item = new RadioMenuFlyoutItem { Text = account.DisplayName, GroupName = "account", IsChecked = account.Uid == Account.CurrentUid };
            item.Click += async (_, _) => await SwitchAsync(account);
            items.Add(item);
        }
        if (items.Count > 0)
            items.Add(new MenuFlyoutSeparator());
        var save = new MenuFlyoutItem { Text = Account.IsCurrentUnsaved ? "保存当前登录的账号" : "更新当前账号的登录信息", IsEnabled = Account.CurrentUid is not null };
        save.Click += (_, _) => Account.SaveCurrent();
        items.Add(save);
        if (Account.Accounts.Count == 0)
            return;
        var rename = new MenuFlyoutSubItem { Text = "重命名" };
        var delete = new MenuFlyoutSubItem { Text = "删除" };
        foreach (var account in Account.Accounts)
        {
            var renameItem = new MenuFlyoutItem { Text = account.DisplayName };
            renameItem.Click += async (_, _) => await RenameAsync(account);
            rename.Items.Add(renameItem);
            var deleteItem = new MenuFlyoutItem { Text = account.DisplayName };
            deleteItem.Click += async (_, _) => await DeleteAsync(account);
            delete.Items.Add(deleteItem);
        }
        items.Add(rename);
        items.Add(delete);
    }

    private async Task SwitchAsync(GameAccount account)
    {
        if (Account.IsCurrentUnsaved && !await ConfirmAsync("当前账号还没有保存", "切换后，当前登录的账号需要在游戏内重新登录。可以先取消，保存后再切换。", "仍要切换"))
            return;
        Account.Switch(account);
    }

    private async Task DeleteAsync(GameAccount account)
    {
        if (await ConfirmAsync($"删除 {account.DisplayName}？", "只删除启动器保存的登录信息，不影响游戏当前的登录。", "删除"))
            Account.Delete(account);
    }

    private async Task RenameAsync(GameAccount account)
    {
        var box = new TextBox { Text = account.Name, PlaceholderText = account.Uid, MaxLength = 20 };
        var dialog = new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = App.Window.Theme, Title = "重命名账号", Content = box, PrimaryButtonText = "保存", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            Account.Rename(account, box.Text);
    }

    private async Task<bool> ConfirmAsync(string title, string text, string action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = App.Window.Theme,
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void Code_Click(object sender, RoutedEventArgs e)
    {
        var code = (LiveCode)((Button)sender).Tag;
        var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        data.SetText(code.Code);
        try
        {
            Clipboard.SetContent(data);
            // 启动器关闭后仍能粘贴
            Clipboard.Flush();
            Codes.MarkCopied(code);
        }
        catch (COMException)
        {
            // 剪贴板正被其他程序使用，再点一次即可
        }
    }

    private void DismissCodes_Click(object sender, RoutedEventArgs e) => Codes.Dismiss();

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        App.Character.ShowCultivation(((TodayCard)((Button)sender).Tag).Role);
        App.Window.Open("Character");
    }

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
