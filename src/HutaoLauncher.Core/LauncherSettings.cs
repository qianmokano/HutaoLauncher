using System.Text.Json;
using System.Text.Json.Serialization;

namespace HutaoLauncher.Core;

public enum WindowMode { GameDefault, Fullscreen, Borderless, Windowed }

public sealed class LauncherSettings
{
    public const int MinFps = 30;
    public const int MaxFps = 240;
    /// <summary>超过该值时服务器可能以 10310-4001 断开连接。</summary>
    public const int SafeFps = 120;
    public const int MaxResin = 200;
    public const int MinWindowWidth = 640;
    public const int MaxWindowWidth = 7680;
    public const int MinWindowHeight = 360;
    public const int MaxWindowHeight = 4320;

    public string GamePath { get; set; } = "";
    public bool UnlockFps { get; set; } = true;
    public int TargetFps { get; set; } = SafeFps;
    public bool PowerSave { get; set; }
    public WindowMode WindowMode { get; set; }
    /// <summary>窗口模式为 <see cref="WindowMode.Windowed"/> 时，用下面的宽高启动游戏。</summary>
    public bool SetWindowSize { get; set; }
    public int WindowWidth { get; set; } = 1600;
    public int WindowHeight { get; set; } = 900;
    public string ExtraArguments { get; set; } = "";
    public bool StartBetterGi { get; set; }
    public string BetterGiPath { get; set; } = "";
    public bool TrackPlayTime { get; set; } = true;
    public bool AutoSign { get; set; }
    public bool RemindResin { get; set; }
    /// <summary>树脂达到这个数量时提醒。</summary>
    public int ResinReminderAt { get; set; } = 180;
    public bool RemindExpedition { get; set; }
    public bool MinimizeAfterLaunch { get; set; } = true;
    public bool AutoCheckUpdate { get; set; } = true;
    /// <summary>上次自动检查且没有新版本的时间；有新版本时不记录，下次打开仍会提示。</summary>
    public DateTimeOffset? UpdateCheckedAt { get; set; }
    public bool RiskAccepted { get; set; }

    public string BuildArguments()
    {
        var mode = WindowMode switch
        {
            WindowMode.Fullscreen => "-screen-fullscreen 1 -window-mode exclusive",
            WindowMode.Borderless => "-screen-fullscreen 1 -window-mode borderless",
            // 附加参数里已经指定大小时以附加参数为准，避免重复
            WindowMode.Windowed when SetWindowSize
                && !ExtraArguments.Contains("-screen-width", StringComparison.OrdinalIgnoreCase)
                && !ExtraArguments.Contains("-screen-height", StringComparison.OrdinalIgnoreCase)
                => $"-screen-fullscreen 0 -screen-width {WindowWidth} -screen-height {WindowHeight}",
            WindowMode.Windowed => "-screen-fullscreen 0",
            _ => "",
        };
        return $"{mode} {ExtraArguments.Trim()}".Trim();
    }

    internal void Sanitize()
    {
        TargetFps = Math.Clamp(TargetFps, MinFps, MaxFps);
        ResinReminderAt = Math.Clamp(ResinReminderAt, 1, MaxResin);
        WindowWidth = Math.Clamp(WindowWidth, MinWindowWidth, MaxWindowWidth);
        WindowHeight = Math.Clamp(WindowHeight, MinWindowHeight, MaxWindowHeight);
        GamePath ??= "";
        ExtraArguments ??= "";
        BetterGiPath ??= "";
        if (!Enum.IsDefined(WindowMode))
            WindowMode = WindowMode.GameDefault;
    }
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoLauncher", "settings.json");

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
        // 先写临时文件再替换，避免中途退出留下半份配置
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, path, overwrite: true);
    }
}
