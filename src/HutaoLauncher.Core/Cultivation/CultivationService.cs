using System.Text.Json;
using System.Text.Json.Nodes;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Cultivation;

/// <summary>用官方的养成计算器读取练度、计算还缺的材料。用量和来源都由官方返回，不在本地维护。</summary>
public sealed class CultivationService(MiyousheService miyoushe)
{
    /// <summary>账号没有允许养成计算器读取游戏数据。</summary>
    private const int SyncDisabled = -502002;
    private const int PageSize = 200;

    public static bool NeedsSync(ApiException e) => e.Code == SyncDisabled;

    /// <summary>上次的结果，不联网。</summary>
    public CultivationData? Load(GameRole role) => miyoushe.LoadCultivation(role);

    /// <summary>允许养成计算器读取游戏数据，会修改账号的设置，只能由用户主动开启。</summary>
    public Task EnableSyncAsync(GameRole role, CancellationToken ct = default)
        => miyoushe.PostCalculatorAsync(role, "v1/avatar/auth", new JsonObject { ["avatar_auth"] = 1 }, ct);

    /// <summary>重新读取练度，保留上次的材料。</summary>
    public async Task<CultivationData> SyncAsync(GameRole role, CancellationToken ct = default)
    {
        var session = miyoushe.SessionOf(role);
        var avatars = new List<CultivationAvatar>();
        for (var page = 1; ; page++)
        {
            var body = new JsonObject
            {
                ["element_attr_ids"] = new JsonArray(),
                ["weapon_cat_ids"] = new JsonArray(),
                ["page"] = page,
                ["size"] = PageSize,
                ["uid"] = role.Uid,
                ["region"] = role.Region,
                ["lang"] = "zh-cn",
            };
            var data = Read<AvatarList>(await PostAsync(role, "v1/sync/avatar/list", body, ct).ConfigureAwait(false));
            avatars.AddRange((data.List ?? []).Select(ToAvatar));
            if (data.List is not { Count: > 0 } || avatars.Count >= data.Total)
                break;
        }
        // 材料仍是以前算的，要保留当时的时间
        var old = Load(role);
        var result = new CultivationData(DateTimeOffset.Now, [.. avatars.DistinctBy(x => x.Id)], old?.Result is { } x ? x with { ComputedAt = old.UpdatedAt } : null);
        miyoushe.SaveCultivation(session, result);
        return result;
    }

    /// <summary>计算全部目标合计的材料。</summary>
    /// <param name="force">为 false 时，目标和练度都没有变化，而且读取练度后计算过，就不再查询。</param>
    public async Task<CultivationData> ComputeAsync(GameRole role, CultivationData data, IReadOnlyList<CultivationPlan> plans, bool force, CancellationToken ct = default)
    {
        var items = ToItems(data, plans);
        var key = items.ToJsonString();
        if (!force && data.Result?.Key == key && !data.IsResultOld)
            return data;
        var session = miyoushe.SessionOf(role);
        var result = new CultivationResult(key, true, []);
        if (items.Count > 0)
        {
            var body = new JsonObject { ["items"] = items, ["uid"] = role.Uid, ["region"] = role.Region, ["lang"] = "zh-cn" };
            result = ToResult(key, Read<ComputeData>(await PostAsync(role, "v3/batch_compute", body, ct).ConfigureAwait(false)), data, plans);
        }
        data = data with { Result = result with { ComputedAt = DateTimeOffset.Now } };
        miyoushe.SaveCultivation(session, data);
        return data;
    }

    /// <summary>保存的材料是不是按现在的目标算出来的。</summary>
    public static bool IsCurrent(CultivationData data, IReadOnlyList<CultivationPlan> plans) => data.Result?.Key == ToItems(data, plans).ToJsonString();

    /// <summary>计算结果里没有材料的原因，与 <see cref="ToItems"/> 提交的目标一致。</summary>
    public static EmptyMaterialsReason WhyEmpty(CultivationData data, IReadOnlyList<CultivationPlan> plans)
    {
        if (ToItems(data, plans).Count > 0)
            return EmptyMaterialsReason.None;
        var enabled = plans.Where(x => x.Enabled).Select(x => (Plan: x, Avatar: data.Avatars.FirstOrDefault(a => a.Id == x.AvatarId))).ToList();
        return enabled.Count == 0 ? EmptyMaterialsReason.AllDisabled
            : enabled.Any(x => x.Avatar is not null && x.Plan.IsWeaponChanged(x.Avatar)) ? EmptyMaterialsReason.WeaponChanged
            : enabled.Any(x => x.Avatar is null) ? EmptyMaterialsReason.AvatarMissing
            : EmptyMaterialsReason.Done;
    }

