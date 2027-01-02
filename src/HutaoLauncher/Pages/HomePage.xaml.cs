using System.ComponentModel;
using System.Runtime.InteropServices;
using HutaoLauncher.Controls;
using HutaoLauncher.Core.Accounts;
using HutaoLauncher.Core.Events;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.ViewManagement;

namespace HutaoLauncher.Pages;

public sealed partial class HomePage : Page
{
    public MainViewModel ViewModel => App.ViewModel;
    public HomeViewModel Overview => App.Home;
    public AccountViewModel Account => App.Account;
    public EventViewModel Events => App.Events;
    public NewsViewModel News => App.News;
    public LiveCodeViewModel Codes => App.Codes;
    public TodayMaterialViewModel Today => App.Today;
    public UpdateViewModel Update => App.Update;

    /// <summary>官方背景上的标题从图片宽度的这个位置开始，国服和国际服的各张背景都相同。</summary>
    private const double TitleStart = 0.1;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };

    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    public HomePage()
    {
        InitializeComponent();
        // InfoBar 不能在 XAML 里设置高度
        foreach (var bar in Messages.Children.OfType<InfoBar>())
            bar.Translation = new(0, 0, 16);
        _bannerTimer.Tick += (_, _) =>
        {
            if (News.Banners.Count > 1)
                BannerView.SelectedIndex = (BannerView.SelectedIndex + 1) % News.Banners.Count;
        };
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
        StartBanner();
        News.PropertyChanged += Content_PropertyChanged;
        Events.PropertyChanged += Content_PropertyChanged;
        UpdateTabs();
        _ = News.RefreshAsync();
        await Overview.RefreshAsync();
        await Today.RefreshAsync();
        _ = Codes.RefreshAsync();
        await Events.RefreshAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _timer.Stop();
        _bannerTimer.Stop();
        // 两个 ViewModel 一直存在，不取消会让每次打开的页面都留在内存里
        News.PropertyChanged -= Content_PropertyChanged;
        Events.PropertyChanged -= Content_PropertyChanged;
    }

    // ---- 布局 ----
    /// <summary>这部分固定用深色样式，不受窗口主题影响，所以要单独切换一次。</summary>
    internal void ReloadTheme()
    {
        Layout.RequestedTheme = ElementTheme.Light;
        Layout.RequestedTheme = ElementTheme.Dark;
    }

    private void Layout_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutMode();

    /// <summary>放不下时把资讯移到启动按钮上方，再不够就不显示横幅。</summary>
    private void UpdateLayoutMode()
    {
        var narrow = Layout.ActualWidth < 800;
        Grid.SetRowSpan(NewsCard, narrow ? 1 : 2);
        Grid.SetColumnSpan(NewsCard, narrow ? 2 : 1);
        Grid.SetRow(Actions, narrow ? 2 : 1);
        Grid.SetRowSpan(Actions, narrow ? 1 : 2);
        Grid.SetColumn(Actions, narrow ? 0 : 1);
        Grid.SetColumnSpan(Actions, narrow ? 2 : 1);
        BannerArea.Visibility = News.Banners.Count > 0 && Layout.ActualHeight >= (narrow ? 720 : 580) ? Visibility.Visible : Visibility.Collapsed;
        NewsCard.Margin = new Thickness(TitleIndent(narrow), 0, 0, 0);
    }

    /// <summary>让资讯的左边与背景图上的版本标题对齐，还需要缩进多少。放不下时尽量靠近。</summary>
    private double TitleIndent(bool narrow)
    {
        // 自带的背景没有标题
        if (News.Background is null || XamlRoot is null)
            return 0;
        // 与 HomeBackdrop 中图片的 UniformToFill 一致：图片铺满窗口并靠左，所以标题的位置只与缩放后的宽度有关
        var window = XamlRoot.Size;
        var title = Math.Max(window.Width, window.Height * MainWindow.BackgroundRatio) * TitleStart;
        // 页面在侧栏右边
        var paneWidth = window.Width - Layout.ActualWidth;
        var padding = Layout.Padding;
        var space = Layout.ActualWidth - padding.Left - padding.Right - NewsCard.Width - (narrow ? 0 : Layout.ColumnSpacing + Actions.ActualWidth);
        return Math.Max(0, Math.Min(title - paneWidth - padding.Left, space));
    }

    // ---- 资讯 ----
    private void Content_PropertyChanged(object? sender, PropertyChangedEventArgs e) => UpdateTabs();

    private void UpdateTabs()
    {
        List<SelectorBarItem> tabs = [];
        if (Events.HasAny)
            tabs.Add(EventTab);
        if (News.Activities.Count > 0)
            tabs.Add(ActivityTab);
        if (News.Announcements.Count > 0)
            tabs.Add(AnnouncementTab);
        if (News.Infos.Count > 0)
            tabs.Add(InfoTab);
        NewsCard.Visibility = Show(tabs.Count > 0);
        var selected = Tabs.SelectedItem;
        // 不能只隐藏标签：第一项隐藏时，控件会让整排都不显示
        if (!tabs.SequenceEqual(Tabs.Items))
        {
            _autoTab = null;
            Tabs.Items.Clear();
            foreach (var tab in tabs)
                Tabs.Items.Add(tab);
        }
        // 用户没有选过时，倒计时读取完就切换过去
        _autoTab = _tabChosen && tabs.Contains(selected) ? selected : tabs.FirstOrDefault();
        Tabs.SelectedItem = _autoTab;
        ShowTab();
        UpdateLayoutMode();
    }

    private bool _tabChosen;
    /// <summary>不是用户选的标签。</summary>
    private SelectorBarItem? _autoTab;

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (Tabs.SelectedItem is null || Tabs.SelectedItem == _autoTab)
            return;
        _autoTab = null;
        _tabChosen = true;
        ShowTab();
    }

    private void ShowTab()
    {
        var tab = Tabs.SelectedItem;
        EventList.Visibility = Show(tab == EventTab);
        PostList.Visibility = Show(tab != EventTab);
        PostList.ItemsSource = tab == ActivityTab ? News.Activities : tab == AnnouncementTab ? News.Announcements : tab == InfoTab ? News.Infos : null;
    }

    private void Backgrounds_Opening(object sender, object e)
    {
        var (items, selected) = News.LoadBackgrounds();
        BackgroundList.ItemsSource = items;
        BackgroundList.SelectedItem = selected;
    }

    private async void Background_Click(object sender, ItemClickEventArgs e)
    {
        // 点击前的选中项不一定是正在显示的，例如上一次选择还没有下载完
        if (!await News.SelectBackgroundAsync(((BackgroundItem)e.ClickedItem).Background))
            BackgroundList.SelectedItem = BackgroundList.Items.OfType<BackgroundItem>().FirstOrDefault(x => x.Background == News.Current);
    }

    private void Post_Click(object sender, ItemClickEventArgs e) => OpenLink(((LauncherPost)e.ClickedItem).Url);

    private void Banner_Click(object sender, RoutedEventArgs e) => OpenLink((string)((Button)sender).Tag);

    private static void OpenLink(string url)
    {
        if (url.Length > 0)
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
    }

    /// <summary>鼠标停在卡片上时不自动翻页。</summary>
    private void NewsCard_PointerEntered(object sender, PointerRoutedEventArgs e) => _bannerTimer.Stop();

    private void NewsCard_PointerExited(object sender, PointerRoutedEventArgs e) => StartBanner();

    /// <summary>用户在 Windows 里关闭了动画效果时不自动翻页。</summary>
    private void StartBanner()
    {
        if (new UISettings().AnimationsEnabled)
            _bannerTimer.Start();
    }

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
        if (Account.Accounts.All(x => !x.HasPrevious))
            return;
        var restore = new MenuFlyoutSubItem { Text = "恢复上一份登录信息" };
        foreach (var account in Account.Accounts.Where(x => x.HasPrevious))
        {
            var restoreItem = new MenuFlyoutItem { Text = account.DisplayName };
            restoreItem.Click += async (_, _) => await RestorePreviousAsync(account);
            restore.Items.Add(restoreItem);
        }
        items.Add(restore);
    }

    private async Task SwitchAsync(GameAccount account)
    {
        if (Account.IsCurrentUnsaved && !await ConfirmAsync("当前账号还没有保存", "切换后，当前登录的账号需要在游戏内重新登录。可以先取消，保存后再切换。", "仍要切换"))
            return;
        if (Account.SwitchDiscardsPrevious(account) && !await ConfirmAsync($"还原 {account.DisplayName} 保存的登录信息？",
            "游戏现在的登录信息还没有保存，会代替这个账号原来的上一份，原来的上一份不能再恢复。", "仍要还原"))
            return;
        Account.Switch(account);
    }

    private async Task RestorePreviousAsync(GameAccount account)
    {
        if (await ConfirmAsync($"恢复 {account.DisplayName} 的上一份登录信息？",
            "切换后进入的是别的账号，或要求重新登录时使用。会切换到这个账号，"
                + (Account.RestoreDiscardsSaved(account) ? "并把游戏现在的登录信息留作上一份。启动器现在保存的一份会被替换，不能再恢复。" : "并与现在保存的一份对调，不对可以再换回来。")
                + (Account.IsCurrentUnsaved ? "当前登录的账号还没有保存，切换后需要在游戏内重新登录。" : ""), "恢复并切换"))
            Account.RestorePrevious(account);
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
        if (await dialog.ShowInTurnAsync() == ContentDialogResult.Primary)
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
        return await dialog.ShowInTurnAsync() == ContentDialogResult.Primary;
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
        TodayFlyout.Hide();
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

    private string GlanceTip(string name, string detail) => detail.Length > 0 ? $"{name}：{detail}" : name;

    /// <summary>设置名称后，读屏不再读按钮里的文字，所以要包含数值。</summary>
    private string GlanceName(string name, Glance glance)
        => glance.Percent == StatTile.NoPercent ? GlanceTip(name, glance.Detail) : GlanceTip(name, $"{glance.Value} {glance.Unit}，{glance.Detail}");

    /// <summary>兑换码按钮的名称，在列表的模板里使用，所以是静态的。</summary>
    public static string CodeName(string code, string reward) => reward.Length > 0 ? $"{code}，{reward}" : code;

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private Visibility Not(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
