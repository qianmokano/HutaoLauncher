using System.Text;
using System.Text.Json;
using System.Web;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class GachaTests : IDisposable
{
    private const string Uid = "100000001";
    private const string Page = "https://webstatic.mihoyo.com/hk4e/event/e20190909gacha-v3/index.html";

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly GachaStore _store;
    private readonly List<GachaItem> _server = [];
    private Func<int, int, string?> _fail = (_, _) => null;
    private readonly FakeHttp _http;

    public GachaTests()
    {
        _store = new GachaStore(new Database(Path.Combine(_dir, "data.db")));
        _http = new FakeHttp((request, _) => Respond(request.RequestUri!));
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private GachaClient Client => new(_http.Client, _store) { Delay = (_, _) => Task.CompletedTask };

    private static GachaUrl Url => GachaUrl.FromCache(Encoding.UTF8.GetBytes($"{Page}?authkey_ver=1&authkey=a%2Bb%3D&page=9#/log\0"), false)!;

    private string Respond(Uri uri)
    {
        if (uri.AbsolutePath.EndsWith("/platsimulator/config"))
            return FakeHttp.Ok("""{"all_avatar":[{"id":10000002,"name":"神里绫华","level":5}],"all_weapon":[{"id":11301,"name":"冷刃","level":3}]}""");
        var query = HttpUtility.ParseQueryString(uri.Query);
        int pool = int.Parse(query["gacha_type"]!), page = int.Parse(query["page"]!);
        if (_fail(pool, page) is { } error)
            return error;
        var end = long.Parse(query["end_id"]!);
        var list = _server.Where(x => x.Pool == pool && (end == 0 || x.Id < end)).OrderByDescending(x => x.Id).Take(20)
            // 真实接口的数字都是字符串，item_id 可能为空
            .Select(x => new { uid = x.Uid, gacha_type = $"{x.GachaType}", item_id = "", count = "1", time = x.Time, name = x.Name, lang = "zh-cn", item_type = x.ItemType, rank_type = $"{x.Rank}", id = $"{x.Id}" });
        return FakeHttp.Ok(JsonSerializer.Serialize(new { page = $"{page}", size = "20", list }));
    }

    private static GachaItem Item(long id, bool five = false, int type = 301, string uid = Uid) => five
        ? new(uid, id, type, "10000002", "神里绫华", "角色", 5, "2026-12-29 10:00:00")
        : new(uid, id, type, "11301", "冷刃", "武器", 3, "2026-12-29 10:00:00");

    [Fact]
    public void Finds_newest_link_and_only_uses_official_host()
    {
        var folder = Path.Combine(_dir, "YuanShen_Data", "webCaches");
        void Write(string version, string content, DateTime time)
        {
            var file = Path.Combine(folder, version, "Cache", "Cache_Data", "data_2");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
            File.SetLastWriteTimeUtc(file, time);
        }
        var exe = Path.Combine(_dir, "YuanShen.exe");
        File.WriteAllText(exe, "");
        var game = GameInstall.FromExe(exe)!;
        Assert.Null(GachaUrl.Find(game));

        Write("2.9.0.0", $"{Page}?authkey=old&timestamp=999\0", new DateTime(2026, 1, 1));
        // 位置靠后但时间更早、没有 authkey、其他域名的都不能选
        Write("2.10.0.0", $"1/0/{Page}?authkey=new%2F&timestamp=200&lang=en&gacha_type=100&end_id=5#/log\0junk{Page}?authkey=older&timestamp=100\0{Page}?timestamp=300\0"
            + "https://evil.example/?u=https://webstatic.mihoyo.com.evil.example/hk4e/event/e20190909gacha?authkey=x&timestamp=900\0", new DateTime(2026, 12, 1));

        var uri = GachaUrl.Find(game)!.Page(302, 2, 77);
        Assert.Equal("public-operation-hk4e.mihoyo.com", uri.Host);
        Assert.Equal("?authkey=new%2F&timestamp=200&lang=zh-cn&gacha_type=302&page=2&size=20&end_id=77", uri.Query);
    }

    [Fact]
    public async Task Syncs_incrementally_and_fills_item_id()
    {
        _server.AddRange(Enumerable.Range(1, 45).Select(x => Item(x, x == 30, x % 2 == 0 ? 301 : 400)));
        Assert.Equal((Uid, 45), await Client.SyncAsync(Url));
        Assert.Equal(45, _store.Load(Uid).Count);
        Assert.Equal("10000002", _store.Load(Uid).Single(x => x.Rank == 5).ItemId);

        _http.Requests.Clear();
        _server.Add(Item(46));
        Assert.Equal((Uid, 1), await Client.SyncAsync(Url));
        // 五个卡池各一页；已同步的不再翻页，也不再下载对照表
        Assert.Equal(5, _http.Requests.Count);
        Assert.Equal((Uid, 0), await Client.SyncAsync(Url));
    }

    [Fact]
    public async Task Interrupted_pool_leaves_no_gap()
    {
        _server.AddRange(Enumerable.Range(1, 50).Select(x => Item(x)));
        _fail = (_, page) => page == 3 ? FakeHttp.Error(-1) : null;
        await Assert.ThrowsAsync<ApiException>(() => Client.SyncAsync(Url));
        Assert.Empty(_store.LoadUids());

        _fail = (_, _) => null;
        Assert.Equal((Uid, 50), await Client.SyncAsync(Url));
    }

    [Fact]
    public async Task Full_sync_repairs_missing_records()
    {
        _server.AddRange(Enumerable.Range(1, 50).Select(x => Item(x)));
        _store.Save([Item(50)]);
        Assert.Equal((Uid, 19), await Client.SyncAsync(Url));
        Assert.Equal((Uid, 30), await Client.SyncAsync(Url, full: true));
    }

    [Fact]
    public async Task Retries_when_too_frequent_and_explains_expired_link()
    {
        _server.Add(Item(1));
        var left = 2;
        _fail = (_, _) => left-- > 0 ? FakeHttp.Error(-110, "visit too frequently") : null;
        Assert.Equal((Uid, 1), await Client.SyncAsync(Url));

        _fail = (_, _) => FakeHttp.Error(-101, "authkey timeout");
        var error = await Assert.ThrowsAsync<ApiException>(() => Client.SyncAsync(Url));
        Assert.Contains("祈愿历史", error.Message);
        Assert.DoesNotContain("a%2Bb", error.ToString());
    }

    [Fact]
    public void Counts_pity_across_both_character_banners()
    {
        List<GachaItem> items = [Item(1), Item(2, five: true), Item(3, type: 400), Item(4, five: true, type: 400), Item(5), Item(6, type: 302)];
        var stats = GachaStats.Analyze(items);
        Assert.Equal([301, 302], stats.Select(x => x.Pool));
        Assert.Equal((5, 1, false), (stats[0].Total, stats[0].Pity, stats[0].PityIsLowerBound));
        Assert.Equal([(2, false), (2, true)], stats[0].FiveStars.Select(x => (x.Pulls, x.IsLowerBound)));
        // 最早一个五星的抽数不完整，不计入平均
        Assert.Equal(2, stats[0].Average);
        Assert.Equal((1, true, null), (stats[1].Pity, stats[1].PityIsLowerBound, stats[1].Average));
    }

    [Fact]
    public void Uigf_roundtrip()
    {
        List<GachaItem> items = [Item(1), Item(2, five: true, type: 400)];
        var json = Uigf.Export(Uid, items, "0.1.0", DateTimeOffset.UnixEpoch);
        using var document = JsonDocument.Parse(json);
        var entry = document.RootElement.GetProperty("hk4e")[0].GetProperty("list")[1];
        Assert.Equal("301", entry.GetProperty("uigf_gacha_type").GetString());
        Assert.Equal("400", entry.GetProperty("gacha_type").GetString());
        Assert.Equal(8, document.RootElement.GetProperty("hk4e")[0].GetProperty("timezone").GetInt32());

        var content = Uigf.Parse(json);
        Assert.False(content.HasOtherGames);
        Assert.Equal(items, content.Items);
        Assert.Equal(2, _store.Save(content.Items));
        Assert.Equal(0, _store.Save(content.Items));
    }

    [Theory]
    [InlineData("600000001", "2026-12-28 21:00:00")]
    [InlineData("700000001", "2026-12-29 03:00:00")]
    [InlineData("1800000001", "2026-12-29 10:00:00")]
    public async Task Uigf_converts_timezone_and_completes_minimal_records(string uid, string expected)
    {
        var content = Uigf.Parse($$"""
            {"info":{"version":"v4.0","export_timestamp":1,"export_app":"x","export_app_version":"1"},"hkrpg":[{}],
             "hk4e":[{"uid":{{uid}},"timezone":8,"list":[{"uigf_gacha_type":"301","gacha_type":"301","item_id":"10000002","time":"2026-12-29 10:00:00","id":"1000000000000000001"}]}]}
            """);
        Assert.True(content.HasOtherGames);
        Assert.Throws<InvalidDataException>(() => Uigf.EnsureComplete(content.Items));
        var items = (await Client.TryLoadMetadataAsync(content.Items)).Complete(content.Items);
        Uigf.EnsureComplete(items);
        Assert.Equal(new GachaItem(uid, 1000000000000000001, 301, "10000002", "神里绫华", "角色", 5, expected), Assert.Single(items));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"info":{"uigf_version":"v3.0"},"list":[]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[{"uid":"100000001","timezone":8,"list":[{"gacha_type":"999","item_id":"1","time":"2026-12-29 10:00:00","id":"1"}]}]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[{"uid":"100000001","timezone":8,"list":[{"gacha_type":"301","item_id":"1","time":"bad","id":"1"}]}]}""")]
    public void Uigf_rejects_invalid(string json) => Assert.Throws<InvalidDataException>(() => Uigf.Parse(json));

    [Fact]
    public void Uigf_refuses_to_export_without_item_id()
        => Assert.Throws<InvalidDataException>(() => Uigf.Export(Uid, [Item(1) with { ItemId = "" }], "0.1.0", DateTimeOffset.Now));
}
