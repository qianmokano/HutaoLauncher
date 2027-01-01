using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Events;

/// <param name="Date">官方给出的“月/日”，没有年份。</param>
public sealed record LauncherPost(string Title, string Date, string Url);

public sealed record LauncherBanner(string ImageUrl, string Url);

/// <summary>官方启动器首页的背景和资讯。</summary>
/// <param name="Background">背景图的地址，图上已经带有版本标题；没有时为空。</param>
public sealed record LauncherNews(
    bool IsGlobal,
    DateTimeOffset FetchedAt,
    string Background,
    IReadOnlyList<LauncherBanner> Banners,
    IReadOnlyList<LauncherPost> Activities,
    IReadOnlyList<LauncherPost> Announcements,
    IReadOnlyList<LauncherPost> Infos);

/// <summary>读取官方启动器首页的内容，不需要登录。</summary>
/// <param name="folder">缓存结果和背景图的文件夹。</param>
public sealed class LauncherNewsClient(HttpClient http, string folder)
{
    private const int MaxBackgroundBytes = 20 * 1024 * 1024;
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(4);
    /// <summary>失败后也不在每次打开页面时重试。</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    /// <summary>不再使用的背景图保留一段时间，来回切换客户端时不用重新下载。</summary>
    private static readonly TimeSpan KeepBackground = TimeSpan.FromDays(60);

    private sealed record Link(string? Url, [property: System.Text.Json.Serialization.JsonPropertyName("link")] string? Target);

    private sealed record Background([property: System.Text.Json.Serialization.JsonPropertyName("background")] Link? Image);

    private sealed record GameInfo(List<Background>? Backgrounds);

    private sealed record InfoList(List<GameInfo>? GameInfoList);

    private sealed record Banner(Link? Image);

    private sealed record Post(string? Type, string? Title, string? Link, string? Date);

    private sealed record Content(List<Banner>? Banners, List<Post>? Posts);

    private sealed record ContentData(Content? Content);

    private readonly SemaphoreSlim _lock = new(1);
    private readonly SemaphoreSlim _downloadLock = new(1);
    private LauncherNews? _cache;
    private (bool IsGlobal, DateTimeOffset Time)? _failed;
    private (string Url, DateTimeOffset Time)? _failedBackground;

    public static string DefaultFolder => Path.Combine(AppData.Folder, "launcher");

    private string FileOf(bool isGlobal) => Path.Combine(folder, isGlobal ? "global.json" : "china.json");

    /// <summary>上次读取的结果，不联网；没有时返回 null。</summary>
    public LauncherNews? Load(bool isGlobal)
    {
        if (_cache is { } cache && cache.IsGlobal == isGlobal)
            return cache;
        try
        {
            if (File.Exists(FileOf(isGlobal))
                && JsonSerializer.Deserialize<LauncherNews>(File.ReadAllText(FileOf(isGlobal))) is { Background: not null, Banners: not null, Activities: not null, Announcements: not null, Infos: not null } news
                && news.IsGlobal == isGlobal)
                return _cache = news;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // 只是缓存，重新读取即可
        }
        return null;
    }

