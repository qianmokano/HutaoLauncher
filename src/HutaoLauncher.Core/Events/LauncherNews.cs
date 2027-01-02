using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Events;

/// <param name="Date">官方给出的“月/日”，没有年份。</param>
public sealed record LauncherPost(string Title, string Date, string Url);

public sealed record LauncherBanner(string ImageUrl, string Url);

/// <param name="Id">官方的编号，换版本后会变，国服和国际服也不同。</param>
/// <param name="Url">背景图的地址，图上已经带有版本标题。</param>
/// <param name="Thumbnail">缩略图的地址，国际服没有单独的小图，与背景图相同。</param>
/// <param name="Video">动态背景，画面上没有版本标题；只有静态图时为空。</param>
/// <param name="VideoTitle">叠在视频上的版本标题，是与背景同样大小的透明图片；没有时为空。</param>
public sealed record LauncherBackground(string Id, string Url, string Thumbnail, string Video, string VideoTitle)
{
    public bool HasVideo => Video.Length > 0;
}

/// <param name="TitleFile">没有标题时为 null。</param>
public sealed record BackgroundVideo(string File, string? TitleFile);

/// <summary>官方启动器首页的背景和资讯。</summary>
/// <param name="Backgrounds">最新的排在最前面。</param>
public sealed record LauncherNews(
    bool IsGlobal,
    DateTimeOffset FetchedAt,
    IReadOnlyList<LauncherBackground> Backgrounds,
    IReadOnlyList<LauncherBanner> Banners,
    IReadOnlyList<LauncherPost> Activities,
    IReadOnlyList<LauncherPost> Announcements,
    IReadOnlyList<LauncherPost> Infos)
{
    /// <summary>用户选的背景；没有选过，或换版本后已经没有这张时用最新的。</summary>
    public LauncherBackground? Select(string? id) => Backgrounds.FirstOrDefault(x => x.Id == id) ?? Backgrounds.FirstOrDefault();
}

/// <summary>读取官方启动器首页的内容，不需要登录。</summary>
/// <param name="folder">缓存结果和背景图的文件夹。</param>
public sealed class LauncherNewsClient(HttpClient http, string folder)
{
    private const int MaxBackgroundBytes = 20 * 1024 * 1024;
    private const int MaxVideoBytes = 100 * 1024 * 1024;
    private static readonly TimeSpan VideoTimeout = TimeSpan.FromMinutes(10);
    private const string VideoType = "BACKGROUND_TYPE_VIDEO";
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(4);
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private bool _isCleaned;
    /// <summary>失败后也不在每次打开页面时重试。</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    /// <summary>不再使用的背景图保留一段时间，来回切换客户端时不用重新下载。</summary>
    private static readonly TimeSpan KeepBackground = TimeSpan.FromDays(60);
    /// <summary>视频比图片大得多，少保留一些时间。</summary>
    private static readonly TimeSpan KeepVideo = TimeSpan.FromDays(14);

    private sealed record Link(string? Url, [property: System.Text.Json.Serialization.JsonPropertyName("link")] string? Target);

    private sealed record Background(string? Id, [property: System.Text.Json.Serialization.JsonPropertyName("background")] Link? Image, string? Type, Link? Video, Link? Theme);

    private sealed record GameInfo(List<Background>? Backgrounds);

    private sealed record InfoList(List<GameInfo>? GameInfoList);

    private sealed record Banner(Link? Image);

    private sealed record Post(string? Type, string? Title, string? Link, string? Date);

    private sealed record Content(List<Banner>? Banners, List<Post>? Posts);

    private sealed record ContentData(Content? Content);

