using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class HoyolabTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-29T15:00:00Z");
    private static readonly GameRole Asia = new("800000001", "os:42", "os_asia", "Traveler", 60);
    private static readonly GameRole Europe = new("700000001", "os:42", "os_euro", "Alt", 20);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly AccountStore _store;
    private readonly Dictionary<string, Func<HttpRequestMessage, string>> _routes = [];
    private readonly FakeHttp _http;

    public HoyolabTests()
    {
        _store = new AccountStore(new Database(Path.Combine(_dir, "data.db"))) { Protect = x => x, Unprotect = x => x };
        _http = new FakeHttp((request, _) => _routes[request.RequestUri!.Segments[^1]](request));
        _routes["getUserGameRolesByCookieToken"] = _ => FakeHttp.Ok("""
            {"list":[{"game_uid":"800000001","region":"os_asia","nickname":"Traveler","level":60},{"game_uid":"700000001","region":"os_euro","nickname":"Alt","level":20}]}
            """);
        _routes["info"] = _ => FakeHttp.Ok("""{"total_sign_day":1,"today":"2026-12-29","is_sign":false,"first_bind":false}""");
        _routes["home"] = _ => FakeHttp.Ok("""{"awards":[{"name":"摩拉","cnt":5000},{"name":"原石","cnt":20}]}""");
        _routes["sign"] = _ => FakeHttp.Ok("""{"code":"ok","first_bind":false,"gt_result":{"risk_code":0,"gt":"","challenge":"","success":0,"is_risk":false}}""");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private MiyousheService Service => new(_http.Client, _store) { Delay = (_, _) => Task.CompletedTask };

    private int Count(string path) => _http.Requests.Count(x => x.Request.RequestUri!.Segments[^1] == path);

    private static Credentials Login => Credentials.FromHoyolabCookies(
        [("ltoken_v2", "v2_lt"), ("ltuid_v2", "42"), ("ltmid_v2", "mid"), ("cookie_token_v2", "v2_ct"), ("account_id_v2", "42"), ("account_mid_v2", "mid"), ("other", "x")])!;

    [Fact]
    public void Reads_only_complete_and_safe_cookies()
    {
        Assert.Equal(new Credentials("os:42", "mid", "", "v2_lt", "v2_ct"), Login);
        Assert.Equal("account_id_v2=42;account_mid_v2=mid;cookie_token_v2=v2_ct;ltuid_v2=42;ltmid_v2=mid;ltoken_v2=v2_lt", Login.Cookie);
        Assert.Null(Credentials.FromHoyolabCookies([("ltoken_v2", "a"), ("ltuid_v2", "42"), ("ltmid_v2", "mid")]));
        Assert.Null(Credentials.FromHoyolabCookies([("ltoken_v2", "a;b=1"), ("ltuid_v2", "42"), ("ltmid_v2", "mid"), ("cookie_token_v2", "c")]));
        Assert.Null(Credentials.FromHoyolabCookies([("ltoken_v2", "a"), ("ltuid_v2", "4x"), ("ltmid_v2", "mid"), ("cookie_token_v2", "c")]));
    }

    [Fact]
    public async Task Does_not_mix_with_miyoushe_account_of_same_id()
    {
        var china = new GameRole("100000001", "42", "cn_gf01", "旅行者", 60);
        _store.Save(new Credentials("42", "cn", "stoken"), [china]);
        await Service.LoginHoyolabAsync(Login);
        Assert.Equal(3, _store.LoadRoles().Count);

        await Service.LogoutAsync("os:42");
        Assert.Equal(china, Assert.Single(_store.LoadRoles()));
        Assert.Equal("cn", _store.LoadCredentials("42")!.Mid);
        Assert.Null(_store.LoadCredentials("os:42"));
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task Note_only_talks_to_hoyolab()
    {
        await Service.LoginHoyolabAsync(Login);
        _routes["dailyNote"] = _ => FakeHttp.Ok("""{"current_resin":150,"max_resin":200,"resin_recovery_time":"24000"}""");
        Assert.Equal(150, (await Service.GetNoteAsync(Asia)).CurrentResin);
        Assert.Equal(150, Service.LoadNote(Asia)!.CurrentResin);
        Assert.All(_http.Requests, x => Assert.EndsWith(".hoyolab.com", x.Request.RequestUri!.Host));
    }

    [Theory]
    [InlineData(-100)]
    [InlineData(10001)]
    [InlineData(10103)]
    public async Task Expired_login_asks_to_login_again(int code)
    {
        await Service.LoginHoyolabAsync(Login);
        _routes["dailyNote"] = _ => FakeHttp.Error(code);
        Assert.Contains("HoYoLAB 登录已失效", (await Assert.ThrowsAsync<ApiException>(() => Service.GetNoteAsync(Asia))).Message);
        Assert.Equal(1, Count("dailyNote"));
    }

    [Fact]
    public async Task Verification_is_left_to_hoyolab()
    {
        await Service.LoginHoyolabAsync(Login);
        _routes["dailyNote"] = _ => FakeHttp.Error(1034);
        var error = await Assert.ThrowsAsync<ApiException>(() => Service.GetNoteAsync(Asia));
        Assert.Contains("HoYoLAB", error.Message);
        Assert.False(MiyousheService.NeedsCaptcha(error));
    }

    [Fact]
    public async Task Auto_sign_runs_once_per_account()
    {
        await Service.LoginHoyolabAsync(Login);
        var info = _routes["info"];
        _routes["info"] = _ => throw new HttpRequestException("offline");
        Assert.True(Assert.Single(await Service.AutoSignAsync(Now)).WillRetry);
        Assert.Equal(1, Count("info"));

        _routes["info"] = info;
        var result = Assert.Single(await Service.AutoSignAsync(Now)).Result!;
        Assert.Equal((SignState.Signed, 2, "原石 ×20"), (result.State, result.Days, result.Reward));
        Assert.Empty(await Service.AutoSignAsync(Now));
        Assert.Equal(1, Count("sign"));
        var (request, body) = Assert.Single(_http.Requests, x => x.Request.Method == HttpMethod.Post);
        Assert.Equal("""{"act_id":"e202102251931481"}""", body);
        Assert.Equal("hk4e", request.Headers.GetValues("x-rpc-signgame").Single());
    }

    [Fact]
    public async Task Risk_is_not_reported_as_signed()
    {
        await Service.LoginHoyolabAsync(Login);
        _routes["sign"] = _ => FakeHttp.Ok("""{"code":"","gt_result":{"risk_code":5001,"gt":"g","challenge":"c","success":1,"is_risk":true}}""");
        Assert.Equal(new SignResult(SignState.NeedVerification, 1) { Date = "2026-12-29" }, await Service.SignAsync(Asia));
        _routes["sign"] = _ => FakeHttp.Error(-5003);
        Assert.Equal(SignState.AlreadySigned, (await Service.SignAsync(Europe)).State);
    }

    [Fact]
    public async Task Verification_counts_for_the_server_day_of_all_roles()
    {
        await Service.LoginHoyolabAsync(Login);
        var sign = _routes["sign"];
        _routes["sign"] = _ => FakeHttp.Ok("""{"code":"","gt_result":{"risk_code":5001,"gt":"g","challenge":"c","success":1,"is_risk":true}}""");
        // 本机已经是 30 日，官方还在 29 日
        var now = Now.AddMinutes(61);
        Assert.Equal(SignState.NeedVerification, Assert.Single(await Service.AutoSignAsync(now)).Result!.State);
        Assert.Equal(("2026-12-29", "2026-12-29"), (_store.GetAutoSignDate(Asia.Uid), _store.GetAutoSignDate(Europe.Uid)));
        Assert.Empty(await Service.AutoSignAsync(now.AddMinutes(10)));
        Assert.Equal((2, 1), (Count("info"), Count("sign")));

        _routes["info"] = _ => FakeHttp.Ok("""{"total_sign_day":1,"today":"2026-12-30","is_sign":false}""");
        _routes["sign"] = sign;
        Assert.Equal(SignState.Signed, Assert.Single(await Service.AutoSignAsync(now.AddMinutes(20))).Result!.State);
        Assert.Empty(await Service.AutoSignAsync(now.AddMinutes(30)));
        Assert.Equal(2, Count("sign"));
    }

    [Fact]
    public async Task Gacha_auto_sync_skips_global_characters()
    {
        await Service.LoginHoyolabAsync(Login);
        var gacha = new GachaClient(_http.Client, new GachaStore(new Database(Path.Combine(_dir, "data.db"))));
        Assert.Empty(await Service.AutoSyncGachaAsync(gacha, Now));
        Assert.Single(_http.Requests);
    }

    [Fact]
    public void Shows_server_name() => Assert.Equal("Traveler（亚服 800000001）", Asia.DisplayName);
}
