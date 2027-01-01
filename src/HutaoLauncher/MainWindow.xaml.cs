using HutaoLauncher.Core;
using HutaoLauncher.Core.Update;
using HutaoLauncher.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;

namespace HutaoLauncher;

public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan PaneAnimationDuration = TimeSpan.FromMilliseconds(200);

    private readonly OverlappedPresenter _presenter;
    private Storyboard? _shiftAnimation;
    private bool _isTogglingPane;
    private bool _exiting;
    private bool _canClose;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"));
        _presenter = (OverlappedPresenter)AppWindow.Presenter;
        ApplyTheme();
        App.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(App.ViewModel.Theme))
                ApplyTheme();
        };
        Closed += (_, _) => App.ViewModel.SaveNow();
        AppWindow.Closing += (sender, e) =>
        {
            if (_canClose)
                return;
            e.Cancel = true;
            if (!App.ViewModel.KeepRunningOnClose)
            {
                _ = ExitAsync();
                return;
            }
            // 关掉程序就无法继续记录时长，所以先隐藏，游戏退出后再结束
            App.ViewModel.SaveNow();
            AppWindow.Hide();
        };
        App.ViewModel.SessionEnded += () =>
        {
            if (IsHidden)
                _ = ExitAsync();
        };
        Nav.IsPaneOpen = !App.ViewModel.SidebarCollapsed;
        Nav.SelectedItem = HomeItem;
    }

    /// <summary>切换到导航栏中的页面，<paramref name="tag"/> 对应菜单项的 Tag。</summary>
    public void Open(string tag) => Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(x => (string)x.Tag == tag);

    /// <summary>当前主题。对话框不在窗口的元素树里，不会继承，要单独设置。</summary>
    public ElementTheme Theme => Root.RequestedTheme;

    private void ApplyTheme()
    {
        // 不设置 Application.RequestedTheme：它启动后不能再改，设置后 Default 也不再跟随系统
        (Root.RequestedTheme, AppWindow.TitleBar.PreferredTheme) = App.ViewModel.Theme switch
        {
            AppTheme.Light => (ElementTheme.Light, TitleBarTheme.Light),
            AppTheme.System => (ElementTheme.Default, TitleBarTheme.UseDefaultAppMode),
            _ => (ElementTheme.Dark, TitleBarTheme.Dark),
        };
    }

    /// <summary>没有显示过或已经转到后台。</summary>
    public bool IsHidden => !AppWindow.IsVisible;

    internal async Task ExitAsync()
    {
        if (_exiting)
            return;
        _exiting = true;
        // 先让当前 Closing 事件返回，避免再次进入同一次关闭流程。
        await Task.Yield();
        try
        {
            await App.ViewModel.StopBackgroundTasksAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception e)
        {
            App.Log(e);
        }
        _canClose = true;
        Close();
    }

    public void Minimize()
    {
        // 最小化隐藏的窗口会让它出现在任务栏
        if (!IsHidden)
            _presenter.Minimize();
    }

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
            RequestedTheme = Theme,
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
            _ = App.Update.AutoCheckAsync();
            App.ViewModel.StartBackgroundTasks();
        }
        else
            await ExitAsync();
    }

    private void AppTitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        _isTogglingPane = Nav.DisplayMode == NavigationViewDisplayMode.Expanded;
        Nav.IsPaneOpen = !Nav.IsPaneOpen;
        // 窄窗口中的侧栏只是临时浮出，不改变记住的状态
        if (Nav.DisplayMode == NavigationViewDisplayMode.Expanded)
            App.ViewModel.SidebarCollapsed = !Nav.IsPaneOpen;
    }

    /// <summary>
    /// 展开或收起侧栏时，WinUI 先把内容排到最终位置，再按侧栏的宽度差平移过去。
    /// 页面内容是居中的，左边距也会变，不补上这一段，内容会先往反方向跳一下。
    /// </summary>
    private void ContentFrame_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isTogglingPane || e.PreviousSize.Width == e.NewSize.Width)
            return;
        _isTogglingPane = false;
        _shiftAnimation?.Stop();
        var shift = ContentMargin(e.PreviousSize.Width) - ContentMargin(e.NewSize.Width);
        if (shift == 0)
            return;
        // 时长和曲线与 SplitView 模板中内容的平移动画一致，两段位移才能合成一次平滑移动
        var animation = new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = shift },
                new SplineDoubleKeyFrame
                {
                    KeyTime = PaneAnimationDuration,
                    KeySpline = new KeySpline { ControlPoint1 = new Point(0, 0.35), ControlPoint2 = new Point(0.15, 1) },
                    Value = 0,
                },
            },
            FillBehavior = FillBehavior.Stop,
        };
        Storyboard.SetTarget(animation, ContentShift);
        Storyboard.SetTargetProperty(animation, "X");
        _shiftAnimation = new Storyboard { Children = { animation } };
        _shiftAnimation.Begin();
        // 立即应用第一帧，否则新布局会先以未补偿的位置显示一帧
        _shiftAnimation.SeekAlignedToLastTick(TimeSpan.Zero);
    }

    /// <summary>页面内容的左边距，与各页面的 Padding 和 MaxWidth 一致。</summary>
    private static double ContentMargin(double width) => Math.Max(24, (width - 1020) / 2);

    private void Nav_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        if (args.DisplayMode != NavigationViewDisplayMode.Expanded)
            return;
        // 切换到宽布局后，控件可能会自行展开侧栏，等它处理完再恢复记住的状态
        DispatcherQueue.TryEnqueue(() =>
        {
            if (Nav.DisplayMode == NavigationViewDisplayMode.Expanded)
                Nav.IsPaneOpen = !App.ViewModel.SidebarCollapsed;
        });
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected ? typeof(SettingsPage) : (args.SelectedItemContainer?.Tag as string) switch
        {
            "PlayTime" => typeof(PlayTimePage),
            "Gacha" => typeof(GachaPage),
            "Note" => typeof(NotePage),
            "Record" => typeof(RecordPage),
            "Character" => typeof(CharacterPage),
            "Ledger" => typeof(LedgerPage),
            "Achievement" => typeof(AchievementPage),
            "Screenshot" => typeof(ScreenshotPage),
            _ => typeof(HomePage),
        };
        ContentFrame.Navigate(page, null, args.RecommendedNavigationTransitionInfo);
    }
}