    private readonly SemaphoreSlim _lock = new(1);
    private readonly SemaphoreSlim _downloadLock = new(1);
    private readonly SemaphoreSlim _videoLock = new(1);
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
                && JsonSerializer.Deserialize<LauncherNews>(File.ReadAllText(FileOf(isGlobal))) is { Backgrounds: not null, Banners: not null, Activities: not null, Announcements: not null, Infos: not null } news
                && news.IsGlobal == isGlobal
                // 旧版的缓存里没有视频
                && news.Backgrounds.All(x => x is { Id: not null, Url: not null, Thumbnail: not null, Video: not null, VideoTitle: not null }))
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
            DeleteUnfinished();
            var old = Load(isGlobal);
            if (old is not null && now - old.FetchedAt < CacheTime && now >= old.FetchedAt
                || _failed is { } failed && failed.IsGlobal == isGlobal && now >= failed.Time && now - failed.Time < RetryDelay)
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
    public string? FindBackground(LauncherBackground? background) => background is not null && File.Exists(PathOf(background.Url)) ? PathOf(background.Url) : null;

    /// <summary>返回背景图的本地路径，没有时下载；失败时返回 null。</summary>
    /// <param name="retry">用户主动选择时为 true，刚失败过也立即重试。</param>
    public async Task<string?> GetBackgroundAsync(LauncherBackground? background, DateTimeOffset now, bool retry = false, CancellationToken ct = default)
    {
        await _downloadLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (FindBackground(background) is { } cached)
                return cached;
            if (background is null || !retry && _failedBackground is { } failed && failed.Url == background.Url && now >= failed.Time && now - failed.Time < RetryDelay)
                return null;
            try
            {
                var file = PathOf(background.Url);
                if (await OfficialImage.DownloadAsync(http, background.Url, file, MaxBackgroundBytes, ct).ConfigureAwait(false))
                {
                    DeleteOld("*.img", KeepBackground, now, file);
                    return file;
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
                || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
            }
            _failedBackground = (background.Url, now);
            return null;
        }
        finally
        {
            _downloadLock.Release();
        }
    }

    /// <summary>返回动态背景的本地路径，没有时下载；没有动态背景或失败时返回 null。</summary>
    /// <param name="canDownload">为 false 时只使用已经下载过的。</param>
    public async Task<BackgroundVideo?> GetVideoAsync(LauncherBackground background, bool canDownload, DateTimeOffset now, CancellationToken ct = default)
    {
        if (!background.HasVideo)
            return null;
        await _videoLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var video = PathOf(background.Video, ".webm");
            var title = background.VideoTitle.Length > 0 ? PathOf(background.VideoTitle) : null;
            if (title is not null && !File.Exists(title)
                && !(canDownload && await OfficialImage.DownloadAsync(http, background.VideoTitle, title, MaxBackgroundBytes, ct).ConfigureAwait(false)))
                return null;
            if (!File.Exists(video))
            {
                if (!canDownload || !await DownloadVideoAsync(background.Video, video, ct).ConfigureAwait(false))
                    return null;
                DeleteOld("*.webm", KeepVideo, now, video);
            }
            return new BackgroundVideo(video, title);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
        finally
        {
            _videoLock.Release();
        }
    }

    /// <summary>边下载边写入文件，不把整个视频放在内存里。</summary>
    private async Task<bool> DownloadVideoAsync(string url, string file, CancellationToken ct)
    {
        if (!OfficialImage.IsOfficial(url, out var uri))
            return false;
        // HttpClient 的超时只管到响应头
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(VideoTimeout);
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxVideoBytes)
            return false;
        Directory.CreateDirectory(folder);
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var target = File.Create(temp))
            {
                var buffer = new byte[81920];
                var head = await source.ReadAtLeastAsync(buffer, 4, throwOnEndOfStream: false, timeout.Token).ConfigureAwait(false);
                // WebM 文件的开头
                if (!buffer.AsSpan(0, head).StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
                    return false;
                for (var count = head; count > 0; count = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false))
                {
                    if (target.Length + count > MaxVideoBytes)
                        return false;
                    await target.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                }
            }
            File.Move(temp, file, overwrite: true);
            return true;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private string PathOf(string url, string extension = ".img") => Path.Combine(folder, System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32] + extension);

    /// <summary>启动器在下载中途退出会留下临时文件。同时只有一个启动器，所以启动前的都已经没有用。</summary>
    private void DeleteUnfinished()
    {
        if (_isCleaned || !Directory.Exists(folder))
            return;
        _isCleaned = true;
        DeleteOld("*.tmp", TimeSpan.Zero, _startedAt, "");
    }

    private void DeleteOld(string pattern, TimeSpan keep, DateTimeOffset now, string current)
    {
        foreach (var file in Directory.EnumerateFiles(folder, pattern).Where(x => x != current && now.UtcDateTime - File.GetLastWriteTimeUtc(x) > keep).ToList())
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
        var backgrounds = (info.GameInfoList ?? []).SelectMany(x => x.Backgrounds ?? [])
            .Where(x => !string.IsNullOrEmpty(x.Id) && OfficialImage.IsOfficial(x.Image?.Url, out _))
            .Select(x => new LauncherBackground(x.Id!, Convert(x.Image!.Url!, "format,jpg/quality,q_95", ".webp"), Convert(x.Image.Url!, "resize,w_480/format,jpg"),
                x.Type == VideoType && OfficialImage.IsOfficial(x.Video?.Url, out _) ? x.Video!.Url! : "",
                x.Type == VideoType && OfficialImage.IsOfficial(x.Theme?.Url, out _) ? Convert(x.Theme!.Url!, "format,png", ".webp") : ""))
            .DistinctBy(x => x.Id).ToList();
        var posts = (content?.Posts ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Title) && IsWeb(x.Link)).ToList();
        return new LauncherNews(isGlobal, now, backgrounds,
            [.. (content?.Banners ?? []).Where(x => OfficialImage.IsOfficial(x.Image?.Url, out _)).Select(x => new LauncherBanner(x.Image!.Url!, IsWeb(x.Image.Target) ? x.Image.Target! : ""))],
            Posts("POST_TYPE_ACTIVITY"), Posts("POST_TYPE_ANNOUNCE"), Posts("POST_TYPE_INFO"));

        IReadOnlyList<LauncherPost> Posts(string type) => [.. posts.Where(x => x.Type == type).Select(x => new LauncherPost(x.Title!.Trim(), x.Date ?? "", x.Link!))];
    }

    /// <summary>
    /// 国服的图片服务器可以转换格式和大小，国际服的不支持，返回原来的地址。有的 Windows 没有 WebP 解码器，所以要转换成 JPEG。
    /// </summary>
    /// <param name="extension">只转换这种格式的图片，为空时都转换。</param>
    private static string Convert(string url, string options, string extension = "")
        => new Uri(url) is { Query: "" } uri && uri.Host.EndsWith(".mihoyo.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? $"{url}?x-oss-process=image/{options}" : url;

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
