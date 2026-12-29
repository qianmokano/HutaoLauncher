using HutaoLauncher.Core.Update;
using HutaoLauncher.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace HutaoLauncher;

public sealed partial class MainWindow : Window
{
    private readonly OverlappedPresenter _presenter;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"));
        _presenter = (OverlappedPresenter)AppWindow.Presenter;
        Closed += (_, _) => App.ViewModel.SaveNow();
        AppWindow.Closing += (_, e) =>
        {
            if (!App.ViewModel.KeepRunningOnClose)
                return;
            // 关掉程序就无法继续记录时长，所以先隐藏，游戏退出后再结束
            e.Cancel = true;
            App.ViewModel.SaveNow();
            AppWindow.Hide();
        };
        App.ViewModel.SessionEnded += () =>
        {
            if (!AppWindow.IsVisible)
                Close();
        };
        Nav.SelectedItem = HomeItem;
    }

    /// <summary>切换到导航栏中的页面，<paramref name="tag"/> 对应菜单项的 Tag。</summary>
    public void Open(string tag) => Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(x => (string)x.Tag == tag);

    public void Minimize() => _presenter.Minimize();

    public void BringToFront()
    {
        AppWindow.Show();
        if (_presenter.State == OverlappedPresenterState.Minimized)
            _presenter.Restore();
        Activate();
    }

    private async void Root_Loaded(object sender, RoutedEventArgs e)
    {
        // 窗口尺寸按显示缩放换算，并限制在工作区内
        var scale = Root.XamlRoot.RasterizationScale;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Math.Min((int)(1200 * scale), area.Width);
        var height = Math.Min((int)(676 * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        _presenter.PreferredMinimumWidth = Math.Min((int)(600 * scale), area.Width);
        _presenter.PreferredMinimumHeight = Math.Min((int)(480 * scale), area.Height);

        Updater.SignalReady(Program.Arguments);
        if (Program.Arguments is [Updater.FailedArgument])
            App.ViewModel.WarnUpdateFailed();

        if (App.ViewModel.RiskAccepted)
        {
            _ = App.Update.AutoCheckAsync();
            App.ViewModel.StartBackgroundTasks();
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "使用前请了解风险",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "帧率解锁会向游戏进程载入第三方组件，BetterGI 属于自动化工具。两者都不是米哈游官方功能，可能违反用户协议，并导致掉线或账号处罚。\n\n"
                     + "没有任何设置能保证账号安全。是否使用、如何使用由你自行决定并承担后果。",
            },
            PrimaryButtonText = "我了解并继续",
            CloseButtonText = "退出",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            App.ViewModel.AcceptRisk();
            App.ViewModel.StartBackgroundTasks();
        }
        else
            Close();
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected ? typeof(SettingsPage) : (args.SelectedItemContainer?.Tag as string) switch
        {
            "PlayTime" => typeof(PlayTimePage),
            "Gacha" => typeof(GachaPage),
            "Note" => typeof(NotePage),
            _ => typeof(HomePage),
        };
        ContentFrame.Navigate(page, null, args.RecommendedNavigationTransitionInfo);
    }
}
