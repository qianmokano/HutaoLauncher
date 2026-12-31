using System.Text;

namespace HutaoLauncher.Core.Gacha;

/// <summary>祈愿记录的查询凭据。含 authkey，不能写入日志或显示。</summary>
public sealed class GachaUrl
{
    // 只向这两个固定地址发送请求，不使用缓存里的主机名
    private const string ChinaApi = "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog";
    private const string GlobalApi = "https://public-operation-hk4e-sg.hoyoverse.com/gacha_info/api/getGachaLog";
    private const string ChinaPage = "https://webstatic.mihoyo.com/hk4e/event/e20190909gacha";
    private const string GlobalPage = "https://gs.hoyoverse.com/genshin/event/e20190909gacha";

    private static readonly string[] Replaced = ["gacha_type", "page", "size", "end_id", "lang"];

    private readonly string _prefix;

    private GachaUrl(string prefix) => _prefix = prefix;

    /// <summary>从游戏内置浏览器的缓存中查找最近打开过的祈愿历史页面；没有时返回 null。</summary>
    public static GachaUrl? Find(GameInstall game)
    {
        var global = game.Region == GameRegion.Global;
        var folder = Path.Combine(Path.GetDirectoryName(game.ExePath)!, global ? "GenshinImpact_Data" : "YuanShen_Data", "webCaches");
        if (!Directory.Exists(folder))
            return null;
        // 浏览器升级后会换新的版本目录，旧目录不会删除
        var cache = Directory.EnumerateDirectories(folder).Prepend(folder)
            .Select(x => new FileInfo(Path.Combine(x, "Cache", "Cache_Data", "data_2")))
            .Where(x => x.Exists)
            .MaxBy(x => x.LastWriteTimeUtc);
        if (cache is null)
            return null;

        using var file = new FileStream(cache.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        file.CopyTo(memory);
        return FromCache(memory.GetBuffer().AsSpan(0, (int)memory.Length), global);
    }

    /// <summary>用米游社换来的 authkey 查询，只有国服支持。</summary>
    internal static GachaUrl FromAuthKey(string authKey)
        => new($"{ChinaApi}?authkey_ver=1&sign_type=2&auth_appid=webview_gacha&game_biz=hk4e_cn&authkey={Uri.EscapeDataString(authKey)}");

    internal static GachaUrl? FromCache(ReadOnlySpan<byte> data, bool global)
    {
        var page = Encoding.ASCII.GetBytes(global ? GlobalPage : ChinaPage);
        GachaUrl? best = null;
        long bestTime = -1;
        while (data.IndexOf(page) is >= 0 and var start)
        {
            data = data[start..];
            var length = data.IndexOfAny("\0\" "u8);
            var url = Encoding.UTF8.GetString(length < 0 ? data : data[..length]);
            data = data[page.Length..];

            // 缓存块会重复使用，位置靠后的不一定更新，所以比较链接里的时间戳
            if (Parse(url, global) is not { } parsed || parsed.Time < bestTime)
                continue;
            (best, bestTime) = (new GachaUrl(parsed.Prefix), parsed.Time);
        }
        return best;
    }

    private static (string Prefix, long Time)? Parse(string url, bool global)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        // 参数保持原样，重新编码可能破坏 authkey
        var pairs = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        if (!pairs.Any(x => x.StartsWith("authkey=", StringComparison.Ordinal) && x.Length > 8))
            return null;
        long time = 0;
        if (pairs.FirstOrDefault(x => x.StartsWith("timestamp=", StringComparison.Ordinal)) is { } stamp)
            _ = long.TryParse(stamp[10..], out time);
        var kept = pairs.Where(x => !Replaced.Contains(x.Split('=')[0]));
        return ($"{(global ? GlobalApi : ChinaApi)}?{string.Join('&', kept)}", time);
    }

    /// <summary>统一请求简体中文，与名称对照表一致。</summary>
    internal Uri Page(int pool, int page, long endId)
        => new($"{_prefix}&lang=zh-cn&gacha_type={pool}&page={page}&size={GachaClient.PageSize}&end_id={endId}");
}
