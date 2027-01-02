using System.Text.Json;
using HutaoLauncher.Core.Events;

namespace HutaoLauncher.Core.Tests;

public sealed class EventTests : IDisposable
{
    private static readonly TimeSpan China = TimeSpan.FromHours(8);
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 20, 0, 0, China);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string CacheFile => Path.Combine(_dir, "sub", "events.json");

    // 以下片段取自真实公告
    private static string Local(string time) => $"""&lt;t class="t_lc" contenteditable="false"&gt;<span style="color:rgba(204,146,85,1)">{time}</span>&lt;/t&gt;""";

    private static string Global(string time) => $"""&lt;t class="t_gl" contenteditable="false"&gt;{time}&lt;/t&gt;""";

    private static string Wish(string start, string end) => $"""
        <p>〓祈愿介绍〓</p><table><tr><td><p><span>祈愿时间</span></p></td><td>概率提升角色（5星）</td></tr><tr><td rowspan="3">{start} ~ {Local(end)}</td><td>x</td></tr></table>
        <p>●活动期间，限定5星角色概率提升。2030/01/01 00:00</p>
        """;

    private static readonly string Phases = $"""
        <p>〓活动时间〓</p><table><tr><td colspan="2">活动内容</td><td>开启时间</td><td>结束时间</td></tr><tr><td>第一阶段</td><td>{Local("2026/12/31 10:00")}</td><td>{Local("2027/01/18 03:59")}</td></tr>
        <tr><td>第二阶段</td><td>{Local("2027/01/02 04:00")}</td></tr></table><p>〓参与条件〓</p><p>2031/01/01 00:00</p>
        """;

    private static DateTimeOffset At(int year, int month, int day, int hour, int minute, int zone = 8) => new(year, month, day, hour, minute, 0, TimeSpan.FromHours(zone));

    [Fact]
    public void Reads_range_and_phases()
    {
        Assert.Equal((At(2027, 1, 5, 18, 0), At(2027, 1, 26, 14, 59), null), GameEventClient.ParseTimes(Wish(Local("2027/01/05 18:00"), "2027/01/26 14:59"), China));
        Assert.Equal((At(2026, 12, 31, 10, 0), At(2027, 1, 18, 3, 59), null), GameEventClient.ParseTimes(Phases, China));
        Assert.Equal((null, At(2027, 1, 5, 17, 59), "7.3"), GameEventClient.ParseTimes(Wish("7.3版本更新后", "2027/01/05 17:59"), China));
        Assert.Equal((null, At(2027, 1, 26, 14, 59), "7.3"), GameEventClient.ParseTimes($"<p>〓获取奖励时限〓</p><p>7.3版本更新后 ~ {Local("2027/01/26 14:59")}</p>", China));
    }

    [Fact]
    public void Local_time_follows_server_and_global_time_does_not()
    {
        var html = $"<p>〓活动时间〓</p>{Local("2027/01/01 10:00")} ~ {Global("2027/01/18 11:59")}";
        Assert.Equal((At(2027, 1, 1, 10, 0, -5), At(2027, 1, 18, 11, 59), null), GameEventClient.ParseTimes(html, TimeSpan.FromHours(-5)));
    }

    [Theory]
    [InlineData("<p>〓活动时间〓</p><p>7.0版本更新后永久开放</p>")]
    [InlineData("<p>〓活动时间〓</p><p>2026/12/04 10:00起</p>")]
    [InlineData("<p>2026/12/04 10:00 ~ 2027/01/01 10:00</p>")]
    [InlineData("")]
    public void Ignores_events_without_end(string html) => Assert.Null(GameEventClient.ParseTimes(html, China));

    private FakeHttp Server(int zone = 8) => new((request, _) => FakeHttp.Ok(request.RequestUri!.Segments[^1] == "getAnnList"
        ? $$"""
            {"timezone":{{zone}},"list":[{"list":[{"ann_id":1,"type":2,"tag_label":"重要","title":"「她所眷爱的世界」7.3版本更新说明","subtitle":"7.3版本更新说明","start_time":"2026-12-16 07:00:00"}]},
             {"list":[{"ann_id":2,"type":1,"tag_label":"扭蛋","title":"「神铸赋形」祈愿：「弓·银昼」「双手剑·春潮」概率UP！","subtitle":"「神铸赋形」祈愿","start_time":"2026-12-14 12:00:00"},
              {"ann_id":3,"type":1,"tag_label":"扭蛋","title":"「极夜初晓时」祈愿：「霜冕昭苏·安娜丝塔夏(冰)」概率UP！","subtitle":"「极夜初晓时」祈愿","start_time":"2026-12-14 12:00:00"},
              {"ann_id":4,"type":1,"tag_label":"活动","title":"x","subtitle":"「七圣召唤」热斗模式","start_time":"2026-12-14 12:00:00"},
              {"ann_id":5,"type":1,"tag_label":"活动","title":"x","subtitle":"「已结束」","start_time":"2026-12-14 12:00:00"},
              {"ann_id":6,"type":1,"tag_label":"活动","title":"x","subtitle":"「没有正文」","start_time":"2026-12-14 12:00:00"}]}]}
            """
        : JsonSerializer.Serialize(new { list = new[]
        {
            new { ann_id = 2, content = Wish("7.3版本更新后", "2027/01/05 17:59") }, new { ann_id = 3, content = Wish("7.3版本更新后", "2027/01/05 17:59") },
            new { ann_id = 4, content = Phases }, new { ann_id = 5, content = $"〓活动时间〓{Local("2026/12/01 10:00")} ~ {Local("2026/12/30 10:00")}" },
        } })));

    [Fact]
    public async Task Lists_current_wishes_and_events()
    {
        var http = Server();
        var list = (await new GameEventClient(http.Client, CacheFile).GetAsync("cn_gf01", Now))!;
        Assert.Equal(
        [
            new GameEvent("神铸赋形", "银昼、春潮", true, At(2026, 12, 16, 7, 0), At(2027, 1, 5, 17, 59)),
            new GameEvent("极夜初晓时", "安娜丝塔夏", true, At(2026, 12, 16, 7, 0), At(2027, 1, 5, 17, 59)),
            new GameEvent("「七圣召唤」热斗模式", "", false, At(2026, 12, 31, 10, 0), At(2027, 1, 18, 3, 59)),
        ], list.Events);
        Assert.All(http.Requests, x => Assert.Equal("hk4e-ann-api.mihoyo.com", x.Request.RequestUri!.Host));
        Assert.All(http.Requests, x => Assert.False(x.Request.Headers.Contains("Cookie")));
    }

    [Fact]
    public async Task Uses_cache_until_it_expires_or_server_changes()
    {
        var http = Server();
        await new GameEventClient(http.Client, CacheFile).GetAsync("cn_gf01", Now);
        var client = new GameEventClient(http.Client, CacheFile);
        Assert.Equal(3, client.Load("cn_gf01")!.Events.Count);
        Assert.Null(client.Load("os_asia"));
        await client.GetAsync("cn_gf01", Now.AddHours(3));
        Assert.Equal(2, http.Requests.Count);
        await client.GetAsync("cn_gf01", Now.AddHours(5));
        Assert.Equal(4, http.Requests.Count);
        await client.GetAsync("os_asia", Now.AddHours(5));
        Assert.Equal("sg-hk4e-api.hoyoverse.com", http.Requests[^1].Request.RequestUri!.Host);
    }

    [Fact]
    public async Task Keeps_old_result_when_offline_and_waits_before_retry()
    {
        await new GameEventClient(Server().Client, CacheFile).GetAsync("cn_gf01", Now);
        var http = new FakeHttp((_, _) => throw new HttpRequestException("offline"));
        var client = new GameEventClient(http.Client, CacheFile);
        Assert.Equal(3, (await client.GetAsync("cn_gf01", Now.AddHours(5)))!.Events.Count);
        await client.GetAsync("cn_gf01", Now.AddHours(5).AddMinutes(1));
        Assert.Single(http.Requests);
        // 系统时间往回校正后不用等到原来的时间
        await client.GetAsync("cn_gf01", Now.AddMinutes(-1));
        Assert.Equal(2, http.Requests.Count);
        File.WriteAllText(CacheFile, "{ broken");
        Assert.Null(await new GameEventClient(http.Client, CacheFile).GetAsync("cn_gf01", Now));
    }
}
