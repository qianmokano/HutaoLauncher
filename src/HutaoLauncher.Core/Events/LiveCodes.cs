using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Events;

/// <param name="Reward">例如“原石*100 摩拉*50000”。</param>
public sealed record LiveCode(string Code, string Reward);

/// <summary>最近一次前瞻特别节目的兑换码。</summary>
/// <param name="ActId">节目的编号；最近没有节目时为空，其余内容也没有意义。</param>
/// <param name="ExpireAt">官方写明的失效时间，没有识别到时为 null。</param>
public sealed record LiveCodeList(DateTimeOffset FetchedAt, string ActId, string Title, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset? ExpireAt, List<LiveCode> Codes)
{
    private const int ExpectedCodes = 3;
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(6);
    /// <summary>直播中陆续放出兑换码，期间多检查几次。</summary>
    private static readonly TimeSpan LiveInterval = TimeSpan.FromMinutes(3);

    /// <summary>不知道失效时间时，显示到节目结束后的第三天。</summary>
    public bool IsAvailableAt(DateTimeOffset now) => Codes.Count > 0 && now < (ExpireAt ?? End.AddDays(3));

    internal bool IsLiveAt(DateTimeOffset now) => ActId.Length > 0 && Codes.Count < ExpectedCodes && now >= Start && now < End.AddHours(1);

    internal bool IsFreshAt(DateTimeOffset now) => now >= FetchedAt
        && now - FetchedAt < (IsLiveAt(now) ? LiveInterval : CacheTime)
        // 节目开始前查询过的，开始后要重新查询
        && !(ActId.Length > 0 && FetchedAt < Start && now >= Start);
}

/// <summary>
/// 从米游社查询前瞻特别节目的兑换码，国服和 B 服通用。不需要登录，请求里没有账号信息。
/// 节目的编号只能从官方账号的预告帖子里找到。
/// </summary>
public sealed partial class LiveCodeClient(HttpClient http, string cacheFile)
{
    private const string OfficialUid = "75276539";
    private const int PageSize = 20;
    private const int MaxPages = 6;
    /// <summary>预告在节目前几天发布，兑换码在节目后几天失效。</summary>
    private static readonly TimeSpan SearchRange = TimeSpan.FromDays(10);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Beijing = TimeSpan.FromHours(8);

    private sealed record PostList(List<Entry>? List, long NextOffset, bool IsLast);

    private sealed record Entry(PostBox? Post);

    private sealed record PostBox(Post? Post);

    private sealed record Post(string? Subject, long CreatedAt, string? StructuredContent);

    private sealed record Index(Live? Live, string? Template);

    private sealed record Live(string? Title, string? Start, string? End, string? CodeVer);

    private sealed record CodeList([property: System.Text.Json.Serialization.JsonPropertyName("code_list")] List<CodeItem>? Codes);

    private sealed record CodeItem(string? Title, string? Code);

    private readonly SemaphoreSlim _lock = new(1);
    private LiveCodeList? _cache;
    private DateTimeOffset _failedAt;

    public static string DefaultCacheFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoLauncher", "codes.json");

