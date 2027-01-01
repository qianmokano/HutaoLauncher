using HutaoLauncher.Core.Events;

namespace HutaoLauncher.Core.Tests;

public sealed class LiveCodeTests : IDisposable
{
    private static DateTimeOffset At(int month, int day, int hour, int minute = 0, int year = 2026) => new(year, month, day, hour, minute, 0, TimeSpan.FromHours(8));

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly FakeHttp _http;
    private string _codes = Code("她所眷爱的世界") + "," + Code("冰之女皇安娜丝塔夏") + "," + Code("冬宫侍影达妮卡");
    private string? _index;
    private string _posts = Posts(At(12, 2, 12));

    public LiveCodeTests() => _http = new FakeHttp((request, _) => request.RequestUri!.Segments[^1] switch
    {
        "list" => _posts,
        "index" => _index ?? FakeHttp.Ok("""
            {"is_login":false,"live":{"title":"原神7.3前瞻","start":"2026-12-04 19:39:19","end":"2026-12-04 20:51:20","remain":0,"is_end":true,"code_ver":"44c7d6"},
             "template":"{\"codeTipText\":\"兑换码将于12月7日12:00过期，请及时兑换~\",\"codeVisible\":true}"}
            """),
        "refreshCode" => FakeHttp.Ok($$"""{"code_list":[{{_codes}}]}"""),
        _ => throw new InvalidOperationException(),
    });

    public void Dispose() => Directory.Delete(_dir, true);

    private LiveCodeClient Client => new(_http.Client, Path.Combine(_dir, "sub", "codes.json"));

    private IEnumerable<string> Requested => _http.Requests.Select(x => x.Request.RequestUri!.Segments[^1]);

    private static string Code(string code) => $$"""{"title":"\u003cp style=\"white-space: pre-wrap;\"\u003e原石*\u003cspan\u003e100\u003c/span\u003e 摩拉*\u003cspan\u003e50000\u003c/span\u003e\u003c/p\u003e","code":"{{code}}","to_get_time":"1796386050"}""";

    private static string Posts(DateTimeOffset time) => FakeHttp.Ok($$$"""
        {"is_last":false,"next_offset":7,"list":[{"id":"0","post":null},
          {"post":{"post":{"subject":"元旦快乐","created_at":{{{time.ToUnixTimeSeconds()}}},"structured_content":"[{\"insert\":\"act_id=other\"}]"}} },
          {"post":{"post":{"subject":"《原神》7.3版本前瞻特别节目预告","created_at":{{{time.ToUnixTimeSeconds()}}},"structured_content":"[{\"attributes\":{\"link\":\"https://webstatic.mihoyo.com/bbs/event/live/index.html?act_id=ea202612011535218543\\u0026game_biz=hk4e\"}}]"}} }]}
        """);

    [Fact]
    public async Task Finds_codes_reward_and_expiry()
    {
        var list = (await Client.GetAsync(At(12, 5, 9)))!;
        Assert.Equal(["她所眷爱的世界", "冰之女皇安娜丝塔夏", "冬宫侍影达妮卡"], list.Codes.Select(x => x.Code));
        Assert.Equal("原石*100 摩拉*50000", list.Codes[0].Reward);
        Assert.Equal(At(12, 7, 12), list.ExpireAt);
        Assert.True(list.IsAvailableAt(At(12, 7, 11, 59)));
        Assert.False(list.IsAvailableAt(At(12, 7, 12)));
        Assert.All(_http.Requests.Skip(1), x => Assert.Equal("ea202612011535218543", x.Request.Headers.GetValues("x-rpc-act_id").Single()));
        Assert.All(_http.Requests, x => Assert.False(x.Request.Headers.Contains("Cookie")));
    }

    [Fact]
    public async Task Caches_result_and_checks_often_only_while_live()
    {
        _codes = Code("一");
        Assert.Single((await Client.GetAsync(At(12, 4, 20, 10)))!.Codes);
        _http.Requests.Clear();
        // 换一个实例也使用缓存文件
        await Client.GetAsync(At(12, 4, 20, 12));
        Assert.Empty(_http.Requests);
        _codes = $"{Code("一")},{Code("二")},{Code("三")},{Code("")}";
        Assert.Equal(3, (await Client.GetAsync(At(12, 4, 20, 14)))!.Codes.Count);
        Assert.Equal(["index", "refreshCode"], Requested);
        _http.Requests.Clear();
        await Client.GetAsync(At(12, 4, 20, 30));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Does_not_ask_for_codes_before_the_show_and_rechecks_when_it_starts()
    {
        Assert.Empty((await Client.GetAsync(At(12, 4, 19, 30)))!.Codes);
        Assert.Equal(["list", "index"], Requested);
        Assert.Equal(3, (await Client.GetAsync(At(12, 4, 19, 40)))!.Codes.Count);
    }

    [Fact]
    public async Task Old_or_ended_shows_have_no_codes()
    {
        _posts = Posts(At(11, 1, 12));
        var client = Client;
        Assert.False((await client.GetAsync(At(12, 5, 9)))!.IsAvailableAt(At(12, 5, 9)));
        Assert.Equal(["list"], Requested);
        _posts = Posts(At(12, 2, 12));
        _index = FakeHttp.Error(-500007, "活动已结束");
        Assert.Empty((await client.GetAsync(At(12, 5, 20)))!.Codes);
    }

    [Fact]
    public async Task Keeps_old_result_when_a_request_fails()
    {
        var client = Client;
        await client.GetAsync(At(12, 5, 9));
        _posts = FakeHttp.Error(-1);
        Assert.Equal(3, (await client.GetAsync(At(12, 5, 16)))!.Codes.Count);
        _http.Requests.Clear();
        await client.GetAsync(At(12, 5, 16, 2));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public void Expiry_can_be_in_the_next_year_or_missing()
    {
        Assert.Equal(At(1, 2, 12, 0, 2027), LiveCodeClient.ParseExpiry("""{"codeTipText":"兑换码将于1月2日12:00过期"}""", At(12, 31, 21)));
        foreach (var template in new[] { null, "", "x", "[]", "{}", """{"codeTipText":"请及时兑换"}""", """{"codeTipText":"13月40日12:00"}""" })
            Assert.Null(LiveCodeClient.ParseExpiry(template, At(12, 31, 21)));
    }
}
