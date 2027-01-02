using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace HutaoLauncher.Core.Storage;

/// <summary>数据库无法打开。与 <see cref="SqliteException"/> 一样可以按 <see cref="DbException"/> 捕获。</summary>
public sealed class DatabaseException(string message, Exception inner) : DbException(message, inner);

/// <summary>本地数据库。每次操作单独打开连接，第一次打开时升级表结构。</summary>
public sealed class Database(string path)
{
    /// <summary>按顺序执行，只能追加，不能修改已发布的条目。</summary>
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE play_session (
            biz      TEXT    NOT NULL,
            pid      INTEGER NOT NULL,
            start_ms INTEGER NOT NULL,
            end_ms   INTEGER NOT NULL,
            source   TEXT    NOT NULL,
            PRIMARY KEY (biz, start_ms, pid)
        );
        """,
        """
        CREATE TABLE gacha_item (
            uid        TEXT    NOT NULL,
            id         INTEGER NOT NULL,
            gacha_type INTEGER NOT NULL,
            item_id    TEXT    NOT NULL,
            name       TEXT    NOT NULL,
            item_type  TEXT    NOT NULL,
            rank       INTEGER NOT NULL,
            time       TEXT    NOT NULL,
            PRIMARY KEY (uid, id)
        );
        CREATE TABLE gacha_meta (
            item_id   TEXT    NOT NULL PRIMARY KEY,
            name      TEXT    NOT NULL,
            item_type TEXT    NOT NULL,
            rank      INTEGER NOT NULL
        );
        """,
        """
        CREATE TABLE account (
            aid    TEXT NOT NULL PRIMARY KEY,
            secret BLOB NOT NULL
        );
        CREATE TABLE game_role (
            uid      TEXT    NOT NULL PRIMARY KEY,
            aid      TEXT    NOT NULL,
            region   TEXT    NOT NULL,
            nickname TEXT    NOT NULL,
            level    INTEGER NOT NULL
        );
        CREATE TABLE kv (
            key   TEXT NOT NULL PRIMARY KEY,
            value TEXT NOT NULL
        );
        """,
        "ALTER TABLE gacha_meta ADD COLUMN icon TEXT NOT NULL DEFAULT ''",
        """
        CREATE TABLE game_account (
            biz      TEXT    NOT NULL,
            uid      TEXT    NOT NULL,
            name     TEXT    NOT NULL,
            secret   BLOB    NOT NULL,
            saved_ms INTEGER NOT NULL,
            PRIMARY KEY (biz, uid)
        );
        """,
        """
        CREATE TABLE battle_record (
            uid         TEXT    NOT NULL,
            kind        TEXT    NOT NULL,
            schedule_id INTEGER NOT NULL,
            start_ms    INTEGER NOT NULL,
            end_ms      INTEGER NOT NULL,
            fetched_ms  INTEGER NOT NULL,
            json        TEXT    NOT NULL,
            PRIMARY KEY (uid, kind, schedule_id)
        );
        """,
        """
        CREATE TABLE cultivation_plan (
            uid          TEXT    NOT NULL,
            avatar_id    INTEGER NOT NULL,
            level        INTEGER NOT NULL,
            attack       INTEGER NOT NULL,
            skill        INTEGER NOT NULL,
            burst        INTEGER NOT NULL,
            weapon_id    INTEGER NOT NULL,
            weapon_level INTEGER NOT NULL,
            enabled      INTEGER NOT NULL,
            created_ms   INTEGER NOT NULL,
            PRIMARY KEY (uid, avatar_id)
        );
        """,
        """
        CREATE TABLE travel_ledger (
            uid        TEXT    NOT NULL,
            month      TEXT    NOT NULL,
            fetched_ms INTEGER NOT NULL,
            json       TEXT    NOT NULL,
            PRIMARY KEY (uid, month)
        );
        """,
        """
        CREATE TABLE achievement (
            uid       TEXT    NOT NULL,
            id        INTEGER NOT NULL,
            current   INTEGER NOT NULL,
            status    INTEGER NOT NULL,
            timestamp INTEGER NOT NULL,
            PRIMARY KEY (uid, id)
        );
        """,
        // 被覆盖前的登录信息，用来恢复
        "ALTER TABLE game_account ADD COLUMN previous BLOB",
    ];

    internal static int LatestVersion => Migrations.Length;

    internal string FilePath => path;

    private readonly Lock _lock = new();
    private bool _ready;

    public static string DefaultPath => Path.Combine(AppData.Folder, "data.db");

    public SqliteConnection Open()
    {
        SqliteConnection? connection = null;
        try
        {
            lock (_lock)
            {
                if (!_ready)
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    // 不用连接池，否则关闭后仍占用文件
                    Pooling = false,
                    DefaultTimeout = 10,
                }.ToString());
                connection.Open();
                if (!_ready)
                    Migrate(connection);
                _ready = true;
            }
            return connection;
        }
        catch (Exception e) when (e is DbException or IOException or UnauthorizedAccessException or DllNotFoundException or TypeInitializationException)
        {
            connection?.Dispose();
            throw new DatabaseException($"无法打开数据库 {path}：{e.Message}", e);
        }
        catch
        {
            connection?.Dispose();
            throw;
        }
    }

    private string BackupPath => path + ".bak";
    private string RestoringPath => path + ".restore";
    private string PendingPath => BackupPath + ".pending";
    public bool UpdatePending => File.Exists(PendingPath);

    internal void BeginUpdate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var marker = File.Open(PendingPath, FileMode.CreateNew, FileAccess.Write);
    }

    internal void FinishUpdate() => File.Delete(PendingPath);

    /// <summary>
    /// 数据库完好，也没有被更新的版本升级过，这个版本能直接使用。没有备份时，不存在也算；
    /// 有备份时，不存在或比备份还旧说明数据已经丢失，不能删除备份。
    /// </summary>
    internal bool IsSupported()
    {
        if (!File.Exists(path))
            return !File.Exists(BackupPath);
        try
        {
            using var connection = OpenRaw(path);
            if (Version(connection) > LatestVersion || connection.Query("PRAGMA quick_check(1)", x => x.GetString(0)) is not ["ok"])
                return false;
            if (!File.Exists(BackupPath))
                return true;
            using var backup = OpenRaw(BackupPath);
            return Version(connection) >= Version(backup);
        }
        catch (Exception e) when (e is DbException or DllNotFoundException or TypeInitializationException)
        {
            return false;
        }
    }

    /// <summary>更新启动器前备份。不升级表结构，数据库不存在时跳过。</summary>
    public void Backup()
    {
        DeleteBackup();
        if (!File.Exists(path))
            return;
        // 用 SQLite 的备份接口，还没有合并的 WAL 内容也会包含在内
        using var source = OpenRaw(path);
        using var destination = OpenRaw(BackupPath);
        source.BackupDatabase(destination);
    }

    /// <summary>更新失败要退回旧版时调用。新版没有升级表结构时旧版能直接使用，保留现有数据。</summary>
    public void RestoreIfUpgraded()
    {
        if (!File.Exists(BackupPath))
            return;
        using (var current = OpenRaw(path))
        using (var backup = OpenRaw(BackupPath))
        {
            if (Version(current) == Version(backup))
                return;
        }
        // 先完整写入临时文件再替换，中途断电时不会留下写了一半的数据库
        File.Copy(BackupPath, RestoringPath, overwrite: true);
        using (var file = File.Open(RestoringPath, FileMode.Open, FileAccess.ReadWrite))
            file.Flush(flushToDisk: true);
        File.Delete(path + "-wal");
        File.Delete(path + "-shm");
        File.Move(RestoringPath, path, overwrite: true);
    }

    /// <summary>备份里有加密的登录凭据，更新成功后要删除，否则退出账号后仍会留在本机。</summary>
    public void DeleteBackup()
    {
        if (UpdatePending)
            throw new IOException("上次更新未完成，请先检查并保留更新备份。");
        // 从没打开过启动器时，数据目录还不存在
        if (!Directory.Exists(Path.GetDirectoryName(path)))
            return;
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(BackupPath + suffix);
        File.Delete(RestoringPath);
    }

    internal static SqliteConnection OpenRaw(string file)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, DefaultTimeout = 10 }.ToString());
        connection.Open();
        return connection;
    }

    internal static int Version(SqliteConnection connection) => connection.Query("PRAGMA user_version", x => x.GetInt32(0))[0];

    private static void Migrate(SqliteConnection connection)
    {
        connection.Execute("PRAGMA journal_mode = WAL");
        using var transaction = connection.BeginTransaction();
        var version = Version(connection);
        if (version > Migrations.Length)
            throw new IOException("数据库由更新版本的启动器创建，请升级启动器。");
        for (; version < Migrations.Length; version++)
            connection.Execute(Migrations[version]);
        connection.Execute($"PRAGMA user_version = {version}");
        transaction.Commit();
    }
}

internal static class SqliteExtensions
{
    public static int Execute(this SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Prepare(sql, parameters);
        return command.ExecuteNonQuery();
    }

    public static List<T> Query<T>(this SqliteConnection connection, string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Prepare(sql, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
            rows.Add(map(reader));
        return rows;
    }

    private static SqliteCommand Prepare(this SqliteConnection connection, string sql, (string Name, object? Value)[] parameters)
    {
        // CreateCommand 会自动加入连接上正在进行的事务
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}
