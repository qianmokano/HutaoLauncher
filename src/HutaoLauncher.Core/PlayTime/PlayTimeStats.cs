using System.Globalization;

namespace HutaoLauncher.Core.PlayTime;

public sealed record PlayDay(DateOnly Date, TimeSpan Duration);

/// <param name="Daily">最近 30 天，从早到晚，没有游戏的日期为 0。</param>
public sealed record PlaySummary(TimeSpan Today, TimeSpan Last7Days, TimeSpan Last30Days, TimeSpan Total, IReadOnlyList<PlayDay> Daily);

/// <summary>一次启动。睡眠或开关记录后会分成几段保存，这里合在一起，时长不含中断的时间。</summary>
public sealed record PlayLaunch(DateTimeOffset Start, TimeSpan Duration);

/// <param name="Sessions">启动次数。</param>
/// <param name="AverageDay">玩过的日子里平均每天的时长。</param>
/// <param name="LongestSession">没有记录时为 null，下同。</param>
public sealed record PlayRecords(TimeSpan Total, int Sessions, int PlayedDays, TimeSpan AverageDay, PlayStreak? LongestStreak,
    PlayLaunch? LongestSession, PlayDay? LongestDay, PlayLaunch? Last);

/// <summary>连续每天都玩的一段日期，包含首尾。</summary>
public sealed record PlayStreak(DateOnly Start, DateOnly End)
{
    public int Days => End.DayNumber - Start.DayNumber + 1;
}

public enum PlayRange { Days15, Weeks12, Months12 }

/// <summary>柱状图的一根，日期包含首尾。</summary>
public sealed record PlayBucket(DateOnly Start, DateOnly End, TimeSpan Duration);

public static class PlayTimeStats
{
    public const int ChartDays = 30;

    public static PlaySummary Summarize(IEnumerable<PlaySession> sessions, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var byDay = ByDay(sessions, zone);
        var today = DateOf(now, zone);
        var daily = Enumerable.Range(0, ChartDays)
            .Select(x => today.AddDays(x - ChartDays + 1))
            .Select(x => new PlayDay(x, byDay.GetValueOrDefault(x)))
            .ToList();
        return new PlaySummary(daily[^1].Duration, Sum(daily.TakeLast(7)), Sum(daily), Sum(byDay.Values), daily);
    }

    /// <summary>每天的时长，只包含玩过的日期。重叠的会话只算一次，跨零点的会话按本地日期拆开。</summary>
    public static SortedDictionary<DateOnly, TimeSpan> ByDay(IEnumerable<PlaySession> sessions, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var byDay = new SortedDictionary<DateOnly, TimeSpan>();
        foreach (var (start, end) in Merge(sessions))
        {
            for (var from = start; from < end;)
            {
                var day = DateOf(from, zone);
                var midnight = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
                var next = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
                var to = next < end ? next : end;
                byDay[day] = byDay.GetValueOrDefault(day) + (to - from);
                from = to;
            }
        }
        return byDay;
    }

    public static PlayRecords Records(IReadOnlyCollection<PlaySession> sessions, SortedDictionary<DateOnly, TimeSpan> byDay)
    {
        var total = Sum(byDay.Values);
        var launches = Launches(sessions);
        PlayStreak? longest = null, current = null;
        foreach (var day in byDay.Keys)
        {
            current = current is not null && current.End.AddDays(1) == day ? current with { End = day } : new PlayStreak(day, day);
            if (longest is null || current.Days > longest.Days)
                longest = current;
        }
        return new PlayRecords(total, launches.Count, byDay.Count, byDay.Count == 0 ? TimeSpan.Zero : total / byDay.Count, longest,
            launches.MaxBy(x => x.Duration),
            byDay.Count == 0 ? null : byDay.Select(x => new PlayDay(x.Key, x.Value)).MaxBy(x => x.Duration),
            launches.MaxBy(x => x.Start));
    }

