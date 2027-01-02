using System.Text.Json;
using System.Text.Json.Serialization;

namespace HutaoLauncher.Core;

public enum WindowMode { GameDefault, Fullscreen, Borderless, Windowed }

/// <summary>启动器的主题，顺序与设置页的选项一致。</summary>
public enum AppTheme { Dark, Light, System }

/// <summary>一个客户端的启动设置。</summary>
public sealed record LaunchProfile(bool UnlockFps, int TargetFps, bool PowerSave, WindowMode WindowMode, string WindowSize, string ExtraArguments, bool StartBetterGi);

/// <summary>启动设置的属性始终是当前客户端的，其他客户端的保存在 <see cref="Profiles"/>，用 <see cref="SwitchProfile"/> 切换。</summary>
public sealed class LauncherSettings
{
    public const int MinFps = 30;
    public const int MaxFps = 240;
    /// <summary>超过该值时服务器可能以 10310-4001 断开连接。</summary>
    public const int SafeFps = 120;
    public const int MaxResin = 200;
    /// <summary>可选的窗口大小，顺序与设置页的选项一致。</summary>
    public static readonly IReadOnlyList<string> WindowSizes =
        ["1280x720", "1366x768", "1600x900", "1920x1080", "2560x1080", "2560x1440", "3440x1440"];

    public string GamePath { get; set; } = "";
    public bool UnlockFps { get; set; } = true;
    public int TargetFps { get; set; } = SafeFps;
    public bool PowerSave { get; set; }
    public WindowMode WindowMode { get; set; }
    /// <summary><see cref="WindowSizes"/> 中的一项，只用于 <see cref="WindowMode.Windowed"/>；为空时跟随游戏设置。</summary>
    public string WindowSize { get; set; } = "";
    public string ExtraArguments { get; set; } = "";
    public bool StartBetterGi { get; set; }
    public string BetterGiPath { get; set; } = "";
    private readonly Lock _trackingLock = new();
    private bool _trackPlayTime = true;
    internal event Action<DateTimeOffset, DateTimeOffset>? TrackingPaused;

    // 重启启动器后仍从最近一次开启记录的时间算起。
    [JsonInclude]
    public DateTimeOffset TrackingSince { get; private set; }

    public bool TrackPlayTime
    {
        get => _trackPlayTime;
        set => SetTracking(value, DateTimeOffset.Now);
    }

    internal void SetTracking(bool enabled, DateTimeOffset now)
    {
        lock (_trackingLock)
        {
            if (_trackPlayTime == enabled)
                return;
            _trackPlayTime = enabled;
            if (enabled)
                TrackingSince = now;
            else
                TrackingPaused?.Invoke(TrackingSince, now);
        }
    }

    internal DateTimeOffset? TrackingStart()
    {
        lock (_trackingLock)
            return _trackPlayTime ? TrackingSince : null;
    }

    /// <summary>系统时间曾经偏快时，校正后开启时间会在未来，一直不记录。改为从现在开始，有改动时返回 true。</summary>
    internal bool FixTrackingSince(DateTimeOffset now)
    {
        lock (_trackingLock)
        {
            if (!_trackPlayTime || TrackingSince <= now)
                return false;
            TrackingSince = now;
            return true;
        }
    }

    public bool AutoSign { get; set; }
    /// <summary>每天自动从米游社同步祈愿记录。</summary>
    public bool AutoSyncGacha { get; set; }
    /// <summary>自动存档战绩和旅行札记。</summary>
    public bool AutoArchive { get; set; }
    public bool RemindResin { get; set; }
    /// <summary>树脂达到这个数量时提醒。</summary>
    public int ResinReminderAt { get; set; } = 180;
    public bool RemindExpedition { get; set; }
    public bool RemindHomeCoin { get; set; }
    public bool RemindTransformer { get; set; }
    /// <summary>深渊、剧诗或危战快结束时还没有完成。</summary>
    public bool RemindBattle { get; set; }
    /// <summary>在启动页显示祈愿和活动倒计时，需要联网读取公告。</summary>
    public bool ShowEvents { get; set; } = true;
    /// <summary>在启动页显示前瞻特别节目的兑换码，需要联网查询。</summary>
    public bool ShowCodes { get; set; } = true;
    /// <summary>在启动页显示官方启动器的背景和资讯，需要联网读取。</summary>
    public bool ShowNews { get; set; } = true;
    /// <summary>启动页选的官方背景，国服和国际服分开保存；为空时使用最新的。</summary>
    public string ChinaBackground { get; set; } = "";
    public string GlobalBackground { get; set; } = "";
    /// <summary>官方提供动态背景时播放视频，每个需要下载约 10–20 MB。</summary>
    public bool PlayVideo { get; set; } = true;
    /// <summary>上次从背景图取的主题色，启动时直接使用；为空时使用 Windows 的主题色。</summary>
    public string AccentColor { get; set; } = "";
    /// <summary>用户不想再看到兑换码的那一次节目。</summary>
    public string DismissedCodes { get; set; } = "";
    public bool MinimizeAfterLaunch { get; set; } = true;
    public bool SidebarCollapsed { get; set; }
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public bool AutoCheckUpdate { get; set; } = true;
    /// <summary>上次自动检查且没有新版本的时间；有新版本时不记录，下次打开仍会提示。</summary>
    public DateTimeOffset? UpdateCheckedAt { get; set; }
    public bool RiskAccepted { get; set; }

