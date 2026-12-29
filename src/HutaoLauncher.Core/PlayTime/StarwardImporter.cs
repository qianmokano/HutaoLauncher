using HutaoLauncher.Core.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace HutaoLauncher.Core.PlayTime;

/// <summary>从 Starward 的数据库只读导入历史时长。</summary>
public static class StarwardImporter
{
    public const string FileName = "StarwardDatabase.db";

    /// <summary>安装版 Starward 的数据库；便携版不写注册表，需要用户选择文件。</summary>
    public static string? FindDatabase()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Starward");
        if (key?.GetValue("UserDataFolder") is not string { Length: > 0 } folder)
            return null;
        var file = Path.Combine(folder.Trim(), FileName);
        return File.Exists(file) ? file : null;
    }

    public static ImportResult Import(string file, PlayTimeStore store) => store.Import(Read(file), "starward");

    private static List<PlaySession> Read(string file)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        if (connection.Query("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'PlayTimeStats'", _ => 0).Count == 0)
            throw new InvalidDataException("没有找到时长记录。请把 Starward 升级到最新版并打开一次，然后重新导入。");
        return connection.Query("""
            SELECT GameBiz, Pid, StartTime, EndTime FROM PlayTimeStats
            WHERE GameBiz IN ('hk4e_cn', 'hk4e_bilibili', 'hk4e_global') ORDER BY StartTime
            """,
            x => new PlaySession(x.GetString(0), x.GetInt32(1),
                DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(2)), DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(3))));
    }
}
