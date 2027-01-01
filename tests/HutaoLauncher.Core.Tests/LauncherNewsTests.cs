using HutaoLauncher.Core.Events;

namespace HutaoLauncher.Core.Tests;

public sealed class LauncherNewsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.FromHours(8));

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly FakeHttp _http;
    private const string Jpeg = "?x-oss-process=image/format,jpg/quality,q_95";

    private string _background = "https://launcher-webstatic.mihoyo.com/new.webp";
    private string _image = "RIFF image";
    private bool _fails;

    public LauncherNewsTests() => _http = new FakeHttp((request, _) => request.RequestUri!.Segments[^1] switch
    {
        _ when _fails => FakeHttp.Error(-1),
        "getAllGameBasicInfo" => FakeHttp.Ok($$$"""
            {"game_info_list":[{"game":{"id":"1"},"backgrounds":[
              {"id":"a","background":{"url":"{{{_background}}}","link":""},"video":{"url":"","size":0},"type":"BACKGROUND_TYPE_VIDEO"},
              {"id":"b","background":{"url":"https://launcher-webstatic.mihoyo.com/old.webp","link":""}}]}]}
            """),
        "getGameContent" => FakeHttp.Ok("""
            {"content":{"language":"zh-cn",
              "banners":[{"id":"1","image":{"url":"https://launcher-webstatic.mihoyo.com/1.jpg","link":"https://www.miyoushe.com/ys/article/1"}},
                         {"id":"2","image":{"url":"https://example.com/2.jpg","link":"https://www.miyoushe.com/ys/article/2"}},
                         {"id":"3","image":{"url":"https://launcher-webstatic.mihoyo.com/3.jpg","link":""}}],
              "posts":[{"type":"POST_TYPE_ACTIVITY","title":"1月生日会","link":"https://www.miyoushe.com/ys/article/3","date":"01/01"},
                       {"type":"POST_TYPE_ANNOUNCE","title":"祈愿","link":"https://www.miyoushe.com/ys/article/4","date":"12/16"},
                       {"type":"POST_TYPE_INFO","title":"活动速递","link":"https://x.com/GenshinImpact","date":"12/15"},
                       {"type":"POST_TYPE_INFO","title":"本地程序","link":"file:///C:/Windows/notepad.exe","date":"12/15"}]}}
            """),
        _ => _image,
    });

    public void Dispose() => Directory.Delete(_dir, true);

    private LauncherNewsClient Client => new(_http.Client, Path.Combine(_dir, "launcher"));

    [Fact]
    public async Task Reads_latest_background_and_groups_posts()
    {
        var news = (await Client.GetAsync(false, Now))!;
        Assert.Equal(_background + Jpeg, news.Background);
        // 图片只接受官方域名，没有链接的横幅仍然显示
        Assert.Equal(["https://www.miyoushe.com/ys/article/1", ""], news.Banners.Select(x => x.Url));
        Assert.Equal(new LauncherPost("1月生日会", "01/01", "https://www.miyoushe.com/ys/article/3"), Assert.Single(news.Activities));
        Assert.Equal("祈愿", Assert.Single(news.Announcements).Title);
        Assert.Equal("活动速递", Assert.Single(news.Infos).Title);
        Assert.All(_http.Requests, x => Assert.False(x.Request.Headers.Contains("Cookie")));
    }

    [Theory]
    [InlineData("https://launcher-webstatic.hoyoverse.com/new.webp")]
    [InlineData("https://launcher-webstatic.mihoyo.com/new.png")]
    public async Task Keeps_address_that_cannot_or_need_not_be_converted(string url)
    {
        _background = url;
        Assert.Equal(url, (await Client.GetAsync(true, Now))!.Background);
    }

    [Fact]
    public async Task Caches_each_client_separately()
    {
        var client = Client;
        Assert.Null(client.Load(false));
        await client.GetAsync(false, Now);
        await client.GetAsync(true, Now);
        Assert.Equal(["hyp-api.mihoyo.com", "hyp-api.mihoyo.com", "sg-hyp-api.hoyoverse.com", "sg-hyp-api.hoyoverse.com"], _http.Requests.Select(x => x.Request.RequestUri!.Host));
        _http.Requests.Clear();
        // 换一个实例也使用缓存文件
        client = Client;
        Assert.False((await client.GetAsync(false, Now.AddHours(3)))!.IsGlobal);
        Assert.True((await client.GetAsync(true, Now.AddHours(3)))!.IsGlobal);
        Assert.Empty(_http.Requests);
        await client.GetAsync(false, Now.AddHours(5));
        Assert.Equal(2, _http.Requests.Count);
    }

    [Fact]
    public async Task Keeps_old_result_when_request_fails()
    {
        var client = Client;
        await client.GetAsync(false, Now);
        _fails = true;
        _http.Requests.Clear();
        Assert.Equal(Now, (await client.GetAsync(false, Now.AddHours(5)))!.FetchedAt);
        await client.GetAsync(false, Now.AddHours(5).AddMinutes(1));
        Assert.Single(_http.Requests);
        Assert.Null(await client.GetAsync(true, Now));
    }

    [Fact]
    public async Task Ignores_damaged_cache()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "launcher"));
        foreach (var text in new[] { "{", "null", "{}" })
        {
            File.WriteAllText(Path.Combine(_dir, "launcher", "china.json"), text);
            Assert.Null(Client.Load(false));
        }
    }

    [Fact]
    public async Task Downloads_background_once()
    {
        var client = Client;
        var news = (await client.GetAsync(false, Now))!;
        Assert.Null(client.FindBackground(news));
        var file = (await client.GetBackgroundAsync(news, Now))!;
        Assert.Equal(_image, File.ReadAllText(file));
        Assert.Equal(file, Client.FindBackground(news));
        _http.Requests.Clear();
        Assert.Equal(file, await client.GetBackgroundAsync(news, Now));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Rejects_background_that_is_not_an_image()
    {
        _image = "<html>";
        var client = Client;
        var news = (await client.GetAsync(false, Now))!;
        Assert.Null(await client.GetBackgroundAsync(news, Now));
        _image = "RIFF image";
        // 刚失败过，过几分钟才重试
        Assert.Null(await client.GetBackgroundAsync(news, Now.AddMinutes(1)));
        Assert.NotNull(await client.GetBackgroundAsync(news, Now.AddMinutes(6)));
    }

    [Fact]
    public async Task Skips_background_from_other_sites()
    {
        _background = "https://example.com/new.webp";
        Assert.Equal("https://launcher-webstatic.mihoyo.com/old.webp" + Jpeg, (await Client.GetAsync(false, Now))!.Background);
    }
}
