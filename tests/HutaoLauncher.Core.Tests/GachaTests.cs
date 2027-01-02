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
    private bool _noMetadata;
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
        if (uri.AbsolutePath.EndsWith(".png"))
            return "RIFF-image";
        if (uri.AbsolutePath.EndsWith("/platsimulator/config"))
            return _noMetadata ? FakeHttp.Error(-1) : FakeHttp.Ok("""{"all_avatar":[{"id":10000002,"name":"神里绫华","level":5,"icon":"https://act-webstatic.mihoyo.com/a.png"}],"all_weapon":[{"id":11301,"name":"冷刃","level":3,"icon":"https://evil.example/b.png"}]}""");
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

    [Theory]
    [InlineData("100000001", "100***001")]
    [InlineData("1800000012", "180***012")]
    [InlineData("12345", "*****")]
    public void Masks_uid(string uid, string expected) => Assert.Equal(expected, MaskedUid.Of(uid));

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
    public async Task Fills_item_id_later_when_metadata_was_unavailable()
    {
        _server.AddRange(Enumerable.Range(1, 45).Select(x => Item(x, x == 1)));
        _noMetadata = true;
        Assert.Equal((Uid, 45), await Client.SyncAsync(Url));
        Assert.All(_store.Load(Uid), x => Assert.Equal("", x.ItemId));

        // 没有新记录，也只会读到第一页，更早的同样要补上
        _noMetadata = false;
        Assert.Equal((Uid, 0), await Client.SyncAsync(Url));
        Assert.DoesNotContain(_store.Load(Uid), x => x.ItemId.Length == 0);
        Assert.Equal("10000002", _store.Load(Uid)[0].ItemId);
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
    public async Task Imported_items_do_not_advance_sync_progress()
    {
        _server.AddRange(Enumerable.Range(1, 50).Select(x => Item(x)));
        _store.Save([Item(50)]);
        Assert.Equal((Uid, 49), await Client.SyncAsync(Url));
        _store.Save([Item(100)]);
        _server.AddRange(Enumerable.Range(51, 50).Select(x => Item(x)));
        Assert.Equal((Uid, 49), await Client.SyncAsync(Url));
    }

    [Fact]
    public async Task Full_sync_repairs_missing_records()
    {
        _server.Add(Item(50));
        Assert.Equal((Uid, 1), await Client.SyncAsync(Url));
        _server.AddRange(Enumerable.Range(1, 49).Select(x => Item(x)));
        Assert.Equal((Uid, 19), await Client.SyncAsync(Url));
        Assert.Equal((Uid, 30), await Client.SyncAsync(Url, full: true));
    }

    [Theory]
    [InlineData("""{"info":{"version":"v4.2"},"hk4e":[null]}""")]
    [InlineData("""{"info":{"version":"v4.2"},"hk4e":[{"uid":"100000001","list":[null]}]}""")]
    [InlineData("""{"info":{"uigf_version":"v3.0","uid":"100000001","region_time_zone":0},"list":[{"id":"1","gacha_type":"301","time":"9999-12-31 23:59:59","name":"x"}]}""")]
    public void Invalid_import_is_reported_as_a_file_error(string json)
        => Assert.Throws<InvalidDataException>(() => Uigf.Parse(json));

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

    [Theory]
    [InlineData("10000002", "2026-12-29 10:00:00", 301, true)]
    [InlineData("10000016", "2026-12-29 10:00:00", 400, false)]
    [InlineData("10000042", "2021-02-20 10:00:00", 301, true)]
    [InlineData("10000042", "2021-03-02 16:00:00", 301, false)]
    [InlineData("10000069", "2022-09-27 17:59:59", 301, true)]
    [InlineData("10000069", "2022-09-27 18:00:00", 301, false)]
    [InlineData("10000016", "2026-12-29 10:00:00", 200, null)]
    [InlineData("", "2026-12-29 10:00:00", 301, null)]
    public void Marks_up_characters(string id, string time, int type, bool? up)
        => Assert.Equal(up, GachaStats.Analyze([Item(1, five: true, type) with { ItemId = id, Time = time }])[0].FiveStars[0].IsUp);

    [Fact]
    public void Up_average_requires_known_boundaries()
    {
        var lost = Item(1, five: true) with { ItemId = "10000016" };
        var up = Item(2, five: true);
        var unknown = Item(3, five: true) with { ItemId = "" };
        Assert.Null(Assert.Single(GachaStats.Analyze([lost, up])).UpAverage);
        Assert.Null(Assert.Single(GachaStats.Analyze([up, unknown, Item(4, five: true)])).UpAverage);
        Assert.Equal(1d, Assert.Single(GachaStats.Analyze([lost, up, Item(3, five: true)])).UpAverage);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"data":{}}""")]
    [InlineData("""{"retcode":0}""")]
    [InlineData("""{"retcode":0,"data":null}""")]
    [InlineData("""{"retcode":0,"data":[]}""")]
    public async Task Malformed_response_is_an_api_error(string body)
    {
        using var http = new FakeHttp((_, _) => body).Client;
        using var request = new HttpRequestMessage(HttpMethod.Get, Page);
        var error = await Assert.ThrowsAsync<ApiException>(() => MihoyoApi.SendAsync<Dictionary<string, string>>(http, request, default));
        Assert.Equal(ApiException.Network, error.Code);
    }

    [Fact]
    public async Task Ignored_result_may_be_null()
    {
        using var http = new FakeHttp((_, _) => """{"retcode":0,"message":"OK","data":null}""").Client;
        using var request = new HttpRequestMessage(HttpMethod.Get, Page);
        var data = await MihoyoApi.SendAsync<System.Text.Json.JsonElement>(http, request, default);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, data.ValueKind);
    }

    [Fact]
    public void Up_average_includes_lost_five_stars()
    {
        GachaItem Lost(long id) => Item(id, five: true) with { ItemId = "10000016", Name = "迪卢克" };
        // 第一个抽数不完整，不计入；之后 2 抽歪、3 抽 UP，再 1 抽 UP
        var stats = Assert.Single(GachaStats.Analyze([Item(1, five: true), Item(2), Lost(3), Item(4), Item(5), Item(6, five: true), Item(7, five: true)]));
        Assert.Equal((2, 3), (stats.Average, stats.UpAverage));
        Assert.Null(Assert.Single(GachaStats.Analyze([Item(1, five: true, 302), Item(2, five: true, 302)])).UpAverage);
    }

    /// <param name="fives">从旧到新：U 是 UP，L 是常驻，? 缺少物品 ID。</param>
    [Theory]
    [InlineData("", null, 0, 0)]
    [InlineData("U", false, 0, 0)]
    [InlineData("L", true, 0, 0)]
    [InlineData("UL", true, 0, 1)]
    [InlineData("ULU", false, 0, 1)]
    [InlineData("UULUU", false, 2, 3)]
    [InlineData("UU?", null, 1, 1)]
    [InlineData("U?U", false, 0, 0)]
    public void Tracks_guarantee_and_wins(string fives, bool? guaranteed, int wins, int chances)
    {
        List<GachaItem> items = [Item(1), .. fives.Select((x, i) => Item(i + 2, five: true) with { ItemId = x switch { 'U' => "10000002", 'L' => "10000016", _ => "" } })];
        var stats = Assert.Single(GachaStats.Analyze(items));
        Assert.Equal((guaranteed, wins, chances), (stats.IsGuaranteed, stats.Wins, stats.Chances));
    }

    [Fact]
    public void Guarantee_only_applies_to_character_banners()
    {
        var stats = Assert.Single(GachaStats.Analyze([Item(1, five: true, 302), Item(2, five: true, 302)]));
        Assert.Equal((null, 0), (stats.IsGuaranteed, stats.Chances));
    }

    [Fact]
    public void Lists_four_stars_with_their_own_pity()
    {
        GachaItem Four(long id) => Item(id) with { Rank = 4, Name = "香菱", ItemId = "10000023" };
        var stats = Assert.Single(GachaStats.Analyze([Item(1), Four(2), Item(3, five: true), Item(4), Four(5) with { Time = "2026-12-30 10:00:00" }]));
        Assert.Equal([(3, false), (2, true)], stats.FourStars.Select(x => (x.Pulls, x.IsLowerBound)));
        Assert.Equal(0, stats.FourStarPity);
        Assert.Equal((5, 1, 2), (stats.Total, stats.FiveStars.Count, stats.ThreeStarCount));
        Assert.Equal(("2026-12-29 10:00:00", "2026-12-30 10:00:00"), (stats.FirstTime, stats.LastTime));
    }

    [Fact]
    public async Task Icons_are_downloaded_once_from_official_host()
    {
        // 旧数据库里的对照表没有头像地址，会更新一次
        _store.SaveMetadata([new GachaMetaItem("10000002", "神里绫华", "角色", 5)]);
        var folder = Path.Combine(_dir, "icons");
        var icons = new GachaIcons(_http.Client, _store, Client, folder);
        var file = await icons.GetAsync("10000002");
        Assert.Equal("RIFF-image", File.ReadAllText(file!));
        Assert.Equal(file, await icons.GetAsync("10000002"));
        Assert.Equal(2, _http.Requests.Count);

        // 非官方地址、未知物品和不安全的 ID 都不下载
        Assert.Null(await icons.GetAsync("11301"));
        Assert.Null(await icons.GetAsync("99999"));
        Assert.Null(await icons.GetAsync("../x"));
        Assert.Equal(2, _http.Requests.Count);
        Assert.Equal(file, await new GachaIcons(_http.Client, _store, Client, folder).GetAsync("10000002"));
        // 只读缓存，没有下载过或编号无效时返回 null
        Assert.Equal(file, icons.FindCached("10000002"));
        Assert.Null(icons.FindCached("10000003"));
        Assert.Null(icons.FindCached("..\\10000002"));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Icon_written_by_another_request_is_used()
    {
        var folder = Path.Combine(_dir, "icons");
        var file = Path.Combine(folder, "10000002.img");
        var offline = false;
        // 下载失败前，另一个请求已经写好了同一个文件
        var http = new FakeHttp((_, _) =>
        {
            if (!offline)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(file, "RIFF-other");
            }
            throw new HttpRequestException("failed");
        });
        _store.SaveMetadata([new GachaMetaItem("10000002", "神里绫华", "角色", 5, "https://act-webstatic.mihoyo.com/a.png")]);
        var icons = new GachaIcons(http.Client, _store, Client, folder);
        Assert.Equal(file, await icons.GetAsync("10000002"));

        // 失败过以后才有缓存的，也能使用
        File.Delete(file);
        offline = true;
        Assert.Null(await icons.GetAsync("10000002"));
        File.WriteAllText(file, "RIFF-other");
        Assert.Equal(file, await icons.GetAsync("10000002"));
    }

    private async Task<List<GachaItem>> ImportAsync(params GachaItem[] source)
    {
        var items = (await Client.TryLoadMetadataAsync(source)).Complete(source);
        Uigf.EnsureComplete(items);
        _store.Save(items);
        return _store.Load(Uid);
    }

    [Fact]
    public async Task Import_translates_names_missing_from_local_metadata()
    {
        _store.SaveMetadata([new GachaMetaItem("11301", "冷刃", "武器", 3)]);
        var english = Item(1, five: true) with { Name = "Kamisato Ayaka", ItemType = "Character" };
        Assert.Equal([Item(1, five: true)], await ImportAsync(english));
        Assert.Single(_http.Requests);
        // 已经够用时不再联网
        await ImportAsync(english);
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task Names_imported_offline_are_translated_by_the_next_sync()
    {
        _noMetadata = true;
        var english = Item(1, five: true) with { Name = "Kamisato Ayaka", ItemType = "Character" };
        Assert.Equal([english, Item(2)], await ImportAsync(english, Item(2)));

        _noMetadata = false;
        _server.Add(Item(3));
        await Client.SyncAsync(Url);
        Assert.Equal([Item(1, five: true), Item(2), Item(3)], _store.Load(Uid));
    }

    [Fact]
    public void Filling_item_id_keeps_the_chinese_name()
    {
        _store.Save([Item(1) with { ItemId = "" }]);
        _store.Save([Item(1) with { Name = "Cool Steel", ItemType = "Weapon" }]);
        Assert.Equal([Item(1)], _store.Load(Uid));
    }

    [Theory]
    [InlineData("Cool Steel")]
    [InlineData("冷たい刃")]
    public async Task Import_rejects_foreign_names_without_item_id(string name)
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ImportAsync(Item(1), Item(2) with { ItemId = "", Name = name }));
        Assert.Contains(name, error.Message);
        Assert.Empty(_store.LoadUids());
    }

    [Fact]
    public async Task Sync_does_not_look_up_unknown_names_every_time()
    {
        _store.Save([Item(1) with { ItemId = "", Name = "未知物品" }]);
        _server.Add(Item(2));
        var client = Client;
        int Lookups() => _http.Requests.Count(x => x.Request.RequestUri!.AbsolutePath.EndsWith("/platsimulator/config"));
        // 查询失败不算查不到
        _noMetadata = true;
        await client.SyncAsync(Url);
        _noMetadata = false;
        _http.Requests.Clear();
        await client.SyncAsync(Url);
        // 卡池里的记录查到后，再为保存的记录确认一次
        Assert.Equal(2, Lookups());
        await client.SyncAsync(Url);
        Assert.Equal(2, Lookups());

        // 对照表里有了以后不用联网也会补上
        _store.SaveMetadata([new GachaMetaItem("10000099", "未知物品", "角色", 5)]);
        await client.SyncAsync(Url);
        Assert.Equal(2, Lookups());
        Assert.Equal("10000099", _store.Load(Uid)[0].ItemId);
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
    [InlineData("v2.2", "100000001", "", "2026-12-29 10:00:00")]
    [InlineData("v2.3", "600000001", "", "2026-12-29 10:00:00")]
    [InlineData("v2.4", "600000001", "\"region_time_zone\":-5,", "2026-12-29 10:00:00")]
    [InlineData("v3.0", "600000001", "\"region_time_zone\":8,", "2026-12-28 21:00:00")]
    [InlineData("v3.0", "700000001", "\"region_time_zone\":\"8\",", "2026-12-29 03:00:00")]
    public void Uigf_reads_legacy_versions(string version, string uid, string zone, string expected)
    {
        var content = Uigf.Parse($$"""
            {"info":{"uid":"{{uid}}","lang":"zh-cn",{{zone}}"export_time":"2026-12-29 12:00:00","export_app":"x","export_app_version":"1","uigf_version":"{{version}}"},
             "list":[{"uigf_gacha_type":"301","gacha_type":"400","item_id":"","count":"1","time":"2026-12-29 10:00:00","name":"神里绫华","item_type":"角色","rank_type":"5","id":"1000000000000000001"}]}
            """);
        Assert.False(content.HasOtherGames);
        Assert.Equal(new GachaItem(uid, 1000000000000000001, 400, "", "神里绫华", "角色", 5, expected), Assert.Single(content.Items));
    }

    [Fact]
    public async Task Uigf_legacy_records_can_be_exported_as_v4()
    {
        var content = Uigf.Parse("""
            {"info":{"uid":"100000001","uigf_version":"v2.0"},
             "list":[{"gacha_type":"301","item_id":"","time":"2026-12-29 10:00:00","name":"神里绫华","item_type":"角色","rank_type":"5","id":"1000000000000000001"}]}
            """);
        var items = (await Client.TryLoadMetadataAsync(content.Items)).Complete(content.Items);
        Assert.Equal("10000002", Assert.Single(items).ItemId);
        Assert.Equal(items, Uigf.Parse(Uigf.Export("100000001", items, "0.3.0", DateTimeOffset.Now)).Items);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"info":{"srgf_version":"v1.0","uid":"100000001"},"list":[{"id":"1"}]}""")]
    [InlineData("""{"info":{"uid":"100000001","uigf_version":"v1.0"},"list":[]}""")]
    [InlineData("""{"info":{"uigf_version":"v3.0"},"list":[{"gacha_type":"301","item_id":"1","time":"2026-12-29 10:00:00","id":"1"}]}""")]
    [InlineData("""{"info":{"uid":"100000001","uigf_version":"v3.0"},"list":[{"gacha_type":"301","item_id":"1","time":"2026-12-29 10:00:00","id":""}]}""")]
    [InlineData("""{"info":{"uigf_version":"v3.0"},"list":[]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[{"uid":"100000001","timezone":8,"list":[{"gacha_type":"999","item_id":"1","time":"2026-12-29 10:00:00","id":"1"}]}]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[{"uid":"100000001","timezone":8,"list":[{"gacha_type":"301","item_id":"1","time":"bad","id":"1"}]}]}""")]
    public void Uigf_rejects_invalid(string json) => Assert.Throws<InvalidDataException>(() => Uigf.Parse(json));

    [Fact]
    public void Uigf_refuses_to_export_without_item_id()
        => Assert.Throws<InvalidDataException>(() => Uigf.Export(Uid, [Item(1) with { ItemId = "" }], "0.1.0", DateTimeOffset.Now));
}
