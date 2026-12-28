namespace HutaoLauncher.Core;

public enum GameRegion { China, Bilibili, Global }

/// <summary>一个已安装的原神客户端。</summary>
public sealed record GameInstall(string ExePath, GameRegion Region, string? Version)
{
    public const string ChinaExe = "YuanShen.exe";
    public const string GlobalExe = "GenshinImpact.exe";
    public static readonly string[] ProcessNames = ["YuanShen", "GenshinImpact"];

    public string RegionName => Region switch
    {
        GameRegion.China => "国服",
        GameRegion.Bilibili => "B 服",
        _ => "国际服",
    };

    public string DisplayName => Version is null ? RegionName : $"{RegionName} {Version}";

    /// <summary>Starward 使用的区服标识。</summary>
    public string GameBiz => Region switch
    {
        GameRegion.China => "hk4e_cn",
        GameRegion.Bilibili => "hk4e_bilibili",
        _ => "hk4e_global",
    };

    public static bool IsGameExe(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals(ChinaExe, StringComparison.OrdinalIgnoreCase)
            || name.Equals(GlobalExe, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>从 exe 路径识别区服和版本；不是原神或文件不存在时返回 null。</summary>
    public static GameInstall? FromExe(string exePath)
    {
        if (!IsGameExe(exePath) || !File.Exists(exePath))
            return null;

        var ini = ReadConfig(Path.Combine(Path.GetDirectoryName(exePath)!, "config.ini"));
        ini.TryGetValue("game_version", out var version);

        GameRegion region;
        if (Path.GetFileName(exePath).Equals(GlobalExe, StringComparison.OrdinalIgnoreCase))
            region = GameRegion.Global;
        else if (ini.GetValueOrDefault("channel") == "14" || ini.GetValueOrDefault("cps") == "bilibili")
            region = GameRegion.Bilibili;
        else
            region = GameRegion.China;

        return new GameInstall(Path.GetFullPath(exePath), region, string.IsNullOrWhiteSpace(version) ? null : version);
    }

    private static Dictionary<string, string> ReadConfig(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var i = line.IndexOf('=');
                if (i > 0)
                    values[line[..i].Trim()] = line[(i + 1)..].Trim();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 没有 config.ini 时仍可按 exe 名判断区服
        }
        return values;
    }
}
