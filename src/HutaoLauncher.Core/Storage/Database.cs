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
    ];

    private readonly Lock _lock = new();
    private bool _ready;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoLauncher", "data.db");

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

    private static void Migrate(SqliteConnection connection)
    {
        connection.Execute("PRAGMA journal_mode = WAL");
        using var transaction = connection.BeginTransaction();
        var version = connection.Query("PRAGMA user_version", x => x.GetInt32(0))[0];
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