    /// <summary>最近一段时间按天、周（周一开始）或月分组，从早到晚，最后一组包含今天。</summary>
    public static List<PlayBucket> Group(SortedDictionary<DateOnly, TimeSpan> byDay, PlayRange range, DateOnly today)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateOnly(today.Year, today.Month, 1);
        var periods = range switch
        {
            PlayRange.Days15 => Enumerable.Range(-14, 15).Select(x => (Start: today.AddDays(x), End: today.AddDays(x))),
            PlayRange.Weeks12 => Enumerable.Range(-11, 12).Select(x => (Start: monday.AddDays(7 * x), End: monday.AddDays(7 * x + 6))),
            _ => Enumerable.Range(-11, 12).Select(x => (Start: month.AddMonths(x), End: month.AddMonths(x + 1).AddDays(-1))),
        };
        return [.. periods.Select(p => new PlayBucket(p.Start, p.End, Sum(byDay.Where(x => x.Key >= p.Start && x.Key <= p.End).Select(x => x.Value))))];
    }

    public static DateOnly DateOf(DateTimeOffset time, TimeZoneInfo? zone = null)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, zone ?? TimeZoneInfo.Local).DateTime);

    public static string Format(TimeSpan time) => time.TotalMinutes < 1
        ? time > TimeSpan.Zero ? "不到 1 分钟" : "0 分钟"
        : time.TotalHours < 1 ? $"{time.Minutes} 分钟"
        : time.Minutes == 0 ? $"{(int)time.TotalHours} 小时"
        : $"{(int)time.TotalHours} 小时 {time.Minutes} 分钟";

    /// <summary>用于大号数字显示，例如 ("1.2", "小时")。</summary>
    public static (string Value, string Unit) Short(TimeSpan time) => time.TotalHours < 1
        ? ($"{(int)time.TotalMinutes}", "分钟")
        : (time.TotalHours < 100 ? time.TotalHours.ToString("0.#", CultureInfo.InvariantCulture) : $"{(int)time.TotalHours}", "小时");

    /// <summary>图表纵轴的上限，单位小时。</summary>
    public static int AxisHours(IEnumerable<TimeSpan> values)
    {
        var max = values.Max().TotalHours;
        return new[] { 1, 2, 4, 6, 8, 12, 16, 20, 30, 40, 60, 80, 120, 160, 200, 300, 400 }.FirstOrDefault(x => x >= max, 800);
    }

    private static TimeSpan Sum(IEnumerable<PlayDay> days) => Sum(days.Select(x => x.Duration));

    private static TimeSpan Sum(IEnumerable<TimeSpan> values) => new(values.Sum(x => x.Ticks));

    /// <summary>同一个客户端相邻、进程编号也相同的记录算作同一次启动。编号为 0 的是来源没有提供，不合并。</summary>
    private static List<PlayLaunch> Launches(IEnumerable<PlaySession> sessions)
    {
        var launches = new List<PlayLaunch>();
        foreach (var client in sessions.GroupBy(x => x.Biz))
        {
            var (pid, end) = (0, default(DateTimeOffset));
            foreach (var x in client.OrderBy(x => x.Start))
            {
                if (x.ProcessId <= 0 || x.ProcessId != pid)
                {
                    launches.Add(new PlayLaunch(x.Start, x.Duration));
                    (pid, end) = (x.ProcessId, x.End);
                    continue;
                }
                // 校正过系统时间的两段可能重叠，只算一次
                var from = x.Start > end ? x.Start : end;
                if (x.End <= from)
                    continue;
                launches[^1] = launches[^1] with { Duration = launches[^1].Duration + (x.End - from) };
                end = x.End;
            }
        }
        return launches;
    }

    /// <summary>合并重叠的区间，避免同一段时间计算两次。</summary>
    private static List<(DateTimeOffset Start, DateTimeOffset End)> Merge(IEnumerable<PlaySession> sessions)
    {
        var merged = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach (var x in sessions.Where(x => x.End > x.Start).OrderBy(x => x.Start))
        {
            if (merged.Count > 0 && x.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, x.End > merged[^1].End ? x.End : merged[^1].End);
            else
                merged.Add((x.Start, x.End));
        }
        return merged;
    }
}
