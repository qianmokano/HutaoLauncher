using System.Text;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class MiyousheTests : IDisposable
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);

    private const string Fingerprint = "38d81ef965498";

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly AccountStore _store;
    private readonly Dictionary<string, Func<HttpRequestMessage, string>> _routes = [];
    private readonly FakeHttp _http;

    public MiyousheTests()
    {
        // 加密方式另外测试，这里只要能还原
        static byte[] Flip(byte[] data) => [.. data.Select(x => (byte)(x ^ 0xFF))];
        _store = new AccountStore(new Database(Path.Combine(_dir, "data.db"))) { Protect = Flip, Unprotect = Flip };
        _http = new FakeHttp((request, _) => _routes[request.RequestUri!.Segments[^1]](request));
        _store.DeviceFingerprint = Fingerprint;
        var tokens = 0;
        _routes["exchange"] = _ => FakeHttp.Ok($$$"""{"token":{"token_type":2,"token":"fresh-{{{++tokens}}}"}}""");
        _routes["getUserGameRolesByCookieToken"] = _ => FakeHttp.Ok("""{"list":[{"game_uid":"100000001","region":"cn_gf01","nickname":"旅行者","level":60}]}""");
        _routes["home"] = _ => FakeHttp.Ok("""{"awards":[{"name":"摩拉","cnt":5000},{"name":"原石","cnt":20}]}""");
        _routes["info"] = _ => FakeHttp.Ok("""{"total_sign_day":1,"is_sign":false,"first_bind":false}""");
        _routes["sign"] = _ => FakeHttp.Ok("""{"success":0,"gt":"","challenge":"","risk_code":0,"is_risk":false}""");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private MiyousheService Service => new(_http.Client, _store) { Delay = (_, _) => Task.CompletedTask };

    private int Count(string path) => _http.Requests.Count(x => x.Request.RequestUri!.Segments[^1] == path);

    private void SignedIn() => _store.Save(new Credentials("42", "mid", "stoken-secret", "ltoken-old", "cookie-old"), [Role]);

    [Fact]
    public void Late_refresh_cannot_recreate_or_replace_a_login()
    {
        SignedIn();
        var old = _store.LoadCredentials("42", out var previous)!;
        _store.Delete("42");
        Assert.False(_store.TryRefreshCredentials(old, previous!));
        Assert.Null(_store.LoadCredentials("42"));
        var current = new Credentials("42", "mid", "new-token");
        _store.Save(current, [Role]);
        Assert.False(_store.TryRefreshCredentials(old, previous!));
        Assert.Equal(current, _store.LoadCredentials("42"));
    }

    private sealed class Recorder : IProgress<(QrCode Code, QrState State)>
    {
        public List<(string Ticket, QrState State)> Items { get; } = [];
        public void Report((QrCode Code, QrState State) value) => Items.Add((value.Code.Ticket, value.State));
    }

    [Fact]
    public void Signature_sorts_query_and_uses_exact_body()
    {
        // 期望值由独立的 MD5 工具算出
        Assert.Equal("1700000000,123456,0cea3ef09388c60574ce981a0a397a3d",
            MiyousheProtocol.Sign(MiyousheProtocol.SaltX4, "server=cn_gf01&role_id=100000001", "", 1700000000, "123456"));
        Assert.Equal("1700000000,abc123,2cc30df237d3a4c9b552fd038ced7764",
            MiyousheProtocol.Sign(MiyousheProtocol.SaltPassport, "", """{"a":1}""", 1700000000, "abc123"));
        Assert.Equal("1700000000,abc123,1339330bbead8294cb7eed8e73e20d97", MiyousheProtocol.SignV1(MiyousheProtocol.SaltLK2, 1700000000, "abc123"));
    }

    [Fact]
    public async Task Login_replaces_expired_code_and_saves_encrypted()
    {
        var created = 0;
        var states = new Queue<string>(["Created", "expired", "Created", "Scanned", "Confirmed"]);
        _routes["createQRLogin"] = _ => FakeHttp.Ok($$"""{"url":"https://user.mihoyo.com/qr","ticket":"t{{++created}}"}""");
        _routes["queryQRLoginStatus"] = _ => states.Dequeue() switch
        {
            "expired" => FakeHttp.Error(-3501),
            "Confirmed" => FakeHttp.Ok("""{"status":"Confirmed","tokens":[{"token_type":1,"token":"stoken-secret"}],"user_info":{"aid":"42","mid":"mid"}}"""),
            var x => FakeHttp.Ok($$"""{"status":"{{x}}","tokens":[],"user_info":null}"""),
        };
        var progress = new Recorder();
        await Service.LoginAsync(progress, default);

        Assert.Equal([("t1", QrState.Created), ("t2", QrState.Created), ("t2", QrState.Scanned), ("t2", QrState.Confirmed)], progress.Items);
        Assert.Equal(Role, Assert.Single(_store.LoadRoles()));
        Assert.Equal(new Credentials("42", "mid", "stoken-secret", "fresh-1", "fresh-2"), _store.LoadCredentials("42"));
        foreach (var file in Directory.GetFiles(_dir))
            Assert.DoesNotContain("stoken-secret", Encoding.Latin1.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public async Task Login_stops_when_nobody_scans()
    {
        _routes["createQRLogin"] = _ => FakeHttp.Ok("""{"url":"u","ticket":"t"}""");
        _routes["queryQRLoginStatus"] = _ => FakeHttp.Error(-106);
        await Assert.ThrowsAsync<ApiException>(() => Service.LoginAsync(new Recorder(), default));
        Assert.Equal(5, Count("createQRLogin"));
        Assert.Empty(_store.LoadRoles());
    }

    [Fact]
    public async Task Note_refreshes_credentials_once()
    {
        SignedIn();
        _routes["dailyNote"] = x => x.Headers.GetValues("Cookie").Single().Contains("ltoken_v2=ltoken-old")
            ? FakeHttp.Error(10001, "请登录")
            : FakeHttp.Ok("""
                {"current_resin":150,"max_resin":200,"resin_recovery_time":"24000","finished_task_num":4,"total_task_num":4,"is_extra_task_reward_received":true,
                 "remain_resin_discount_num":1,"resin_discount_num_limit":3,"current_expedition_num":1,"max_expedition_num":5,
                 "expeditions":[{"avatar_side_icon":"x","status":"Ongoing","remained_time":"3600"}],
                 "current_home_coin":100,"max_home_coin":2400,"home_coin_recovery_time":"7200","calendar_url":"",
                 "transformer":{"obtained":true,"recovery_time":{"Day":2,"Hour":0,"Minute":0,"Second":0,"reached":false},"wiki":""}}
                """);
        var note = await Service.GetNoteAsync(Role);
        Assert.Equal((150, 24000, 7200), (note.CurrentResin, note.ResinRecoveryTime, note.HomeCoinRecoveryTime));
        Assert.Equal(3600, Assert.Single(note.Expeditions!).RemainedTime);
        Assert.Equal(2, note.Transformer!.RecoveryTime!.Day);
        Assert.Equal((2, 2), (Count("dailyNote"), Count("exchange")));

        // 首页使用保存的结果，并按时间推算
        var saved = Service.LoadNote(Role)!;
        Assert.Equal((note.FetchedAt, 1, 2), (saved.FetchedAt, saved.Expeditions!.Count, saved.Transformer!.RecoveryTime!.Day));
        Assert.Equal(150, saved.ResinAt(saved.FetchedAt));
        Assert.Equal(151, saved.ResinAt(saved.FetchedAt.AddMinutes(9)));
        Assert.Equal(200, saved.ResinAt(saved.FetchedAt.AddDays(1)));

        // 新凭据已保存，下次不用再换
        await Service.GetNoteAsync(Role);
        Assert.Equal(2, Count("exchange"));
    }

    [Fact]
    public async Task Still_expired_after_refresh_asks_to_login()
    {
        SignedIn();
        _routes["dailyNote"] = _ => FakeHttp.Error(-100);
        var error = await Assert.ThrowsAsync<ApiException>(() => Service.GetNoteAsync(Role));
        Assert.Contains("重新扫码", error.Message);
        Assert.Equal(2, Count("dailyNote"));
        Assert.DoesNotContain("secret", error.ToString());
    }

    [Fact]
    public async Task Note_explains_verification()
    {
        SignedIn();
        _routes["dailyNote"] = _ => FakeHttp.Error(1034, "");
        Assert.Contains("验证", (await Assert.ThrowsAsync<ApiException>(() => Service.GetNoteAsync(Role))).Message);
        Assert.Equal(0, Count("exchange"));
    }

    [Fact]
    public async Task Note_is_loaded_after_captcha()
    {
        SignedIn();
        var service = Service;
        _routes["createVerification"] = _ => FakeHttp.Ok("""{"challenge":"c1","gt":"g1","new_captcha":1,"success":1,"captcha_version":"","v4":null}""");
        _routes["verifyVerification"] = _ => FakeHttp.Ok("""{"challenge":"passed"}""");
        _routes["dailyNote"] = x => x.Headers.TryGetValues("x-rpc-challenge", out var value) && value.Single() == "passed"
            ? FakeHttp.Ok("""{"current_resin":150,"max_resin":200,"resin_recovery_time":"24000"}""")
            : FakeHttp.Error(5003, "");
        var error = await Assert.ThrowsAsync<ApiException>(() => service.GetNoteAsync(Role));
        Assert.True(MiyousheService.NeedsCaptcha(error));

        Assert.Equal(new Captcha("g1", "c1"), await service.CreateCaptchaAsync(Role));
        Assert.Equal(150, (await service.GetNoteAsync(Role, new CaptchaResult("c1x", "v", "v|jordan"))).CurrentResin);
        Assert.Equal(150, service.LoadNote(Role)!.CurrentResin);

        var (request, body) = Assert.Single(_http.Requests, x => x.Request.Method == HttpMethod.Post);
        Assert.Equal("""{"geetest_challenge":"c1x","geetest_validate":"v","geetest_seccode":"v|jordan"}""", body);
        var ds = request.Headers.GetValues("DS").Single().Split(',');
        Assert.Equal(MiyousheProtocol.Sign(MiyousheProtocol.SaltX4, "", body, long.Parse(ds[0]), ds[1]), string.Join(',', ds));
        // 两步的设备、路径和请求编号要一致
        var steps = _http.Requests.Where(x => x.Request.RequestUri!.AbsolutePath.EndsWith("Verification")).Select(x => x.Request.Headers).ToList();
        Assert.Equal(2, steps.Count);
        Assert.All(steps, x =>
        {
            Assert.Equal("/game_record/app/genshin/api/dailyNote", x.GetValues("x-rpc-challenge_path").Single());
            Assert.Equal(FakeHttp.TraceId, x.GetValues("x-rpc-challenge_trace").Single());
            Assert.Equal(Fingerprint, x.GetValues("x-rpc-device_fp").Single());
            Assert.Equal(_store.GetDeviceId(), x.GetValues("x-rpc-device_id").Single());
        });
    }

    [Fact]
    public async Task Device_is_registered_once()
    {
        _store.DeviceFingerprint = "";
        SignedIn();
        _routes["getFp"] = _ => FakeHttp.Ok($$"""{"device_fp":"{{Fingerprint}}","code":200,"msg":"ok"}""");
        await Service.GetSignedAsync(Role);
        await Service.GetSignedAsync(Role);
        Assert.Equal(1, Count("getFp"));
        Assert.Equal(Fingerprint, _store.DeviceFingerprint);
        Assert.All(_http.Requests.Where(x => x.Request.RequestUri!.Segments[^1] == "info"), x => Assert.Equal(Fingerprint, x.Request.Headers.GetValues("x-rpc-device_fp").Single()));
        Assert.DoesNotContain("cookie", string.Concat(_http.Requests.First(x => x.Request.RequestUri!.Segments[^1] == "getFp").Request.Headers.Select(x => x.Key)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Rejected_registration_does_not_block()
    {
        _store.DeviceFingerprint = "";
        SignedIn();
        // 失败时接口仍返回成功，并原样返回提交的值
        _routes["getFp"] = _ => FakeHttp.Ok($$"""{"device_fp":"{{Fingerprint}}","code":403,"msg":"传入的参数有误"}""");
        var service = Service;
        Assert.Null(await service.GetSignedAsync(Role));
        Assert.Null(await service.GetSignedAsync(Role));
        Assert.Equal(1, Count("getFp"));
        Assert.DoesNotContain(_http.Requests, x => x.Request.Headers.Contains("x-rpc-device_fp"));
    }

    [Fact]
    public async Task Captcha_is_submitted_once()
    {
        SignedIn();
        _routes["verifyVerification"] = _ => FakeHttp.Ok("""{"challenge":"passed"}""");
        _routes["dailyNote"] = _ => FakeHttp.Error(5003, "");
        var error = await Assert.ThrowsAsync<ApiException>(() => Service.GetNoteAsync(Role, new CaptchaResult("c", "v", "v|jordan")));
        Assert.Contains("已经完成验证", error.Message);
        Assert.Equal((1, 1), (Count("verifyVerification"), Count("dailyNote")));
    }

    [Fact]
    public async Task Sign_continues_after_captcha()
    {
        SignedIn();
        _routes["sign"] = x => x.Headers.Contains("x-rpc-validate")
            ? FakeHttp.Ok("""{"success":0,"gt":"","challenge":"","is_risk":false}""")
            : FakeHttp.Ok("""{"success":1,"gt":"g","challenge":"c","risk_code":375,"is_risk":true}""");
        Assert.Equal(new Captcha("g", "c"), (await Service.SignAsync(Role)).Captcha);
        Assert.Equal(SignState.Signed, (await Service.SignAsync(Role, new CaptchaResult("c1", "v", "v|jordan"))).State);
        var headers = _http.Requests.Last(x => x.Request.Method == HttpMethod.Post).Request.Headers;
        Assert.Equal(("c1", "v", "v|jordan"), (headers.GetValues("x-rpc-challenge").Single(), headers.GetValues("x-rpc-validate").Single(), headers.GetValues("x-rpc-seccode").Single()));
    }

    [Theory]
    [InlineData("""{"geetest_challenge":"a1","geetest_validate":"b2","geetest_seccode":"b2|jordan"}""", true)]
    [InlineData("""{"geetest_challenge":"a1","geetest_validate":"b2"}""", false)]
    [InlineData("""{"geetest_challenge":"a1\r\nCookie: x","geetest_validate":"b2","geetest_seccode":"b2|jordan"}""", false)]
    [InlineData("false", false)]
    public void Captcha_result_is_checked(string json, bool valid)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(valid ? new CaptchaResult("a1", "b2", "b2|jordan") : null, CaptchaResult.Parse(document.RootElement));
    }

    [Fact]
    public async Task Signs_once_and_reports_reward()
    {
        SignedIn();
        Assert.Equal(new SignResult(SignState.Signed, 2, "原石 ×20"), await Service.SignAsync(Role));
        var (request, body) = Assert.Single(_http.Requests, x => x.Request.Method == HttpMethod.Post);
        Assert.Equal("hk4e", request.Headers.GetValues("x-rpc-signgame").Single());
        Assert.Contains("cookie_token_v2=cookie-old", request.Headers.GetValues("Cookie").Single());
        Assert.Contains("\"uid\":\"100000001\"", body);
        var ds = request.Headers.GetValues("DS").Single().Split(',');
        Assert.Equal(MiyousheProtocol.Sign(MiyousheProtocol.SaltX6, "", body, long.Parse(ds[0]), ds[1]), string.Join(',', ds));
    }

    [Fact]
    public async Task Does_not_submit_when_already_signed()
    {
        SignedIn();
        _routes["info"] = _ => FakeHttp.Ok("""{"total_sign_day":2,"is_sign":true}""");
        Assert.Equal(SignState.AlreadySigned, (await Service.SignAsync(Role)).State);
        Assert.Equal(new SignResult(SignState.AlreadySigned, 2, "原石 ×20"), await Service.GetSignedAsync(Role));
        Assert.Equal(0, Count("sign"));
    }

    [Theory]
    [InlineData("""{"retcode":0,"message":"OK","data":{"success":1,"gt":"g","challenge":"c","risk_code":375,"is_risk":true}}""", SignState.NeedVerification)]
    [InlineData("""{"retcode":-5003,"message":"已签到","data":null}""", SignState.AlreadySigned)]
    public async Task Sign_result_is_not_mistaken_for_success(string response, SignState expected)
    {
        SignedIn();
        _routes["sign"] = _ => response;
        Assert.Equal(expected, (await Service.SignAsync(Role)).State);
        Assert.Equal(1, Count("sign"));
    }

    [Fact]
    public async Task Failed_sign_is_not_retried()
    {
        SignedIn();
        _routes["sign"] = _ => FakeHttp.Error(-500001);
        await Assert.ThrowsAsync<ApiException>(() => Service.SignAsync(Role));
        Assert.Equal(1, Count("sign"));
    }

    private static readonly DateTimeOffset BeijingEvening = DateTimeOffset.Parse("2026-12-29T15:00:00Z");

    [Fact]
    public async Task Auto_sign_runs_once_per_beijing_day()
    {
        SignedIn();
        Assert.Equal(SignState.Signed, Assert.Single(await Service.AutoSignAsync(BeijingEvening)).Result!.State);
        Assert.Empty(await Service.AutoSignAsync(BeijingEvening.AddMinutes(59)));
        Assert.Equal(1, Count("sign"));
        Assert.Single(await Service.AutoSignAsync(BeijingEvening.AddMinutes(60)));
        Assert.Equal(2, Count("sign"));
    }

    [Theory]
    [InlineData(true, SignState.AlreadySigned)]
    [InlineData(false, SignState.Signed)]
    public async Task Auto_sign_waits_for_the_server_day_when_clock_is_fast(bool signed, SignState state)
    {
        SignedIn();
        string Info(string day, bool signed) => FakeHttp.Ok($$"""{"total_sign_day":1,"today":"{{day}}","is_sign":{{(signed ? "true" : "false")}},"first_bind":false}""");
        // 本机已经是 30 日，官方还在 29 日
        var now = BeijingEvening.AddMinutes(61);
        _routes["info"] = _ => Info("2026-12-29", signed);
        Assert.Equal(state, Assert.Single(await Service.AutoSignAsync(now)).Result!.State);
        _routes["info"] = _ => Info("2026-12-30", false);
        Assert.Equal(SignState.Signed, Assert.Single(await Service.AutoSignAsync(now.AddMinutes(10))).Result!.State);
        Assert.Empty(await Service.AutoSignAsync(now.AddMinutes(20)));
        Assert.Equal(signed ? 1 : 2, Count("sign"));
    }

    [Theory]
    [InlineData("""{"retcode":0,"message":"OK","data":{"success":1,"gt":"g","challenge":"c","risk_code":375,"is_risk":true}}""")]
    [InlineData("""{"retcode":-500001,"message":"error","data":null}""")]
    public async Task Auto_sign_failure_counts_for_the_server_day(string response)
    {
        SignedIn();
        string Info(string day) => FakeHttp.Ok($$"""{"total_sign_day":1,"today":"{{day}}","is_sign":false,"first_bind":false}""");
        // 本机已经是 30 日，官方还在 29 日
        var now = BeijingEvening.AddMinutes(61);
        var sign = _routes["sign"];
        _routes["info"] = _ => Info("2026-12-29");
        _routes["sign"] = _ => response;
        Assert.False(Assert.Single(await Service.AutoSignAsync(now)).WillRetry);
        Assert.Equal("2026-12-29", _store.GetAutoSignDate(Role.Uid));
        // 官方还是同一天时只查询，不再提交
        Assert.Empty(await Service.AutoSignAsync(now.AddMinutes(10)));
        Assert.Equal(1, Count("sign"));

        _routes["info"] = _ => Info("2026-12-30");
        _routes["sign"] = sign;
        Assert.Equal(SignState.Signed, Assert.Single(await Service.AutoSignAsync(now.AddMinutes(20))).Result!.State);
        Assert.Empty(await Service.AutoSignAsync(now.AddMinutes(30)));
        Assert.Equal(2, Count("sign"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replaced_credentials_are_overwritten(bool refresh)
    {
        // 新的比旧的短，不覆盖时会留下旧的末尾
        _store.Save(new Credentials("42", "mid", "stoken", "ltoken", new string('x', 200) + "OLD-SECRET"), [Role]);
        var current = new Credentials("42", "mid", "stoken", "l", "c");
        _store.LoadCredentials("42", out var previous);
        if (refresh)
            Assert.True(_store.TryRefreshCredentials(current, previous!));
        else
            _store.Save(current, [Role]);
        Assert.Equal(current, _store.LoadCredentials("42"));
        var old = Encoding.Latin1.GetString("OLD-SECRET".Select(x => (byte)(x ^ 0xFF)).ToArray());
        foreach (var file in Directory.GetFiles(_dir))
            Assert.DoesNotContain(old, Encoding.Latin1.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Auto_sign_retries_only_roles_that_failed_to_connect()
    {
        var other = Role with { Uid = "100000002", Level = 50 };
        _store.Save(new Credentials("42", "mid", "stoken-secret", "ltoken-old", "cookie-old"), [Role, other]);
        var info = _routes["info"];
        _routes["info"] = x => x.RequestUri!.Query.Contains(other.Uid) ? throw new HttpRequestException("offline") : info(x);
        var attempts = await Service.AutoSignAsync(BeijingEvening);
        Assert.Equal([(Role, false), (other, true)], attempts.Select(x => (x.Role, x.WillRetry)));

        _routes["info"] = info;
        Assert.Equal(other, Assert.Single(await Service.AutoSignAsync(BeijingEvening)).Role);
        Assert.Empty(await Service.AutoSignAsync(BeijingEvening));
        Assert.Equal(2, Count("sign"));
    }

    [Theory]
    [InlineData("""{"retcode":0,"message":"OK","data":{"success":1,"gt":"g","challenge":"c","risk_code":375,"is_risk":true}}""")]
    [InlineData("""{"retcode":-500001,"message":"error","data":null}""")]
    [InlineData("<html>")]
    public async Task Auto_sign_stops_for_the_day_on_other_failures(string response)
    {
        SignedIn();
        _routes["sign"] = _ => response;
        Assert.False(Assert.Single(await Service.AutoSignAsync(BeijingEvening)).WillRetry);
        Assert.Empty(await Service.AutoSignAsync(BeijingEvening));
        Assert.Equal(1, Count("sign"));
    }

    [Fact]
    public async Task Gacha_link_only_sends_stoken()
    {
        SignedIn();
        _routes["genAuthKey"] = _ => FakeHttp.Ok("""{"sign_type":2,"authkey_ver":1,"authkey":"a+b/c="}""");
        var url = await Service.CreateGachaUrlAsync(Role);

        var (request, body) = Assert.Single(_http.Requests);
        Assert.Equal("https://api-takumi.mihoyo.com/binding/api/genAuthKey", request.RequestUri!.AbsoluteUri);
        Assert.Equal("""{"auth_appid":"webview_gacha","game_biz":"hk4e_cn","game_uid":"100000001","region":"cn_gf01"}""", body);
        Assert.Equal("mid=mid;stoken=stoken-secret", request.Headers.GetValues("Cookie").Single());
        var ds = request.Headers.GetValues("DS").Single().Split(',');
        Assert.Equal(MiyousheProtocol.SignV1(MiyousheProtocol.SaltLK2, long.Parse(ds[0]), ds[1]), string.Join(',', ds));
        Assert.StartsWith("https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog?", url.Page(301, 1, 0).AbsoluteUri);
        Assert.Contains("&authkey=a%2Bb%2Fc%3D&", url.Page(301, 1, 0).AbsoluteUri);
    }

    [Fact]
    public async Task Gacha_auto_sync_runs_once_a_day_and_retries_when_offline()
    {
        SignedIn();
        var gacha = new GachaClient(_http.Client, new GachaStore(new Database(Path.Combine(_dir, "data.db")))) { Delay = (_, _) => Task.CompletedTask };
        _routes["genAuthKey"] = _ => throw new HttpRequestException("offline");
        Assert.True(Assert.Single(await Service.AutoSyncGachaAsync(gacha, BeijingEvening)).WillRetry);

        _routes["genAuthKey"] = _ => FakeHttp.Ok("""{"authkey":"key"}""");
        _routes["getGachaLog"] = x => FakeHttp.Ok(x.RequestUri!.Query.Contains("gacha_type=301")
            ? """{"list":[{"uid":"100000001","id":"5","gacha_type":"301","item_id":"10000089","name":"芙宁娜","item_type":"角色","rank_type":"5","time":"2026-12-01 10:00:00"}]}"""
            : """{"list":[]}""");
        Assert.Equal(1, Assert.Single(await Service.AutoSyncGachaAsync(gacha, BeijingEvening)).Added);
        Assert.Empty(await Service.AutoSyncGachaAsync(gacha, BeijingEvening));
        Assert.Equal(0, Assert.Single(await Service.AutoSyncGachaAsync(gacha, BeijingEvening.AddDays(1))).Added);
    }

    [Fact]
    public async Task Gacha_auto_sync_stops_for_the_day_when_refused()
    {
        SignedIn();
        var gacha = new GachaClient(_http.Client, new GachaStore(new Database(Path.Combine(_dir, "data.db"))));
        _routes["genAuthKey"] = _ => FakeHttp.Error(-10001, "invalid request");
        var error = Assert.Single(await Service.AutoSyncGachaAsync(gacha, BeijingEvening)).Error!;
        Assert.DoesNotContain("secret", error.ToString());
        Assert.Empty(await Service.AutoSyncGachaAsync(gacha, BeijingEvening));
        Assert.Equal(1, Count("genAuthKey"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Late_note_cannot_recreate_cache_after_logout(bool signInAgain)
    {
        SignedIn();
        _routes["dailyNote"] = _ =>
        {
            _store.Delete(Role.Aid);
            if (signInAgain)
                SignedIn();
            return FakeHttp.Ok("""{"current_resin":150,"max_resin":200,"resin_recovery_time":"24000"}""");
        };
        await Service.GetNoteAsync(Role);
        Assert.Null(_store.LoadNote(Role.Uid));
    }

    [Fact]
    public async Task Logout_always_deletes_local_credentials()
    {
        SignedIn();
        var session = _store.SessionOf(Role);
        _store.SaveNote(session, new DailyNote(1, 200, 0, 0, 0, false, 0, 0, 0, 0, null, 0, 0, 0, null));
        _store.SetAutoSignDate(session, "2026-12-29");
        _store.SetGachaSyncDate(session, "2026-12-29");
        _store.SetRecordSyncTime(session, BeijingEvening);
        _routes["logout"] = _ => FakeHttp.Error(-1);
        await Service.LogoutAsync("42");
        Assert.Empty(_store.LoadRoles());
        Assert.Null(_store.LoadCredentials("42"));
        Assert.Null(_store.LoadNote(Role.Uid));
        Assert.Null(_store.GetAutoSignDate(Role.Uid));
        Assert.Null(_store.GetGachaSyncDate(Role.Uid));
        Assert.Null(_store.GetRecordSyncTime(Role.Uid));
        Assert.Equal(1, Count("logout"));
    }

    [Fact]
    public void Device_id_is_stable() => Assert.Equal(_store.GetDeviceId(), _store.GetDeviceId());

    [Fact]
    public void Credentials_never_print_tokens() => Assert.DoesNotContain("secret", new Credentials("42", "mid", "secret", "secret", "secret").ToString());
}
