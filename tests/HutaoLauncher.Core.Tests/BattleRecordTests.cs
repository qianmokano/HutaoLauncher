using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class BattleRecordTests : IDisposable
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);
    private static readonly GameRole Global = new("800000001", "os:7", "os_asia", "Traveler", 60);

    private const string EmptyAbyss = """{"schedule_id":120,"start_time":"1767124800","end_time":"1769803199","total_battle_times":0,"total_win_times":0,"max_floor":"0-0","total_star":0,"floors":[],"is_unlock":true}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly AccountStore _accounts;
    private readonly BattleRecordStore _store;
    private readonly Dictionary<string, Func<HttpRequestMessage, string>> _routes = [];
    private readonly FakeHttp _http;
    private readonly MiyousheService _miyoushe;

    public BattleRecordTests()
    {
        var database = new Database(Path.Combine(_dir, "data.db"));
        _accounts = new AccountStore(database) { Protect = x => x, Unprotect = x => x };
        _accounts.DeviceFingerprint = "38d81ef965498";
        _accounts.Save(new Credentials("42", "mid", "stoken", "l", "c"), [Role]);
        _accounts.Save(new Credentials("os:7", "mid", "", "l", "c"), [Global]);
        _store = new BattleRecordStore(database);
        _http = new FakeHttp((request, _) => _routes[request.RequestUri!.Segments[^1]](request));
        _miyoushe = new MiyousheService(_http.Client, _accounts);
        _routes["spiralAbyss"] = x => FakeHttp.Ok(x.RequestUri!.Query.Contains("schedule_type=1") ? EmptyAbyss : Abyss(36));
        _routes["role_combat"] = _ => FakeHttp.Ok($$"""{"data":[{{Theater(detail: true)}},{"has_data":false,"has_detail_data":false,"schedule":{"start_time":"1","end_time":"2","schedule_id":9} }],"is_unlock":true}""");
        _routes["hard_challenge"] = _ => FakeHttp.Ok($$"""{"data":[{{Onslaught(detail: true)}},{{EmptyOnslaught}}],"is_unlock":true}""");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private BattleRecordService Service => new(_miyoushe, _store);

    private static string Abyss(int star) => $$"""
        {"schedule_id":119,"start_time":"1765828800","end_time":"1768507199","total_battle_times":14,"total_win_times":12,"max_floor":"12-3","total_star":{{star}},
         "damage_rank":[{"avatar_id":10000089,"avatar_icon":"https://act-webstatic.mihoyo.com/x.png","value":654321,"rarity":5}],"defeat_rank":[],
         "floors":[{"index":12,"icon":"","is_unlock":true,"settle_time":"0","star":9,"max_star":9,"levels":[{"index":1,"star":3,"max_star":3,
           "battles":[{"index":1,"timestamp":"1766000000","avatars":[{"id":10000089,"icon":"https://a","level":90,"rarity":5}]},{"index":2,"timestamp":"1766000100","avatars":[]}]}]}]}
        """;

    private static string Theater(bool detail) => $$"""
        {"detail":{{(detail ? """{"rounds_data":[{"avatars":[{"avatar_id":10000005,"avatar_type":3,"name":"旅行者","element":"Anemo","image":"https://b","level":80,"rarity":5}],"is_get_medal":true,"round_id":1,"finish_time":"1765000000","is_tarot":false,"tarot_serial_no":0}],"fight_statisic":{"max_damage_avatar":{"avatar_id":"10000089","avatar_icon":"","value":"123456","rarity":5},"total_use_time":"600"}}""" : "null")}},
         "stat":{"difficulty_id":4,"max_round_id":10,"heraldry":4,"get_medal_round_list":[1,0,1],"medal_num":2,"coin_num":100,"avatar_bonus_num":0,"rent_cnt":0,"tarot_finished_cnt":2},
         "schedule":{"start_time":"1764532800","end_time":"1767211199","schedule_type":1,"schedule_id":20},"has_data":true,"has_detail_data":{{(detail ? "true" : "false")}}}
        """;

    private const string EmptyOnslaught = """{"schedule":{"schedule_id":"0","start_time":"9999999999","end_time":"0","is_valid":false,"name":""},"single":{"has_data":false},"mp":{"has_data":false}}""";

    private static string Onslaught(bool detail) => $$"""
        {"schedule":{"schedule_id":"5269","start_time":"1764727200","end_time":"1768334399","is_valid":true,"name":"示例"},
         "single":{"best":{"difficulty":4,"second":183,"icon":"UI_LeyLineChallenge_Medal_4"},"has_data":true,"challenge":{{(detail ? """
           [{"name":"首领","second":61,"teams":[{"avatar_id":10000089,"name":"芙宁娜","element":"Hydro","image":"https://a","level":90,"rarity":5,"rank":1}],
             "best_avatar":[{"avatar_id":10000089,"side_icon":"https://b","dps":"353064","type":1},{"avatar_id":10000089,"side_icon":"https://b","dps":"3874297000","type":2}],
             "monster":{"name":"首领","level":100,"icon":"https://c","desc":["说明"],"tags":[],"monster_id":1}}]
           """ : "[]")}}},
         "mp":{"best":null,"challenge":[],"has_data":false},"blings":[]}
        """;

    [Fact]
    public async Task Archives_onslaught_and_skips_invalid_periods()
    {
        await Service.SyncAsync(Role);
        var record = Assert.Single(_store.Load(Role.Uid, BattleKind.Onslaught));
        Assert.Equal((5269, DateTimeOffset.FromUnixTimeSeconds(1764727200)), (record.ScheduleId, record.Start));
        var x = record.Parse<OnslaughtRecord>()!;
        Assert.Equal((4, 183), (x.Single!.Best!.Difficulty, x.Single.Best.Second));
        Assert.Equal((false, null), (x.Mp!.HasData, x.Mp.Best));
        var challenge = Assert.Single(x.Single.Challenge!);
        Assert.Equal(("首领", 61, "芙宁娜"), (challenge.Name, challenge.Second, challenge.Teams![0].Name));
        Assert.Equal([(353064L, 1), (3874297000L, 2)], challenge.BestAvatar!.Select(d => (d.Dps, d.Type)));
        Assert.All(_http.Requests.Where(r => r.Request.RequestUri!.AbsolutePath.EndsWith("hard_challenge")), r => Assert.Contains("need_detail=true", r.Request.RequestUri!.Query));

        // 只剩统计时不能覆盖带详情的存档
        _routes["hard_challenge"] = _ => FakeHttp.Ok($$"""{"data":[{{Onslaught(detail: false)}}]}""");
        await Service.SyncAsync(Role);
        Assert.Single(Assert.Single(_store.Load(Role.Uid, BattleKind.Onslaught)).Parse<OnslaughtRecord>()!.Single!.Challenge!);
    }

    [Fact]
    public async Task Archives_coop_only_onslaught()
    {
        _routes["hard_challenge"] = _ => FakeHttp.Ok("""{"data":[{"schedule":{"schedule_id":"7","start_time":"1","end_time":"2"},"single":{"has_data":false,"best":null,"challenge":[]},"mp":{"has_data":true,"best":null,"challenge":[{"name":"首领","second":50}]}}]}""");
        await Service.SyncAsync(Role);
        Assert.True(Assert.Single(_store.Load(Role.Uid, BattleKind.Onslaught)).Parse<OnslaughtRecord>()!.Mp!.HasData);
    }

    [Fact]
    public async Task Archives_periods_and_skips_empty_ones()
    {
        await Service.SyncAsync(Role);
        var record = Assert.Single(_store.Load(Role.Uid, BattleKind.Abyss));
        Assert.Equal((119, DateTimeOffset.FromUnixTimeSeconds(1765828800)), (record.ScheduleId, record.Start));
        var abyss = record.Parse<AbyssRecord>()!;
        Assert.Equal(("12-3", 36, 654321), (abyss.MaxFloor, abyss.TotalStar, abyss.DamageRank![0].Value));
        Assert.Equal(10000089, abyss.Floors![0].Levels![0].Battles![0].Avatars![0].Id);

        var theater = Assert.Single(_store.Load(Role.Uid, BattleKind.Theater)).Parse<TheaterRecord>()!;
        Assert.Equal((12, 2, 600), (theater.Stat!.Rounds, theater.Stat.Medals, theater.Detail!.FightStatisic!.TotalUseTime));
        Assert.Equal((10000005, 3), (theater.Detail.RoundsData![0].Avatars![0].AvatarId, theater.Detail.RoundsData[0].Avatars![0].AvatarType));
        Assert.NotNull(_miyoushe.GetRecordSyncTime(Role));
        Assert.Equal([Role.Uid], _store.LoadUids());
    }

    [Fact]
    public async Task Newer_result_updates_but_never_loses_details()
    {
        await Service.SyncAsync(Role);
        _routes["spiralAbyss"] = _ => FakeHttp.Ok(Abyss(33));
        _routes["role_combat"] = _ => FakeHttp.Ok($$"""{"data":[{{Theater(detail: false)}}]}""");
        await Service.SyncAsync(Role);
        Assert.Equal(33, Assert.Single(_store.Load(Role.Uid, BattleKind.Abyss)).Parse<AbyssRecord>()!.TotalStar);
        Assert.NotNull(Assert.Single(_store.Load(Role.Uid, BattleKind.Theater)).Parse<TheaterRecord>()!.Detail);
    }

    [Fact]
    public async Task Continues_after_captcha_with_matching_path()
    {
        var abyss = _routes["spiralAbyss"];
        var theater = _routes["role_combat"];
        _routes["role_combat"] = x => x.Headers.TryGetValues("x-rpc-challenge", out var value) && value.Single() == "passed" ? theater(x) : FakeHttp.Error(1034);
        _routes["createVerification"] = _ => FakeHttp.Ok("""{"challenge":"c","gt":"g"}""");
        _routes["verifyVerification"] = _ => FakeHttp.Ok("""{"challenge":"passed"}""");
        var service = Service;
        Assert.True(MiyousheService.NeedsCaptcha(await Assert.ThrowsAsync<ApiException>(() => service.SyncAsync(Role))));
        // 失败前取回的已保存，但不算查询成功
        Assert.Single(_store.Load(Role.Uid, BattleKind.Abyss));
        Assert.Null(_miyoushe.GetRecordSyncTime(Role));

        _routes["spiralAbyss"] = x => x.Headers.Contains("x-rpc-challenge") ? FakeHttp.Error(1034) : abyss(x);
        Assert.Equal(new Captcha("g", "c"), await _miyoushe.CreateRecordCaptchaAsync(Role, RecordGroup.Battle));
        await service.SyncAsync(Role, new CaptchaResult("c", "v", "s"));
        Assert.Single(_store.Load(Role.Uid, BattleKind.Theater));
        Assert.All(_http.Requests.Where(x => x.Request.RequestUri!.AbsolutePath.EndsWith("Verification")),
            x => Assert.Equal("/game_record/app/genshin/api/role_combat", x.Request.Headers.GetValues("x-rpc-challenge_path").Single()));
    }

    [Fact]
    public async Task Signs_the_exact_query()
    {
        await Service.SyncAsync(Role);
        Assert.All(_http.Requests, x =>
        {
            var ds = x.Request.Headers.GetValues("DS").Single().Split(',');
            Assert.Equal(MiyousheProtocol.Sign(MiyousheProtocol.SaltX4, x.Request.RequestUri!.Query.TrimStart('?'), "", long.Parse(ds[0]), ds[1]), string.Join(',', ds));
        });
    }

    [Fact]
    public async Task Global_character_uses_hoyolab()
    {
        await Service.SyncAsync(Global);
        Assert.Single(_store.Load(Global.Uid, BattleKind.Abyss));
        Assert.Empty(_store.Load(Role.Uid, BattleKind.Abyss));
        Assert.All(_http.Requests, x => Assert.EndsWith(".hoyolab.com", x.Request.RequestUri!.Host));
    }

    [Fact]
    public async Task Archive_survives_logout()
    {
        await Service.SyncAsync(Global);
        await _miyoushe.LogoutAsync(Global.Aid);
        Assert.Single(_store.Load(Global.Uid, BattleKind.Theater));
        Assert.Null(_miyoushe.GetRecordSyncTime(Global));
    }

    [Fact]
    public async Task Unrecognized_data_is_an_api_error()
    {
        _routes["spiralAbyss"] = _ => FakeHttp.Ok("""{"schedule_id":{}}""");
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role));
        Assert.Null(new BattleRecord(BattleKind.Abyss, 1, default, default, "[]").Parse<AbyssRecord>());
    }
}
