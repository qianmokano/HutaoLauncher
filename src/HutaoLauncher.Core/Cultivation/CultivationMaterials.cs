using HutaoLauncher.Core.Gacha;

namespace HutaoLauncher.Core.Cultivation;

/// <summary>按去哪里获取给材料分组。</summary>
public static class CultivationMaterials
{
    /// <summary>服务器当天是周几，1 是周一，7 是周日；凌晨 4 点换日。</summary>
    public static int DayOf(string uid, DateTimeOffset now)
        => ((int)now.ToOffset(TimeSpan.FromHours(GachaTime.ZoneOf(uid))).AddHours(-4).DayOfWeek + 6) % 7 + 1;

    /// <summary>今天开放、还缺材料的秘境。目标或练度变化后还没有重新计算时返回空列表，避免显示旧的材料。</summary>
    /// <param name="day"><see cref="DayOf"/> 的结果。</param>
    public static List<MaterialPlace> Today(CultivationData data, IReadOnlyList<CultivationPlan> plans, int day)
        => data.Result is { } result && CultivationService.IsCurrent(data, plans)
            ? Group(result, day).FirstOrDefault(x => x.Kind == MaterialGroupKind.Today)?.Places ?? [] : [];

    /// <summary>没有材料的组不返回。</summary>
    /// <param name="day"><see cref="DayOf"/> 的结果。</param>
    public static List<MaterialGroup> Group(CultivationResult result, int day)
    {
        var groups = result.Materials.ToLookup(x => x switch
        {
            _ when result.HasBag && x.Lack <= 0 => MaterialGroupKind.Enough,
            { Source: MaterialSource.Domain, Days.Count: > 0 } => x.Days.Contains(day) ? MaterialGroupKind.Today : MaterialGroupKind.OtherDomains,
            { Source: MaterialSource.WeeklyBoss } => MaterialGroupKind.WeeklyBoss,
            { Source: MaterialSource.Enemy } => MaterialGroupKind.Enemy,
            _ => MaterialGroupKind.Other,
        });
        return [.. Enum.GetValues<MaterialGroupKind>().Where(groups.Contains).Select(kind => new MaterialGroup(kind,
            [.. groups[kind].GroupBy(x => kind is MaterialGroupKind.Today or MaterialGroupKind.OtherDomains or MaterialGroupKind.WeeklyBoss
                    // 同一个秘境不同日子掉落的材料不同，要分开
                    ? $"{x.Place}|{string.Join(',', x.Days)}" : "")
                .Select(x => new MaterialPlace(x.Key.Length == 0 ? "" : x.First().Place, x.Key.Length == 0 ? [] : x.First().Days,
                    [.. x.SelectMany(m => m.AvatarIds).Distinct()], [.. x.OrderByDescending(m => m.Rarity).ThenBy(m => m.Id)]))]))];
    }
}
