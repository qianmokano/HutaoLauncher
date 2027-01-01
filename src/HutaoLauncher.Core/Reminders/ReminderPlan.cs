using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Records;

namespace HutaoLauncher.Core.Reminders;

/// <param name="Id">用作通知的标签，同一角色的同类提醒只保留一条。</param>
public sealed record Reminder(string Id, string Title, string Text, DateTimeOffset At);

/// <param name="ResinAt">树脂达到这个数量时提醒，超过上限时按上限算。</param>
public sealed record ReminderOptions(bool Resin, int ResinAt, bool Expedition, bool HomeCoin = false, bool Transformer = false, bool Battle = false)
{
    public bool IsEnabled => NeedsNote || Battle;

    /// <summary>有提醒要用到便笺。</summary>
    public bool NeedsNote => Resin || Expedition || HomeCoin || Transformer;
}

/// <summary>根据上次查询的便笺和战绩推算提醒时间，不联网。</summary>
public static class ReminderPlan
{
    /// <summary>按时间排序；已经过去的不包含在内。</summary>
    public static List<Reminder> Build(IEnumerable<(GameRole Role, DailyNote Note)> notes, ReminderOptions options, DateTimeOffset now,
        IEnumerable<(GameRole Role, BattleStatusList Status)>? battles = null)
    {
        var reminders = new List<Reminder>();
        foreach (var (role, note) in notes)
        {
            if (options.Resin && note.MaxResin > 0)
            {
                var target = Math.Min(options.ResinAt, note.MaxResin);
                reminders.Add(new Reminder($"resin-{role.Uid}", $"树脂已到 {target}",
                    target >= note.MaxResin ? $"{role.Nickname}的树脂已回满" : $"{role.Nickname}的树脂将在 {note.ResinFullAt.LocalDateTime:HH:mm} 回满",
                    note.ReachesResinAt(target)));
            }
            if (options.Expedition && note.Expeditions is { Count: > 0 } expeditions)
                reminders.Add(new Reminder($"expedition-{role.Uid}", "探索派遣已完成",
                    $"{role.Nickname}的 {expeditions.Count} 个派遣全部完成", note.FetchedAt.AddSeconds(expeditions.Max(x => x.RemainedTime))));
            if (options.HomeCoin && note.MaxHomeCoin > 0 && note.CurrentHomeCoin < note.MaxHomeCoin)
                reminders.Add(new Reminder($"home-coin-{role.Uid}", "洞天宝钱已存满",
                    $"{role.Nickname}的洞天宝钱已达到上限 {note.MaxHomeCoin}", note.FetchedAt.AddSeconds(note.HomeCoinRecoveryTime)));
            if (options.Transformer && note.Transformer is { Obtained: true, RecoveryTime: { Reached: false } time })
                reminders.Add(new Reminder($"transformer-{role.Uid}", "参量质变仪可以使用了",
                    $"{role.Nickname}的参量质变仪已冷却完成", note.FetchedAt + LatestReady(time)));
        }
        foreach (var (role, status) in options.Battle ? battles ?? [] : [])
        {
            foreach (var x in status.Items.Where(x => !x.IsDone && x.Start <= now))
                reminders.AddRange(x.RemindAt.Select((at, i) => new Reminder($"battle-{x.Kind}-{i}-{role.Uid}", TitleOf(x),
                    $"{role.Nickname}的这一期在 {x.End.LocalDateTime:M 月 d 日 HH:mm} 结束（{status.FetchedAt.LocalDateTime:M 月 d 日}查询）", at)));
        }
        return [.. reminders.Where(x => x.At > now).OrderBy(x => x.At)];
    }

    private static string TitleOf(BattleStatus x) => x.Kind switch
    {
        BattleKind.Abyss when x.IsPlayed => $"深境螺旋还没有满星（{x.Stars} 星）",
        BattleKind.Abyss => "深境螺旋还没有挑战",
        BattleKind.Theater => "幻想真境剧诗还没有挑战",
        _ => "幽境危战还没有挑战",
    };

    /// <summary>官方通常只给出最大的一个单位，例如“6 天”，零头不确定。按最晚的可能推算，宁可晚一些也不提前误报。</summary>
    private static TimeSpan LatestReady(TransformerTime x)
        => new TimeSpan(x.Day, x.Hour, x.Minute, x.Second) + x switch
        {
            { Second: > 0 } => TimeSpan.Zero,
            { Minute: > 0 } => TimeSpan.FromMinutes(1),
            { Hour: > 0 } => TimeSpan.FromHours(1),
            { Day: > 0 } => TimeSpan.FromDays(1),
            _ => TimeSpan.FromMinutes(1),
        };
}
