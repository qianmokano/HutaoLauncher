using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Storage;
using Microsoft.Data.Sqlite;

namespace HutaoLauncher.Core.Tests;

public sealed class PlayTimeTests : IDisposable
{
    private static readonly TimeZoneInfo Beijing = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(8), null, null);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly PlayTimeStore _store;

    public PlayTimeTests() => _store = new PlayTimeStore(new Database(Path.Combine(_dir, "data.db")));

    public void Dispose() => Directory.Delete(_dir, true);

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time + "+08:00");

    private static PlaySession Session(string start, string end, string biz = "hk4e_cn", int pid = 1) => new(biz, pid, At(start), At(end));

    [Fact]
    public void Resuming_tracking_survives_launcher_restart()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var settings = new LauncherSettings { TrackPlayTime = false };
        var resumed = At("2026-12-29 14:00");
        settings.SetTracking(true, resumed);
        store.Save(settings);
        Assert.Equal(resumed, store.Load().TrackingStart());
    }

    [Fact]
    public async Task Pausing_and_resuming_between_ticks_excludes_the_gap()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var settings = new LauncherSettings { TrackPlayTime = false };
        var recorder = new PlayTimeRecorder(_store, settings) { Warn = Assert.Fail };
        var exit = new TaskCompletionSource();
        var run = recorder.RunAsync("hk4e_cn", process, exit.Task, default);
        var start = DateTimeOffset.Now;
        settings.SetTracking(true, start);
        settings.SetTracking(false, start.AddMinutes(30));
        settings.SetTracking(true, start.AddHours(2));
        settings.SetTracking(false, start.AddHours(2.5));
        exit.SetResult();
        await run;
        var sessions = _store.Load();
        Assert.Equal(2, sessions.Count);
        Assert.Equal(TimeSpan.FromHours(1), PlayTimeStats.Summarize(sessions, start).Total);
    }

    /// <summary>可以分别拨动系统时间和不含睡眠的运行时间。</summary>
    private sealed class FakeClock(DateTimeOffset now)
    {
        private readonly Lock _lock = new();
        private DateTimeOffset _now = now;
        private TimeSpan _active;

        public void Advance(TimeSpan wall, TimeSpan active)
        {
            lock (_lock)
                (_now, _active) = (_now + wall, _active + active);
        }

        public (DateTimeOffset, TimeSpan) Read()
        {
            lock (_lock)
                return (_now, _active);
        }
    }

    [Theory]
    // 睡眠 8 小时，或把慢了 8 小时的系统时间校正过来
    [InlineData(8)]
    // 把快了的系统时间往回调
    [InlineData(-3)]
    public async Task Clock_jumps_are_not_counted(int hours)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        DateTimeOffset start = process.StartTime;
        var clock = new FakeClock(start.AddHours(1));
        var minutes = TimeSpan.FromMinutes(10);

        await RecordAsync(async () =>
        {
            await WaitAsync(1);
            clock.Advance(TimeSpan.FromHours(hours) + minutes, minutes);
            await WaitAsync(2);
        });
        // 重开启动器后接着最后一段，不能把睡眠补回来
        if (hours > 0)
            await RecordAsync(() => Task.CompletedTask);

        var sessions = _store.Load();
        Assert.Equal(2, sessions.Count);
        Assert.Equal(70, sessions.Sum(x => x.Duration.TotalMinutes), 0.01);

        async Task RecordAsync(Func<Task> play)
        {
            var exit = new TaskCompletionSource();
            var recorder = new PlayTimeRecorder(_store, new LauncherSettings()) { Warn = Assert.Fail, Interval = TimeSpan.FromMilliseconds(10), Clock = clock.Read, SinceWake = () => null };
            var run = recorder.RunAsync("hk4e_cn", process, exit.Task, default);
            await play();
            exit.SetResult();
            await run;
        }

        async Task WaitAsync(int count)
        {
            for (var i = 0; i < 500 && _store.Load().Count < count; i++)
                await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Sleep_while_launcher_was_closed_is_not_counted()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        DateTimeOffset start = process.StartTime;
        // 之前记录了 1 小时，关闭启动器后睡眠，唤醒 20 分钟后才打开
        _store.Save(new PlaySession("hk4e_cn", process.Id, start, start.AddHours(1)));
        var now = start.AddHours(9);
        await RecordAsync(now, TimeSpan.FromMinutes(20));
        Assert.Equal([TimeSpan.FromMinutes(20), TimeSpan.FromHours(1)], Durations());

        // 再次打开启动器时接着唤醒后的一段，换算有少许误差也一样
        await RecordAsync(now.AddMinutes(10), TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(5));
        Assert.Equal([TimeSpan.FromMinutes(30), TimeSpan.FromHours(1)], Durations());

        // 唤醒之后才打开游戏，或者没有睡眠过，从游戏启动时开始
        await RecordAsync(now, TimeSpan.FromHours(20), "hk4e_global");
        await RecordAsync(now, null, "hk4e_bilibili");
        Assert.All(_store.Load().Where(x => x.Biz != "hk4e_cn"), x => Assert.Equal(9, x.Duration.TotalHours, 0.001));

        // 保存到毫秒，比较时去掉误差
        List<TimeSpan> Durations() => [.. _store.Load().Where(x => x.Biz == "hk4e_cn").Select(x => TimeSpan.FromSeconds(Math.Round(x.Duration.TotalSeconds)))];

        Task RecordAsync(DateTimeOffset time, TimeSpan? sinceWake, string biz = "hk4e_cn")
            => new PlayTimeRecorder(_store, new LauncherSettings())
            {
                Warn = Assert.Fail, Clock = () => (time, TimeSpan.Zero), SinceWake = () => sinceWake,
            }.RunAsync(biz, process, Task.CompletedTask, default);
    }

    [Fact]
    public async Task Tracking_start_in_the_future_does_not_stop_recording()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var now = new DateTimeOffset(process.StartTime).AddHours(1);
        var settings = new LauncherSettings { TrackPlayTime = false };
        settings.SetTracking(true, now.AddHours(5));
        var clock = new FakeClock(now);
        var recorder = new PlayTimeRecorder(_store, settings)
        {
            Warn = Assert.Fail, Interval = TimeSpan.FromMilliseconds(10), Clock = clock.Read, SinceWake = () => null,
        };
        var exit = new TaskCompletionSource();
        var run = recorder.RunAsync("hk4e_cn", process, exit.Task, default);
        clock.Advance(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));
        exit.SetResult();
        await run;
        Assert.Equal(now, settings.TrackingStart());
        Assert.Equal(10, Assert.Single(_store.Load()).Duration.TotalMinutes, 0.01);
    }

    [Fact]
    public void Splits_at_local_midnight_and_merges_overlaps()
    {
        var summary = PlayTimeStats.Summarize(
        [
            Session("2026-12-28 23:00", "2026-12-29 01:30"),
            Session("2026-12-29 01:00", "2026-12-29 02:00"),
            Session("2026-12-22 10:00", "2026-12-22 11:00"),
            Session("2026-01-01 10:00", "2026-01-01 15:00"),
        ], At("2026-12-29 12:00"), Beijing);

        Assert.Equal(TimeSpan.FromHours(2), summary.Today);
        Assert.Equal(TimeSpan.FromHours(3), summary.Last7Days);
        Assert.Equal(TimeSpan.FromHours(4), summary.Last30Days);
        Assert.Equal(TimeSpan.FromHours(9), summary.Total);
        Assert.Equal(PlayTimeStats.ChartDays, summary.Daily.Count);
        Assert.Equal(new PlayDay(new DateOnly(2026, 12, 28), TimeSpan.FromHours(1)), summary.Daily[^2]);
    }

    [Theory]
    [InlineData(0, "0 分钟")]
    [InlineData(20, "不到 1 分钟")]
    [InlineData(59 * 60, "59 分钟")]
    [InlineData(7200, "2 小时")]
    [InlineData(100 * 3600 + 60, "100 小时 1 分钟")]
    public void Formats(int seconds, string text) => Assert.Equal(text, PlayTimeStats.Format(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(0, "0", "分钟", 1)]
    [InlineData(59, "59", "分钟", 1)]
    [InlineData(72, "1.2", "小时", 2)]
    [InlineData(300, "5", "小时", 6)]
    [InlineData(1200, "20", "小时", 20)]
    [InlineData(29190, "486", "小时", 800)]
    public void Short_numbers_and_axis(int minutes, string value, string unit, int axis)
    {
        var time = TimeSpan.FromMinutes(minutes);
        Assert.Equal((value, unit), PlayTimeStats.Short(time));
        Assert.Equal(axis, PlayTimeStats.AxisHours([time]));
    }

    [Fact]
    public void Records_longest_streak_session_and_day()
    {
        List<PlaySession> sessions =
        [
            Session("2026-12-01 10:00", "2026-12-01 11:00"),
            Session("2026-12-10 23:00", "2026-12-11 01:00", pid: 2),
            Session("2026-12-12 08:00", "2026-12-12 09:30", pid: 3),
            Session("2026-12-12 20:00", "2026-12-12 21:30", pid: 4),
            Session("2026-12-20 10:00", "2026-12-20 10:30", pid: 5),
        ];
        var records = PlayTimeStats.Records(sessions, PlayTimeStats.ByDay(sessions, Beijing));
        Assert.Equal((TimeSpan.FromHours(6.5), 5, 5, TimeSpan.FromHours(1.3)), (records.Total, records.Sessions, records.PlayedDays, records.AverageDay));
        // 跨零点的一次算两天
        Assert.Equal((new DateOnly(2026, 12, 10), 3), (records.LongestStreak!.Start, records.LongestStreak.Days));
        Assert.Equal(new PlayLaunch(sessions[1].Start, TimeSpan.FromHours(2)), records.LongestSession);
        Assert.Equal(new PlayDay(new DateOnly(2026, 12, 12), TimeSpan.FromHours(3)), records.LongestDay);
        Assert.Equal(new PlayLaunch(sessions[4].Start, TimeSpan.FromHours(0.5)), records.Last);

        var empty = PlayTimeStats.Records([], []);
        Assert.Equal((TimeSpan.Zero, null, null), (empty.AverageDay, empty.LongestStreak, empty.Last));
    }

    [Fact]
    public void Records_count_split_segments_as_one_launch()
    {
        // 与 Load 一样最近的在前
        List<PlaySession> sessions =
        [
            // 来源没有提供进程编号
            Session("2026-12-03 12:00", "2026-12-03 12:10", "hk4e_bilibili", 0),
            Session("2026-12-03 10:00", "2026-12-03 10:10", "hk4e_bilibili", 0),
            // 编号被另一次启动重新使用
            Session("2026-12-02 20:00", "2026-12-02 21:00", pid: 1),
            Session("2026-12-02 10:00", "2026-12-02 11:00", pid: 2),
            // 睡眠分开的同一次启动，中间打开过别的客户端
            Session("2026-12-01 18:00", "2026-12-01 19:30", pid: 1),
            Session("2026-12-01 12:00", "2026-12-01 12:30", "hk4e_global", 3),
            Session("2026-12-01 10:00", "2026-12-01 11:00", pid: 1),
        ];
        var records = PlayTimeStats.Records(sessions, PlayTimeStats.ByDay(sessions, Beijing));
        Assert.Equal(6, records.Sessions);
        Assert.Equal(new PlayLaunch(At("2026-12-01 10:00"), TimeSpan.FromHours(2.5)), records.LongestSession);

        // 重叠的部分只算一次
        sessions = [Session("2026-12-01 10:00", "2026-12-01 12:00"), Session("2026-12-01 11:00", "2026-12-01 13:00")];
        Assert.Equal(new PlayLaunch(At("2026-12-01 10:00"), TimeSpan.FromHours(3)), PlayTimeStats.Records(sessions, []).Last);
    }

    [Fact]
    public void Groups_by_day_week_and_month()
    {
        var today = new DateOnly(2026, 12, 29);
        var hour = TimeSpan.FromHours(1);
        var byDay = new SortedDictionary<DateOnly, TimeSpan>
        {
            [new(2025, 12, 31)] = hour, [new(2026, 1, 1)] = hour, [new(2026, 12, 14)] = hour,
            [new(2026, 12, 15)] = hour, [new(2026, 12, 27)] = hour, [new(2026, 12, 28)] = hour, [today] = hour,
        };
        List<PlayBucket> Group(PlayRange range) => PlayTimeStats.Group(byDay, range, today);

        var days = Group(PlayRange.Days15);
        Assert.Equal((15, new DateOnly(2026, 12, 15), today), (days.Count, days[0].Start, days[^1].End));
        Assert.Equal(4 * hour, new TimeSpan(days.Sum(x => x.Duration.Ticks)));
        // 2026-12-28 是周一
        var weeks = Group(PlayRange.Weeks12);
        Assert.Equal((12, new DateOnly(2026, 12, 28), 2 * hour, hour), (weeks.Count, weeks[^1].Start, weeks[^1].Duration, weeks[^2].Duration));
        var months = Group(PlayRange.Months12);
        Assert.Equal((12, new DateOnly(2026, 1, 1), hour, 5 * hour), (months.Count, months[0].Start, months[0].Duration, months[^1].Duration));
    }

    [Fact]
    public void Saving_again_updates_the_same_session()
    {
        _store.Save(Session("2026-12-29 10:00", "2026-12-29 10:30"));
        _store.Save(Session("2026-12-29 10:00", "2026-12-29 11:00"));
        // 时钟回拨不能让时长变短
        _store.Save(Session("2026-12-29 10:00", "2026-12-29 10:10"));
        Assert.Equal(TimeSpan.FromHours(1), Assert.Single(_store.Load()).Duration);
    }

    [Fact]
    public void Imports_starward_once_and_skips_overlaps()
    {
        var file = CreateStarward(
            ("hk4e_cn", 1, "2026-12-01 10:00", "2026-12-01 11:00"),
            ("hk4e_global", 2, "2026-12-29 10:00", "2026-12-29 11:00"),
            ("hkrpg_cn", 3, "2026-12-02 10:00", "2026-12-02 11:00"),
            ("hk4e_cn", 4, "2026-12-29 10:00", "2026-12-29 11:00"));
        // 本地已记录的 B 服会话，在 Starward 里算作国服
        _store.Save(Session("2026-12-29 10:00", "2026-12-29 11:01", "hk4e_bilibili", 4));

        Assert.Equal(new ImportResult(2, 1), StarwardImporter.Import(file, _store));
        Assert.Equal(3, _store.Load().Count);
        Assert.Equal(new ImportResult(0, 3), StarwardImporter.Import(file, _store));
        Assert.Equal(3, _store.Load().Count);
    }

    [Fact]
    public void Old_starward_database_is_explained()
    {
        var file = Path.Combine(_dir, "old.db");
        Run(file, "CREATE TABLE PlayTimeItem (TimeStamp INTEGER)");
        Assert.Contains("升级", Assert.Throws<InvalidDataException>(() => StarwardImporter.Import(file, _store)).Message);
    }

    [Fact]
    public void Newer_database_is_refused_without_changes()
    {
        _store.Load();
        var file = Path.Combine(_dir, "data.db");
        Run(file, "PRAGMA user_version = 999");
        Assert.Throws<DatabaseException>(() => new Database(file).Open());
    }

    private string CreateStarward(params (string Biz, int Pid, string Start, string End)[] rows)
    {
        var file = Path.Combine(_dir, StarwardImporter.FileName);
        // 表结构取自 Starward 的 DatabaseService
        Run(file, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE PlayTimeStats (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, GameBiz TEXT NOT NULL, Pid INTEGER NOT NULL,
                StartTime INTEGER NOT NULL, EndTime INTEGER NOT NULL, Interruption INTEGER NOT NULL DEFAULT 0, Type INTEGER NOT NULL DEFAULT 0);
            """ + string.Concat(rows.Select(x =>
            $"INSERT INTO PlayTimeStats (GameBiz, Pid, StartTime, EndTime) VALUES ('{x.Biz}', {x.Pid}, {At(x.Start).ToUnixTimeMilliseconds()}, {At(x.End).ToUnixTimeMilliseconds()});")));
        return file;
    }

    private static void Run(string file, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        connection.Execute(sql);
    }
}
