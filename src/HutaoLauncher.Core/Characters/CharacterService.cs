using System.Text.Json;
using System.Text.Json.Nodes;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Characters;

/// <summary>查询已有角色的练度。只保存最近一次的结果，退出账号时删除。</summary>
public sealed class CharacterService(MiyousheService miyoushe)
{
    private const string ListPath = "character/list";
    private const string DetailPath = "character/detail";

    /// <summary>每个角色的详情有几十 KB，角色多时分批查询，避免超时。</summary>
    internal const int BatchSize = 40;

    /// <summary>上次查询到的角色，不联网。</summary>
    public CharacterBox? Load(GameRole role) => miyoushe.LoadCharacters(role);

    /// <summary>全部取回后才保存，中途失败时保留上次的结果。</summary>
    /// <param name="captcha">上次查询要求的验证的结果。</param>
    public async Task<CharacterBox> SyncAsync(GameRole role, CaptchaResult? captcha = null, CancellationToken ct = default)
    {
        var session = miyoushe.SessionOf(role);
        (string Path, string Challenge)? passed = captcha is null ? null
            : await miyoushe.VerifyRecordCaptchaAsync(role, RecordGroup.Character, captcha, ct).ConfigureAwait(false);

        var ids = (await QueryAsync<ListData>(ListPath, []).ConfigureAwait(false)).List?.Select(x => x.Id).ToList() ?? [];
        var characters = new List<Character>();
        foreach (var batch in ids.Chunk(BatchSize))
        {
            var body = new JsonObject { ["character_ids"] = new JsonArray([.. batch.Select(x => (JsonNode)x)]) };
            characters.AddRange(ToCharacters(await QueryAsync<DetailData>(DetailPath, body).ConfigureAwait(false)));
        }
        if (characters.Count < ids.Count)
            throw Unrecognized();
        var box = new CharacterBox(DateTimeOffset.Now, characters);
        miyoushe.SaveCharacters(session, box);
        return box;

        async Task<T> QueryAsync<T>(string path, JsonObject body)
        {
            var json = await miyoushe.GetRecordAsync(role, RecordGroup.Character, path, "", passed, ct, body).ConfigureAwait(false);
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

    private static ApiException Unrecognized() => new(ApiException.Network, "无法识别官方返回的角色，接口可能已经变化。");

    // ---- 官方格式 ----
    private sealed record ListItem(int Id);

    private sealed record ListData(List<ListItem>? List);

    private sealed record DetailData(List<Detail>? List, Dictionary<string, PropertyInfo>? PropertyMap);

    private sealed record PropertyInfo(string? Name);

    private sealed record Detail(BaseData? Base, WeaponData? Weapon, List<RelicData>? Relics, List<ConstellationData>? Constellations, List<SkillData>? Skills,
        List<Property>? BaseProperties, List<Property>? ExtraProperties, List<Property>? ElementProperties);

    private sealed record BaseData(int Id, string? Name, string? Icon, string? Element, int Rarity, int Level, int Fetter, int ActivedConstellationNum);

    private sealed record WeaponData(int Id, string? Name, string? Icon, int Rarity, int Level, int AffixLevel, Property? MainProperty, Property? SubProperty);

    private sealed record Property(int PropertyType, string? Base, string? Add, string? Final);

    private sealed record ConstellationData(bool IsActived);

    private sealed record SkillData(int SkillId, int SkillType, string? Name, int Level);

    private sealed record RelicData(int Id, string? Name, string? Icon, int Pos, string? PosName, int Rarity, int Level, SetData? Set,
        RelicProperty? MainProperty, List<RelicProperty>? SubPropertyList);

    private sealed record SetData(string? Name, List<AffixData>? Affixes);

    private sealed record AffixData(int ActivationNumber);

    private sealed record RelicProperty(int PropertyType, string? Value);

    private static IEnumerable<Character> ToCharacters(DetailData data)
    {
        // 属性只给出编号，名称在对照表里；其中“暴击率”等带有不换行空格
        string NameOf(int type) => (data.PropertyMap?.GetValueOrDefault($"{type}")?.Name ?? "").Replace('\u00A0', ' ').Trim();
        CharacterStat ToStat(Property x) => new(NameOf(x.PropertyType), x.Final ?? "", x.Base ?? "", x.Add ?? "");
        CharacterStat ToRelicStat(RelicProperty x) => new(NameOf(x.PropertyType), x.Value ?? "");

        foreach (var x in data.List ?? [])
        {
            if (x.Base is not { } info)
                continue;
            yield return new Character(info.Id, info.Name ?? "", info.Icon ?? "", info.Element ?? "", info.Rarity, info.Level, info.Fetter,
                x.Constellations?.Count(c => c.IsActived) ?? info.ActivedConstellationNum,
                x.Weapon is not { } weapon ? null : new CharacterWeapon(weapon.Id, weapon.Name ?? "", weapon.Icon ?? "", weapon.Rarity, weapon.Level, weapon.AffixLevel,
                    [.. new[] { weapon.MainProperty, weapon.SubProperty }.OfType<Property>().Select(ToStat)]),
                [.. (x.Skills ?? []).Where(s => s.SkillType == 1).Select(s => new CharacterSkill(s.SkillId, s.Name ?? "", s.Level))],
                [.. (x.Relics ?? []).OrderBy(r => r.Pos).Select(r => new Relic(r.Id, r.Name ?? "", r.Icon ?? "", r.Pos, r.PosName ?? "", r.Rarity, r.Level,
                    r.Set?.Name ?? "", [.. (r.Set?.Affixes ?? []).Select(a => a.ActivationNumber)],
                    r.MainProperty is null ? null : ToRelicStat(r.MainProperty), [.. (r.SubPropertyList ?? []).Select(ToRelicStat)]))],
                [.. (x.BaseProperties ?? []).Concat(x.ExtraProperties ?? []).Concat(x.ElementProperties ?? [])
                    .DistinctBy(p => p.PropertyType).Where(p => p.Final?.Any(c => c is >= '1' and <= '9') == true).Select(ToStat)]);
        }
    }
}
