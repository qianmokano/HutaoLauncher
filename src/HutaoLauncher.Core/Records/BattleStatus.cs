using HutaoLauncher.Core.Gacha;

namespace HutaoLauncher.Core.Records;

/// <summary>一期挑战的完成情况，用于提醒。没有挑战过的也会保存。</summary>
/// <param name="Stars">深境螺旋获得的渊星，其他为 0。</param>
public sealed record BattleStatus(BattleKind Kind, DateTimeOffset Start, DateTimeOffset End, bool IsPlayed, int Stars = 0)
{
    private const int MaxStars = 36;

    public bool IsDone => Kind == BattleKind.Abyss ? Stars >= MaxStars : IsPlayed;

    /// <summary>每期在凌晨 4 点结束，在结束前倒数第三天和最后一天的 20 点提醒。</summary>
    public IReadOnlyList<DateTimeOffset> RemindAt => [End.AddHours(-56), End.AddHours(-8)];

    /// <summary>临近结束又没有完成，需要查询最新的情况，避免完成后仍然提醒。</summary>
    internal bool NeedsUpdateAt(DateTimeOffset now) => !IsDone && now >= RemindAt[0].AddDays(-1) && now < End;
}

/// <param name="FetchedAt">查询的时间，之后的挑战不包含在内。</param>
public sealed record BattleStatusList(DateTimeOffset FetchedAt, List<BattleStatus> Items);

public static class BattleSchedule
{
    /// <summary>
    /// 最近一次换期的时间：幻想真境剧诗是每月 1 日，深境螺旋是 16 日，都在服务器的凌晨 4 点。
    /// 官方能查到上一期，所以每次换期后查询一次就能存下完整的历史。幽境危战每期有几周，也在这两次里存下。
    /// </summary>
    internal static DateTimeOffset LastReset(DateTimeOffset now, string uid)
    {
        var zone = TimeSpan.FromHours(GachaTime.ZoneOf(uid));
        var date = now.ToOffset(zone).AddHours(-4);
        return new DateTimeOffset(date.Year, date.Month, date.Day >= 16 ? 16 : 1, 4, 0, 0, zone);
    }
}
