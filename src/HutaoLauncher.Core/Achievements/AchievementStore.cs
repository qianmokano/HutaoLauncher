using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Achievements;

public enum AchievementStatus { Invalid, Unfinished, Finished, RewardTaken }

/// <param name="Timestamp">达成的时间，UNIX 秒；不知道时为 <see cref="UnknownTime"/>。</param>
public sealed record AchievementRecord(int Id, int Current, AchievementStatus Status, long Timestamp)
{
    /// <summary>UIAF 标准规定的“不知道时间”。</summary>
    public const long UnknownTime = 253402271999;

    public bool IsFinished => Status is AchievementStatus.Finished or AchievementStatus.RewardTaken;

    public DateTimeOffset? FinishedAt => IsFinished && Timestamp is > 0 and < UnknownTime ? DateTimeOffset.FromUnixTimeSeconds(Timestamp) : null;
}

/// <summary>成就的完成情况，按 UID 分开保存。退出账号后保留，和祈愿记录一样。</summary>
public sealed class AchievementStore(Database database)
{
    public List<string> LoadUids()
    {
        using var connection = database.Open();
        return connection.Query("SELECT DISTINCT uid FROM achievement ORDER BY uid", x => x.GetString(0));
    }

    public Dictionary<int, AchievementRecord> Load(string uid)
    {
        using var connection = database.Open();
        return connection.Query("SELECT id, current, status, timestamp FROM achievement WHERE uid = $uid",
            x => new AchievementRecord(x.GetInt32(0), x.GetInt32(1), (AchievementStatus)x.GetInt32(2), x.GetInt64(3)), ("$uid", uid)).ToDictionary(x => x.Id);
    }

    /// <summary>合并导入的内容。已经达成的不会变回未达成；没有收录的成就也保存，以后更新成就列表时就能显示。</summary>
    /// <returns>新达成的数量。</returns>
    public int Import(string uid, IEnumerable<AchievementRecord> records)
    {
        var saved = Load(uid);
        var changed = new Dictionary<int, AchievementRecord>();
        var added = 0;
        foreach (var x in records)
        {
            var old = changed.GetValueOrDefault(x.Id) ?? saved.GetValueOrDefault(x.Id);
            if (x.IsFinished && old is not { IsFinished: true })
                added++;
            changed[x.Id] = old is null ? x : x with
            {
                Current = Math.Max(old.Current, x.Current),
                Status = old.Status > x.Status ? old.Status : x.Status,
                Timestamp = old.FinishedAt is not null || !x.IsFinished ? old.Timestamp : x.Timestamp,
            };
        }
        Save(uid, changed.Values, []);
        return added;
    }

    /// <summary>手动修改一个阶段。达成后面的阶段时，前面的一定也达成了；反过来也一样。</summary>
    public void Mark(string uid, Achievement achievement, AchievementStage stage, bool finished, DateTimeOffset now)
    {
        var index = achievement.Stages.IndexOf(stage);
        if (!finished)
        {
            Save(uid, [], achievement.Stages.Skip(index).Select(x => x.Id));
            return;
        }
        var saved = Load(uid);
        // 前面的阶段不知道是什么时候达成的
        Save(uid, achievement.Stages.Take(index + 1).Where(x => saved.GetValueOrDefault(x.Id) is not { IsFinished: true })
            .Select(x => new AchievementRecord(x.Id, x.Target, AchievementStatus.RewardTaken, x == stage ? now.ToUnixTimeSeconds() : AchievementRecord.UnknownTime)), []);
    }

    private void Save(string uid, IEnumerable<AchievementRecord> records, IEnumerable<int> deleted)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var x in records)
            connection.Execute("INSERT OR REPLACE INTO achievement (uid, id, current, status, timestamp) VALUES ($uid, $id, $current, $status, $time)",
                ("$uid", uid), ("$id", x.Id), ("$current", x.Current), ("$status", (int)x.Status), ("$time", x.Timestamp));
        foreach (var id in deleted)
            connection.Execute("DELETE FROM achievement WHERE uid = $uid AND id = $id", ("$uid", uid), ("$id", id));
        transaction.Commit();
    }
}