    /// <summary>可以反复调用，缓存没有过期时不联网。失败时继续使用原来的结果，没有时返回 null。</summary>
    public async Task<LiveCodeList?> GetAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _cache ??= Load();
            if (_cache?.IsFreshAt(now) == true || now >= _failedAt && now - _failedAt < RetryDelay)
                return _cache;
            try
            {
                _cache = await FetchAsync(now, ct).ConfigureAwait(false);
            }
            catch (ApiException)
            {
                _failedAt = now;
                return _cache;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(_cache), ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            return _cache;
        }
        finally
        {
            _lock.Release();
        }
    }

    private LiveCodeList? Load()
    {
        try
        {
            return File.Exists(cacheFile) && JsonSerializer.Deserialize<LiveCodeList>(File.ReadAllText(cacheFile)) is { ActId: not null, Codes: not null } x ? x : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // 只是缓存，重新查询即可
            return null;
        }
    }

    private async Task<LiveCodeList> FetchAsync(DateTimeOffset now, CancellationToken ct)
    {
        // 直播中反复查询时不用再找编号
        var id = _cache?.IsLiveAt(now) == true ? _cache.ActId : await FindActIdAsync(now, ct).ConfigureAwait(false);
        var none = new LiveCodeList(now, "", "", default, default, null, []);
        if (id is null)
            return none;
        Index index;
        try
        {
            index = await SendAsync<Index>("https://api-takumi.mihoyo.com/event/miyolive/index", id, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (e.Code == -500007)
        {
            // 活动已结束
            return none;
        }
        if (index.Live is not { } live || ParseTime(live.Start) is not { } start || ParseTime(live.End) is not { } end)
            throw new ApiException(ApiException.Network, "无法识别官方返回的前瞻特别节目。");
        var codes = string.IsNullOrEmpty(live.CodeVer) || now < start ? null
            : await SendAsync<CodeList>($"https://api-takumi-static.mihoyo.com/event/miyolive/refreshCode?version={Uri.EscapeDataString(live.CodeVer)}&time={now.ToUnixTimeSeconds()}", id, ct).ConfigureAwait(false);
        return new LiveCodeList(now, id, live.Title ?? "", start, end, ParseExpiry(index.Template, end),
            [.. (codes?.Codes ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Code)).Select(x => new LiveCode(x.Code!.Trim(), PlainText(x.Title ?? "")))]);
    }

    private async Task<string?> FindActIdAsync(DateTimeOffset now, CancellationToken ct)
    {
        long offset = 0;
        for (var page = 0; page < MaxPages; page++)
        {
            var list = await SendAsync<PostList>($"https://bbs-api.mihoyo.com/painter/api/user_instant/list?offset={offset}&size={PageSize}&uid={OfficialUid}", null, ct).ConfigureAwait(false);
            // 官方转发的内容没有帖子
            var posts = (list.List ?? []).Select(x => x.Post?.Post).OfType<Post>().ToList();
            foreach (var post in posts)
            {
                if (now - DateTimeOffset.FromUnixTimeSeconds(post.CreatedAt) < SearchRange && post.Subject?.Contains("前瞻", StringComparison.Ordinal) == true
                    && ActId.Match(post.StructuredContent ?? "") is { Success: true } match)
                    return match.Groups[1].Value;
            }
            if (list.IsLast || posts.Count == 0 || now - DateTimeOffset.FromUnixTimeSeconds(posts[^1].CreatedAt) >= SearchRange)
                break;
            offset = list.NextOffset;
        }
        return null;
    }

    private Task<T> SendAsync<T>(string url, string? actId, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (actId is not null)
            request.Headers.Add("x-rpc-act_id", actId);
        return MihoyoApi.SendAsync<T>(http, request, ct);
    }

    // ---- 解析 ----
    [GeneratedRegex(@"act_id=(\w+)")]
    private static partial Regex ActId { get; }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag { get; }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces { get; }

    [GeneratedRegex(@"(\d{1,2})月(\d{1,2})日\s*(\d{1,2})[:：](\d{2})")]
    private static partial Regex ExpiryTime { get; }

    private static string PlainText(string html) => Spaces.Replace(WebUtility.HtmlDecode(Tag.Replace(html, "")), " ").Trim();

    /// <summary>页面配置里的提示，例如“兑换码将于12月7日12:00过期”，没有年份。</summary>
    internal static DateTimeOffset? ParseExpiry(string? template, DateTimeOffset end)
    {
        try
        {
            if (string.IsNullOrEmpty(template))
                return null;
            using var json = JsonDocument.Parse(template);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("codeTipText", out var tip) || tip.ValueKind != JsonValueKind.String
                || ExpiryTime.Match(tip.GetString()!) is not { Success: true } match)
                return null;
            var year = end.ToOffset(Beijing).Year;
            return Enumerable.Range(year, 2).Select(x => ParseTime($"{x}-{match.Groups[1].Value}-{match.Groups[2].Value} {match.Groups[3].Value}:{match.Groups[4].Value}:00"))
                .FirstOrDefault(x => x > end);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DateTimeOffset? ParseTime(string? text)
        => DateTime.TryParseExact(text, "yyyy-M-d H:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? new DateTimeOffset(time, Beijing) : null;
}
