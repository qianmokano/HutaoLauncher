namespace HutaoLauncher.Core.Gacha;

/// <param name="Pulls">从上一个同星级物品之后算起的抽数。</param>
/// <param name="IsLowerBound">更早的记录缺失，实际抽数可能更多。</param>
/// <param name="IsUp">是不是当期 UP，只判断角色活动祈愿的五星，其他为 null。</param>
public sealed record GachaPull(string ItemId, string Name, string Time, int Pulls, bool IsLowerBound, bool? IsUp = null);

/// <param name="Pity">距离上一个五星的抽数。</param>
/// <param name="FiveStars">从新到旧，四星相同。</param>
/// <param name="Average">平均每个五星的抽数，只统计抽数完整的五星；没有时为 null。</param>
/// <param name="UpAverage">平均每个 UP 五星的抽数，包含中间没抽中 UP 的五星；不适用或没有时为 null。</param>
/// <param name="FourStarPity">距离上一个四星的抽数。</param>
/// <param name="IsGuaranteed">下一个五星是否必为 UP（大保底）；不适用或无法判断时为 null。</param>
/// <param name="Wins">小保底抽中 UP 的次数，包含触发“捕获明光”的，祈愿记录里无法区分。</param>
/// <param name="Chances">小保底的总次数；不能确定当时是不是大保底的五星不计入。</param>
/// <param name="FirstTime">最早一抽的时间，服务器当地时间。</param>
public sealed record GachaPoolStats(int Pool, int Total, int Pity, bool PityIsLowerBound, IReadOnlyList<GachaPull> FiveStars,
    IReadOnlyList<GachaPull> FourStars, double? Average, double? UpAverage, int FourStarPity, bool? IsGuaranteed, int Wins, int Chances,
    string FirstTime, string LastTime)
{
    public int ThreeStarCount => Total - FiveStars.Count - FourStars.Count;
}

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
        var ordered = items.OrderBy(x => x.Id).ToList();
        var (fives, pity) = Collect(ordered, 5, truncated);
        var (fours, fourPity) = Collect(ordered, 4, truncated);
        var complete = fives.Where(x => !x.IsLowerBound).ToList();
        var (guaranteed, wins, chances) = CountChances(fives);
        return new GachaPoolStats(pool, ordered.Count, pity, truncated && fives.Count == 0, fives, fours,
            complete.Count == 0 ? null : complete.Average(x => x.Pulls), AverageUp(fives), fourPity,
            guaranteed, wins, chances, ordered[0].Time, ordered[^1].Time);
    }

    /// <param name="pulls">从新到旧。</param>
    private static (bool? IsGuaranteed, int Wins, int Chances) CountChances(List<GachaPull> pulls)
    {
        // 最早一个五星之前的记录可能缺失，不知道当时是不是大保底
        bool? guaranteed = null;
        int wins = 0, chances = 0;
        foreach (var x in pulls.AsEnumerable().Reverse())
        {
            if (guaranteed == false && x.IsUp is { } up)
            {
                chances++;
                if (up)
                    wins++;
            }
            guaranteed = !x.IsUp;
        }
        return (guaranteed, wins, chances);
    }

    /// <param name="pulls">从新到旧。</param>
    private static double? AverageUp(List<GachaPull> pulls)
    {
        var costs = new List<int>();
        // 两个已知 UP 之间的抽数才完整。中途有未知五星时，从下一个 UP 重新计数。
        int? cost = null;
        foreach (var x in pulls.AsEnumerable().Reverse())
        {
            if (x.IsUp is null)
            {
                cost = null;
                continue;
            }
            cost += x.Pulls;
            if (x.IsUp != true)
                continue;
            if (cost is { } complete)
                costs.Add(complete);
            cost = 0;
        }
        return costs.Count == 0 ? null : costs.Average();
    }

    private static (List<GachaPull> Pulls, int Pity) Collect(List<GachaItem> items, int rank, bool truncated)
    {
        var pulls = new List<GachaPull>();
        var pity = 0;
        foreach (var item in items)
        {
            pity++;
            if (item.Rank != rank)
                continue;
            pulls.Add(new GachaPull(item.ItemId, item.Name, item.Time, pity, truncated && pulls.Count == 0, rank == 5 ? GachaUp.IsUp(item) : null));
            pity = 0;
        }
        pulls.Reverse();
        return (pulls, pity);
    }
}
