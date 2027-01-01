using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class LedgerTests : IDisposable
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);
    private static readonly GameRole Global = new("800000001", "os:7", "os_asia", "Traveler", 60);
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.FromHours(8));

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly AccountStore _accounts;
    private readonly LedgerStore _store;
    private readonly FakeHttp _http;
    private readonly MiyousheService _miyoushe;

    private int _currentMonth = 1;
    private int _primogems = 1000;
    private Func<int, string?> _override = _ => null;

    public LedgerTests()
    {
        var database = new Database(Path.Combine(_dir, "data.db"));
        _accounts = new AccountStore(database) { Protect = x => x, Unprotect = x => x };
        _accounts.DeviceFingerprint = "38d81ef965498";
        _accounts.Save(new Credentials("42", "mid", "stoken", "l", "c"), [Role]);
        _accounts.Save(new Credentials("os:7", "mid", "", "l", "c"), [Global]);
        _store = new LedgerStore(database);
        _http = new FakeHttp((request, _) =>
        {
            var month = MonthIn(request);
            return _override(month) ?? FakeHttp.Ok(Data(month == 0 ? _currentMonth : month));
        });
        _miyoushe = new MiyousheService(_http.Client, _accounts);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private LedgerService Service => new(_miyoushe, _store);

    private static int MonthIn(HttpRequestMessage x) => int.Parse(x.RequestUri!.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("month="))[6..]);

    private IEnumerable<int> RequestedMonths => _http.Requests.Select(x => MonthIn(x.Request));

    private string Data(int month) => $$"""
        {"uid":100000001,"region":"cn_gf01","account_id":42,"nickname":"旅行者","date":"2027-01-10","month":{{_currentMonth}},"optional_month":[11,12,1],"data_month":{{month}},"data_last_month":{{(month + 10) % 12 + 1}},
         "day_data":{"current_primogems":60,"current_mora":1000,"last_primogems":60,"last_mora":1000},
         "month_data":{"current_primogems":{{_primogems}},"current_mora":500000,"last_primogems":800,"last_mora":400000,"current_primogems_level":1,"primogems_rate":25,"mora_rate":25,
           "group_by":[{"action_id":0,"action":"其他","num":600,"percent":60},{"action_id":3,"action":"每日活跃","num":100,"percent":10},{"action_id":6,"action":"活动奖励","num":300,"percent":30},{"action_id":5,"action":"邮件奖励","num":0,"percent":0}]},"lantern":false}
        """;

    [Fact]
    public async Task Archives_every_available_month_with_the_right_year()
    {
        await Service.SyncAsync(Role, Now);
        var months = _store.Load(Role.Uid);
        Assert.Equal([new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1)], months.Select(x => x.Month));
        Assert.Equal((1000, 500000, 800, 400000), (months[2].Income.CurrentPrimogems, months[2].Income.CurrentMora, months[2].Income.LastPrimogems, months[2].Income.LastMora));
        // 从多到少，“其他”最后，没有收入的不显示
        Assert.Equal(["活动奖励", "每日活跃", "其他"], months[2].Income.Sources.Select(x => x.Action));
        Assert.Equal([0, 11, 12], RequestedMonths);
        // 存档在退出账号后保留，不能带上账号编号
        Assert.All(months, x => Assert.DoesNotContain("account_id", x.Json));
        Assert.Equal([Role.Uid], _store.LoadUids());
    }

    [Theory]
    [InlineData(1, "2027-01-10T12:00:00+08:00", "2027-01-01")]
    [InlineData(12, "2027-01-10T12:00:00+08:00", "2026-12-01")]
    [InlineData(11, "2027-01-10T12:00:00+08:00", "2026-11-01")]
    [InlineData(12, "2027-02-10T12:00:00+08:00", "2026-12-01")]
    [InlineData(4, "2027-06-30T23:00:00+08:00", "2027-04-01")]
    // 本机时间稍慢，官方已经跨年
    [InlineData(1, "2026-12-31T23:59:00+08:00", "2027-01-01")]
    public void Finds_year_of_month(int month, string now, string expected)
        => Assert.Equal(DateOnly.Parse(expected), LedgerService.MonthOf(month, DateTimeOffset.Parse(now), Role.Uid));

    [Fact]
    public async Task Skips_months_that_can_no_longer_change()
    {
        await Service.SyncAsync(Role, Now);
        _http.Requests.Clear();
        await Service.SyncAsync(Role, Now.AddHours(2));
        Assert.Equal([0], RequestedMonths);
    }

    [Fact]
    public async Task Queries_last_month_again_after_it_ends()
    {
        _currentMonth = 12;
        await Service.SyncAsync(Role, new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8)));
        var partial = _store.Load(Role.Uid).Single(x => x.Month == new DateOnly(2026, 12, 1));
        Assert.Equal((false, 20), (partial.IsComplete(Role.Uid), partial.DaysCovered(Role.Uid)));

        (_currentMonth, _primogems) = (1, 1500);
        _http.Requests.Clear();
        await Service.SyncAsync(Role, Now);
        Assert.Equal([0, 12], RequestedMonths);
        var whole = _store.Load(Role.Uid).Single(x => x.Month == new DateOnly(2026, 12, 1));
        Assert.Equal((true, 31, 1500), (whole.IsComplete(Role.Uid), whole.DaysCovered(Role.Uid), whole.Income.CurrentPrimogems));
    }

    [Fact]
    public async Task Smaller_result_does_not_overwrite_archive()
    {
        await Service.SyncAsync(Role, Now);
        _primogems = 0;
        await Service.SyncAsync(Role, Now.AddHours(2));
        Assert.Equal(1000, _store.Load(Role.Uid)[^1].Income.CurrentPrimogems);
    }

    [Fact]
    public async Task Keeps_fetched_months_when_a_later_one_fails()
    {
        _override = x => x == 11 ? FakeHttp.Error(-1) : null;
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role, Now));
        Assert.Equal(new DateOnly(2027, 1, 1), Assert.Single(_store.Load(Role.Uid)).Month);
    }

    [Theory]
    [InlineData("""{"month":1,"data_month":0,"optional_month":[],"month_data":{}}""")]
    [InlineData("""{"month":1,"data_month":1,"optional_month":[],"month_data":null}""")]
    [InlineData("""{"month":1,"data_month":1,"optional_month":[],"month_data":{"current_primogems":"x"}}""")]
    [InlineData("""{"month":1,"data_month":1,"optional_month":[]}""")]
    public async Task Unrecognized_data_is_not_saved(string data)
    {
        _override = _ => FakeHttp.Ok(data);
        await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(Role, Now));
        Assert.Empty(_store.Load(Role.Uid));
    }

    [Fact]
    public async Task Each_region_uses_its_own_api_and_archive_survives_logout()
    {
        await Service.SyncAsync(Role, Now);
        Assert.All(_http.Requests, x =>
        {
            Assert.StartsWith("https://hk4e-api.mihoyo.com/event/ys_ledger/monthInfo?", x.Request.RequestUri!.AbsoluteUri);
            Assert.Contains("bind_uid=100000001&bind_region=cn_gf01", x.Request.RequestUri.Query);
        });
        _http.Requests.Clear();
        await Service.SyncAsync(Global, Now);
        Assert.All(_http.Requests, x =>
        {
            Assert.StartsWith("https://sg-hk4e-api.hoyolab.com/event/ysledgeros/month_info?", x.Request.RequestUri!.AbsoluteUri);
            Assert.Contains("region=os_asia&uid=800000001", x.Request.RequestUri.Query);
            Assert.Contains("account_id_v2=7;", x.Request.Headers.GetValues("Cookie").Single());
        });

        await _miyoushe.LogoutAsync(Global.Aid);
        Assert.Equal(3, _store.Load(Global.Uid).Count);
    }

    [Fact]
    public async Task Captcha_is_not_offered_in_the_launcher()
    {
        _override = _ => FakeHttp.Error(1034);
        foreach (var role in new[] { Role, Global })
        {
            var e = await Assert.ThrowsAsync<ApiException>(() => Service.SyncAsync(role, Now));
            Assert.False(MiyousheService.NeedsCaptcha(e));
            Assert.Contains("旅行札记", e.Message);
        }
    }
}