    private async Task<JsonElement> PostAsync(GameRole role, string path, JsonObject body, CancellationToken ct)
    {
        try
        {
            return await miyoushe.PostCalculatorAsync(role, path, body, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (NeedsSync(e))
        {
            throw new ApiException(e.Code, $"{(role.IsGlobal ? "HoYoLAB " : "米游社")}的养成计算器还没有开启数据同步，开启后才能读取练度和背包。（{e.Code}）");
        }
    }

    // ---- 提交的内容 ----
    private static JsonArray ToItems(CultivationData data, IReadOnlyList<CultivationPlan> plans)
    {
        var items = new JsonArray();
        foreach (var plan in plans.Where(x => x.Enabled))
        {
            if (data.Avatars.FirstOrDefault(x => x.Id == plan.AvatarId) is not { } x || !plan.HasRemaining(x))
                continue;
            var item = new JsonObject
            {
                ["avatar_id"] = x.Id,
                ["avatar_level_current"] = Math.Min(x.Level, x.MaxLevel),
                ["avatar_level_target"] = TargetOf(x.Level, plan.Level, x.MaxLevel),
                ["element_attr_id"] = x.Element,
                // 两项一起提交，才能区分 80 级时有没有突破
                ["from_user_sync"] = true,
                ["avatar_promote_level"] = x.Promote,
                ["skill_list"] = new JsonArray([.. x.Skills.Zip(plan.Skills).Select(s => new JsonObject
                {
                    ["id"] = s.First.GroupId,
                    ["level_current"] = Math.Min(s.First.Level, s.First.MaxLevel),
                    ["level_target"] = TargetOf(s.First.Level, s.Second, s.First.MaxLevel),
                })]),
            };
            if (plan.HasWeaponRemaining(x))
            {
                item["weapon"] = new JsonObject
                {
                    ["id"] = x.Weapon!.Id,
                    ["level_current"] = x.Weapon.Level,
                    ["level_target"] = TargetOf(x.Weapon.Level, plan.WeaponLevel, x.Weapon.MaxLevel),
                };
            }
            items.Add((JsonNode)item);
        }
        return items;
    }

    /// <summary>目标不能低于当前等级，也不能超过官方支持的上限。</summary>
    private static int TargetOf(int current, int target, int max) => Math.Min(Math.Max(current, target), max);

    // ---- 官方格式 ----
    private sealed record AvatarList(List<AvatarData>? List, int Total);

    private sealed record AvatarData(int Id, string? Name, string? Icon, int ElementAttrId, int LevelCurrent, int MaxLevel, int PromoteLevel,
        List<SkillData>? SkillList, WeaponData? Weapon);

    private sealed record SkillData(int GroupId, string? Name, int LevelCurrent, int MaxLevel);

    private sealed record WeaponData(int Id, string? Name, int LevelCurrent, int MaxLevel);

    private sealed record ComputeData(List<ConsumeData>? OverallConsume, SourceGroups? OverallMaterialConsume, bool HasUserInfo);

    private sealed record ConsumeData(int Id, string? Name, string? Icon, int Level, long Num, long LackNum);

    private sealed record SourceGroups(List<SourceData>? AvatarConsume, List<SourceData>? AvatarSkillConsume, List<SourceData>? WeaponConsume);

    private sealed record SourceData(List<ConsumeData>? Consume, List<OwnerData>? Avatars, List<OwnerData>? Weapons, string? MaterialSource,
        MonsterData? Monster, DungeonData? DungeonCalendar);

    private sealed record OwnerData(int Id);

    private sealed record MonsterData(string? MonsterName);

    private sealed record DungeonData(string? DungeonName, List<int>? DropDay);

    private static CultivationAvatar ToAvatar(AvatarData x) => new(x.Id, x.Name ?? "", x.Icon ?? "", x.ElementAttrId, x.LevelCurrent, x.MaxLevel, x.PromoteLevel,
        // 冲刺和固有天赋只有一级，不能升级
        [.. (x.SkillList ?? []).Where(s => s.MaxLevel > 1).Take(3).Select(s => new CultivationSkill(s.GroupId, s.Name ?? "", Math.Max(1, s.LevelCurrent), s.MaxLevel))],
        x.Weapon is { Id: > 0 } weapon ? new CultivationWeapon(weapon.Id, weapon.Name ?? "", Math.Max(1, weapon.LevelCurrent), weapon.MaxLevel) : null);

    private static CultivationResult ToResult(string key, ComputeData data, CultivationData current, IReadOnlyList<CultivationPlan> plans)
    {
        if (data.OverallConsume is null)
            throw Unrecognized();
        var groups = data.OverallMaterialConsume;
        var sources = new[] { groups?.AvatarConsume, groups?.AvatarSkillConsume, groups?.WeaponConsume }.SelectMany(x => x ?? [])
            .SelectMany(x => (x.Consume ?? []).Select(m => (m.Id, Source: x))).ToLookup(x => x.Id, x => x.Source);
        // 武器材料只给出武器，要找回装备它的角色
        var weapons = plans.Where(p => p.Enabled && current.Avatars.Any(a => a.Id == p.AvatarId && p.HasWeaponRemaining(a)))
            .ToLookup(x => x.WeaponId, x => x.AvatarId);
        return new CultivationResult(key, data.HasUserInfo, [.. data.OverallConsume.Select(x =>
        {
            var source = sources[x.Id].FirstOrDefault();
            var kind = source?.MaterialSource switch
            {
                "MT_DUNGEON" => MaterialSource.Domain, "MT_WEEKLY_DUNGEON" => MaterialSource.WeeklyBoss, "MT_MONSTER" => MaterialSource.Enemy, _ => MaterialSource.Other,
            };
            return new CultivationMaterial(x.Id, x.Name ?? "", x.Icon ?? "", x.Level, x.Num, data.HasUserInfo ? Math.Max(0, x.LackNum) : x.Num, kind,
                (kind == MaterialSource.Domain ? source?.DungeonCalendar?.DungeonName : source?.Monster?.MonsterName) ?? "",
                // 同一个秘境的各个材料返回的顺序不一致
                [.. (source?.DungeonCalendar?.DropDay ?? []).Distinct().Order()],
                [.. sources[x.Id].SelectMany(s => (s.Avatars ?? []).Select(a => a.Id).Concat((s.Weapons ?? []).SelectMany(w => weapons[w.Id])))
                    .Distinct().Where(id => current.Avatars.Any(a => a.Id == id))]);
        })]);
    }

    private static ApiException Unrecognized() => new(ApiException.Network, "无法识别养成计算器返回的数据，接口可能已经变化。");

    private static T Read<T>(JsonElement json)
    {
        try
        {
            return json.Deserialize<T>(MihoyoApi.Options) ?? throw Unrecognized();
        }
        catch (JsonException)
        {
            throw Unrecognized();
        }
    }
}
