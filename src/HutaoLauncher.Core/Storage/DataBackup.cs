using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Records;
using Microsoft.Data.Sqlite;

namespace HutaoLauncher.Core.Storage;

/// <param name="Name">显示的名称，例如“祈愿记录”。</param>
public sealed record BackupCount(string Name, int Count);

/// <param name="Updated">本机已有、用备份补全或更新的数量。</param>
public sealed record RestoreCount(string Name, int Added, int Updated);

/// <summary>
/// 备份和恢复记录。备份是只含记录的 SQLite 文件，不含登录凭据和缓存；恢复时与本机的记录合并，可以重复执行。
/// </summary>
public sealed class DataBackup(Database database)
{
    public const string Extension = ".hutaobackup";

    /// <summary>写在备份文件的 application_id 里，用来和其他数据库区分。</summary>
    private const int ApplicationId = 0x48755461; // HuTa

    private static readonly string GlobalBiz = GameInstall.BizOf(GameRegion.Global);

    private const string FinishedStatus = "(2, 3)";
    /// <summary>与 <see cref="Achievements.AchievementRecord.FinishedAt"/> 的判断一致。</summary>
    private const string KnownTime = "BETWEEN 1 AND 253402271998";

    /// <param name="Name">为 null 时不向用户显示。</param>
    /// <param name="Newer">本机（x）和备份（b）都有时，满足条件才更新；为 null 时保留本机的。</param>
    /// <param name="Set">更新哪些列。</param>
    /// <param name="Insert">本机没有时，还要满足的条件。</param>
    private sealed record Part(string Table, string? Name, string[] Keys, string? Newer = null, string Set = "", string Insert = "true");

    /// <summary>新增数据表时，要么加到这里，要么加到 <see cref="Excluded"/>。</summary>
    private static readonly Part[] Parts =
    [
        // 启动器重开后会延长同一条记录。从其他工具导入过的，可能和备份里的是同一次游戏，所以跳过重叠的；
        // 其他工具把 B 服记为国服，所以这两个区服要一起比较
        new("play_session", "游戏时长", ["biz", "start_ms", "pid"],
            "b.end_ms > x.end_ms", "end_ms = b.end_ms",
            $"""
            b.end_ms > b.start_ms AND NOT EXISTS (SELECT 1 FROM main.play_session AS x
                WHERE (x.biz = '{GlobalBiz}') = (b.biz = '{GlobalBiz}') AND x.start_ms < b.end_ms AND b.start_ms < x.end_ms)
            """),
        new("gacha_item", "祈愿记录", ["uid", "id"], "x.item_id = '' AND b.item_id <> ''", "item_id = b.item_id"),
        new("gacha_meta", null, ["item_id"]),
        new("battle_record", "战绩", ["uid", "kind", "schedule_id"],
            "prefer_battle(x.kind, x.json, b.json, b.fetched_ms > x.fetched_ms)", "start_ms = b.start_ms, end_ms = b.end_ms, fetched_ms = b.fetched_ms, json = b.json"),
        new("travel_ledger", "旅行札记", ["uid", "month"], "b.fetched_ms > x.fetched_ms AND keep_income(x.json, b.json)", "fetched_ms = b.fetched_ms, json = b.json"),
        // 已经达成的不会变回未达成，只补上不知道的时间
        new("achievement", "成就", ["uid", "id"],
            $"""
            CASE WHEN x.status NOT IN {FinishedStatus} THEN b.status IN {FinishedStatus} OR b.current > x.current
                ELSE b.status IN {FinishedStatus} AND b.timestamp {KnownTime} AND x.timestamp NOT {KnownTime} END
            """,
            "current = MAX(x.current, b.current), status = MAX(x.status, b.status), timestamp = b.timestamp"),
        new("cultivation_plan", "养成目标", ["uid", "avatar_id"]),
    ];

    /// <summary>登录凭据只有当前 Windows 用户能解开，也不应该离开本机；其他的可以重新获取。</summary>
    private static readonly string[] Excluded = ["account", "game_role", "game_account", "kv"];

    /// <summary>测试用：确认每张表都决定了要不要备份。</summary>
    internal static IEnumerable<string> KnownTables => Parts.Select(x => x.Table).Concat(Excluded);

