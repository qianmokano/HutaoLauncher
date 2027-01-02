using System.Text;
using HutaoLauncher.Core.Achievements;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Tests;

public sealed class DataBackupTests : IDisposable
{
    private const string Uid = "100000001";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1798790000);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly Database _old;
    private readonly Database _new;
    private readonly string _file;

    public DataBackupTests()
    {
        _old = new Database(Path.Combine(_dir, "old", "data.db"));
        _new = new Database(Path.Combine(_dir, "new", "data.db"));
        _file = Path.Combine(_dir, "a" + DataBackup.Extension);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static PlaySession Session(int start, int end, string biz = "hk4e_cn", int pid = 1) => new(biz, pid, Now.AddMinutes(start), Now.AddMinutes(end));

    private static GachaItem Wish(long id, string itemId = "10000046") => new(Uid, id, 301, itemId, "胡桃", "角色", 5, "2026-12-01 12:00:00");

    private static BattleRecord Battle(int id, string json) => new(BattleKind.Abyss, id, Now, Now.AddDays(15), json);

    private static LedgerMonth Month(int month, int fetched, string json) => new(new DateOnly(2026, month, 1), Now.AddDays(fetched), json);

    private static AchievementRecord Done(int id, long time) => new(id, 1, AchievementStatus.Finished, time);

    private static AchievementRecord Undone(int id, int current) => new(id, current, AchievementStatus.Unfinished, AchievementRecord.UnknownTime);

    private static void Fill(Database database)
    {
        new PlayTimeStore(database).Save(Session(0, 60));
        new GachaStore(database).Save([Wish(1), Wish(2)]);
        new GachaStore(database).SaveMetadata([new("10000046", "胡桃", "角色", 5, "https://example.com/a.png")]);
        new BattleRecordStore(database).Save(Uid, Battle(1, "{}"));
        new LedgerStore(database).Save(Uid, Month(12, 0, "{}"));
        new AchievementStore(database).Import(Uid, [Done(1, 1700000000)]);
        new CultivationStore(database).Save(Uid, new(10000046, 90, 10, 10, 10, 0, 0));
    }

    private List<RestoreCount> Transfer()
    {
        new DataBackup(_old).Export(_file, Now);
        using var backup = DataBackup.Open(_file);
        return new DataBackup(_new).Restore(backup);
    }

    private static void Execute(Database database, string sql)
    {
        using var connection = database.Open();
        connection.Execute(sql);
    }

    private static int Count(Database database, string table)
    {
        using var connection = database.Open();
        return connection.Query($"SELECT COUNT(*) FROM {table}", x => x.GetInt32(0))[0];
    }

    [Fact]
    public void Every_table_is_either_backed_up_or_excluded()
    {
        using var connection = _old.Open();
        var tables = connection.Query("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'", x => x.GetString(0));
        Assert.Equal(tables.Order(), DataBackup.KnownTables.Order());
    }

    [Fact]
    public void Moves_all_records_to_an_empty_database_and_can_be_repeated()
    {
        Fill(_old);
        Assert.All(Transfer(), x => Assert.Equal((x.Name == "祈愿记录" ? 2 : 1, 0), (x.Added, x.Updated)));
        Assert.Equal([Session(0, 60)], new PlayTimeStore(_new).Load());
        Assert.Equal([Wish(1), Wish(2)], new GachaStore(_new).Load(Uid));
        Assert.Equal("https://example.com/a.png", new GachaStore(_new).LoadMetadata().IconOf("10000046"));
        Assert.Equal(new BattleRecordStore(_old).Load(Uid, BattleKind.Abyss), new BattleRecordStore(_new).Load(Uid, BattleKind.Abyss));
        Assert.Equal(new LedgerStore(_old).Load(Uid), new LedgerStore(_new).Load(Uid));
        Assert.Equal(Done(1, 1700000000), new AchievementStore(_new).Load(Uid)[1]);
        Assert.Equal(new CultivationStore(_old).Load(Uid), new CultivationStore(_new).Load(Uid));

        Assert.All(Transfer(), x => Assert.Equal((0, 0), (x.Added, x.Updated)));
    }

    [Fact]
    public void Reports_time_and_counts_without_touching_the_file()
    {
        Fill(_old);
        new DataBackup(_old).Export(_file, Now);
        var content = File.ReadAllBytes(_file);
        File.SetAttributes(_file, FileAttributes.ReadOnly);
        using (var backup = DataBackup.Open(_file))
        {
            Assert.Equal(Now, backup.CreatedAt);
            Assert.Equal(["游戏时长 1", "祈愿记录 2", "战绩 1", "旅行札记 1", "成就 1", "养成目标 1"], backup.Counts.Select(x => $"{x.Name} {x.Count}"));
        }
        File.SetAttributes(_file, FileAttributes.Normal);
        Assert.Equal(content, File.ReadAllBytes(_file));
        Assert.Equal([_file], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Leaves_out_credentials_and_caches()
    {
        Fill(_old);
        var accounts = new AccountStore(_old) { Protect = x => x, Unprotect = x => x };
        accounts.Save(new Credentials("42", "mid", "SECRET-stoken", "SECRET-ltoken", "SECRET-cookie"), [new GameRole(Uid, "42", "cn_gf01", "SECRET-nickname", 60)]);
        accounts.DeviceFingerprint = "SECRET-fp";
        Execute(_old, "INSERT INTO game_account VALUES ('hk4e_cn', '100000001', 'SECRET-name', CAST('SECRET-login' AS BLOB), 1, CAST('SECRET-previous' AS BLOB))");
        new DataBackup(_old).Export(_file, Now);

        Assert.DoesNotContain("SECRET", Encoding.Latin1.GetString(File.ReadAllBytes(_file)));
        using var backup = DataBackup.Open(_file);
        var copy = new Database(backup.DatabasePath);
        Assert.All(new[] { "account", "game_role", "game_account", "kv" }, x => Assert.Equal(0, Count(copy, x)));
    }

    [Fact]
    public void Restoring_keeps_local_login()
    {
        Fill(_old);
        var accounts = new AccountStore(_new) { Protect = x => x, Unprotect = x => x };
        var credentials = new Credentials("42", "mid", "stoken", "l", "c");
        accounts.Save(credentials, []);
        Transfer();
        Assert.Equal(credentials, accounts.LoadCredentials("42"));
    }

    [Fact]
    public void Play_time_extends_the_same_session_and_skips_overlaps()
    {
        var old = new PlayTimeStore(_old);
        old.Save(Session(0, 60));
        old.Save(Session(100, 160));
        old.Save(Session(200, 260));
        old.Save(Session(300, 360, "hk4e_global"));
        var local = new PlayTimeStore(_new);
        local.Save(Session(0, 30));
        // 从其他工具导入的同一次游戏，B 服记为国服
        local.Import([Session(101, 159, "hk4e_bilibili", 0)], "starward");
        // 国际服可以和国服同时运行
        local.Save(Session(310, 320));

        var result = Transfer()[0];
        Assert.Equal((2, 1), (result.Added, result.Updated));
        Assert.Equal([Session(310, 320), Session(300, 360, "hk4e_global"), Session(200, 260), Session(101, 159, "hk4e_bilibili", 0), Session(0, 60)], local.Load());
    }

    [Fact]
    public void Overlapping_sessions_inside_the_backup_are_all_kept()
    {
        var old = new PlayTimeStore(_old);
        old.Save(Session(0, 60));
        old.Save(Session(10, 50, "hk4e_bilibili", 2));
        Assert.Equal(2, Transfer()[0].Added);
    }

    [Fact]
    public void Wishes_only_fill_missing_item_ids()
    {
        new GachaStore(_old).Save([Wish(1), Wish(2, "")]);
        new GachaStore(_new).Save([Wish(1, ""), Wish(2), Wish(3)]);
        var result = Transfer()[1];
        Assert.Equal((0, 1), (result.Added, result.Updated));
        Assert.Equal([Wish(1), Wish(2), Wish(3)], new GachaStore(_new).Load(Uid));
    }

    [Fact]
    public void Restore_prefers_details_over_newer_summaries_and_keeps_both_onslaught_modes()
    {
        var local = new BattleRecordStore(_new);
        var backup = new BattleRecordStore(_old);
        const string detail = """{"has_detail_data":true,"detail":{"rounds_data":[]}}""";
        const string summary = """{"has_detail_data":false}""";
        const string both = """{"single":{"challenge":[{}]},"mp":{"challenge":[{}]}}""";
        const string single = """{"single":{"challenge":[{}]}}""";
        local.Save(Uid, Battle(1, detail) with { Kind = BattleKind.Theater });
        backup.Save(Uid, Battle(1, summary) with { Kind = BattleKind.Theater });
        local.Save(Uid, Battle(2, summary) with { Kind = BattleKind.Theater });
        backup.Save(Uid, Battle(2, detail) with { Kind = BattleKind.Theater });
        local.Save(Uid, Battle(3, both) with { Kind = BattleKind.Onslaught });
        backup.Save(Uid, Battle(3, single) with { Kind = BattleKind.Onslaught });
        Execute(_old, "UPDATE battle_record SET fetched_ms = 10");
        Execute(_new, "UPDATE battle_record SET fetched_ms = CASE WHEN schedule_id = 2 THEN 20 ELSE 5 END");

        Assert.Equal(1, Transfer()[2].Updated);
        Assert.All(local.Load(Uid, BattleKind.Theater), x => Assert.Equal(detail, x.Json));
        Assert.Equal(both, Assert.Single(local.Load(Uid, BattleKind.Onslaught)).Json);
        Assert.Equal(0, Transfer()[2].Updated);
    }

    [Fact]
    public void Restore_rejects_decreases_in_either_monthly_income()
    {
        var local = new LedgerStore(_new);
        var backup = new LedgerStore(_old);
        const string original = """{"current_primogems":100,"current_mora":200}""";
        local.Save(Uid, Month(11, 1, original));
        local.Save(Uid, Month(12, 1, original));
        backup.Save(Uid, Month(11, 2, """{"current_primogems":99,"current_mora":300}"""));
        backup.Save(Uid, Month(12, 2, """{"current_primogems":101,"current_mora":199}"""));
        Assert.Equal(0, Transfer()[3].Updated);
        Assert.All(local.Load(Uid), x => Assert.Equal(original, x.Json));
    }

    [Fact]
    public void Archives_keep_the_latest_version()
    {
        const string oldJson = """{"version":1}""";
        const string newJson = """{"version":2}""";
        var old = new BattleRecordStore(_old);
        var local = new BattleRecordStore(_new);
        foreach (var id in new[] { 1, 2 })
        {
            old.Save(Uid, Battle(id, oldJson));
            local.Save(Uid, Battle(id, newJson));
        }
        Execute(_old, "UPDATE battle_record SET fetched_ms = schedule_id * 10");
        Execute(_new, "UPDATE battle_record SET fetched_ms = 15");
        new LedgerStore(_old).Save(Uid, Month(11, 1, oldJson));
        new LedgerStore(_old).Save(Uid, Month(12, 3, oldJson));
        new LedgerStore(_new).Save(Uid, Month(11, 2, newJson));
        new LedgerStore(_new).Save(Uid, Month(12, 2, newJson));

        var result = Transfer();
        Assert.Equal([(0, 1), (0, 1)], result.Skip(2).Take(2).Select(x => (x.Added, x.Updated)));
        Assert.Equal([newJson, oldJson], local.Load(Uid, BattleKind.Abyss).OrderBy(x => x.ScheduleId).Select(x => x.Json));
        Assert.Equal([Month(11, 2, newJson), Month(12, 3, oldJson)], new LedgerStore(_new).Load(Uid));
    }

    [Fact]
    public void Achievements_never_lose_progress()
    {
        new AchievementStore(_old).Import(Uid, [Undone(1, 5), Done(2, 1600000000), Done(3, 1600000000), Done(4, 1600000000), Undone(5, 9), Undone(6, 3)]);
        new AchievementStore(_new).Import(Uid, [Done(1, 1700000000), Undone(2, 0), Done(3, AchievementRecord.UnknownTime), Done(4, 1700000000), Undone(5, 4), Undone(6, 7)]);
        Assert.Equal(3, Transfer()[4].Updated);
        Assert.Equal([Done(1, 1700000000), Done(2, 1600000000), Done(3, 1600000000), Done(4, 1700000000), Undone(5, 9), Undone(6, 7)],
            new AchievementStore(_new).Load(Uid).Values.OrderBy(x => x.Id));
    }

    [Fact]
    public void Plans_keep_local_goals()
    {
        new CultivationStore(_old).Save(Uid, new(1, 90, 10, 10, 10, 0, 0));
        new CultivationStore(_old).Save(Uid, new(2, 90, 10, 10, 10, 0, 0));
        new CultivationStore(_new).Save(Uid, new(1, 80, 6, 6, 6, 0, 0));
        Assert.Equal(1, Transfer()[5].Added);
        Assert.Equal([80, 90], new CultivationStore(_new).Load(Uid).OrderBy(x => x.AvatarId).Select(x => x.Level));
    }

    [Fact]
    public void Restores_achievements_without_a_login()
    {
        new AchievementStore(_old).Import("", [Done(1, 1700000000)]);
        Transfer();
        Assert.True(new AchievementStore(_new).Load("")[1].IsFinished);
    }

    [Fact]
    public void Validates_backup_before_restore()
    {
        Fill(_old);
        foreach (var sql in new[]
        {
            "UPDATE backup_info SET created_ms = 9223372036854775807",
            "UPDATE play_session SET end_ms = 9223372036854775807",
            "UPDATE gacha_item SET time = 'bad'",
            "UPDATE gacha_meta SET rank = 99",
            "UPDATE battle_record SET kind = 99",
            "UPDATE travel_ledger SET month = '2026-13'",
            "UPDATE travel_ledger SET json = '[]'",
            """UPDATE travel_ledger SET json = '{"group_by":[{"action_id":1},null]}'""",
            """UPDATE battle_record SET json = '{"floors":[{"levels":[null]}]}'""",
            "PRAGMA user_version = 0",
            "PRAGMA user_version = -1",
            "UPDATE achievement SET uid = 'invalid'",
            "UPDATE cultivation_plan SET enabled = 2",
        })
        {
            new DataBackup(_old).Export(_file, Now);
            using (var connection = Database.OpenRaw(_file))
                connection.Execute(sql);
            Assert.Throws<InvalidDataException>(() => DataBackup.Open(_file));
        }
    }

    [Fact]
    public void Null_fields_in_archives_are_allowed()
    {
        const string json = """{"detail":null,"floors":[{"levels":null}],"0":null}""";
        new BattleRecordStore(_old).Save(Uid, Battle(1, json));
        new LedgerStore(_old).Save(Uid, Month(12, 0, json));
        Assert.Equal([1, 1], Transfer().Skip(2).Take(2).Select(x => x.Added));
    }

    [Fact]
    public void Sessions_ending_before_start_do_not_block_restore()
    {
        Fill(_old);
        // v0.6.0 及更早的版本在系统时间往回调后会留下这样的记录
        Execute(_old, $"INSERT INTO play_session (biz, pid, start_ms, end_ms, source) VALUES ('hk4e_cn', 2, {Now.AddDays(1).ToUnixTimeMilliseconds()}, {Now.ToUnixTimeMilliseconds()}, '')");
        Assert.Equal(1, Transfer()[0].Added);
        Assert.Equal(1, Count(_new, "play_session"));
        Assert.Equal(2, Count(_new, "gacha_item"));
    }

    [Fact]
    public void Failed_restore_changes_nothing()
    {
        Fill(_old);
        // 最后一张表写入失败
        Execute(_new, "CREATE TRIGGER fail BEFORE INSERT ON cultivation_plan BEGIN SELECT RAISE(ABORT, 'x'); END");
        Assert.ThrowsAny<System.Data.Common.DbException>(Transfer);
        Assert.Equal(0, Count(_new, "play_session"));
        Assert.Equal(0, Count(_new, "gacha_item"));
    }

    [Fact]
    public void Upgrades_backups_from_older_versions()
    {
        Fill(_old);
        new DataBackup(_old).Export(_file, Now);
        using (var connection = Database.OpenRaw(_file))
        {
            // 退回还没有成就的版本
            connection.Execute("DROP TABLE achievement");
            connection.Execute("ALTER TABLE game_account DROP COLUMN previous");
            connection.Execute("PRAGMA user_version = 8");
        }
        using var backup = DataBackup.Open(_file);
        var result = new DataBackup(_new).Restore(backup);
        Assert.Equal([1, 2, 1, 1, 0, 1], result.Select(x => x.Added));
    }

    [Fact]
    public void Rejects_backups_from_newer_versions()
    {
        new DataBackup(_old).Export(_file, Now);
        using (var connection = Database.OpenRaw(_file))
            connection.Execute("PRAGMA user_version = 999");
        Assert.Contains("升级启动器", Assert.Throws<InvalidDataException>(() => DataBackup.Open(_file)).Message);
    }

    [Fact]
    public void Rejects_other_and_damaged_files()
    {
        File.WriteAllText(_file, "");
        Assert.Throws<InvalidDataException>(() => DataBackup.Open(_file));
        File.WriteAllText(_file, new string('x', 5000));
        Assert.Throws<InvalidDataException>(() => DataBackup.Open(_file));

        // 启动器自己的数据库不是备份
        Fill(_old);
        Assert.Throws<InvalidDataException>(() => DataBackup.Open(_old.FilePath));

        new DataBackup(_old).Export(_file, Now);
        var content = File.ReadAllBytes(_file);
        File.WriteAllBytes(_file, content[..(content.Length / 2)]);
        Assert.Throws<InvalidDataException>(() => DataBackup.Open(_file));

        File.WriteAllBytes(_file, content);
        using (var connection = Database.OpenRaw(_file))
            connection.Execute("CREATE TRIGGER t AFTER INSERT ON kv BEGIN SELECT 1; END");
        Assert.Throws<InvalidDataException>(() => DataBackup.Open(_file));
    }

    [Fact]
    public void Failed_export_keeps_the_previous_file()
    {
        Fill(_old);
        Assert.Throws<IOException>(() => new DataBackup(_old).Export(_old.FilePath, Now));
        Assert.Equal(2, Count(_old, "gacha_item"));

        new DataBackup(_old).Export(_file, Now);
        var content = File.ReadAllBytes(_file);
        File.WriteAllText(Path.Combine(_dir, "broken.db"), new string('x', 5000));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => new DataBackup(new Database(Path.Combine(_dir, "broken.db"))).Export(_file, Now));
        Assert.Equal(content, File.ReadAllBytes(_file));
    }
}
