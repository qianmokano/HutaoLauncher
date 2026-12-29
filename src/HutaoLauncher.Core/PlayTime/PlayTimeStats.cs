using System.Globalization;

namespace HutaoLauncher.Core.PlayTime;

public sealed record PlayDay(DateOnly Date, TimeSpan Duration);

/// <param name="Daily">最近 30 天，从早到晚，没有游戏的日期为 0。</param>
public sealed record PlaySummary(TimeSpan Today, TimeSpan Last7Days, TimeSpan Last30Days, TimeSpan Total, IReadOnlyList<PlayDay> Daily);

public static class PlayTimeStats
{
    public const int ChartDays = 30;

    public static PlaySummary Summarize(IEnumerable<PlaySession> sessions, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var byDay = new Dictionary<DateOnly, TimeSpan>();
        var total = TimeSpan.Zero;
        foreach (var (start, end) in Merge(sessions))
        {
            total += end - start;
            // 跨零点的会话按本地日期拆开
            for (var from = start; from < end;)
            {
                var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).DateTime);
                var midnight = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
                var next = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
                var to = next < end ? next : end;
                byDay[day] = byDay.GetValueOrDefault(day) + (to - from);
                from = to;
            }
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var daily = Enumerable.Range(0, ChartDays)
            .Select(x => today.AddDays(x - ChartDays + 1))
            .Select(x => new PlayDay(x, byDay.GetValueOrDefault(x)))
            .ToList();
        return new PlaySummary(daily[^1].Duration, Sum(daily.TakeLast(7)), Sum(daily), total, daily);
    }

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
    public static int AxisHours(IEnumerable<PlayDay> days)
    {
        var max = days.Max(x => x.Duration.TotalHours);
        return new[] { 1, 2, 4, 6, 8, 12, 16 }.FirstOrDefault(x => x >= max, 24);
    }

    private static TimeSpan Sum(IEnumerable<PlayDay> days) => new(days.Sum(x => x.Duration.Ticks));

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
