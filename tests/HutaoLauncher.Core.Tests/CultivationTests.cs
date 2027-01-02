using System.Text.Json.Nodes;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class CultivationTests : IDisposable
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);
    private static readonly GameRole Global = new("800000001", "os:7", "os_asia", "Traveler", 60);
    private static readonly CultivationPlan Plan = new(1, 90, 9, 9, 9, 11513, 90);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly Dictionary<string, Func<string, string>> _routes = [];
    private readonly FakeHttp _http;
    private readonly CultivationStore _store;
    private readonly MiyousheService _miyoushe;
    private int _level = 80;
    private int _weapon = 11513;

    public CultivationTests()
    {
        var database = new Database(Path.Combine(_dir, "data.db"));
        var accounts = new AccountStore(database) { Protect = x => x, Unprotect = x => x };
        accounts.DeviceFingerprint = "38d81ef965498";
        accounts.Save(new Credentials("42", "mid", "stoken", "l", "c"), [Role]);
        accounts.Save(new Credentials("os:7", "mid", "", "l", "c"), [Global]);
        _store = new CultivationStore(database);
        _http = new FakeHttp((request, body) => _routes[request.RequestUri!.Segments[^1]](body));
        _miyoushe = new MiyousheService(_http.Client, accounts);
        _routes["list"] = _ => FakeHttp.Ok($$"""{"list":[{{Avatar(1, _level)}},{{Avatar(2, 90)}}],"total":2}""");
        _routes["auth"] = _ => FakeHttp.Ok("{}");
        _routes["batch_compute"] = _ => FakeHttp.Ok(Computed);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private CultivationService Service => new(_miyoushe);

    private string Avatar(int id, int level) => $$"""
        {"id":{{id}},"name":"角色{{id}}","icon":"https://act-webstatic.mihoyo.com/a.png","element_attr_id":6,"max_level":90,"level_current":{{level}},"promote_level":6,
         "skill_list":[{"id":10891,"group_id":8931,"name":"普攻","max_level":10,"level_current":1},{"id":3,"group_id":8933,"name":"冲刺","max_level":1,"level_current":1},
           {"id":10892,"group_id":8932,"name":"战技","max_level":10,"level_current":10},{"id":10895,"group_id":8939,"name":"爆发","max_level":10,"level_current":8},
           {"id":8921,"group_id":8921,"name":"固有","max_level":1,"level_current":0}],
         "weapon":{"id":{{_weapon}},"name":"武器","max_level":90,"level_current":80},"reliquary_list":[]}
        """;

    private const string Computed = """
        {"items":[],"available_material":[],"has_user_info":true,
         "overall_consume":[{"id":202,"name":"摩拉","icon":"https://act-webstatic.mihoyo.com/m.png","num":2973602,"level":3,"lack_num":100},
           {"id":301,"name":"哲学","icon":"","num":46,"level":4,"lack_num":30},{"id":302,"name":"指引","icon":"","num":21,"level":3,"lack_num":20},
           {"id":303,"name":"神体","icon":"","num":6,"level":5,"lack_num":2},{"id":304,"name":"金鳞","icon":"","num":8,"level":5,"lack_num":5},
           {"id":305,"name":"徽记","icon":"","num":6,"level":1,"lack_num":0},{"id":306,"name":"魔矿","icon":"","num":9,"level":3,"lack_num":9}],
         "overall_material_consume":{
           "avatar_consume":[{"consume":[{"id":202,"name":"摩拉","num":1,"level":3}],"avatars":[{"id":1}],"weapons":[],"material_source":"MT_SPECIAL"}],
           "avatar_skill_consume":[
             {"consume":[{"id":302,"num":21},{"id":301,"num":46}],"avatars":[{"id":1}],"weapons":[],"material_source":"MT_DUNGEON","dungeon_calendar":{"dungeon_name":"太山府","drop_day":["4","7","1"],"has_data":true}},
             {"consume":[{"id":304,"num":8}],"avatars":[{"id":1}],"weapons":[],"material_source":"MT_WEEKLY_DUNGEON","monster":{"monster_id":"1","monster_name":"若陀龙王"}},
             {"consume":[{"id":305,"num":6}],"avatars":[{"id":1}],"weapons":[],"material_source":"MT_MONSTER","monster":{"monster_id":"2","monster_name":"愚人众"}}],
           "weapon_consume":[
             {"consume":[{"id":303,"num":6}],"avatars":[],"weapons":[{"id":11513}],"material_source":"MT_DUNGEON","dungeon_calendar":{"dungeon_name":"震雷连山密宫","drop_day":["2","5","7"],"has_data":true}},
             {"consume":[{"id":306,"num":9}],"avatars":[],"weapons":[{"id":11513}],"material_source":"MT_DUNGEON"}]}}
        """;

    private int Count(string name) => _http.Requests.Count(x => x.Request.RequestUri!.Segments[^1] == name);

    private JsonArray Items() => JsonNode.Parse(_http.Requests.Last(x => x.Request.RequestUri!.Segments[^1] == "batch_compute").Body)!["items"]!.AsArray();

    [Fact]
    public async Task Submits_only_unfinished_goals()
    {
        var data = await Service.SyncAsync(Role);
        Assert.Equal([8931, 8932, 8939], data.Avatars[0].Skills.Select(x => x.GroupId));
        await Service.ComputeAsync(Role, data, [Plan, Plan with { AvatarId = 2, Attack = 1, Burst = 1, WeaponId = 0 }, Plan with { AvatarId = 3 }], force: false);
        var item = Assert.Single(Items())!;
        // 已经超过目标的天赋不会降级
        Assert.Equal("""
            {"avatar_id":1,"avatar_level_current":80,"avatar_level_target":90,"element_attr_id":6,"from_user_sync":true,"avatar_promote_level":6,
            "skill_list":[{"id":8931,"level_current":1,"level_target":9},{"id":8932,"level_current":10,"level_target":10},{"id":8939,"level_current":8,"level_target":9}],
            "weapon":{"id":11513,"level_current":80,"level_target":90}}
            """.ReplaceLineEndings(""), item.ToJsonString());

        var (request, body) = _http.Requests[^1];
        Assert.Equal("https://api-takumi.mihoyo.com/event/e20200928calculate/v3/batch_compute", request.RequestUri!.AbsoluteUri);
        Assert.Equal((Role.Uid, Role.Region), ((string)JsonNode.Parse(body)!["uid"]!, (string)JsonNode.Parse(body)!["region"]!));
        var ds = request.Headers.GetValues("DS").Single().Split(',');
        Assert.Equal(MiyousheProtocol.Sign(MiyousheProtocol.SaltX4, "", body, long.Parse(ds[0]), ds[1]), string.Join(',', ds));
    }

    [Fact]
    public async Task Weapon_materials_exclude_finished_weapons_of_the_same_type()
    {
        var data = await Service.ComputeAsync(Role, await Service.SyncAsync(Role),
            [Plan, Plan with { AvatarId = 2, WeaponLevel = 80 }], force: true);
        Assert.Equal([1], data.Result!.Materials.Single(x => x.Id == 303).AvatarIds);
    }

    [Fact]
    public async Task Recomputes_only_when_goals_or_levels_change()
    {
        var data = await Service.ComputeAsync(Role, await Service.SyncAsync(Role), [Plan], force: false);
        Assert.True(CultivationService.IsCurrent(data, [Plan]));
        Assert.False(CultivationService.IsCurrent(data, [Plan with { Level = 85 }]));
        await Service.ComputeAsync(Role, Service.Load(Role)!, [Plan], force: false);
        Assert.Equal(1, Count("batch_compute"));
        await Service.ComputeAsync(Role, data, [Plan], force: true);
        Assert.Equal(2, Count("batch_compute"));

        _level = 85;
        data = await Service.SyncAsync(Role);
        // 重新读取练度后，旧的材料仍然保留，但不再是最新的
        Assert.NotNull(data.Result);
        Assert.False(CultivationService.IsCurrent(data, [Plan]));

        // 没有需要计算的目标时不联网
        data = await Service.ComputeAsync(Role, data, [Plan with { Enabled = false }], force: true);
        Assert.Empty(data.Result!.Materials);
        Assert.Equal(2, Count("batch_compute"));
    }

    [Fact]
    public async Task Failed_compute_keeps_previous_data()
    {
        var data = await Service.ComputeAsync(Role, await Service.SyncAsync(Role), [Plan], force: false);
        _routes["batch_compute"] = _ => FakeHttp.Ok("""{"overall_consume":null}""");
        await Assert.ThrowsAsync<ApiException>(() => Service.ComputeAsync(Role, data, [Plan], force: true));
        _routes["batch_compute"] = _ => FakeHttp.Error(-500001);
        await Assert.ThrowsAsync<ApiException>(() => Service.ComputeAsync(Role, data, [Plan], force: true));
        Assert.Equal(7, Service.Load(Role)!.Result!.Materials.Count);
    }

    [Fact]
    public async Task Materials_are_not_shown_as_new_until_recomputed()
    {
        var data = await Service.ComputeAsync(Role, await Service.SyncAsync(Role), [Plan], force: false);
        Assert.False(data.IsResultOld);
        // 重新读取练度后，计算失败或启动器中途退出
        await Service.SyncAsync(Role);
        var saved = Service.Load(Role)!;
        Assert.True(saved.IsResultOld);
        Assert.Equal(data.UpdatedAt, saved.UpdatedAt);
        // 再读取一次也不会变成新的
        await Service.SyncAsync(Role);
        Assert.Equal(data.UpdatedAt, Service.Load(Role)!.UpdatedAt);
        // 目标和练度没有变化也要重新计算
        Assert.True(CultivationService.IsCurrent(saved, [Plan]));
        Assert.False((await Service.ComputeAsync(Role, Service.Load(Role)!, [Plan], force: false)).IsResultOld);
        Assert.Equal(2, Count("batch_compute"));
        // 旧版本没有保存计算时间
        var legacy = data with { Result = data.Result! with { ComputedAt = null } };
        Assert.Equal((legacy.FetchedAt, false), (legacy.UpdatedAt, legacy.IsResultOld));
    }

    [Fact]
    public async Task Changed_weapon_is_not_computed_and_not_done()
    {
        _weapon = 11509;
        var data = await Service.SyncAsync(Role);
        Assert.True(Plan.IsWeaponChanged(data.Avatars[0]));
        await Service.ComputeAsync(Role, data, [Plan], force: false);
        Assert.Null(Assert.Single(Items())!["weapon"]);

        var finished = Plan with { Level = 80, Attack = 1, Skill = 1, Burst = 1 };
        Assert.False(finished.HasRemaining(data.Avatars[0]));
        Assert.False(finished.IsDone(data.Avatars[0]));
        Assert.True((finished with { WeaponId = 0 }).IsDone(data.Avatars[0]));
    }

    [Fact]
    public async Task Explains_why_there_are_no_materials()
    {
        var data = await Service.SyncAsync(Role);
        var done = Plan with { Level = 80, Attack = 1, Skill = 1, Burst = 1, WeaponLevel = 80 };
        var missing = Plan with { AvatarId = 3 };
        var changed = done with { WeaponId = 11509 };
        Assert.Equal(EmptyMaterialsReason.None, CultivationService.WhyEmpty(data, [Plan, missing]));
        Assert.Equal(EmptyMaterialsReason.Done, CultivationService.WhyEmpty(data, [done]));
        // 暂不计入的目标不影响原因
        Assert.Equal(EmptyMaterialsReason.Done, CultivationService.WhyEmpty(data, [done, missing with { Enabled = false }]));
        Assert.Equal(EmptyMaterialsReason.AllDisabled, CultivationService.WhyEmpty(data, [Plan with { Enabled = false }]));
        Assert.Equal(EmptyMaterialsReason.AvatarMissing, CultivationService.WhyEmpty(data, [done, missing]));
        Assert.Equal(EmptyMaterialsReason.WeaponChanged, CultivationService.WhyEmpty(data, [changed, missing]));
        // 换了武器，但还有其他目标要计算
        Assert.Equal(EmptyMaterialsReason.None, CultivationService.WhyEmpty(data, [changed with { Level = 90 }]));
    }

    [Theory]
    [InlineData(80, true)]
    [InlineData(81, false)]
    [InlineData(90, false)]
    [InlineData(1, false)]
    public void Weapon_promotion_is_ambiguous_at_caps(int level, bool expected) => Assert.Equal(expected, new CultivationWeapon(1, "", level, 90).IsPromoteUnknown);

    [Fact]
    public void Max_level_weapon_has_no_more_promotions() => Assert.False(new CultivationWeapon(1, "", 70, 70).IsPromoteUnknown);

    [Fact]
    public async Task Groups_materials_by_place_and_day()
    {
        var result = (await Service.ComputeAsync(Role, await Service.SyncAsync(Role), [Plan], force: false)).Result!;
        var groups = CultivationMaterials.Group(result, 4);
        Assert.Equal(Enum.GetValues<MaterialGroupKind>().Where(x => x != MaterialGroupKind.Enemy), groups.Select(x => x.Kind));
        var today = Assert.Single(groups[0].Places);
        Assert.Equal(("太山府", 2), (today.Name, today.Materials.Count));
        Assert.Equal([1, 4, 7], today.Days);
        Assert.Equal([301, 302], today.Materials.Select(x => x.Id));
        // 武器材料也能找到角色
        Assert.Equal([1], Assert.Single(groups[1].Places).AvatarIds);
        Assert.Equal("若陀龙王", Assert.Single(groups[2].Places).Name);
        // 没有开放日的矿石不算秘境
        Assert.Equal([202, 306], groups[3].Places.Single().Materials.Select(x => x.Id).Order());
        Assert.Equal(305, Assert.Single(groups[4].Places.Single().Materials).Id);
        // 周日全部开放
        Assert.Equal(2, CultivationMaterials.Group(result, 7)[0].Places.Count);
        // 没有背包信息时不能说已足够
        Assert.DoesNotContain(CultivationMaterials.Group(result with { HasBag = false }, 4), x => x.Kind == MaterialGroupKind.Enough);
    }

    [Fact]
    public async Task Today_lists_open_domains_for_current_goals()
    {
        var synced = await Service.SyncAsync(Role);
        Assert.Empty(CultivationMaterials.Today(synced, [Plan], 4));
        var data = await Service.ComputeAsync(Role, synced, [Plan], force: false);
        Assert.Equal("太山府", Assert.Single(CultivationMaterials.Today(data, [Plan], 4)).Name);
        Assert.Empty(CultivationMaterials.Today(data, [Plan], 3));
        // 改了目标还没有重新计算
        Assert.Empty(CultivationMaterials.Today(data, [Plan with { Level = 85 }], 4));
        // 材料已经足够
        var enough = data with { Result = data.Result! with { Materials = [.. data.Result.Materials.Select(x => x with { Lack = 0 })] } };
        Assert.Empty(CultivationMaterials.Today(enough, [Plan], 4));
    }

    [Fact]
    public async Task Shows_total_when_bag_is_unavailable()
    {
        _routes["batch_compute"] = _ => FakeHttp.Ok(Computed.Replace("\"has_user_info\":true", "\"has_user_info\":false"));
        var result = (await Service.ComputeAsync(Role, await Service.SyncAsync(Role), [Plan], force: false)).Result!;
        Assert.False(result.HasBag);
        Assert.All(result.Materials, x => Assert.Equal(x.Need, x.Lack));
    }

    [Theory]
    // 2026-12-31 是周四，凌晨 4 点换日
    [InlineData("100000001", "2026-12-31T03:59:00+08:00", 3)]
    [InlineData("100000001", "2026-12-31T04:00:00+08:00", 4)]
    [InlineData("600000001", "2026-12-31T16:59:00+08:00", 3)]
    [InlineData("600000001", "2026-12-31T17:00:00+08:00", 4)]
    [InlineData("700000001", "2026-12-31T11:00:00+08:00", 4)]
    [InlineData("800000001", "2027-01-03T12:00:00+08:00", 7)]
    public void Day_follows_server_time(string uid, string now, int day) => Assert.Equal(day, CultivationMaterials.DayOf(uid, DateTimeOffset.Parse(now)));

    [Fact]
    public async Task Sync_permission_is_only_enabled_on_request()
    {
        _routes["list"] = _ => FakeHttp.Error(-502002);
        var error = await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role));
        Assert.True(CultivationService.NeedsSync(error));
        Assert.Contains("养成计算器", error.Message);
        Assert.Equal(0, Count("auth"));
        await Service.EnableSyncAsync(Role);
        Assert.Equal("""{"avatar_auth":1}""", _http.Requests[^1].Body);
    }

    [Fact]
    public async Task Reads_every_page()
    {
        _routes["list"] = body => FakeHttp.Ok($$"""{"list":[{{Avatar((int)JsonNode.Parse(body)!["page"]!, 90)}}],"total":3}""");
        Assert.Equal([1, 2, 3], (await Service.SyncAsync(Role)).Avatars.Select(x => x.Id));
    }

    [Fact]
    public async Task Global_uses_hoyolab_and_goals_survive_logout()
    {
        _store.Save(Global.Uid, Plan);
        await Service.ComputeAsync(Global, await Service.SyncAsync(Global), [Plan], force: false);
        Assert.All(_http.Requests, x => Assert.EndsWith(".hoyolab.com", x.Request.RequestUri!.Host));
        await _miyoushe.LogoutAsync(Global.Aid);
        Assert.Null(Service.Load(Global));
        Assert.Equal(Plan, Assert.Single(_store.Load(Global.Uid)));
    }

    [Fact]
    public void Goals_are_updated_in_place()
    {
        _store.Save(Role.Uid, Plan with { AvatarId = 5 });
        Thread.Sleep(5);
        _store.Save(Role.Uid, Plan);
        _store.Save(Role.Uid, Plan with { AvatarId = 5, Level = 80, Enabled = false });
        Assert.Equal([Plan with { AvatarId = 5, Level = 80, Enabled = false }, Plan], _store.Load(Role.Uid));
        Assert.Empty(_store.Load(Global.Uid));
        _store.Delete(Role.Uid, 5);
        Assert.Equal([Plan], _store.Load(Role.Uid));
    }
}
