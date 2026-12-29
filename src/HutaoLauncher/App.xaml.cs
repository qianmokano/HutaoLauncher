using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;

namespace HutaoLauncher;

public partial class App : Application
{
    private const string InstanceName = @"Local\HutaoLauncher.Activate";
    private EventWaitHandle? _activate;

    public static MainWindow Window { get; private set; } = null!;
    public static Database Database { get; } = new(Database.DefaultPath);
    public static PlayTimeStore PlayTime { get; } = new(Database);
    public static HttpClient Http { get; } = MihoyoApi.CreateClient();
    public static HomeViewModel Home { get; private set; } = null!;
    public static GachaViewModel Gacha { get; private set; } = null!;
    public static NoteViewModel Note { get; private set; } = null!;
    public static MainViewModel ViewModel { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 单实例：第二次打开时唤起已有窗口
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out var isFirst);
        if (!isFirst)
        {
            _activate.Set();
            Exit();
            return;
        }

        ViewModel = new MainViewModel();
        var gacha = new GachaStore(Database);
        var client = new GachaClient(Http, gacha);
        Gacha = new GachaViewModel(gacha, client, new GachaIcons(Http, gacha, client, GachaIcons.DefaultFolder));
        var miyoushe = new MiyousheService(Http, new AccountStore(Database));
        Note = new NoteViewModel(miyoushe);
        Home = new HomeViewModel(PlayTime, gacha, miyoushe);
        Window = new MainWindow();
        Window.Activate();

        var thread = new Thread(() =>
        {
            while (_activate.WaitOne())
                Window.DispatcherQueue.TryEnqueue(Window.BringToFront);
        }) { IsBackground = true };
        thread.Start();
    }

    private static void Log(Exception e)
    {
        try
        {
            var folder = Path.GetDirectoryName(Core.SettingsStore.DefaultPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "error.log"), $"{DateTime.Now:O} {e}\n");
        }
        catch (IOException)
        {
        }
    }
}
