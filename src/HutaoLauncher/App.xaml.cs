using HutaoLauncher.Core.Accounts;
using HutaoLauncher.Core.Events;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Reminders;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Update;
using HutaoLauncher.Core.Web;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;

namespace HutaoLauncher;

public partial class App : Application
{
    internal const string InstanceName = @"Local\HutaoLauncher.Activate";
    private EventWaitHandle? _activate;

    public static MainWindow Window { get; private set; } = null!;
    public static Database Database { get; } = new(Database.DefaultPath);
    public static PlayTimeStore PlayTime { get; } = new(Database);
    public static HttpClient Http { get; } = MihoyoApi.CreateClient();
    public static HomeViewModel Home { get; private set; } = null!;
    public static AccountViewModel Account { get; private set; } = null!;
    public static EventViewModel Events { get; private set; } = null!;
    public static GachaViewModel Gacha { get; private set; } = null!;
    public static NoteViewModel Note { get; private set; } = null!;
    public static RecordViewModel Record { get; private set; } = null!;
    public static UpdateViewModel Update { get; private set; } = null!;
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
            // 更新后用户自己先打开了新版，也算启动成功
            Updater.SignalReady(Program.Arguments);
            Exit();
            return;
        }

        ViewModel = new MainViewModel();
        Account = new AccountViewModel(new GameAccounts(Database, new RegistryGameLogin()));
        Account.Refresh(ViewModel.SelectedGame);
        Update = new UpdateViewModel(new UpdateClient(UpdateClient.CreateHttp(), UpdateManifest.TrustedKeys), new UpdateLayout(AppContext.BaseDirectory));
        var gacha = new GachaStore(Database);
        var client = new GachaClient(Http, gacha);
        var miyoushe = new MiyousheService(Http, new AccountStore(Database));
        var icons = new GachaIcons(Http, gacha, client, GachaIcons.DefaultFolder);
        Gacha = new GachaViewModel(gacha, client, icons, miyoushe);
        var records = new BattleRecordStore(Database);
        Record = new RecordViewModel(miyoushe, records, new BattleRecordService(miyoushe, records), icons);
        Note = new NoteViewModel(miyoushe, new ToastScheduler("HutaoLauncher", Path.Combine(AppContext.BaseDirectory, "Assets", "Toast.png")));
        Home = new HomeViewModel(PlayTime, gacha, miyoushe);
        Events = new EventViewModel(new GameEventClient(Http, GameEventClient.DefaultCacheFile), miyoushe);
        Window = new MainWindow();
        Window.Activate();

        var thread = new Thread(() =>
        {
            while (_activate.WaitOne())
                Window.DispatcherQueue.TryEnqueue(Window.BringToFront);
        }) { IsBackground = true };
        thread.Start();
    }

    internal static void Log(Exception e)
    {
        try
        {
            var folder = Path.GetDirectoryName(Core.SettingsStore.DefaultPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "error.log"), $"{DateTime.Now:O} {e}\n");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
        }
    }
}
