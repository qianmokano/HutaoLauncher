namespace HutaoLauncher.Core.Gacha;

/// <param name="Pulls">从上一个五星之后算起的抽数。</param>
/// <param name="IsLowerBound">更早的记录缺失，实际抽数可能更多。</param>
public sealed record GachaFiveStar(string Name, string Time, int Pulls, bool IsLowerBound);

/// <param name="Pity">距离上一个五星的抽数。</param>
/// <param name="FiveStars">从新到旧。</param>
/// <param name="Average">平均每个五星的抽数，只统计抽数完整的五星；没有时为 null。</param>
public sealed record GachaPoolStats(int Pool, int Total, int Pity, bool PityIsLowerBound, IReadOnlyList<GachaFiveStar> FiveStars, double? Average);

public static class GachaStats
{
    public static List<GachaPoolStats> Analyze(IEnumerable<GachaItem> items)
    {
        var pools = items.ToLookup(x => x.Pool);
        return [.. GachaPools.All.Where(pools.Contains).Select(x => Analyze(x, pools[x]))];
    }

    private static GachaPoolStats Analyze(int pool, IEnumerable<GachaItem> items)
    {
        // 官方只提供一段时间内的记录，最早一个五星之前可能还有查不到的抽数；新手祈愿总数很少，不会缺
        var truncated = pool != GachaPools.Beginner;
        var fives = new List<GachaFiveStar>();
        int total = 0, pity = 0;
        foreach (var item in items.OrderBy(x => x.Id))
        {
            total++;
            pity++;
            if (item.Rank != 5)
                continue;
            fives.Add(new GachaFiveStar(item.Name, item.Time, pity, truncated && fives.Count == 0));
            pity = 0;
        }
        var complete = fives.Where(x => !x.IsLowerBound).ToList();
        var pityIsLowerBound = truncated && fives.Count == 0;
        fives.Reverse();
        return new GachaPoolStats(pool, total, pity, pityIsLowerBound, fives, complete.Count == 0 ? null : complete.Average(x => x.Pulls));
    }
}
