using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HutaoLauncher.Core;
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
    [NotifyPropertyChangedFor(nameof(HasGame), nameof(GamePathText), nameof(IsUnlockOutdated), nameof(OutdatedMessage))]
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
        QueueSave();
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

    // ---- 提醒 ----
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

    public async Task AutoSignAsync()
    {
        if (await App.Note.AutoSignAsync() is { } problem)
            AddWarning(problem);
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
            OnPropertyChanged(nameof(CanEditWindowSize));
            QueueSave();
        }
    }

    /// <summary>只有窗口模式才能指定窗口大小。</summary>
    public bool IsWindowed => _settings.WindowMode == WindowMode.Windowed;
    public bool CanEditWindowSize => IsWindowed && SetWindowSize;

    public bool SetWindowSize
    {
        get => _settings.SetWindowSize;
        set
        {
            if (!SetProperty(_settings.SetWindowSize, value, _settings, (s, v) => s.SetWindowSize = v))
                return;
            OnPropertyChanged(nameof(CanEditWindowSize));
            QueueSave();
        }
    }

    /// <summary>供 NumberBox 绑定；清空时会传入 NaN，这时恢复原来的值。</summary>
    public double WindowWidth
    {
        get => _settings.WindowWidth;
        set
        {
            if (double.IsNaN(value))
                OnPropertyChanged();
            else if (SetProperty(_settings.WindowWidth, Math.Clamp((int)Math.Round(value), LauncherSettings.MinWindowWidth, LauncherSettings.MaxWindowWidth), _settings, (s, v) => s.WindowWidth = v))
                QueueSave();
        }
    }

    public double WindowHeight
    {
        get => _settings.WindowHeight;
        set
        {
            if (double.IsNaN(value))
                OnPropertyChanged();
            else if (SetProperty(_settings.WindowHeight, Math.Clamp((int)Math.Round(value), LauncherSettings.MinWindowHeight, LauncherSettings.MaxWindowHeight), _settings, (s, v) => s.WindowHeight = v))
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
    [NotifyPropertyChangedFor(nameof(IsPreparing), nameof(LaunchText), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    public partial LaunchStage? Stage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    public partial string WarningText { get; private set; } = "";

    [ObservableProperty]
    public partial string WarningTitle { get; private set; } = DefaultWarningTitle;

    private const string DefaultWarningTitle = "部分功能没有生效";

    public bool HasWarning => WarningText.Length > 0;
    public bool IsPreparing => Stage is not null and not LaunchStage.Running;
    public string LaunchText => Stage switch
    {
        null => "启动游戏",
        LaunchStage.Running => "游戏运行中",
        _ => "正在启动",
    };
    public string StatusText => Stage switch
    {
        null => "准备就绪",
        LaunchStage.Starting => "正在启动游戏…",
        LaunchStage.WaitingForWindow => "等待游戏窗口…",
        LaunchStage.Unlocking => "正在解锁帧率…",
        LaunchStage.StartingBetterGi => "正在启动 BetterGI…",
        _ => "可以在这里实时调整帧率",
    };

    public void ClearWarning()
    {
        WarningText = "";
        WarningTitle = DefaultWarningTitle;
    }

    private void AddWarning(string text) => WarningText = HasWarning ? $"{WarningText}\n{text}" : text;

    private bool CanLaunch => HasGame && Stage is null;

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private async Task LaunchAsync()
    {
        ClearWarning();
        SaveNow();
        var session = new GameSession(_unlocker, _settings, App.PlayTime);
        session.Warning += x =>
        {
            // 已在 UI 线程时必须立即显示，否则下面判断是否最小化时还看不到警告
            if (_dispatcher.HasThreadAccess)
                AddWarning(x);
            else
                _dispatcher.TryEnqueue(() => AddWarning(x));
        };
        var started = false;
        session.StageChanged += x =>
        {
            Stage = x;
            // 运行中补做解锁后会再次进入 Running，那时用户正在操作启动器，不能最小化
            if (x != LaunchStage.Running || started)
                return;
            started = true;
            if (MinimizeAfterLaunch && !HasWarning)
                App.Window.Minimize();
        };
        try
        {
            await session.RunAsync(SelectedGame!);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            if (Stage == LaunchStage.Starting)
                WarningTitle = "游戏没有启动";
            AddWarning(e.Message);
        }
        finally
        {
            Stage = null;
        }
        // 窗口隐藏时，SessionEnded 之后程序就会退出，所以要先更新提醒
        await App.Note.RefreshRemindersAsync();
        SessionEnded?.Invoke();
        await App.Home.RefreshAsync();
    }
}