    /// <summary>写入备份文件，已存在时替换。中途失败时不影响原来的文件。</summary>
    public void Export(string file, DateTimeOffset now)
    {
        if (Path.GetFullPath(file).Equals(Path.GetFullPath(database.FilePath), StringComparison.OrdinalIgnoreCase))
            throw new IOException("不能覆盖启动器正在使用的数据库，请换一个位置。");
        // 先升级表结构，两边的列才一致
        database.Open().Dispose();
        using var folder = new TempFolder();
        var copy = Path.Combine(folder.Path, "data.db");
        // 新建数据库再写入需要的表，而不是复制后删除，这样凭据不会残留在文件里
        using (var connection = new Database(copy).Open())
        {
            connection.Execute("ATTACH DATABASE $path AS source", ("$path", database.FilePath));
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var x in Parts)
                    connection.Execute($"INSERT INTO main.{x.Table} SELECT * FROM source.{x.Table}");
                connection.Execute("CREATE TABLE main.backup_info (created_ms INTEGER NOT NULL)");
                connection.Execute("INSERT INTO main.backup_info VALUES ($now)", ("$now", now.ToUnixTimeMilliseconds()));
                connection.Execute($"PRAGMA main.application_id = {ApplicationId}");
                transaction.Commit();
            }
            connection.Execute("DETACH DATABASE source");
            // 合并 WAL，只留下一个文件
            connection.Execute("PRAGMA journal_mode = DELETE");
        }
        var temp = file + ".tmp";
        try
        {
            File.Copy(copy, temp, overwrite: true);
            File.Move(temp, file, overwrite: true);
        }
        catch
        {
            TempFolder.TryDelete(() => File.Delete(temp));
            throw;
        }
    }

    /// <summary>检查并打开备份，不修改原文件。不是备份或已损坏时抛出 <see cref="InvalidDataException"/>。</summary>
    public static BackupFile Open(string file)
    {
        var folder = new TempFolder();
        try
        {
            var copy = Path.Combine(folder.Path, "data.db");
            File.Copy(file, copy);
            // 只读属性会一起复制过来
            File.SetAttributes(copy, FileAttributes.Normal);
            try
            {
                return Read(copy, folder);
            }
            // 不是数据库，或内容损坏
            catch (SqliteException e)
            {
                throw new InvalidDataException("这不是 HutaoLauncher 的备份，或者文件已损坏。", e);
            }
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    private static BackupFile Read(string copy, TempFolder folder)
    {
        using (var raw = Database.OpenRaw(copy))
        {
            // 视图和触发器不会出现在备份里，有就说明文件被改过
            if (raw.Query("PRAGMA application_id", x => x.GetInt32(0))[0] != ApplicationId
                || raw.Query("PRAGMA quick_check(1)", x => x.GetString(0)) is not ["ok"]
                || raw.Query("SELECT COUNT(*) FROM sqlite_master WHERE type IN ('view', 'trigger')", x => x.GetInt32(0))[0] > 0)
                throw new InvalidDataException("这不是 HutaoLauncher 的备份，或者文件已损坏。");
            var version = Database.Version(raw);
            // 启动器写出的数据库至少是 1
            if (version < 1)
                throw new InvalidDataException("这不是 HutaoLauncher 的备份，或者文件已损坏。");
            if (version > Database.LatestVersion)
                throw new InvalidDataException("这份备份由更新版本的启动器创建，请先升级启动器。");
        }
        // 打开时会把旧版的备份升级到现在的表结构
        using var connection = new Database(copy).Open();
        Validate(connection, folder);
        var created = connection.Query("SELECT created_ms FROM backup_info", x => x.GetInt64(0));
        if (created is not [var time])
            throw new InvalidDataException("这不是 HutaoLauncher 的备份，或者文件已损坏。");
        var counts = Parts.Where(x => x.Name is not null)
            .Select(x => new BackupCount(x.Name!, connection.Query($"SELECT COUNT(*) FROM {x.Table}", r => r.GetInt32(0))[0])).ToList();
        return new BackupFile(folder, copy, DateTimeOffset.FromUnixTimeMilliseconds(time), counts);
    }

    private static void Validate(SqliteConnection connection, TempFolder folder)
    {
        // 恢复按列顺序复制，先对照当前版本的空库，再检查 SQLite 实际存储的类型和值。
        using var schema = new Database(Path.Combine(folder.Path, "schema.db")).Open();
        const string validUid = "length(uid) IN (9, 10) AND uid NOT GLOB '*[^0-9]*'";
        const string uid = validUid + " AND ";
        const string ms = " BETWEEN 0 AND 253402214399999";
        Check("backup_info", $"typeof(created_ms) = 'integer' AND created_ms{ms}");
        foreach (var part in Parts)
        {
            var table = part.Table;
            var columns = schema.Query($"PRAGMA table_info({table})", r => (Name: r.GetString(1), Type: r.GetString(2).ToLowerInvariant()));
            if (!columns.Select(x => x.Name).SequenceEqual(connection.Query($"PRAGMA table_xinfo({table})", r => r.GetString(1))))
                throw new InvalidDataException("备份中的表结构不正确。");
            // 官方的数组里没有 null，显示时会出错；字段的值可以是 null。列名要带上表名，否则指的是 json_tree 自己的隐藏列
            var archive = $"json_valid(json) AND json_type(json) = 'object' AND NOT EXISTS (SELECT 1 FROM json_tree({table}.json) AS j WHERE j.type = 'null' AND typeof(j.key) = 'integer') AND ";
            var types = string.Join(" AND ", columns.Select(x => $"typeof({x.Name}) = '{x.Type}'"));
            // 旧版在系统时间往回调后会写出“结束早于开始”的时长，恢复时会跳过，不能因此拒绝整份备份
            var values = table switch
            {
                "play_session" => $"biz IN ('hk4e_cn','hk4e_global','hk4e_bilibili') AND pid BETWEEN 0 AND 2147483647 AND start_ms{ms} AND end_ms{ms}",
                "gacha_item" => uid + "id > 0 AND gacha_type IN (100,200,301,302,400,500) AND rank BETWEEN 3 AND 5 AND datetime(time,'+0 seconds') = time AND time >= '0001-01-01'",
                "gacha_meta" => "item_id <> '' AND rank BETWEEN 1 AND 5",
                "battle_record" => uid + archive + $"kind IN ('abyss','theater','onslaught') AND schedule_id BETWEEN 0 AND 2147483647 AND start_ms{ms} AND end_ms{ms} AND fetched_ms{ms}",
                "travel_ledger" => uid + archive + $"fetched_ms{ms} AND month >= '0001-01' AND date(month || '-01') = month || '-01'",
                "achievement" => $"(uid = '' OR ({validUid})) AND id BETWEEN 1 AND 2147483647 AND current BETWEEN 0 AND 2147483647 AND status IN (1,2,3) AND timestamp BETWEEN 0 AND 253402271999",
                "cultivation_plan" => uid + $"avatar_id BETWEEN 1 AND 2147483647 AND level BETWEEN 1 AND 100 AND attack BETWEEN 0 AND 15 AND skill BETWEEN 0 AND 15 AND burst BETWEEN 0 AND 15 AND weapon_id BETWEEN 0 AND 2147483647 AND weapon_level BETWEEN 0 AND 100 AND enabled IN (0,1) AND created_ms{ms}",
                _ => throw new InvalidDataException("备份中有无法校验的数据表。"),
            };
            Check(table, $"{types} AND {values}");
        }

        void Check(string table, string valid)
        {
            if (connection.Query($"SELECT 1 FROM {table} WHERE ({valid}) IS NOT TRUE LIMIT 1", _ => true).Count != 0)
                throw new InvalidDataException($"备份中的 {table} 记录无效，没有恢复。");
        }
    }

    /// <summary>在一个事务里与本机的记录合并，失败时全部撤销。</summary>
    public List<RestoreCount> Restore(BackupFile backup)
    {
        using var connection = database.Open();
        connection.CreateFunction<string, string, string, bool, bool>("prefer_battle", BattleRecord.PreferBackup);
        connection.CreateFunction<string, string, bool>("keep_income", (local, incoming) => LedgerMonth.Parse(incoming).CanReplace(LedgerMonth.Parse(local)));
        connection.Execute("ATTACH DATABASE $path AS backup", ("$path", backup.DatabasePath));
        using var transaction = connection.BeginTransaction();
        var counts = new List<RestoreCount>();
        foreach (var x in Parts)
        {
            // 先更新再添加，否则刚添加的也会参与比较
            var updated = x.Newer is null ? 0 : connection.Execute($"""
                UPDATE main.{x.Table} AS x SET {x.Set} FROM backup.{x.Table} AS b
                WHERE {string.Join(" AND ", x.Keys.Select(k => $"x.{k} = b.{k}"))} AND ({x.Newer})
                """);
            var added = connection.Execute($"INSERT OR IGNORE INTO main.{x.Table} SELECT * FROM backup.{x.Table} AS b WHERE {x.Insert}");
            if (x.Name is not null)
                counts.Add(new RestoreCount(x.Name, added, updated));
        }
        transaction.Commit();
        return counts;
    }
}

/// <summary>已通过检查的备份。用完后要释放，以删除临时文件。</summary>
public sealed class BackupFile : IDisposable
{
    private readonly TempFolder _folder;

    internal BackupFile(TempFolder folder, string databasePath, DateTimeOffset createdAt, IReadOnlyList<BackupCount> counts)
        => (_folder, DatabasePath, CreatedAt, Counts) = (folder, databasePath, createdAt, counts);

    internal string DatabasePath { get; }
    public DateTimeOffset CreatedAt { get; }
    public IReadOnlyList<BackupCount> Counts { get; }

    public void Dispose() => _folder.Dispose();
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("HutaoLauncher").FullName;

    public void Dispose() => TryDelete(() => Directory.Delete(Path, true));

    /// <summary>清理失败不影响结果，也不能掩盖真正的错误。</summary>
    internal static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
