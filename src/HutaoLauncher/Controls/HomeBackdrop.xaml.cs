using HutaoLauncher.Core.Events;
using HutaoLauncher.ViewModels;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System.Power;
using Windows.UI.ViewManagement;

namespace HutaoLauncher.Controls;

/// <summary>启动页的背景，铺满整个窗口，包括标题栏和侧栏下面。</summary>
public sealed partial class HomeBackdrop : UserControl
{
    public NewsViewModel News => App.News;

    public HomeBackdrop()
    {
        InitializeComponent();
        News.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(News.Background) && News.Background is null)
                Fallback.Visibility = Visibility.Visible;
            else if (e.PropertyName == nameof(News.Current))
                UpdateVideo();
        };
        App.ViewModel.PropertyChanged += (_, e) =>
        {
            // 用户重新打开时立即重试
            if (e.PropertyName == nameof(App.ViewModel.PlayVideo))
                _failed = null;
            if (e.PropertyName is nameof(App.ViewModel.PlayVideo) or nameof(App.ViewModel.Stage) or nameof(App.ViewModel.IsGameRunningUntracked))
                UpdateVideo();
        };
        PowerManager.PowerSupplyStatusChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateVideo);
        _system.AnimationsEnabledChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateVideo);
    }

    /// <summary>图片显示后隐藏下面的背景，否则上面的玻璃可能一直使用它的颜色。</summary>
    private void Image_Opened(object sender, RoutedEventArgs e) => Fallback.Visibility = Visibility.Collapsed;

    private void Image_Failed(object sender, ExceptionRoutedEventArgs e) => Fallback.Visibility = Visibility.Visible;

    /// <summary>侧栏现在的宽度，它下面的背景要调暗或调亮，图标才看得清。</summary>
    public double PaneWidth
    {
        set
        {
            PaneScrim.Width = value;
            TitleScrim.Margin = new Thickness(value, 0, 0, 0);
        }
    }

    // ---- 动态背景 ----
    /// <summary>失败后过一会儿才重试。</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

    private readonly UISettings _system = new();
    private LauncherBackground? _video;
    private CancellationTokenSource? _loading;
    private MediaPlayer? _player;
    private CanvasRenderTarget? _frame;
    private CanvasImageSource? _canvas;
    private DateTimeOffset _failedAt;
    private LauncherBackground? _failed;
    private string _failedProblem = "";

    /// <summary>正在显示启动页，而且窗口没有最小化或隐藏；否则暂停播放。</summary>
    public bool IsActive
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            UpdateVideo();
        }
    }

    /// <summary>游戏运行时不占用显卡，用电池时省电，都改为显示静态图。Windows 关闭了动画效果时也不播放。</summary>
    private bool IsVideoAllowed => App.ViewModel.PlayVideo && _system.AnimationsEnabled
        && App.ViewModel.Stage is null && !App.ViewModel.IsGameRunningUntracked && PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent;

    private async void UpdateVideo()
    {
        if (News.Current is not { HasVideo: true } background || !IsVideoAllowed)
        {
            CloseVideo();
            News.VideoProblem = App.ViewModel.PlayVideo && !_system.AnimationsEnabled ? "Windows 的“动画效果”已关闭，所以显示静态图" : "";
            return;
        }
        if (_video != background)
        {
            CloseVideo();
            if (!IsActive)
                return;
            if (_failed == background && DateTimeOffset.Now - _failedAt < RetryDelay)
            {
                // 期间暂时不允许播放时，原因会被清空
                News.VideoProblem = _failedProblem;
                return;
            }
            _video = background;
            var loading = _loading = new CancellationTokenSource();
            try
            {
                if (await News.GetVideoAsync(background, loading.Token) is not { } files)
                {
                    if (!loading.IsCancellationRequested)
                        FailVideo(background);
                    return;
                }
                var file = await StorageFile.GetFileFromPathAsync(files.File);
                // 等待期间换了背景或不再允许播放
                if (loading.IsCancellationRequested)
                    return;
                OpenVideo(background, file, files.TitleFile);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                // 精简版或 N 版系统没有媒体组件，创建播放器时就会失败，具体的异常类型不固定
                App.Log(e);
                if (!loading.IsCancellationRequested)
                    FailVideo(background);
                return;
            }
        }
        if (IsActive)
            _player?.Play();
        else
            _player?.Pause();
    }

    /// <summary>亚克力采不到 MediaPlayerElement 的画面，所以逐帧画到图片上，玻璃才会跟着变。</summary>
    private void OpenVideo(LauncherBackground background, StorageFile file, string? title)
    {
        var player = _player = new MediaPlayer { IsMuted = true, IsLoopingEnabled = true, IsVideoFrameServerEnabled = true };
        // 不在系统的媒体控制里显示，也不响应键盘上的播放键
        player.CommandManager.IsEnabled = false;
        // 事件在其他线程触发，到界面线程时可能已经换了播放器。处理函数里只用 sender，引用 player 会循环引用，无法回收
        player.MediaFailed += (sender, e) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_player != sender)
                return;
            App.Log(new InvalidOperationException($"动态背景无法播放：{e.Error} {e.ErrorMessage}", e.ExtendedErrorCode));
            FailVideo(background);
        });
        // 界面线程忙时跳过中间的画面，不让它们排队
        var pending = 0;
        player.VideoFrameAvailable += (sender, _) =>
        {
            if (Interlocked.Exchange(ref pending, 1) != 0)
                return;
            var queued = DispatcherQueue.TryEnqueue(() =>
            {
                Volatile.Write(ref pending, 0);
                if (_player == sender)
                    DrawFrame(sender, background);
            });
            if (!queued)
                Volatile.Write(ref pending, 0);
        };
        VideoTitle.Source = title is null ? null : new BitmapImage(new Uri(title));
        player.Source = MediaSource.CreateFromStorageFile(file);
    }

    private void DrawFrame(MediaPlayer player, LauncherBackground background)
    {
        try
        {
            if (_frame is null || _canvas is null)
            {
                var (width, height) = (player.PlaybackSession.NaturalVideoWidth, player.PlaybackSession.NaturalVideoHeight);
                if (width == 0 || height == 0)
                    return;
                var device = CanvasDevice.GetSharedDevice();
                _frame = new CanvasRenderTarget(device, width, height, 96);
                _canvas = new CanvasImageSource(device, width, height, 96, CanvasAlphaMode.Ignore);
                VideoImage.Source = _canvas;
            }
            player.CopyFrameToVideoSurface(_frame);
            using (var drawing = _canvas.CreateDrawingSession(Colors.Black))
                drawing.DrawImage(_frame);
            // 画出第一帧才盖住静态图，避免黑屏
            VideoStage.Opacity = 1;
        }
        catch (Exception e)
        {
            // 更新显卡驱动或显卡重置后画布会失效，过一会儿重新打开时再创建
            App.Log(e);
            FailVideo(background);
        }
    }

    private void FailVideo(LauncherBackground background)
    {
        if (!News.HasVideoProblem)
            News.VideoProblem = "动态背景无法播放，可以关掉再打开这个开关重试";
        CloseVideo();
        (_failed, _failedAt, _failedProblem) = (background, DateTimeOffset.Now, News.VideoProblem);
    }

    /// <summary>停止下载和播放并释放播放器，露出下面的静态图。</summary>
    private void CloseVideo()
    {
        _video = null;
        _loading?.Cancel();
        _loading = null;
        VideoStage.Opacity = 0;
        if (_player is not { } player)
            return;
        _player = null;
        VideoImage.Source = null;
        _canvas = null;
        _frame?.Dispose();
        _frame = null;
        VideoTitle.Source = null;
        var source = player.Source as MediaSource;
        player.Source = null;
        source?.Dispose();
        player.Dispose();
    }

    /// <summary>与静态图的 UniformToFill 一致：铺满窗口，靠左并上下居中。</summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        VideoStage.Width = Math.Max(e.NewSize.Width, e.NewSize.Height * MainWindow.BackgroundRatio);
        VideoStage.Height = VideoStage.Width / MainWindow.BackgroundRatio;
    }
}
