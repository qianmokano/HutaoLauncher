using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Events;

/// <param name="Detail">祈愿的 UP 角色或武器，活动为空。</param>
public sealed record GameEvent(string Name, string Detail, bool IsWish, DateTimeOffset Start, DateTimeOffset End)
{
    /// <summary>已经过去的比例，0 到 100。</summary>
    public double PercentAt(DateTimeOffset now) => End <= Start ? 0 : Math.Clamp(100 * (now - Start) / (End - Start), 0, 100);
}

/// <param name="Server">区服，例如 cn_gf01。</param>
public sealed record GameEventList(string Server, DateTimeOffset FetchedAt, List<GameEvent> Events);

/// <summary>
/// 从游戏内公告读取限时活动和祈愿的起止时间。公告不需要登录，请求里没有账号信息。
/// 公告列表里的是公告自身的展示时间，活动的时间只写在正文里。
/// </summary>
public sealed partial class GameEventClient(HttpClient http, string cacheFile)
{
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(4);
    /// <summary>失败后也不在每次打开页面时重试。</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

    private const int EventType = 1;

    private sealed record Item(int AnnId, string? Title, string? Subtitle, int Type, string? TagLabel, string? StartTime);

    private sealed record Group(List<Item>? List);

    private sealed record ItemList(List<Group>? List, int Timezone);

    private sealed record Content(int AnnId, [property: System.Text.Json.Serialization.JsonPropertyName("content")] string? Html);

    private sealed record ContentList(List<Content>? List);

    private readonly SemaphoreSlim _lock = new(1);
    private GameEventList? _cache;
    private (string Server, DateTimeOffset Time) _failed;

    public static string DefaultCacheFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoLauncher", "events.json");

    /// <summary>上次读取的结果，不联网；没有或属于别的区服时返回 null。</summary>
    public GameEventList? Load(string server)
    {
        if (_cache is null)
        {
            try
            {
                if (File.Exists(cacheFile))
                    _cache = JsonSerializer.Deserialize<GameEventList>(File.ReadAllText(cacheFile));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // 只是缓存，重新读取即可
            }
        }
        return _cache is { Events: not null } cache && cache.Server == server ? cache : null;
    }