    /// <summary>缓存过期时重新读取；失败时继续使用原来的结果，没有时返回 null。</summary>
    /// <param name="isGlobal">B 服没有单独的资讯，与国服相同。</param>
    public async Task<LauncherNews?> GetAsync(bool isGlobal, DateTimeOffset now, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var old = Load(isGlobal);
            if (old is not null && now - old.FetchedAt < CacheTime && now >= old.FetchedAt
                || _failed is { } failed && failed.IsGlobal == isGlobal && now - failed.Time < RetryDelay)
                return old;
            try
            {
                var news = _cache = await FetchAsync(isGlobal, now, ct).ConfigureAwait(false);
                try
                {
                    Directory.CreateDirectory(folder);
                    await File.WriteAllTextAsync(FileOf(isGlobal), JsonSerializer.Serialize(news), ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
                return news;
            }
            catch (ApiException)
            {
                _failed = (isGlobal, now);
                return old;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>已经下载过的背景图；没有时返回 null，不联网。</summary>
    public string? FindBackground(LauncherNews news) => news.Background.Length > 0 && File.Exists(PathOf(news.Background)) ? PathOf(news.Background) : null;

    /// <summary>返回背景图的本地路径，没有时下载；失败时返回 null。</summary>
    public async Task<string?> GetBackgroundAsync(LauncherNews news, DateTimeOffset now, CancellationToken ct = default)
    {
        await _downloadLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (FindBackground(news) is { } cached)
                return cached;
            if (news.Background.Length == 0 || _failedBackground is { } failed && failed.Url == news.Background && now - failed.Time < RetryDelay)
                return null;
            try
            {
                var file = PathOf(news.Background);
                if (await OfficialImage.DownloadAsync(http, news.Background, file, MaxBackgroundBytes, ct).ConfigureAwait(false))
                {
                    DeleteOld(file, now);
                    return file;
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
                || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
            }
            _failedBackground = (news.Background, now);
            return null;
        }
        finally
        {
            _downloadLock.Release();
        }
    }

    private string PathOf(string url) => Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32] + ".img");

    private void DeleteOld(string current, DateTimeOffset now)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.img").Where(x => x != current && now.UtcDateTime - File.GetLastWriteTimeUtc(x) > KeepBackground).ToList())
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 下次再删
            }
        }
    }

    private async Task<LauncherNews> FetchAsync(bool isGlobal, DateTimeOffset now, CancellationToken ct)
    {
        var info = await SendAsync<InfoList>("getAllGameBasicInfo", isGlobal, ct).ConfigureAwait(false);
        var content = (await SendAsync<ContentData>("getGameContent", isGlobal, ct).ConfigureAwait(false)).Content;
        // 最新的排在最前面
        var background = (info.GameInfoList ?? []).SelectMany(x => x.Backgrounds ?? []).Select(x => x.Image?.Url).FirstOrDefault(x => OfficialImage.IsOfficial(x, out _));
        background = background is null ? "" : ToJpeg(background);
        var posts = (content?.Posts ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Title) && IsWeb(x.Link)).ToList();
        return new LauncherNews(isGlobal, now, background,
            [.. (content?.Banners ?? []).Where(x => OfficialImage.IsOfficial(x.Image?.Url, out _)).Select(x => new LauncherBanner(x.Image!.Url!, IsWeb(x.Image.Target) ? x.Image.Target! : ""))],
            Posts("POST_TYPE_ACTIVITY"), Posts("POST_TYPE_ANNOUNCE"), Posts("POST_TYPE_INFO"));

        IReadOnlyList<LauncherPost> Posts(string type) => [.. posts.Where(x => x.Type == type).Select(x => new LauncherPost(x.Title!.Trim(), x.Date ?? "", x.Link!))];
    }

    /// <summary>有的 Windows 没有 WebP 解码器。国服的图片服务器可以转换成 JPEG，国际服的不支持。</summary>
    private static string ToJpeg(string url)
        => new Uri(url) is { Query: "" } uri && uri.Host.EndsWith(".mihoyo.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            ? $"{url}?x-oss-process=image/format,jpg/quality,q_95" : url;

    /// <summary>链接会用浏览器打开，不接受其他协议。国际服会链接到社交网站，所以不限制域名。</summary>
    private static bool IsWeb(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private async Task<T> SendAsync<T>(string path, bool isGlobal, CancellationToken ct)
    {
        var (root, launcher, game) = isGlobal
            ? ("https://sg-hyp-api.hoyoverse.com", "VYTpXlbWo8", "gopR6Cufr3")
            : ("https://hyp-api.mihoyo.com", "jGHBHlcOq1", "1Z8W5NHUQb");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{root}/hyp/hyp-connect/api/{path}?launcher_id={launcher}&game_id={game}&language=zh-cn");
        return await MihoyoApi.SendAsync<T>(http, request, ct).ConfigureAwait(false);
    }
}
