using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.PlayTime;

/// <summary>一次游戏会话。<paramref name="Biz"/> 取值见 <see cref="GameInstall.GameBiz"/>。</summary>
public sealed record PlaySession(string Biz, int ProcessId, DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Duration => End - Start;

    internal bool Overlaps(PlaySession other) => Start < other.End && other.Start < End;
}

public sealed record ImportResult(int Imported, int Skipped);

public sealed class PlayTimeStore(Database database)
{
    private const string Own = "local";

    /// <summary>
    /// 保存会话的最新状态。开始时间是游戏进程的创建时间，启动器重开后再次附加会更新同一条记录。
    /// </summary>
    public void Save(PlaySession session)
    {
        using var connection = database.Open();
        connection.Execute("""
            INSERT INTO play_session (biz, pid, start_ms, end_ms, source) VALUES ($biz, $pid, $start, $end, $source)
            ON CONFLICT DO UPDATE SET end_ms = MAX(end_ms, excluded.end_ms), source = excluded.source
            """, Parameters(session, Own));
    }

    /// <summary>这个进程最近一段记录的开始时间。睡眠后会另开一段，重开启动器时要接着最后一段。</summary>
    /// <param name="since">进程的创建时间，更早的属于用过同一编号的其他进程。</param>
    public DateTimeOffset? FindLastStart(string biz, int pid, DateTimeOffset since)
    {
        using var connection = database.Open();
        var start = connection.Query("SELECT MAX(start_ms) FROM play_session WHERE biz = $biz AND pid = $pid AND start_ms >= $since",
            x => x.IsDBNull(0) ? (long?)null : x.GetInt64(0), ("$biz", biz), ("$pid", pid), ("$since", since.ToUnixTimeMilliseconds()))[0];
        return start is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
    }

    /// <summary>全部会话，最近的在前。</summary>
    public List<PlaySession> Load()
    {
        using var connection = database.Open();
        return connection.Query("SELECT biz, pid, start_ms, end_ms FROM play_session ORDER BY start_ms DESC",
            x => new PlaySession(x.GetString(0), x.GetInt32(1),
                DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(2)), DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(3))));
    }

    /// <summary>导入其他工具的记录。与已有会话重叠的跳过，因此可以重复导入。</summary>
    public ImportResult Import(IEnumerable<PlaySession> sessions, string source)
    {
        var existing = Load().ToLookup(x => IsGlobal(x.Biz));
        int imported = 0, skipped = 0;
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var session in sessions)
        {
            // Starward 把 B 服记为国服，所以这两个区服要一起比较
            if (session.End <= session.Start || existing[IsGlobal(session.Biz)].Any(session.Overlaps))
                skipped++;
            else if (connection.Execute("""
                INSERT OR IGNORE INTO play_session (biz, pid, start_ms, end_ms, source) VALUES ($biz, $pid, $start, $end, $source)
                """, Parameters(session, source)) > 0)
                imported++;
            else
                skipped++;
        }
        transaction.Commit();
        return new ImportResult(imported, skipped);
    }

    private static bool IsGlobal(string biz) => biz == GameInstall.BizOf(GameRegion.Global);

    private static (string, object?)[] Parameters(PlaySession x, string source) =>
    [
        ("$biz", x.Biz), ("$pid", x.ProcessId), ("$source", source),
        ("$start", x.Start.ToUnixTimeMilliseconds()), ("$end", x.End.ToUnixTimeMilliseconds()),
    ];
}
