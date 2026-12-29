namespace HutaoLauncher.Core;

public enum GameRegion { China, Bilibili, Global }

/// <summary>一个已安装的原神客户端。</summary>
public sealed record GameInstall(string ExePath, GameRegion Region, string? Version)
{
    public const string ChinaExe = "YuanShen.exe";
    public const string GlobalExe = "GenshinImpact.exe";
    public static readonly string[] ProcessNames = ["YuanShen", "GenshinImpact"];

    public string RegionName => NameOf(Region);

    public string DisplayName => Version is null ? RegionName : $"{RegionName} {Version}";

    /// <summary>米哈游使用的区服标识。</summary>
    public string GameBiz => BizOf(Region);

    public static string NameOf(GameRegion region) => region switch
    {
        GameRegion.China => "国服",
        GameRegion.Bilibili => "B 服",
        _ => "国际服",
    };

    public static string BizOf(GameRegion region) => region switch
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

    /// <summary>识别正在运行的游戏进程；读不到路径时返回 null。</summary>
    public static GameInstall? FromProcess(int processId)
    {
        // 只要求最低的查询权限，不用 Process.MainModule，它需要读取游戏内存的权限
        var handle = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == 0)
            return null;
        try
        {
            var path = new char[32768];
            var length = (uint)path.Length;
            return Native.QueryFullProcessImageNameW(handle, 0, path, ref length)
                ? FromExe(new string(path, 0, (int)length))
                : null;
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }

    /// <summary>加入列表；同一个 exe（忽略大小写）已存在时更新原有的一项。</summary>
    public static void AddOrUpdate(IList<GameInstall> games, GameInstall game)
    {
        for (var i = 0; i < games.Count; i++)
        {
            if (!games[i].ExePath.Equals(game.ExePath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (games[i] != game)
                games[i] = game;
            return;
        }
        games.Add(game);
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
