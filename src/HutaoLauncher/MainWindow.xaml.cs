using CommunityToolkit.WinUI;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Update;
using HutaoLauncher.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace HutaoLauncher;

public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan PaneAnimationDuration = TimeSpan.FromMilliseconds(200);

    private readonly OverlappedPresenter _presenter;
    /// <summary>要一直持有，否则收不到对比度主题的变化。</summary>
    private AccessibilitySettings? _accessibility;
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
            else if (e.PropertyName == nameof(App.ViewModel.Accent))
            {
                App.ApplyAccent();
                ReloadTheme();
            }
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
        Nav.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty, (_, _) => UpdatePaneWidth());
        // 菜单按钮加载后才能设置；跟随系统时，系统主题变化后也要更新
        AppTitleBar.Loaded += (_, _) => ApplyTitleBarTheme();
        Root.ActualThemeChanged += (_, _) => ApplyTitleBarTheme();
        WatchHighContrast();
        Nav.SelectedItem = HomeItem;
        UpdatePaneWidth();
        WindowAspectRatio.Lock(this, BackgroundRatio, ClearMinimumSize, SetMinimumSize);
        // 最小化、还原、隐藏和显示
        AppWindow.Changed += (_, _) => UpdateBackdropActive();
    }

    /// <summary>切换到导航栏中的页面，<paramref name="tag"/> 对应菜单项的 Tag。</summary>
    public void Open(string tag) => Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(x => (string)x.Tag == tag);

    /// <summary>当前主题。对话框不在窗口的元素树里，不会继承，要单独设置。</summary>
    public ElementTheme Theme => Root.RequestedTheme;

    private void ApplyTheme()
    {
        // 不设置 Application.RequestedTheme：它启动后不能再改，设置后 Default 也不再跟随系统
        Root.RequestedTheme = App.ViewModel.Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.System => ElementTheme.Default,
            _ => ElementTheme.Dark,
        };
        ApplyTitleBarTheme();
    }

    /// <summary>
    /// 启动页的标题栏叠在背景图上，固定用白字。菜单按钮在侧栏的底色上，展开后图标和名称也是，仍然跟随主题。
    /// </summary>
    internal void ApplyTitleBarTheme()
    {
        AppTitleBar.RequestedTheme = IsHome && !IsPaneInline ? ElementTheme.Dark : ElementTheme.Default;
        if (AppTitleBar.FindDescendant("PART_PaneToggleButton") is Button toggle)
        {
            toggle.RequestedTheme = Root.ActualTheme;
            // 失去焦点时控件会用标题栏的颜色，与侧栏的底色不匹配，所以与侧栏的图标一样保持不变
            if (toggle.FindDescendant("Content") is IconElement icon)
                icon.Foreground = new SolidColorBrush(new AccessibilitySettings().HighContrast ? new UISettings().UIElementColor(UIElementType.WindowText)
                    : Root.ActualTheme == ElementTheme.Light ? Color.FromArgb(0xE4, 0, 0, 0) : Microsoft.UI.Colors.White);
        }
        AppWindow.TitleBar.PreferredTheme = (IsHome ? ElementTheme.Dark : Root.RequestedTheme) switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    private void WatchHighContrast()
    {
        try
        {
            _accessibility = new AccessibilitySettings();
            _accessibility.HighContrastChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyTitleBarTheme);
        }
        catch (Exception)
        {
            // 桌面程序里可能不能订阅，App 也会在系统颜色变化后更新
        }
    }

    /// <summary>主题色变化后，切换一次主题才会更新正在显示的控件。</summary>
    internal void ReloadTheme()
    {
        Root.RequestedTheme = Root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        ApplyTheme();
        (ContentFrame.Content as HomePage)?.ReloadTheme();
    }

    /// <summary>官方背景的宽高比，窗口按它锁定，启动页的背景不用裁剪。</summary>
    public const double BackgroundRatio = 16.0 / 9;

    private bool IsHome => ReferenceEquals(Nav.SelectedItem, HomeItem);

    /// <summary>启动页的版本标题在左侧，展开的侧栏会盖住它，所以进入时收起，离开后恢复记住的状态。</summary>
    private void RestorePane() => Nav.IsPaneOpen = !IsHome && !App.ViewModel.SidebarCollapsed;

    /// <summary>看不到启动页时暂停动态背景。</summary>
    private void UpdateBackdropActive() => Backdrop.IsActive = IsHome && AppWindow.IsVisible && _presenter.State != OverlappedPresenterState.Minimized;

    /// <summary>侧栏展开并嵌在窗口里。窄窗口中的侧栏是浮出的，自带底色。</summary>
    private bool IsPaneInline => Nav.IsPaneOpen && Nav.DisplayMode == NavigationViewDisplayMode.Expanded;

    private void UpdatePaneWidth()
    {
        Backdrop.PaneWidth = IsPaneInline ? Nav.OpenPaneLength : Nav.CompactPaneLength;
        ApplyTitleBarTheme();
    }

    /// <summary>没有显示过或已经转到后台。</summary>
    public bool IsHidden => !AppWindow.IsVisible;

    /// <summary>已经开始退出，不能再显示窗口或启动游戏。</summary>
    internal bool IsExiting => _exiting;

    internal async Task ExitAsync()
    {
        if (_exiting)
            return;
        _exiting = true;
        // 先让当前 Closing 事件返回，避免再次进入同一次关闭流程。
        await Task.Yield();
        try
        {
            // 最多还要等几秒，期间不能再操作，否则更改的设置不会保存
            AppWindow.Hide();
            var stopping = App.ViewModel.StopBackgroundTasksAsync();
            // 让这时打开的启动器成为第一个实例，而不是通知这一个后退出。
            // 更新时不行：新的启动器会清理更新目录，也会占用要替换的文件
            if (!App.Update.InstallCommand.IsRunning)
            {
                App.ViewModel.SaveAndClose();
                ((App)Application.Current).StopListening();
            }
            await stopping.WaitAsync(TimeSpan.FromSeconds(3));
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
        if (_exiting)
            return;
        AppWindow.Show();
        if (_presenter.State == OverlappedPresenterState.Minimized)
            _presenter.Restore();
        Activate();
    }

    /// <summary>按客户区的高度计算窗口大小。按显示缩放换算，并限制在所在屏幕的工作区内。</summary>
    private (SizeInt32 Size, RectInt32 Area) SizeOf(double height, double scale)
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        // 边框不算在比例里。屏幕放不下时按比例缩小
        var (borderWidth, borderHeight) = (AppWindow.Size.Width - AppWindow.ClientSize.Width, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        height = Math.Min(height * scale, Math.Min((area.Width - borderWidth) / BackgroundRatio, area.Height - borderHeight));
        return (new SizeInt32((int)Math.Round(height * BackgroundRatio) + borderWidth, (int)Math.Round(height) + borderHeight), area);
    }

    /// <summary>最小尺寸以像素为单位，拖到缩放不同的屏幕或修改系统缩放后要重新计算。</summary>
    private void SetMinimumSize(double scale)
    {
        var (size, _) = SizeOf(495, scale);
        _presenter.PreferredMinimumWidth = size.Width;
        _presenter.PreferredMinimumHeight = size.Height;
    }

    /// <summary>系统按新的缩放调整窗口时，不能受原来的最小尺寸限制。</summary>
    private void ClearMinimumSize()
    {
        _presenter.PreferredMinimumWidth = null;
        _presenter.PreferredMinimumHeight = null;
    }

    private async void Root_Loaded(object sender, RoutedEventArgs e)
    {
        var scale = Root.XamlRoot.RasterizationScale;
        var (size, area) = SizeOf(675, scale);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height));
        SetMinimumSize(scale);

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
        if (await dialog.ShowInTurnAsync() == ContentDialogResult.Primary)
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
        // 窄窗口和启动页中的侧栏只是临时展开，不改变记住的状态
        if (!IsHome && Nav.DisplayMode == NavigationViewDisplayMode.Expanded)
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
        // 启动页的内容不是居中的
        if (ContentFrame.Content is HomePage)
            return;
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
        UpdatePaneWidth();
        if (args.DisplayMode != NavigationViewDisplayMode.Expanded)
            return;
        // 切换到宽布局后，控件可能会自行展开侧栏，等它处理完再恢复记住的状态
        DispatcherQueue.TryEnqueue(() =>
        {
            if (Nav.DisplayMode == NavigationViewDisplayMode.Expanded)
                RestorePane();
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
        ContentLayer.Visibility = IsHome ? Visibility.Collapsed : Visibility.Visible;
        Backdrop.Opacity = IsHome ? 1 : 0;
        UpdateBackdropActive();
        ApplyTitleBarTheme();
        if (Nav.DisplayMode == NavigationViewDisplayMode.Expanded)
            RestorePane();
        ContentFrame.Navigate(page, null, args.RecommendedNavigationTransitionInfo);
    }
}
