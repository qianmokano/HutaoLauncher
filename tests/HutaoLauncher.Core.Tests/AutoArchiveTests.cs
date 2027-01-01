using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Reminders;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Tests;

public sealed class AutoArchiveTests : IDisposable
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly AccountStore _accounts;
    private readonly FakeHttp _http;
    private readonly MiyousheService _miyoushe;
    private readonly AutoArchiveService _service;
    private readonly Clock _clock = new();
    private int _stars = 30;
    private string? _error;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public AutoArchiveTests()
    {
        var database = new Database(Path.Combine(_dir, "data.db"));
        _accounts = new AccountStore(database) { Protect = x => x, Unprotect = x => x };
        _accounts.DeviceFingerprint = "38d81ef965498";
        _accounts.Save(new Credentials("42", "mid", "stoken", "l", "c"), [Role]);
        _http = new FakeHttp((request, _) => _error ?? FakeHttp.Ok(request.RequestUri!.Segments[^1] switch
        {
            "spiralAbyss" => request.RequestUri.Query.Contains("schedule_type=1")
                ? $$"""{"schedule_id":120,"start_time":"{{At(1, 16, 4).ToUnixTimeSeconds()}}","end_time":"{{At(2, 16, 4).ToUnixTimeSeconds() - 1}}","total_battle_times":{{(_stars > 0 ? 9 : 0)}},"total_star":{{_stars}},"is_unlock":true}"""
                : """{"schedule_id":0,"start_time":"0","end_time":"0","total_battle_times":0,"total_star":0}""",
            "role_combat" => $$"""{"data":[{"has_data":false,"has_detail_data":false,"schedule":{"schedule_id":21,"start_time":"{{At(2, 1, 4).ToUnixTimeSeconds()}}","end_time":"{{At(3, 1, 4).ToUnixTimeSeconds()}}"} }],"is_unlock":true}""",
            "hard_challenge" => $$"""{"data":[{"schedule":{"schedule_id":"5","start_time":"{{At(1, 20, 4).ToUnixTimeSeconds()}}","end_time":"{{At(3, 3, 4).ToUnixTimeSeconds()}}"},"single":{"has_data":false},"mp":{"has_data":false} }],"is_unlock":false}""",
            _ => """{"month":2,"data_month":MONTH,"optional_month":[12,1,2],"month_data":{"current_primogems":10,"current_mora":10}}"""
                .Replace("MONTH", request.RequestUri.Query.Contains("month=12") ? "12" : request.RequestUri.Query.Contains("month=1&") || request.RequestUri.Query.EndsWith("month=1") ? "1" : "2"),
        }));
        _miyoushe = new MiyousheService(_http.Client, _accounts);
        var ledger = new LedgerStore(database);
        _service = new AutoArchiveService(_miyoushe, new BattleRecordService(_miyoushe, new BattleRecordStore(database)) { Clock = _clock }, new LedgerService(_miyoushe, ledger), ledger);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static DateTimeOffset At(int month, int day, int hour, int minute = 0) => new(2027, month, day, hour, minute, 0, TimeSpan.FromHours(8));

    private async Task<List<ArchiveKind>> RunAsync(DateTimeOffset now, bool archive = true, bool remind = false)
        => [.. (await _service.RunAsync(archive, remind, _clock.Now = now)).Select(x => x.Kind)];

    [Theory]
    [InlineData(2, 1, 3, 59, 1, 16)]
    [InlineData(2, 1, 4, 0, 2, 1)]
    [InlineData(2, 16, 3, 59, 2, 1)]
    [InlineData(2, 16, 4, 0, 2, 16)]
    public void Finds_last_reset(int month, int day, int hour, int minute, int resetMonth, int resetDay)
        => Assert.Equal(At(resetMonth, resetDay, 4), BattleSchedule.LastReset(At(month, day, hour, minute), Role.Uid));

    [Fact]
    public async Task Queries_once_after_each_reset()
    {
        Assert.Equal([ArchiveKind.Battle], await RunAsync(At(2, 1, 12)));
        Assert.Empty(await RunAsync(At(2, 2, 12)));
        // 上个月的札记从 3 日起不再变化
        Assert.Equal([ArchiveKind.Ledger], await RunAsync(At(2, 3, 12)));
        Assert.Empty(await RunAsync(At(2, 15, 12)));
        Assert.Equal([ArchiveKind.Battle], await RunAsync(At(2, 16, 4)));
        Assert.Empty(await RunAsync(At(2, 17, 12)));
    }

    [Fact]
    public async Task Failures_stop_for_the_day_unless_transient()
    {
        _error = FakeHttp.Error(1034);
        Assert.Equal([ArchiveKind.Battle, ArchiveKind.Ledger], await RunAsync(At(2, 5, 12)));
        _http.Requests.Clear();
        Assert.Empty(await RunAsync(At(2, 5, 13)));
        await _service.RefreshAfterGameAsync(At(2, 5, 13));
        Assert.Empty(_http.Requests);
        _error = null;
        Assert.Equal([ArchiveKind.Battle, ArchiveKind.Ledger], await RunAsync(At(2, 6, 12)));
    }

    [Fact]
    public async Task Reminder_checks_daily_only_near_the_end()
    {
        Assert.Equal([ArchiveKind.Battle], await RunAsync(At(2, 1, 12), archive: false, remind: true));
        Assert.Empty(await RunAsync(At(2, 12, 12), archive: false, remind: true));
        Assert.Equal([ArchiveKind.Battle], await RunAsync(At(2, 13, 12), archive: false, remind: true));
        Assert.Empty(await RunAsync(At(2, 13, 20), archive: false, remind: true));
        // 满星后不再查询
        _stars = 36;
        Assert.Equal([ArchiveKind.Battle], await RunAsync(At(2, 14, 12), archive: false, remind: true));
        Assert.Empty(await RunAsync(At(2, 15, 12), archive: false, remind: true));
    }

    [Fact]
    public async Task Refreshes_after_game_near_the_end()
    {
        await RunAsync(At(2, 5, 12), archive: false, remind: true);
        _http.Requests.Clear();
        await _service.RefreshAfterGameAsync(At(2, 6, 12));
        Assert.Empty(_http.Requests);
        _clock.Now = At(2, 13, 20);
        await _service.RefreshAfterGameAsync(_clock.Now);
        Assert.NotEmpty(_http.Requests);
        _http.Requests.Clear();
        await _service.RefreshAfterGameAsync(At(2, 13, 20, 30));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Builds_reminders_from_saved_status()
    {
        await RunAsync(At(2, 5, 12), archive: false, remind: true);
        var status = _miyoushe.LoadBattleStatus(Role)!;
        // 没有解锁的不提醒
        Assert.Equal([BattleKind.Abyss, BattleKind.Theater], status.Items.Select(x => x.Kind));
        var options = new ReminderOptions(false, 180, false, Battle: true);
        var reminders = ReminderPlan.Build([], options, At(2, 5, 12), [(Role, status)]);
        Assert.Equal([At(2, 13, 20).AddSeconds(-1), At(2, 15, 20).AddSeconds(-1), At(2, 26, 20), At(2, 28, 20)], reminders.Select(x => x.At));
        Assert.Equal(4, reminders.Select(x => x.Id).Distinct().Count());
        Assert.Equal("深境螺旋还没有满星（30 星）", reminders[0].Title);
        Assert.Empty(ReminderPlan.Build([], options with { Battle = false }, At(2, 5, 12), [(Role, status)]));
        // 还没有开始的不提醒，已经过去的不补发
        Assert.Equal([At(2, 15, 20).AddSeconds(-1)], ReminderPlan.Build([], options, At(2, 14, 12), [(Role, status with { Items = [status.Items[0]] })]).Select(x => x.At));
        Assert.Empty(ReminderPlan.Build([], options, At(1, 31, 12), [(Role, status with { Items = [status.Items[1]] })]));

        await _miyoushe.LogoutAsync(Role.Aid);
        Assert.Null(_miyoushe.LoadBattleStatus(Role));
    }
}
