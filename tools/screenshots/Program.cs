// 仅由 tools/screenshots.ps1 在临时副本中替换入口。复用实际的窗口和页面，不启动单实例、游戏检测或后台任务。
using HutaoLauncher.Core;
using HutaoLauncher.Core.Accounts;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Events;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Update;
using HutaoLauncher.Pages;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;

namespace HutaoLauncher;

internal static class Program
{
    public static string[] Arguments => [];

    [STAThread]
    private static void Main()
    {
        AppContext.SetSwitch("HutaoLauncher.UpdateTest", true);
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new ScreenshotApp();
        });
    }

    private sealed partial class ScreenshotApp : App
    {
        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            try
            {
                var folder = Path.Combine(AppContext.BaseDirectory, ".test-data");
                if (Database.DefaultPath != Path.Combine(folder, "data.db") || Directory.Exists(folder))
                    throw new InvalidOperationException("截图需要全新的隔离数据目录。");
                SampleData.Create();
                OpenForScreenshots();
                await Window.CaptureAsync();
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "complete"), "OK");
            }
            catch (Exception e)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "capture-error.log"), e.ToString());
            }
            finally
            {
                Exit();
            }
        }
    }
}

public partial class App
{
    private sealed class EmptyLogin : IGameLoginSource
    {
        public GameLogin? Read(string biz) => null;
        public void Write(string biz, GameLogin login) => throw new NotSupportedException();
    }

    internal static void OpenForScreenshots()
    {
        new SettingsStore(SettingsStore.DefaultPath).Save(new LauncherSettings
        {
            Theme = AppTheme.Dark,
            ShowNews = true,
            ChinaBackground = "",
            PlayVideo = false,
            AutoCheckUpdate = false,
            ShowCodes = false,
        });
        ViewModel = new MainViewModel();
        ViewModel.Games.Clear();
        ViewModel.Games.Add(new GameInstall(Path.Combine(AppContext.BaseDirectory, GameInstall.ChinaExe), GameRegion.China, null));
        ViewModel.SelectedGame = ViewModel.Games[0];
        ApplyAccent();
        Account = new AccountViewModel(new GameAccounts(Database, new EmptyLogin()));
        Account.Refresh(ViewModel.SelectedGame);
        Update = new UpdateViewModel(new UpdateClient(UpdateClient.CreateHttp(), UpdateManifest.TrustedKeys), new UpdateLayout(AppContext.BaseDirectory));
        Miyoushe = new MiyousheService(Http, new AccountStore(Database));
        var icons = new GachaIcons(Http, GachaRecords, new GachaClient(Http, GachaRecords), GachaIcons.DefaultFolder);
        Today = new TodayMaterialViewModel(Miyoushe, new CultivationService(Miyoushe), new CultivationStore(Database), icons);
        Home = new HomeViewModel(PlayTime, GachaRecords, Miyoushe);
        Events = new EventViewModel(new GameEventClient(Http, GameEventClient.DefaultCacheFile), Miyoushe);
        News = new NewsViewModel(new LauncherNewsClient(Http, LauncherNewsClient.DefaultFolder));
        Codes = new LiveCodeViewModel(new LiveCodeClient(Http, LiveCodeClient.DefaultCacheFile));
        Window = new MainWindow();
    }
}

public sealed partial class MainWindow
{
    internal async Task CaptureAsync()
    {
        Root.Loaded -= Root_Loaded;
        Root.IsHitTestVisible = false;
        Activate();
        await WaitAsync(() => Root.IsLoaded);
        var (size, area) = SizeOf(732, Root.XamlRoot.RasterizationScale);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height));

        await WaitAsync(() => App.News.Current is not null && App.News.Background is BitmapImage { PixelWidth: > 0 }
            && App.ViewModel.Accent is not null && App.Home.Wish.Value != "—"
            && (App.News.Banners.Count == 0 || App.News.Banners[0].Image is BitmapImage { PixelWidth: > 0 }));
        if (Theme != ElementTheme.Dark || App.ViewModel.PlayVideo || App.News.Current != App.News.LoadBackgrounds().Items.First().Background)
            throw new InvalidOperationException("启动页必须使用深色主题和第一张官方静态背景。");

        using var capture = new WindowCapture(this);
        await capture.SaveAsync("home.png");
        Open("PlayTime");
        await WaitAsync(() => ContentFrame.Content is PlayTimePage { ViewModel.Heat.Count: > 0 });
        await capture.SaveAsync("play-time.png");
        Open("Achievement");
        await WaitAsync(() => ContentFrame.Content is AchievementPage { ViewModel.IsIdle: true, ViewModel.Owner: not null });
        await capture.SaveAsync("achievements.png");
    }

    private static async Task WaitAsync(Func<bool> ready, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ready))] string? condition = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (!ready())
        {
            if (timeout.IsCancellationRequested)
                throw new TimeoutException($"截图等待超时：{condition}");
            await Task.Delay(100);
        }
    }
}
