using System.Text.Json.Nodes;
using HutaoLauncher.Core.Characters;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class CharacterTests : IDisposable
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);
    private static readonly GameRole Global = new("800000001", "os:7", "os_asia", "Traveler", 60);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly Dictionary<string, Func<HttpRequestMessage, string, string>> _routes = [];
    private readonly FakeHttp _http;
    private readonly Database _database;
    private readonly MiyousheService _miyoushe;
    private int _count = 2;

    public CharacterTests()
    {
        _database = new Database(Path.Combine(_dir, "data.db"));
        var accounts = new AccountStore(_database) { Protect = x => x, Unprotect = x => x };
        accounts.DeviceFingerprint = "38d81ef965498";
        accounts.Save(new Credentials("42", "mid", "stoken", "l", "c"), [Role]);
        accounts.Save(new Credentials("os:7", "mid", "", "l", "c"), [Global]);
        _http = new FakeHttp((request, body) => _routes[request.RequestUri!.Segments[^1]](request, body));
        _miyoushe = new MiyousheService(_http.Client, accounts);
        _routes["list"] = (_, _) => FakeHttp.Ok($$"""{"list":[{{string.Join(',', Enumerable.Range(1, _count).Select(x => $$"""{"id":{{x}},"level":90 }"""))}}]}""");
        _routes["detail"] = (_, body) => Details([.. JsonNode.Parse(body)!["character_ids"]!.AsArray().Select(x => (int)x!)]);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private CharacterService Service => new(_miyoushe);

    private static string Details(int[] ids) => FakeHttp.Ok($$"""{"list":[{{string.Join(',', ids.Select(Detail))}}],"property_map":{"2000":{"property_type":2000,"name":"生命值上限"},"20":{"property_type":20,"name":"暴击率\u00a0"},"40":{"property_type":40,"name":"火元素伤害加成"} } }""");

    private static string Relic(int pos, string set) => $$"""
        {"id":{{75540 + pos}},"name":"圣遗物{{pos}}","icon":"https://act-webstatic.mihoyo.com/r.png","pos":{{pos}},"rarity":5,"level":20,
         "set":{"id":1,"name":"{{set}}","affixes":[{"activation_number":2,"effect":"a"},{"activation_number":4,"effect":"b"}]},"pos_name":"部位{{pos}}",
         "main_property":{"property_type":2000,"value":"4780","times":0},"sub_property_list":[{"property_type":20,"value":"3.9%","times":1}]}
        """;

    private static string Detail(int id) => $$"""
        {"base":{"id":{{id}},"name":"角色{{id}}","icon":"https://act-webstatic.mihoyo.com/a.png","element":"Pyro","fetter":10,"level":90,"rarity":5,"actived_constellation_num":1,"weapon":{"id":11513} },
         "weapon":{"id":11513,"name":"武器","icon":"","type":1,"rarity":5,"level":90,"promote_level":6,"affix_level":2,"main_property":{"property_type":2000,"base":"","add":"","final":"542"},"sub_property":null},
         "relics":[{{Relic(2, "甲")}},{{Relic(1, "甲")}},{{Relic(3, "乙")}}],
         "constellations":[{"id":1,"is_actived":true},{"id":2,"is_actived":false}],"costumes":[],
         "base_properties":[{"property_type":2000,"base":"15000","add":"20000","final":"35000"}],
         "extra_properties":[{"property_type":20,"base":"","add":"","final":"71.5%"}],
         "element_properties":[{"property_type":40,"base":"","add":"","final":"0.0%"}],
         "skills":[{"skill_id":1,"skill_type":1,"level":9,"name":"普攻"},{"skill_id":2,"skill_type":2,"level":1,"name":"固有"}]}
        """;

    [Fact]
    public async Task Logout_during_detail_request_does_not_recreate_cache()
    {
        _routes["detail"] = (_, _) =>
        {
            new AccountStore(_database).Delete(Role.Aid);
            return Details([1, 2]);
        };
        await Service.SyncAsync(Role);
        Assert.Null(Service.Load(Role));
    }

    [Fact]
    public async Task Reads_characters_and_saves_them()
    {
        Assert.Null(Service.Load(Role));
        await Service.SyncAsync(Role);
        var box = Service.Load(Role)!;
        Assert.Equal([1, 2], box.Characters.Select(x => x.Id));
        var x = box.Characters[0];
        Assert.Equal(("角色1", "Pyro", 5, 90, 10, 1), (x.Name, x.Element, x.Rarity, x.Level, x.Fetter, x.Constellation));
        Assert.Equal((2, "生命值上限", "542"), (x.Weapon!.Refinement, x.Weapon.Stats.Single().Name, x.Weapon.Stats.Single().Value));
        Assert.Equal(new CharacterSkill(1, "普攻", 9), Assert.Single(x.Skills));
        // 为零的属性不显示，名称里的不换行空格去掉
        Assert.Equal([new CharacterStat("生命值上限", "35000", "15000", "20000"), new CharacterStat("暴击率", "71.5%")], x.Stats);
        Assert.Equal([1, 2, 3], x.Relics.Select(r => r.Position));
        Assert.Equal(new CharacterStat("暴击率", "3.9%"), Assert.Single(x.Relics[0].Subs));
        Assert.Equal([("甲", 2)], x.Sets);
    }

    [Fact]
    public async Task Signs_the_exact_body()
    {
        await Service.SyncAsync(Role);
        Assert.Equal(2, _http.Requests.Count);
        Assert.All(_http.Requests, x =>
        {
            Assert.Equal(HttpMethod.Post, x.Request.Method);
            Assert.StartsWith("https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/character/", x.Request.RequestUri!.AbsoluteUri);
            var body = JsonNode.Parse(x.Body)!;
            Assert.Equal((Role.Uid, Role.Region), ((string)body["role_id"]!, (string)body["server"]!));
            var ds = x.Request.Headers.GetValues("DS").Single().Split(',');
            Assert.Equal(MiyousheProtocol.Sign(MiyousheProtocol.SaltX4, "", x.Body, long.Parse(ds[0]), ds[1]), string.Join(',', ds));
        });
    }

    [Fact]
    public async Task Splits_large_accounts_and_keeps_old_result_when_a_batch_fails()
    {
        await Service.SyncAsync(Role);
        _count = CharacterService.BatchSize + 1;
        var detail = _routes["detail"];
        var calls = 0;
        _routes["detail"] = (x, body) => ++calls == 2 ? FakeHttp.Error(-1) : detail(x, body);
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role));
        Assert.Equal(2, Service.Load(Role)!.Characters.Count);

        _routes["detail"] = detail;
        Assert.Equal(_count, (await Service.SyncAsync(Role)).Characters.Count);
        Assert.Equal(_count, Service.Load(Role)!.Characters.Count);
    }

    [Fact]
    public async Task Incomplete_or_unrecognized_data_is_not_saved()
    {
        _routes["detail"] = (_, _) => Details([1]);
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role));
        _routes["detail"] = (_, _) => FakeHttp.Ok("""{"list":{}}""");
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role));
        Assert.Null(Service.Load(Role));
    }

    [Fact]
    public async Task Captcha_is_kept_apart_from_battle_records()
    {
        var detail = _routes["detail"];
        _routes["detail"] = (x, body) => x.Headers.Contains("x-rpc-challenge") ? detail(x, body) : FakeHttp.Error(1034);
        _routes["spiralAbyss"] = (_, _) => FakeHttp.Error(1034);
        _routes["createVerification"] = (_, _) => FakeHttp.Ok("""{"challenge":"c","gt":"g"}""");
        _routes["verifyVerification"] = (_, _) => FakeHttp.Ok("""{"challenge":"passed"}""");
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role));
        // 之后战绩页也被要求验证，不能影响角色页的
        await Assert.ThrowsAsync<ApiException>(() => new BattleRecordService(_miyoushe, new BattleRecordStore(_database)).SyncAsync(Role));

        await _miyoushe.CreateRecordCaptchaAsync(Role, RecordGroup.Character);
        await Service.SyncAsync(Role, new CaptchaResult("c", "v", "s"));
        await _miyoushe.CreateRecordCaptchaAsync(Role, RecordGroup.Battle);
        Assert.Equal(["character/detail", "character/detail", "spiralAbyss"],
            _http.Requests.Where(x => x.Request.RequestUri!.AbsolutePath.EndsWith("Verification"))
                .Select(x => x.Request.Headers.GetValues("x-rpc-challenge_path").Single().Replace("/game_record/app/genshin/api/", "")));
    }

    [Fact]
    public async Task Global_character_uses_hoyolab_and_is_deleted_on_logout()
    {
        await Service.SyncAsync(Global);
        Assert.All(_http.Requests, x =>
        {
            Assert.EndsWith(".hoyolab.com", x.Request.RequestUri!.Host);
            Assert.Equal(Global.Uid, (string)JsonNode.Parse(x.Body)!["role_id"]!);
        });
        await _miyoushe.LogoutAsync(Global.Aid);
        Assert.Null(Service.Load(Global));
    }

    [Fact]
    public async Task Refreshes_expired_login_and_sends_the_same_body_again()
    {
        var list = _routes["list"];
        var calls = 0;
        _routes["list"] = (x, body) => ++calls == 1 ? FakeHttp.Error(-100) : list(x, body);
        _routes["exchange"] = (_, _) => FakeHttp.Ok("""{"token":{"token_type":2,"token":"new"}}""");
        Assert.Equal(2, (await Service.SyncAsync(Role)).Characters.Count);
        var bodies = _http.Requests.Where(x => x.Request.RequestUri!.AbsolutePath.EndsWith("character/list")).Select(x => x.Body).ToList();
        Assert.Equal(2, bodies.Count);
        Assert.Equal(bodies[0], bodies[1]);
    }
}
