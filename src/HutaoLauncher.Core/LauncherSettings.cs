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

    public string GamePath { get; set; } = "";
    public bool UnlockFps { get; set; } = true;
    public int TargetFps { get; set; } = SafeFps;
    public bool PowerSave { get; set; }
    public WindowMode WindowMode { get; set; }
    public string ExtraArguments { get; set; } = "";
    public bool StartBetterGi { get; set; }
    public string BetterGiPath { get; set; } = "";
    public bool RecordPlayTime { get; set; }
    public bool MinimizeAfterLaunch { get; set; } = true;
    public bool RiskAccepted { get; set; }

    public string BuildArguments()
    {
        var mode = WindowMode switch
        {
            WindowMode.Fullscreen => "-screen-fullscreen 1 -window-mode exclusive",
            WindowMode.Borderless => "-screen-fullscreen 1 -window-mode borderless",
            WindowMode.Windowed => "-screen-fullscreen 0",
            _ => "",
        };
        return $"{mode} {ExtraArguments.Trim()}".Trim();
    }

    internal void Sanitize()
    {
        TargetFps = Math.Clamp(TargetFps, MinFps, MaxFps);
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

    public LauncherSettings Load()
    {
        LauncherSettings? settings = null;
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), Options);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // 配置损坏时回到默认值
        }
        settings ??= new LauncherSettings();
        settings.Sanitize();
        return settings;
    }

    public void Save(LauncherSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 先写临时文件再替换，避免中途退出留下半份配置
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, path, overwrite: true);
    }
}
