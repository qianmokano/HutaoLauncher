using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Records;
using Microsoft.UI.Dispatching;

namespace HutaoLauncher.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsStore _store = new(SettingsStore.DefaultPath);
    private readonly LauncherSettings _settings;
    private readonly FpsUnlocker _unlocker = new();
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _saveTimer;

    public MainViewModel()
    {
        _settings = _store.Load();
        if (_store.LoadError is { } error)
            AddWarning($"设置读取失败，已使用默认值，原文件会备份到 {_store.BackupPath}：{error}");
        _saveTimer = _dispatcher.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(400);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => SaveNow();
        RefreshGames();
        BetterGiPath = File.Exists(_settings.BetterGiPath) ? _settings.BetterGiPath : BetterGi.Find() ?? "";
    }

    // ---- 游戏 ----
    public ObservableCollection<GameInstall> Games { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGame), nameof(GamePathText), nameof(ProfileText), nameof(IsUnlockOutdated), nameof(OutdatedMessage))]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    public partial GameInstall? SelectedGame { get; set; }

    public bool HasGame => SelectedGame is not null;
    public string GamePathText => SelectedGame?.ExePath ?? "没有找到原神，请手动选择游戏程序";
    public bool IsUnlockOutdated => UnlockFps && UpstreamInfo.Current.IsOutdatedFor(SelectedGame?.Version);
    public string OutdatedMessage => $"内置组件适配到 {UpstreamInfo.Current.GameVersion}，当前游戏是 {SelectedGame?.Version}，可能无法解锁。可以关闭帧率解锁后启动。";

    partial void OnSelectedGameChanged(GameInstall? value)
    {
        if (value is null)
            return;
        _settings.GamePath = value.ExePath;
        if (_settings.ProfileBiz != value.GameBiz)
        {
            _settings.SwitchProfile(value.GameBiz);
            foreach (var name in ProfileProperties)
                OnPropertyChanged(name);
        }
        QueueSave();
        ShortcutText = ShortcutHint;
        // 构造时还没有创建，由 App 负责第一次读取
        App.Account?.Refresh(value);
        _ = App.Today?.RefreshAsync();
        _ = App.Events?.RefreshAsync();
        _ = App.Codes?.RefreshAsync();
    }

    /// <summary>切换客户端后会变化的属性。</summary>
    private static readonly string[] ProfileProperties =
    [
        nameof(UnlockFps), nameof(TargetFps), nameof(PowerSave), nameof(IsFpsRisky), nameof(IsUnlockOutdated), nameof(StartBetterGi), nameof(CanToggleBetterGi),
        nameof(WindowModeIndex), nameof(IsWindowed), nameof(WindowSizeIndex), nameof(ExtraArguments),
    ];

    /// <summary>由启动器运行游戏时不能切换，否则正在使用的帧率设置会换成另一个客户端的。</summary>
    public bool CanSelectGame => Stage is null or LaunchStage.Recording;

    public string ProfileText => SelectedGame is { } game ? $"游戏启动（{game.RegionName}）" : "游戏启动";
    public string ProfileHint => Games.Select(x => x.GameBiz).Distinct().Count() > 1
        ? "窗口、启动参数、后台省电、帧率和 BetterGI 开关按客户端分别保存，在“启动”页切换客户端" : "";

    /// <summary>已在运行的可能不是选中的客户端，选中它才会使用正确的设置。</summary>
    private void SelectRunning(System.Diagnostics.Process process)
    {
        if (GameInstall.FromProcess(process.Id) is not { } running)
            return;
        GameInstall.AddOrUpdate(Games, running);
        SelectedGame = Games.First(x => x.ExePath.Equals(running.ExePath, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshGames()
    {
        foreach (var game in GameLocator.FindAll())
            GameInstall.AddOrUpdate(Games, game);
        if (GameInstall.FromExe(_settings.GamePath) is { } saved)
            GameInstall.AddOrUpdate(Games, saved);
        SelectedGame = Games.FirstOrDefault(x => x.ExePath.Equals(_settings.GamePath, StringComparison.OrdinalIgnoreCase)) ?? Games.FirstOrDefault();
    }

    public bool AddGame(string path)
    {
        if (GameInstall.FromExe(path) is not { } game)
            return false;
        GameInstall.AddOrUpdate(Games, game);
        SelectedGame = game;
        return true;
    }

    // ---- 帧率 ----
    public bool UnlockFps
    {
        get => _settings.UnlockFps;
        set
        {
            if (!SetProperty(_settings.UnlockFps, value, _settings, (s, v) => s.UnlockFps = v))
                return;
            OnPropertyChanged(nameof(IsFpsRisky));
            OnPropertyChanged(nameof(IsUnlockOutdated));
            ApplyFps();
        }
    }

    /// <summary>供 Slider 和 NumberBox 绑定；NumberBox 清空时会传入 NaN。</summary>
    public double TargetFps
    {
        get => _settings.TargetFps;
        set
        {
            if (double.IsNaN(value))
            {
                OnPropertyChanged();
                return;
            }
            var fps = Math.Clamp((int)Math.Round(value), LauncherSettings.MinFps, LauncherSettings.MaxFps);
            if (!SetProperty(_settings.TargetFps, fps, _settings, (s, v) => s.TargetFps = v))
                return;
            OnPropertyChanged(nameof(IsFpsRisky));
            ApplyFps();
        }
    }

    public bool PowerSave
    {
        get => _settings.PowerSave;
        set
        {
            if (SetProperty(_settings.PowerSave, value, _settings, (s, v) => s.PowerSave = v))
                ApplyFps();
        }
    }

    public bool IsFpsRisky => UnlockFps && _settings.TargetFps > LauncherSettings.SafeFps;

    private void ApplyFps()
    {
        _unlocker.Update(_settings);
        QueueSave();
    }

    // ---- 联动 ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBetterGi), nameof(BetterGiText), nameof(BetterGiHint), nameof(CanToggleBetterGi))]
    public partial string BetterGiPath { get; private set; } = "";

    public bool HasBetterGi => BetterGiPath.Length > 0;
    /// <summary>程序被卸载后仍允许关闭已打开的开关。</summary>
    public bool CanToggleBetterGi => HasBetterGi || StartBetterGi;
    public string BetterGiHint => HasBetterGi ? "启动并开始识别" : "没有找到，请在设置中选择";
    public string BetterGiText => HasBetterGi ? BetterGiPath : "没有找到 BetterGI，请手动选择";

    public bool StartBetterGi
    {
        get => _settings.StartBetterGi;
        set
        {
            if (!SetProperty(_settings.StartBetterGi, value, _settings, (s, v) => s.StartBetterGi = v))
                return;
            OnPropertyChanged(nameof(CanToggleBetterGi));
            QueueSave();
        }
    }

    public bool SetBetterGi(string path)
    {
        if (!Path.GetFileName(path).Equals(BetterGi.ExeName, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return false;
        BetterGiPath = _settings.BetterGiPath = path;
        QueueSave();
        return true;
    }

    // ---- 时长 ----
    public bool TrackPlayTime
    {
        get => _settings.TrackPlayTime;
        set
        {
            if (SetProperty(_settings.TrackPlayTime, value, _settings, (s, v) => s.TrackPlayTime = v))
                QueueSave();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>关闭窗口时是否要留在后台，直到游戏退出。</summary>
    public bool KeepRunningOnClose => Stage is not null && TrackPlayTime;

    /// <summary>游戏退出或没能启动。</summary>
    public event Action? SessionEnded;

    // ---- 自动签到 ----
    public bool AutoSign
    {
        get => _settings.AutoSign;
        set
        {
            if (SetProperty(_settings.AutoSign, value, _settings, (s, v) => s.AutoSign = v))
                QueueSave();
        }
    }

    // ---- 祈愿记录 ----
    public bool AutoSyncGacha
    {
        get => _settings.AutoSyncGacha;
        set
        {
            if (!SetProperty(_settings.AutoSyncGacha, value, _settings, (s, v) => s.AutoSyncGacha = v))
                return;
            QueueSave();
            // 打开后不用等到下一次检查
            _ = AutoSyncGachaAsync();
        }
    }

    // ---- 存档 ----
    public bool AutoArchive
    {
        get => _settings.AutoArchive;
        set
        {
            if (!SetProperty(_settings.AutoArchive, value, _settings, (s, v) => s.AutoArchive = v))
                return;
            QueueSave();
            // 打开后不用等到下一次检查
            _ = AutoArchiveAsync();
        }
    }

    // ---- 提醒 ----
    /// <summary>需要先查询战绩才知道每期什么时候结束，所以打开后立即查询。</summary>
    public bool RemindBattle
    {
        get => _settings.RemindBattle;
        set
        {
            if (!SetProperty(_settings.RemindBattle, value, _settings, (s, v) => s.RemindBattle = v))
                return;
            QueueSave();
            _ = AutoArchiveAsync();
        }
    }

    public bool RemindResin
    {
        get => _settings.RemindResin;
        set
        {
            if (SetProperty(_settings.RemindResin, value, _settings, (s, v) => s.RemindResin = v))
                QueueSave();
        }
    }

    public int ResinReminderAt
    {
        get => _settings.ResinReminderAt;
        set
        {
            if (SetProperty(_settings.ResinReminderAt, Math.Clamp(value, 1, LauncherSettings.MaxResin), _settings, (s, v) => s.ResinReminderAt = v))
                QueueSave();
        }
    }

    public bool RemindExpedition
    {
        get => _settings.RemindExpedition;
        set
        {
            if (SetProperty(_settings.RemindExpedition, value, _settings, (s, v) => s.RemindExpedition = v))
                QueueSave();
        }
    }

    public bool RemindHomeCoin
    {
        get => _settings.RemindHomeCoin;
        set
        {
            if (SetProperty(_settings.RemindHomeCoin, value, _settings, (s, v) => s.RemindHomeCoin = v))
                QueueSave();
        }
    }

    public bool RemindTransformer
    {
        get => _settings.RemindTransformer;
        set
        {
            if (SetProperty(_settings.RemindTransformer, value, _settings, (s, v) => s.RemindTransformer = v))
                QueueSave();
        }
    }

    // ---- 界面 ----
    public bool ShowCodes
    {
        get => _settings.ShowCodes;
        set
        {
            if (SetProperty(_settings.ShowCodes, value, _settings, (s, v) => s.ShowCodes = v))
                QueueSave();
        }
    }

    public string DismissedCodes
    {
        get => _settings.DismissedCodes;
        set
        {
            _settings.DismissedCodes = value;
            QueueSave();
        }
    }

    public bool ShowEvents
    {
        get => _settings.ShowEvents;
        set
        {
            if (SetProperty(_settings.ShowEvents, value, _settings, (s, v) => s.ShowEvents = v))
                QueueSave();
        }
    }

    public bool SidebarCollapsed
    {
        get => _settings.SidebarCollapsed;
        set
        {
            if (SetProperty(_settings.SidebarCollapsed, value, _settings, (s, v) => s.SidebarCollapsed = v))
                QueueSave();
        }
    }

    // ---- 后台任务 ----
    private static readonly TimeSpan AutoSignInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FindGameInterval = TimeSpan.FromSeconds(5);

    private DispatcherQueueTimer? _autoSignTimer;
    private DispatcherQueueTimer? _findGameTimer;
    private DispatcherQueueTimer? _autoSyncTimer;
    private DispatcherQueueTimer? _archiveTimer;
    private bool _isArchiving;
    private bool _isAutoSigning;
    private bool _isAutoSyncing;
    private bool _isFindingGame;

    /// <summary>自动签到正在等待重试的提示。重试期间只提示一次，成功后撤下。</summary>
    private string? _autoSignNotice;

    /// <summary>用户了解风险后调用：立即执行一次自动签到和查找游戏，之后定时重复。</summary>
    public void StartBackgroundTasks()
    {
        // 定时检查才能在过了零点或网络恢复后签到；今天已处理过的角色不会再联网
        _autoSignTimer ??= Repeat(AutoSignInterval, AutoSignAsync);
        _autoSyncTimer ??= Repeat(AutoSignInterval, AutoSyncGachaAsync);
        _archiveTimer ??= Repeat(AutoSignInterval, AutoArchiveAsync);
        _findGameTimer ??= Repeat(FindGameInterval, FindGameAsync);
    }

    private DispatcherQueueTimer Repeat(TimeSpan interval, Func<Task> action)
    {
        var timer = _dispatcher.CreateTimer();
        timer.Interval = interval;
        timer.Tick += async (_, _) => await action();
        timer.Start();
        _ = action();
        return timer;
    }

    private async Task AutoSignAsync()
    {
        if (!AutoSign || _isAutoSigning)
            return;
        _isAutoSigning = true;
        try
        {
            var (problem, willRetry) = await App.Note.AutoSignAsync();
            SetAutoSignNotice(willRetry ? "自动签到没有连上服务器，稍后会自动重试。" : null);
            if (problem is not null)
                AddWarning(problem);
        }
        catch (System.Data.Common.DbException e)
        {
            SetAutoSignNotice($"自动签到没有完成，稍后会自动重试：{e.Message}");
        }
        finally
        {
            _isAutoSigning = false;
        }
    }

    private async Task AutoSyncGachaAsync()
    {
        if (!AutoSyncGacha || _isAutoSyncing)
            return;
        _isAutoSyncing = true;
        try
        {
            if (await App.Gacha.AutoSyncAsync() is { } problem)
                AddWarning(problem);
        }
        catch (System.Data.Common.DbException e)
        {
            // 下次还会再试，不反复打扰
            App.Log(e);
        }
        finally
        {
            _isAutoSyncing = false;
        }
    }

    private async Task AutoArchiveAsync()
    {
        // 用户正在查询时等下一次
        if (!AutoArchive && !RemindBattle || _isArchiving || App.Record.IsBusy || App.Ledger.IsBusy)
            return;
        _isArchiving = true;
        try
        {
            var (archive, remind) = (AutoArchive, RemindBattle);
            var attempts = await Task.Run(() => App.Archive.RunAsync(archive, remind, DateTimeOffset.Now));
            if (attempts.Any(x => x.Kind == ArchiveKind.Battle && x.Error is null))
                await App.Note.UpdateBattleRemindersAsync();
            var problems = attempts.Where(x => x.Error is not null && !x.WillRetry)
                .Select(x => $"{x.Role.DisplayName}的{(x.Kind == ArchiveKind.Battle ? "战绩" : "旅行札记")}：{x.Error!.Message}").ToList();
            if (problems.Count > 0)
                AddWarning($"战绩或旅行札记没有自动更新，今天不会再自动尝试，可以在对应的页面手动刷新。\n{string.Join('\n', problems)}");
        }
        catch (System.Data.Common.DbException e)
        {
            // 下次还会再试，不反复打扰
            App.Log(e);
        }
        finally
        {
            _isArchiving = false;
        }
    }

    private void SetAutoSignNotice(string? text)
    {
        if (text == _autoSignNotice)
            return;
        if (_autoSignNotice is { } old)
            WarningText = string.Join('\n', WarningText.Split('\n').Where(x => x != old));
        _autoSignNotice = text;
        if (text is not null)
            AddWarning(text);
    }

    // ---- 更新 ----
    public bool AutoCheckUpdate
    {
        get => _settings.AutoCheckUpdate;
        set
        {
            if (SetProperty(_settings.AutoCheckUpdate, value, _settings, (s, v) => s.AutoCheckUpdate = v))
                QueueSave();
        }
    }

    public DateTimeOffset? UpdateCheckedAt
    {
        get => _settings.UpdateCheckedAt;
        set
        {
            _settings.UpdateCheckedAt = value;
            QueueSave();
        }
    }

    public void WarnUpdateFailed()
    {
        WarningTitle = "更新没有完成";
        AddWarning("已恢复到原来的版本，原因记录在 error.log。可以重试，或从下载页手动更新。");
    }

    // ---- 其他设置 ----
    public int WindowModeIndex
    {
        get => (int)_settings.WindowMode;
        set
        {
            if (value < 0 || !SetProperty(_settings.WindowMode, (WindowMode)value, _settings, (s, v) => s.WindowMode = v))
                return;
            OnPropertyChanged(nameof(IsWindowed));
            QueueSave();
        }
    }

    /// <summary>只有窗口模式才能指定窗口大小。</summary>
    public bool IsWindowed => _settings.WindowMode == WindowMode.Windowed;

    /// <summary>0 为跟随游戏设置，之后依次对应 <see cref="LauncherSettings.WindowSizes"/>。</summary>
    public int WindowSizeIndex
    {
        get => LauncherSettings.WindowSizes.ToList().IndexOf(_settings.WindowSize) + 1;
        set
        {
            if (value >= 0 && SetProperty(_settings.WindowSize, value == 0 ? "" : LauncherSettings.WindowSizes[value - 1], _settings, (s, v) => s.WindowSize = v))
                QueueSave();
        }
    }

    public string ExtraArguments
    {
        get => _settings.ExtraArguments;
        set
        {
            if (SetProperty(_settings.ExtraArguments, value, _settings, (s, v) => s.ExtraArguments = v))
                QueueSave();
        }
    }

    public bool MinimizeAfterLaunch
    {
        get => _settings.MinimizeAfterLaunch;
        set
        {
            if (SetProperty(_settings.MinimizeAfterLaunch, value, _settings, (s, v) => s.MinimizeAfterLaunch = v))
                QueueSave();
        }
    }

    public bool RiskAccepted => _settings.RiskAccepted;

    public void AcceptRisk()
    {
        _settings.RiskAccepted = true;
        SaveNow();
    }

    public string AppVersion => typeof(MainViewModel).Assembly.GetName().Version!.ToString(3);
    public string UpstreamText => $"34736384/genshin-fps-unlock · {UpstreamInfo.Current.Commit[..7]}（{UpstreamInfo.Current.Date}）· 适配 {UpstreamInfo.Current.GameVersion}";

    private void QueueSave() => _saveTimer.Start();

    public void SaveNow()
    {
        _saveTimer.Stop();
        try
        {
            _store.Save(_settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AddWarning($"设置没有保存：{e.Message}");
        }
    }

    // ---- 启动 ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreparing), nameof(CanSelectGame), nameof(LaunchText), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    public partial LaunchStage? Stage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    public partial string WarningText { get; private set; } = "";

    [ObservableProperty]
    public partial string WarningTitle { get; private set; } = DefaultWarningTitle;

    private const string DefaultWarningTitle = "部分功能没有生效";

    public bool HasWarning => WarningText.Length > 0;
    public bool IsPreparing => Stage is not (null or LaunchStage.Running or LaunchStage.Recording);
    public string LaunchText => Stage switch
    {
        null => "启动游戏",
        LaunchStage.Running => "游戏运行中",
        LaunchStage.Recording => "应用解锁和联动",
        _ => "正在启动",
    };
    public string StatusText => Stage switch
    {
        null => "准备就绪",
        LaunchStage.Starting => "正在启动游戏…",
        LaunchStage.WaitingForWindow => "等待游戏窗口…",
        LaunchStage.Unlocking => "正在解锁帧率…",
        LaunchStage.StartingBetterGi => "正在启动 BetterGI…",
        LaunchStage.Recording => TrackPlayTime ? "游戏已在运行，正在记录时长" : "游戏已在运行",
        _ => "可以在这里实时调整帧率",
    };

    public void ClearWarning()
    {
        WarningText = "";
        WarningTitle = DefaultWarningTitle;
    }

    public void WarnAccount(string text)
    {
        WarningTitle = "账号没有切换或保存";
        AddWarning(text);
    }

    /// <summary>启动过程中的问题。窗口没有显示时要显示出来，否则用户看不到。</summary>
    private void AddLaunchWarning(string text)
    {
        AddWarning(text);
        if (_isSilent && App.Window.IsHidden)
            App.Window.BringToFront();
    }

    private void AddWarning(string text) => WarningText = HasWarning ? $"{WarningText}\n{text}" : text;

    private bool CanLaunch => HasGame && Stage is null or LaunchStage.Recording;

    private CancellationTokenSource? _watching;
    private Task _watch = Task.CompletedTask;

    /// <summary>无法记录的游戏进程，不再反复尝试。</summary>
    private int _unwatchable;

    /// <summary>游戏不是从启动器打开时，也自动开始记录时长。</summary>
    private async Task FindGameAsync()
    {
        if (!TrackPlayTime || Stage is not null || _isFindingGame)
            return;
        _isFindingGame = true;
        try
        {
            var process = await Task.Run(GameSession.FindRunningGame);
            // 查找期间用户可能点了启动
            if (process is null || Stage is not null || process.Id == _unwatchable)
                process?.Dispose();
            else
            {
                SelectRunning(process);
                _watch = WatchAsync(process);
            }
        }
        finally
        {
            _isFindingGame = false;
        }
    }

    private async Task WatchAsync(System.Diagnostics.Process process)
    {
        using var _ = process;
        using var watching = _watching = new CancellationTokenSource();
        try
        {
            await CreateSession(x => Stage = x).WatchAsync(process, watching.Token);
        }
        catch (OperationCanceledException)
        {
            // 用户点了启动，由 LaunchAsync 接管
            return;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _unwatchable = process.Id;
            AddWarning($"时长没有记录：{e.Message}");
        }
        finally
        {
            _watching = null;
        }
        // 取消的同时游戏刚好退出，也由 LaunchAsync 接管
        if (watching.IsCancellationRequested)
            return;
        Stage = null;
        await FinishAsync();
    }

    private GameSession CreateSession(Action<LaunchStage> stageChanged)
    {
        var session = new GameSession(_unlocker, _settings, App.PlayTime);
        session.Warning += x =>
        {
            // 已在 UI 线程时必须立即显示，否则判断是否最小化时还看不到警告
            if (_dispatcher.HasThreadAccess)
                AddLaunchWarning(x);
            else
                _dispatcher.TryEnqueue(() => AddLaunchWarning(x));
        };
        session.StageChanged += stageChanged;
        return session;
    }

    /// <summary>游戏退出后更新提醒和概览。</summary>
    private async Task FinishAsync()
    {
        // 窗口隐藏时，SessionEnded 之后程序就会退出，所以要先更新提醒
        await App.Note.RefreshRemindersAsync();
        // 更新提醒期间可能又打开了游戏
        if (Stage is null)
            SessionEnded?.Invoke();
        await App.Home.RefreshAsync();
        // 游戏里可能换了账号
        App.Account.Refresh(SelectedGame);
    }

    /// <summary>从快捷方式启动，过程中不显示窗口。</summary>
    private bool _isSilent;

    /// <param name="biz">要启动的客户端。</param>
    public async Task LaunchFromShortcutAsync(string biz)
    {
        var game = SelectedGame?.GameBiz == biz ? SelectedGame : Games.FirstOrDefault(x => x.GameBiz == biz);
        // 已经在启动或运行、还没有了解风险，或找不到游戏时，都需要用户处理
        if (!CanSelectGame || !RiskAccepted || game is null)
        {
            App.Window.BringToFront();
            if (game is null)
            {
                ClearWarning();
                WarningTitle = "游戏没有启动";
                AddWarning("没有找到快捷方式对应的客户端，请重新选择游戏程序，然后在设置里重新创建快捷方式。");
            }
            return;
        }
        SelectedGame = game;
        _isSilent = App.Window.IsHidden;
        try
        {
            var launch = LaunchCommand.ExecuteAsync(null);
            // 平时由窗口显示后开始
            StartBackgroundTasks();
            await launch;
        }
        finally
        {
            _isSilent = false;
        }
    }

    [ObservableProperty]
    public partial string ShortcutText { get; private set; } = ShortcutHint;

    private const string ShortcutHint = "双击后直接启动当前客户端，不显示启动器界面";

    public void CreateShortcut()
    {
        if (SelectedGame is not { } game)
            return;
        try
        {
            ShortcutText = $"已创建：{Path.GetFileName(LaunchShortcut.CreateOnDesktop(game, Environment.ProcessPath!))}";
        }
        catch (IOException e)
        {
            ShortcutText = e.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private async Task LaunchAsync()
    {
        ClearWarning();
        using (var running = GameSession.FindRunningGame())
        {
            if (running is not null)
                SelectRunning(running);
        }
        SaveNow();
        // 先占住状态，等待期间不会再自动开始记录
        Stage = LaunchStage.Starting;
        if (_watching is { } watching)
        {
            watching.Cancel();
            await _watch;
        }
        var started = false;
        var session = CreateSession(x =>
        {
            Stage = x;
            // 运行中补做解锁后会再次进入 Running，那时用户正在操作启动器，不能最小化
            if (x != LaunchStage.Running || started)
                return;
            started = true;
            // 不记录时长时没有必要留在后台
            if (_isSilent && App.Window.IsHidden && !KeepRunningOnClose)
                App.Window.Close();
            else if (MinimizeAfterLaunch && !HasWarning)
                App.Window.Minimize();
        });
        try
        {
            await session.RunAsync(SelectedGame!);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            if (Stage == LaunchStage.Starting)
                WarningTitle = "游戏没有启动";
            AddLaunchWarning(e.Message);
        }
        finally
        {
            Stage = null;
        }
        await FinishAsync();
    }
}