    /// <summary>缓存过期时重新读取；失败时继续使用原来的结果，没有时返回 null。</summary>
    public async Task<GameEventList?> GetAsync(string server, DateTimeOffset now, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var old = Load(server);
            if (old is not null && now - old.FetchedAt < CacheTime && now >= old.FetchedAt || _failed.Server == server && now - _failed.Time < RetryDelay)
                return old;
            try
            {
                var list = await FetchAsync(server, now, ct).ConfigureAwait(false);
                _cache = list;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                    await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(list), ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
                return list;
            }
            catch (ApiException)
            {
                _failed = (server, now);
                return old;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<GameEventList> FetchAsync(string server, DateTimeOffset now, CancellationToken ct)
    {
        var list = await SendAsync<ItemList>("getAnnList", server, ct).ConfigureAwait(false);
        var contents = await SendAsync<ContentList>("getAnnContent", server, ct).ConfigureAwait(false);
        var html = (contents.List ?? []).GroupBy(x => x.AnnId).ToDictionary(x => x.Key, x => x.First().Html ?? "");
        var items = (list.List ?? []).SelectMany(x => x.List ?? []).ToList();
        var zone = TimeSpan.FromHours(list.Timezone);

        var events = new List<GameEvent>();
        foreach (var item in items.Where(x => x.Type == EventType && !string.IsNullOrWhiteSpace(x.Subtitle)))
        {
            // 没有写明结束时间的是永久开放，不用倒计时
            if (ParseTimes(html.GetValueOrDefault(item.AnnId, ""), zone) is not { } times)
                continue;
            var start = times.Start ?? VersionStart(times.Version) ?? ParseListTime(item.StartTime, zone) ?? now;
            if (times.End <= start || times.End <= now)
                continue;
            var isWish = item.TagLabel == "扭蛋" || item.Subtitle!.EndsWith("祈愿", StringComparison.Ordinal);
            events.Add(new GameEvent(NameOf(item.Subtitle!), isWish ? UpNames(item.Title ?? "") : "", isWish, start, times.End));
        }
        return new GameEventList(server, now, [.. events.OrderBy(x => x.End).ThenBy(x => x.Start)]);

        // “7.3版本更新后”用版本更新说明的时间
        DateTimeOffset? VersionStart(string? version) => version is null ? null
            : ParseListTime(items.FirstOrDefault(x => x.Title?.Contains($"{version}版本更新说明", StringComparison.Ordinal) == true)?.StartTime, zone);
    }

    private async Task<T> SendAsync<T>(string path, string server, CancellationToken ct)
    {
        var global = server.StartsWith("os_", StringComparison.Ordinal);
        var root = global ? "https://sg-hk4e-api.hoyoverse.com/common/hk4e_global" : "https://hk4e-ann-api.mihoyo.com/common/hk4e_cn";
        var biz = global ? "hk4e_global" : "hk4e_cn";
        // 接口要求有 uid 和 level，固定值即可，不使用用户的
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{root}/announcement/api/{path}?game=hk4e&game_biz={biz}&bundle_id={biz}&region={server}&platform=pc&lang=zh-cn&level=60&uid=100000000");
        return await MihoyoApi.SendAsync<T>(http, request, ct).ConfigureAwait(false);
    }

    // ---- 解析 ----
    [GeneratedRegex("""<t\s+class="t_gl"[^>]*>""")]
    private static partial Regex GlobalTimeTag { get; }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag { get; }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces { get; }

    /// <summary>“〓活动时间〓”到下一个标题之间，或祈愿表格到第一条说明之间。</summary>
    [GeneratedRegex("(?:祈愿时间|活动时间|奖励时限)\\s*〓?(.*?)(?:〓|●|$)", RegexOptions.Singleline)]
    private static partial Regex Section { get; }

    [GeneratedRegex(@"([~～至]\s*)?(\u0001\s*)?(\d{4}/\d{1,2}/\d{1,2} \d{1,2}:\d{2}(?::\d{2})?)")]
    private static partial Regex Date { get; }

    [GeneratedRegex(@"(\d+\.\d+)版本更新后")]
    private static partial Regex AfterVersion { get; }

    [GeneratedRegex("「([^「」]+)」")]
    private static partial Regex Quoted { get; }

    /// <summary>有多个阶段时取最早的开始和最晚的结束。没有写明结束时间时返回 null。</summary>
    internal static (DateTimeOffset? Start, DateTimeOffset End, string? Version)? ParseTimes(string html, TimeSpan zone)
    {
        // 时间放在转义过的 <t> 里：t_lc 是区服时间，t_gl 是全球统一的北京时间
        var text = GlobalTimeTag.Replace(WebUtility.HtmlDecode(html), "\u0001");
        text = Spaces.Replace(Tag.Replace(text, " ").Replace('\u00A0', ' '), " ");
        if (Section.Match(text) is not { Success: true } section)
            return null;
        var dates = Date.Matches(section.Groups[1].Value)
            .Select(x => (IsEnd: x.Groups[1].Success, Time: ParseTime(x.Groups[3].Value, x.Groups[2].Success ? TimeSpan.FromHours(8) : zone)))
            .Where(x => x.Time is not null).Select(x => (x.IsEnd, Time: x.Time!.Value)).ToList();
        if (dates.Count == 0 || dates is [{ IsEnd: false }])
            return null;
        var version = AfterVersion.Match(section.Groups[1].Value) is { Success: true } after ? after.Groups[1].Value : null;
        return (version is null && dates.Count > 1 ? dates.Min(x => x.Time) : null, dates.Max(x => x.Time), version);
    }

    private static DateTimeOffset? ParseTime(string text, TimeSpan zone)
        => DateTime.TryParseExact(text, ["yyyy/M/d H:mm", "yyyy/M/d H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? new DateTimeOffset(time, zone) : null;

    private static DateTimeOffset? ParseListTime(string? text, TimeSpan zone)
        => DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? new DateTimeOffset(time, zone) : null;

    private static string NameOf(string subtitle)
    {
        var name = Spaces.Replace(Tag.Replace(WebUtility.HtmlDecode(subtitle), " "), " ").Trim();
        // 「极夜初晓时」祈愿 → 极夜初晓时；「七圣召唤」热斗模式 保持原样
        return Quoted.Match(name) is { Success: true, Index: 0 } quoted && name[quoted.Length..] is "" or "祈愿" ? Quoted.Match(name).Groups[1].Value : name;
    }

    /// <summary>「极夜初晓时」祈愿：「霜冕昭苏·安娜丝塔夏(冰)」概率UP！ → 安娜丝塔夏</summary>
    private static string UpNames(string title)
    {
        var start = title.IndexOf('：');
        return start < 0 ? "" : string.Join("、", Quoted.Matches(title[start..]).Select(x => x.Groups[1].Value)
            .Select(x => x[(x.LastIndexOf('·') + 1)..]).Select(x => x.IndexOf('(') is > 0 and var i ? x[..i] : x));
    }
}
