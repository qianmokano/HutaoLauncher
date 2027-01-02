using HutaoLauncher.Core;
using HutaoLauncher.Core.Accounts;
using HutaoLauncher.Core.Achievements;
using HutaoLauncher.Core.Characters;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Events;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Reminders;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Update;
using HutaoLauncher.Core.Web;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;

namespace HutaoLauncher;

public partial class App : Application
{
    internal const string InstanceName = @"Local\HutaoLauncher.Activate";
    private EventWaitHandle? _activate;
    private EventWaitHandle[] _launches = [];
    private readonly ManualResetEvent _stopListening = new(false);
    private Thread? _listener;
    /// <summary>要一直持有，否则收不到系统颜色的变化。</summary>
    private UISettings? _system;
    /// <summary>上次应用时 Windows 的主题色。</summary>
    private static Windows.UI.Color _systemAccent;

    public static MainWindow Window { get; private set; } = null!;
    public static Database Database { get; } = new(Database.DefaultPath);
    public static PlayTimeStore PlayTime { get; } = new(Database);
    public static AchievementStore Achievements { get; } = new(Database);
    public static GachaStore GachaRecords { get; } = new(Database);
    public static HttpClient Http { get; } = MihoyoApi.CreateClient();
    public static MiyousheService Miyoushe { get; private set; } = null!;
    public static AutoArchiveService Archive { get; private set; } = null!;
    public static HomeViewModel Home { get; private set; } = null!;
    public static AccountViewModel Account { get; private set; } = null!;
    public static EventViewModel Events { get; private set; } = null!;
    public static NewsViewModel News { get; private set; } = null!;
    public static TodayMaterialViewModel Today { get; private set; } = null!;
    public static LiveCodeViewModel Codes { get; private set; } = null!;
    public static GachaViewModel Gacha { get; private set; } = null!;
    public static NoteViewModel Note { get; private set; } = null!;
    public static RecordViewModel Record { get; private set; } = null!;
    public static CharacterViewModel Character { get; private set; } = null!;
    public static LedgerViewModel Ledger { get; private set; } = null!;
    public static BackupViewModel Backup { get; } = new(new DataBackup(Database));
    public static UpdateViewModel Update { get; private set; } = null!;
    public static MainViewModel ViewModel { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var client = LaunchShortcut.Parse(Program.Arguments);
        // 要在 InstanceName 之前创建，第二个启动器看到它时，这些一定已经可以使用
        _launches = [.. LaunchShortcut.Clients.Select(x => new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\HutaoLauncher.Launch.{x}"))];
        // 单实例：第二次打开时唤起已有窗口，从快捷方式打开时让已有的启动器启动游戏
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out var isFirst);
        if (!isFirst)
        {
            (client is null ? _activate : _launches[LaunchShortcut.Clients.ToList().IndexOf(client)]).Set();
            // 更新后用户自己先打开了新版，也算启动成功
            Updater.SignalReady(Program.Arguments);
            Exit();
            return;
        }

        ViewModel = new MainViewModel();
        ApplyAccent();
        Account = new AccountViewModel(new GameAccounts(Database, new RegistryGameLogin()));
        Account.Refresh(ViewModel.SelectedGame);
        Update = new UpdateViewModel(new UpdateClient(UpdateClient.CreateHttp(), UpdateManifest.TrustedKeys), new UpdateLayout(AppContext.BaseDirectory));
        var gacha = GachaRecords;
        var gachaClient = new GachaClient(Http, gacha);
        var miyoushe = Miyoushe = new MiyousheService(Http, new AccountStore(Database));
        var icons = new GachaIcons(Http, gacha, gachaClient, GachaIcons.DefaultFolder);
        Gacha = new GachaViewModel(gacha, gachaClient, icons, miyoushe);
        var records = new BattleRecordStore(Database);
        var battles = new BattleRecordService(miyoushe, records);
        Record = new RecordViewModel(miyoushe, records, battles, icons);
        var cultivation = new CultivationService(miyoushe);
        var plans = new CultivationStore(Database);
        Character = new CharacterViewModel(miyoushe, new CharacterService(miyoushe), new CultivationViewModel(cultivation, plans, icons), icons);
        Today = new TodayMaterialViewModel(miyoushe, cultivation, plans, icons);
        var ledger = new LedgerStore(Database);
        var ledgerService = new LedgerService(miyoushe, ledger);
        Ledger = new LedgerViewModel(miyoushe, ledger, ledgerService);
        Archive = new AutoArchiveService(miyoushe, battles, ledgerService, ledger);
        Note = new NoteViewModel(miyoushe, new ToastScheduler("HutaoLauncher", Path.Combine(AppContext.BaseDirectory, "Assets", "Toast.png")));
        Home = new HomeViewModel(PlayTime, gacha, miyoushe);
        Events = new EventViewModel(new GameEventClient(Http, GameEventClient.DefaultCacheFile), miyoushe);
        News = new NewsViewModel(new LauncherNewsClient(Http, LauncherNewsClient.DefaultFolder));
        Codes = new LiveCodeViewModel(new LiveCodeClient(Http, LiveCodeClient.DefaultCacheFile));
        Window = new MainWindow();
        WatchSystemColors();
        UpdateTaskbarMenu();
        ViewModel.Games.CollectionChanged += (_, _) => UpdateTaskbarMenu();
        // 从快捷方式打开时不显示窗口，需要用户处理时才显示
        if (client is null)
            Window.Activate();
        else
            _ = ViewModel.LaunchFromShortcutAsync(client);

        WaitHandle[] events = [_stopListening, _activate, .. _launches];
        _listener = new Thread(() =>
        {
            while (WaitHandle.WaitAny(events) is var index and not 0)
            {
                Window.DispatcherQueue.TryEnqueue(() =>
                {
                    // 排队期间开始退出的，不再处理
                    if (Window.IsExiting)
                        return;
                    if (index == 1)
                        Window.BringToFront();
                    else
                        _ = ViewModel.LaunchFromShortcutAsync(LaunchShortcut.Clients[index - 2]);
                });
            }
        }) { IsBackground = true };
        _listener.Start();
    }

    /// <summary>退出时调用，之后打开的启动器不再通知这一个，而是自己成为第一个实例。</summary>
    internal void StopListening()
    {
        if (_listener is null)
            return;
        // 句柄不能在等待时释放，要先让线程结束。它不会等待界面线程
        _stopListening.Set();
        _listener.Join();
        _listener = null;
        // 与创建的顺序相反：只要还能看到 InstanceName，其他事件就一定可以使用
        _activate?.Dispose();
        foreach (var launch in _launches)
            launch.Dispose();
    }

    /// <summary>更改 Windows 的主题色或对比度主题后更新界面。</summary>
    private void WatchSystemColors()
    {
        try
        {
            _system = new UISettings();
            // 事件在其他线程触发，一次更改可能触发多次
            _system.ColorValuesChanged += (_, _) => Window.DispatcherQueue.TryEnqueue(OnSystemColorsChanged);
        }
        catch (Exception e)
        {
            // 只是不能立即更新，重新打开后仍会使用新的颜色
            Log(e);
        }
    }

    private void OnSystemColorsChanged()
    {
        if (Window.IsExiting)
            return;
        // ReloadTheme 只切换窗口的主题，不改系统的颜色，不会再次触发
        if (ViewModel.Accent is null && !_system!.GetColorValue(UIColorType.Accent).Equals(_systemAccent))
        {
            ApplyAccent();
            Window.ReloadTheme();
        }
        else
            Window.ApplyTitleBarTheme();
    }

    /// <summary>用背景图的颜色代替 Windows 的主题色。已经显示的控件要重新应用主题后才会变化。</summary>
    internal static void ApplyAccent()
    {
        var palette = ViewModel.Accent is { } color ? AccentPalette.Create(color) : null;
        var system = new UISettings();
        _systemAccent = system.GetColorValue(UIColorType.Accent);
        Set("", palette?.Base, UIColorType.Accent);
        Set("Light1", palette?.Light1, UIColorType.AccentLight1);
        Set("Light2", palette?.Light2, UIColorType.AccentLight2);
        Set("Light3", palette?.Light3, UIColorType.AccentLight3);
        Set("Dark1", palette?.Dark1, UIColorType.AccentDark1);
        Set("Dark2", palette?.Dark2, UIColorType.AccentDark2);
        Set("Dark3", palette?.Dark3, UIColorType.AccentDark3);

        void Set(string shade, Rgb? value, UIColorType type)
        {
            var color = value is { } x ? Windows.UI.Color.FromArgb(255, x.R, x.G, x.B) : system.GetColorValue(type);
            // 控件库的画刷只认主题字典里的颜色，只写在外层不起作用。高对比度保持系统的颜色
            foreach (var theme in new[] { "Light", "Default" })
                ((ResourceDictionary)Current.Resources.ThemeDictionaries[theme])[$"SystemAccentColor{shade}"] = color;
        }
    }

    /// <summary>任务栏菜单只是便捷入口，更新失败时不打扰用户。</summary>
    private static void UpdateTaskbarMenu()
    {
        try
        {
            TaskbarMenu.Update(ViewModel.Games, Environment.ProcessPath!);
        }
        catch (IOException e)
        {
            Log(e);
        }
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