    /// <summary>以 <see cref="GameInstall.GameBiz"/> 为键。当前客户端的可能已经过时，以属性为准。</summary>
    public Dictionary<string, LaunchProfile> Profiles { get; set; } = [];

    /// <summary>启动设置现在属于哪个客户端；从旧版升级后第一次选择客户端前为空。</summary>
    public string ProfileBiz { get; set; } = "";

    /// <summary>换成另一个客户端的启动设置。第一次使用的客户端沿用当前的设置。</summary>
    public void SwitchProfile(string biz)
    {
        if (biz == ProfileBiz)
            return;
        if (ProfileBiz.Length > 0)
            Profiles[ProfileBiz] = new LaunchProfile(UnlockFps, TargetFps, PowerSave, WindowMode, WindowSize, ExtraArguments, StartBetterGi);
        ProfileBiz = biz;
        if (!Profiles.TryGetValue(biz, out var x))
            return;
        (UnlockFps, TargetFps, PowerSave, WindowMode, WindowSize, ExtraArguments, StartBetterGi)
            = (x.UnlockFps, x.TargetFps, x.PowerSave, x.WindowMode, x.WindowSize, x.ExtraArguments, x.StartBetterGi);
        Sanitize();
    }

    public string BuildArguments()
    {
        var mode = WindowMode switch
        {
            WindowMode.Fullscreen => "-screen-fullscreen 1 -window-mode exclusive",
            WindowMode.Borderless => "-screen-fullscreen 1 -window-mode borderless",
            // 附加参数里已经指定大小时以附加参数为准，避免重复
            WindowMode.Windowed when WindowSize.Split('x') is [var width, var height]
                && !ExtraArguments.Contains("-screen-width", StringComparison.OrdinalIgnoreCase)
                && !ExtraArguments.Contains("-screen-height", StringComparison.OrdinalIgnoreCase)
                => $"-screen-fullscreen 0 -screen-width {width} -screen-height {height}",
            WindowMode.Windowed => "-screen-fullscreen 0",
            _ => "",
        };
        return $"{mode} {ExtraArguments.Trim()}".Trim();
    }

    internal void Sanitize()
    {
        TargetFps = Math.Clamp(TargetFps, MinFps, MaxFps);
        ResinReminderAt = Math.Clamp(ResinReminderAt, 1, MaxResin);
        if (WindowSize is null || !WindowSizes.Contains(WindowSize))
            WindowSize = "";
        GamePath ??= "";
        ExtraArguments ??= "";
        BetterGiPath ??= "";
        ProfileBiz ??= "";
        DismissedCodes ??= "";
        AccentColor ??= "";
        ChinaBackground ??= "";
        GlobalBackground ??= "";
        Profiles ??= [];
        foreach (var biz in Profiles.Where(x => x.Value is null).Select(x => x.Key).ToList())
            Profiles.Remove(biz);
        if (!Enum.IsDefined(WindowMode))
            WindowMode = WindowMode.GameDefault;
        if (!Enum.IsDefined(Theme))
            Theme = AppTheme.Dark;
    }
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(AppData.Folder, "settings.json");

    private bool _backupBeforeSave;

    public string BackupPath => path + ".bak";

    /// <summary>上次读取失败的原因；成功或文件不存在时为 null。</summary>
    public string? LoadError { get; private set; }

    public LauncherSettings Load()
    {
        LoadError = null;
        LauncherSettings? settings = null;
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), Options);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // 损坏或被占用时先用默认值，保存前会备份原文件
            LoadError = e.Message;
            _backupBeforeSave = true;
        }
        settings ??= new LauncherSettings();
        settings.Sanitize();
        if (settings.FixTrackingSince(DateTimeOffset.Now))
        {
            try
            {
                Save(settings);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 关闭启动器时还会保存
            }
        }
        return settings;
    }

    public void Save(LauncherSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (_backupBeforeSave)
        {
            // 备份失败会抛出异常并放弃保存，不能让默认值覆盖用户的配置
            if (File.Exists(path))
                File.Copy(path, BackupPath, overwrite: true);
            _backupBeforeSave = false;
        }
        // 先写临时文件再替换，避免中途退出留下半份配置；替换前写入磁盘，避免断电后只剩空文件
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, settings, Options);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
