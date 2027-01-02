using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HutaoLauncher.Core.Web;
using P = HutaoLauncher.Core.Miyoushe.MiyousheProtocol;

namespace HutaoLauncher.Core.Miyoushe;

/// <summary>米游社接口，不保存任何状态。</summary>
public sealed class MiyousheClient(HttpClient http, string deviceId)
{
    private const string Passport = "https://passport-api.mihoyo.com/account/";
    private const string Record = "https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/";
    private const string Card = "https://api-takumi-record.mihoyo.com/game_record/app/card/wapi/";
    private const string Calculator = "https://api-takumi.mihoyo.com/event/e20200928calculate/";
    private const string Ledger = "https://hk4e-api.mihoyo.com/event/ys_ledger/";
    private const string Luna = "https://api-takumi.mihoyo.com/event/luna/hk4e/";

    /// <summary>为 null 时不发送。</summary>
    internal string? DeviceFingerprint { get; set; }

    private static readonly string LifecycleId = Guid.NewGuid().ToString();

    private sealed record TokenData(int TokenType, string Token);

    private sealed record UserData(string Aid, string Mid);

    private sealed record QrStatusData(string Status, List<TokenData>? Tokens, UserData? UserInfo);

    private sealed record ExchangeData(TokenData Token);

    private sealed record RoleData(string GameUid, string Region, string Nickname, int Level);

    private sealed record RoleList(List<RoleData>? List);

    private sealed record SignInfo(int TotalSignDay, bool IsSign, bool FirstBind, string? Today);

    private sealed record Award(string Name, int Cnt);

    private sealed record SignHome(List<Award>? Awards);

    private sealed record SignData(int Success, string? Gt, string? Challenge, bool IsRisk);

    private sealed record VerifyData(string Challenge);

    private sealed record AuthKeyData(string? Authkey);

    // ---- 设备 ----
    private sealed record FingerprintData(int Code, string? DeviceFp);

    /// <summary>
    /// 登记这台设备并取得标识，缺少它时便笺接口会拒绝查询（5003），验证结果也不会被接受（10306）。
    /// 只提交真实的信息，不冒充手机。
    /// </summary>
    public async Task<string> RegisterDeviceAsync(CancellationToken ct = default)
    {
        var fields = new JsonObject
        {
            ["userAgent"] = P.UserAgent,
            ["browserTimeZone"] = TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var zone) ? zone : TimeZoneInfo.Local.Id,
            ["browserLanguage"] = "zh-CN",
            ["hardwareConcurrency"] = $"{Environment.ProcessorCount}",
        };
        var body = new JsonObject
        {
            ["device_id"] = deviceId,
            ["seed_id"] = Guid.NewGuid().ToString(),
            ["seed_time"] = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            ["platform"] = P.FingerprintPlatform,
            // 首次登记用随机值，由服务器换成正式的
            ["device_fp"] = RandomNumberGenerator.GetHexString(13, lowercase: true),
            ["app_name"] = "bbs_cn",
            ["ext_fields"] = fields.ToJsonString(),
        }.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, "https://public-data-api.mihoyo.com/device-fp/api/getFp") { Content = Json(body) };
        Add(request, ("User-Agent", P.UserAgent));
        var data = await SendAsync<FingerprintData>(request, ct).ConfigureAwait(false);
        // 失败时会原样返回随机值，不能使用
        return data is { Code: 200, DeviceFp: { Length: 13 } value } && value.All(char.IsAsciiHexDigit) ? value
            : throw new ApiException(ApiException.Network, $"米哈游没有登记这台设备（{data.Code}）");
    }

    // ---- 登录 ----
    public Task<QrCode> CreateQrAsync(CancellationToken ct = default)
        => SendAsync<QrCode>(QrRequest("createQRLogin", "{}"), ct);

    /// <summary>查询扫码状态；手机上确认后同时返回凭据。</summary>
    public async Task<(QrState State, Credentials? Credentials)> QueryQrAsync(QrCode code, CancellationToken ct = default)
    {
        var data = await SendAsync<QrStatusData>(QrRequest("queryQRLoginStatus", new JsonObject { ["ticket"] = code.Ticket }.ToJsonString()), ct).ConfigureAwait(false);
        if (data.Status != "Confirmed")
            return (data.Status == "Scanned" ? QrState.Scanned : QrState.Created, null);
        var token = data.Tokens?.FirstOrDefault(x => x.TokenType == P.TokenSToken)?.Token;
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(data.UserInfo?.Aid) || string.IsNullOrEmpty(data.UserInfo.Mid))
            throw new ApiException(ApiException.Network, "米游社没有返回可用的登录凭据，接口可能已经变化。");
        return (QrState.Confirmed, new Credentials(data.UserInfo.Aid, data.UserInfo.Mid, token));
    }

    /// <summary>用 SToken 换取新的 LToken 和 CookieToken。</summary>
    public async Task<Credentials> RefreshAsync(Credentials x, CancellationToken ct = default) => x with
    {
        LToken = await ExchangeAsync(x, P.TokenLToken, ct).ConfigureAwait(false),
        CookieToken = await ExchangeAsync(x, P.TokenCookieToken, ct).ConfigureAwait(false),
    };

    private async Task<string> ExchangeAsync(Credentials x, int target, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["dst_token_type"] = target,
            ["src_token"] = new JsonObject { ["token"] = x.SToken, ["token_type"] = P.TokenSToken },
            ["mid"] = x.Mid,
        }.ToJsonString();
        var data = await SendAsync<ExchangeData>(PassportRequest("ma-cn-session/app/exchange", body), ct).ConfigureAwait(false);
        return data.Token.Token;
    }

    /// <summary>让官方作废 SToken。</summary>
    public Task LogoutAsync(Credentials x, CancellationToken ct = default) => SendAsync<JsonElement>(PassportRequest("ma-cn-session/app/logout",
        new JsonObject { ["mid"] = x.Mid, ["token"] = new JsonObject { ["token"] = x.SToken, ["token_type"] = P.TokenSToken } }.ToJsonString()), ct);

    // ---- 角色和便笺 ----
    public async Task<List<GameRole>> GetRolesAsync(Credentials x, CancellationToken ct = default)
    {
        var request = Get($"https://passport-api.mihoyo.com/binding/api/getUserGameRolesByCookieToken?game_biz={P.GameBiz}", x);
        request.Headers.Add("Referer", "https://act.mihoyo.com/");
        var data = await SendAsync<RoleList>(request, ct).ConfigureAwait(false);
        return [.. (data.List ?? []).Select(r => new GameRole(r.GameUid, x.Aid, r.Region, r.Nickname, r.Level))];
    }

    /// <param name="challenge">完成验证后由 <see cref="VerifyCaptchaAsync"/> 得到。</param>
    public async Task<DailyNote> GetNoteAsync(Credentials x, GameRole role, string? challenge = null, CancellationToken ct = default)
    {
        try
        {
            var note = await SendAsync<DailyNote>(RecordRequest(x, role, NotePath, "", challenge), ct).ConfigureAwait(false);
            return note with { FetchedAt = DateTimeOffset.Now };
        }
        catch (ApiException e) when (NeedsCaptcha(e))
        {
            throw new ApiException(e.Code, challenge is null
                ? $"米游社要求验证，完成后才能查看便笺。（{e.Code}）"
                : $"已经完成验证，但米游社仍然没有返回便笺。请稍后再试，或在米游社 App 里查看一次实时便笺。（{e.Code}）")
            {
                TraceId = e.TraceId,
            };
        }
        catch (ApiException e) when (e.Code is 10102 or 10104)
        {
            throw new ApiException(e.Code, $"实时便笺没有开启，请在米游社 App 的“我的角色”中开启。（{e.Code}）");
        }
    }

    internal const string NotePath = "dailyNote";

    /// <summary>查询战绩，返回原始内容。</summary>
    /// <param name="query">角色以外的参数，以 &amp; 开头。</param>
    /// <param name="body">不为 null 时用 POST 提交，内容是角色以外的参数。</param>
    public async Task<JsonElement> GetRecordAsync(Credentials x, GameRole role, string path, string query, string? challenge = null, CancellationToken ct = default, JsonObject? body = null)
    {
        try
        {
            return await SendAsync<JsonElement>(body is null ? RecordRequest(x, role, path, query, challenge) : RecordPostRequest(x, role, path, body, challenge), ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (NeedsCaptcha(e))
        {
            throw new ApiException(e.Code, challenge is null
                ? $"米游社要求验证，完成后才能查看战绩。（{e.Code}）"
                : $"已经完成验证，但米游社仍然没有返回战绩。请稍后再试，或在米游社 App 里查看一次战绩。（{e.Code}）")
            {
                TraceId = e.TraceId,
            };
        }
        catch (ApiException e) when (e.Code == 10102)
        {
            throw new ApiException(e.Code, $"战绩没有公开，请在米游社 App 的“我的角色”中开启。（{e.Code}）");
        }
    }

    private HttpRequestMessage RecordRequest(Credentials x, GameRole role, string path, string extra, string? challenge)
    {
        var query = $"role_id={role.Uid}&server={role.Region}{extra}";
        var request = Get($"{Record}{path}?{query}", x);
        request.Headers.Add("Referer", "https://webstatic.mihoyo.com/");
        AddWebHeaders(request, "5", P.SaltX4, query, "");
        if (challenge is not null)
            Add(request, ("x-rpc-challenge", challenge));
        return request;
    }

    private HttpRequestMessage RecordPostRequest(Credentials x, GameRole role, string path, JsonObject extra, string? challenge)
    {
        var body = RecordBody(role, extra);
        var request = new HttpRequestMessage(HttpMethod.Post, Record + path) { Content = Json(body) };
        Add(request, ("User-Agent", P.UserAgent), ("Cookie", x.Cookie), ("Referer", "https://webstatic.mihoyo.com/"));
        AddDevice(request);
        AddWebHeaders(request, "5", P.SaltX4, "", body);
        if (challenge is not null)
            Add(request, ("x-rpc-challenge", challenge));
        return request;
    }

    /// <summary>换新凭据后会用同样的参数再请求一次，所以不修改 <paramref name="extra"/>。</summary>
    internal static string RecordBody(GameRole role, JsonObject extra)
    {
        var body = (JsonObject)extra.DeepClone();
        body["role_id"] = role.Uid;
        body["server"] = role.Region;
        return body.ToJsonString();
    }

    // ---- 旅行札记 ----
    /// <param name="month">0 是本月。</param>
    public async Task<JsonElement> GetLedgerAsync(Credentials x, GameRole role, int month, CancellationToken ct = default)
    {
        // 这个接口不用签名
        var request = Get($"{Ledger}monthInfo?month={month}&bind_uid={role.Uid}&bind_region={role.Region}&bbs_presentation_style=fullscreen&bbs_auth_required=true&mys_source=GameRecord", x);
        Add(request, ("Referer", "https://webstatic.mihoyo.com/"), ("X-Requested-With", "com.mihoyo.hyperion"));
        try
        {
            return await SendAsync<JsonElement>(request, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (NeedsCaptcha(e))
        {
            // 启动器里的验证只用于战绩接口，换成别的错误码，避免界面提供
            throw new ApiException(ApiException.Network, $"米游社要求验证，请在米游社 App 里查看一次旅行札记，完成验证后再刷新。（{e.Code}）");
        }
    }

    // ---- 养成计算器 ----
    public Task<JsonElement> PostCalculatorAsync(Credentials x, string path, JsonObject data, CancellationToken ct = default)
    {
        var body = data.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, Calculator + path) { Content = Json(body) };
        Add(request, ("User-Agent", P.UserAgent), ("Cookie", x.Cookie), ("Referer", "https://webstatic.mihoyo.com/"));
        AddDevice(request);
        AddWebHeaders(request, "5", P.SaltX4, "", body);
        return SendAsync<JsonElement>(request, ct);
    }

    // ---- 祈愿记录 ----
    /// <summary>用 SToken 换取查询祈愿记录的 authkey，和游戏里打开祈愿历史时用的一样。不能写入日志或显示。</summary>
    public async Task<string> CreateAuthKeyAsync(Credentials x, GameRole role, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["auth_appid"] = "webview_gacha",
            ["game_biz"] = P.GameBiz,
            ["game_uid"] = role.Uid,
            ["region"] = role.Region,
        }.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api-takumi.mihoyo.com/binding/api/genAuthKey") { Content = Json(body) };
        // 这个接口只认 SToken，不带其他凭据
        Add(request, ("User-Agent", P.UserAgent), ("Cookie", $"mid={x.Mid};stoken={x.SToken}"), ("Referer", "https://webstatic.mihoyo.com/"),
            ("DS", P.SignV1(P.SaltLK2)), ("x-rpc-app_version", P.AppVersion), ("x-rpc-client_type", "5"), ("X-Requested-With", "com.mihoyo.hyperion"));
        AddDevice(request);
        var data = await SendAsync<AuthKeyData>(request, ct).ConfigureAwait(false);
        return !string.IsNullOrEmpty(data.Authkey) ? data.Authkey
            : throw new ApiException(ApiException.Network, "米游社没有返回祈愿记录的查询凭据，接口可能已经变化。");
    }

    // ---- 人机验证 ----
    /// <summary>便笺和战绩接口要求验证时的错误码。</summary>
    public static bool NeedsCaptcha(ApiException e) => e.Code is 1034 or 5003 or 10035 or 10041;

    /// <param name="path">触发验证的接口，两步要一致。</param>
    /// <param name="traceId">被拒绝的请求的编号，两步要一致。</param>
    public async Task<Captcha> CreateCaptchaAsync(Credentials x, string path, string? traceId = null, CancellationToken ct = default)
    {
        const string query = "is_high=true";
        var request = Get($"{Card}createVerification?{query}", x);
        request.Headers.Add("Referer", "https://webstatic.mihoyo.com/");
        AddWebHeaders(request, "5", P.SaltX4, query, "");
        AddChallengeHeaders(request, path, traceId);
        var captcha = await SendAsync<Captcha>(request, ct).ConfigureAwait(false);
        return !string.IsNullOrEmpty(captcha.Gt) && !string.IsNullOrEmpty(captcha.Challenge) ? captcha
            : throw new ApiException(ApiException.Network, "米游社没有返回可用的验证，请在米游社 App 里完成。");
    }

    /// <summary>提交验证结果，返回重新查询时要带上的值。</summary>
    public async Task<string> VerifyCaptchaAsync(Credentials x, CaptchaResult result, string path, string? traceId = null, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["geetest_challenge"] = result.Challenge,
            ["geetest_validate"] = result.Validate,
            ["geetest_seccode"] = result.Seccode,
        }.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Card}verifyVerification") { Content = Json(body) };
        Add(request, ("User-Agent", P.UserAgent), ("Cookie", x.Cookie), ("Referer", "https://webstatic.mihoyo.com/"));
        AddDevice(request);
        AddWebHeaders(request, "5", P.SaltX4, "", body);
        AddChallengeHeaders(request, path, traceId);
        try
        {
            return (await SendAsync<VerifyData>(request, ct).ConfigureAwait(false)).Challenge;
        }
        catch (ApiException e) when (e.Code == 10306)
        {
            throw new ApiException(e.Code, $"米游社没有接受这次验证，请再试一次。（{e.Code}）");
        }
    }

    /// <summary>说明验证是哪个接口触发的，2 是原神。路径不能带域名，否则提交时会返回 10306。</summary>
    private static void AddChallengeHeaders(HttpRequestMessage request, string path, string? traceId)
    {
        Add(request, ("x-rpc-challenge_game", "2"), ("x-rpc-challenge_path", new Uri(Record + path).AbsolutePath), ("x-rpc-page", "/ys"));
        if (!string.IsNullOrEmpty(traceId))
            Add(request, ("x-rpc-challenge_trace", traceId));
    }

    // ---- 签到 ----
    /// <summary>只查询，不会签到。</summary>
    public async Task<SignResult?> GetSignedAsync(Credentials x, GameRole role, CancellationToken ct = default)
    {
        var info = await GetSignInfoAsync(x, role, ct).ConfigureAwait(false);
        return info.FirstBind ? new SignResult(SignState.NotBound)
            : info.IsSign ? new SignResult(SignState.AlreadySigned, info.TotalSignDay, await GetRewardAsync(x, info.TotalSignDay, ct).ConfigureAwait(false))
            : null;
    }

    /// <summary>签到一次。先查询状态，已签到时不再提交；提交后无论结果如何都不重试。</summary>
    /// <param name="captcha">上次签到要求的验证的结果。</param>
    /// <param name="handledDate">官方仍是这一天时不提交，返回 null。</param>
    public async Task<SignResult?> SignAsync(Credentials x, GameRole role, CaptchaResult? captcha = null, string? handledDate = null, CancellationToken ct = default)
    {
        var info = await GetSignInfoAsync(x, role, ct).ConfigureAwait(false);
        if (handledDate is not null && info.Today == handledDate)
            return null;
        if (info.FirstBind)
            return new SignResult(SignState.NotBound) { Date = info.Today };
        if (info.IsSign)
            return new SignResult(SignState.AlreadySigned, info.TotalSignDay) { Date = info.Today };

        var body = new JsonObject { ["act_id"] = P.SignActId, ["lang"] = "zh-cn", ["region"] = role.Region, ["uid"] = role.Uid }.ToJsonString();
        var request = new HttpRequestMessage(HttpMethod.Post, Luna + "sign") { Content = Json(body) };
        AddSignHeaders(request, x);
        AddWebHeaders(request, "2", P.SaltX6, "", body);
        if (captcha is not null)
            Add(request, ("x-rpc-challenge", captcha.Challenge), ("x-rpc-validate", captcha.Validate), ("x-rpc-seccode", captcha.Seccode));
        SignData data;
        try
        {
            data = await SendAsync<SignData>(request, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (e.Code == -5003)
        {
            return new SignResult(SignState.AlreadySigned, info.TotalSignDay) { Date = info.Today };
        }
        catch (ApiException e)
        {
            e.SignDate = info.Today;
            throw;
        }
        // 触发风控时 retcode 仍是 0，不能当成签到成功
        if (data.Success != 0 || data.IsRisk || !string.IsNullOrEmpty(data.Gt))
            return new SignResult(SignState.NeedVerification, info.TotalSignDay,
                Captcha: string.IsNullOrEmpty(data.Gt) || string.IsNullOrEmpty(data.Challenge) ? null : new Captcha(data.Gt, data.Challenge)) { Date = info.Today };
        var days = info.TotalSignDay + 1;
        return new SignResult(SignState.Signed, days, await GetRewardAsync(x, days, ct).ConfigureAwait(false)) { Date = info.Today };
    }

    private Task<SignInfo> GetSignInfoAsync(Credentials x, GameRole role, CancellationToken ct)
    {
        var request = Get($"{Luna}info?lang=zh-cn&act_id={P.SignActId}&region={role.Region}&uid={role.Uid}", x);
        AddSignHeaders(request, x);
        return SendAsync<SignInfo>(request, ct);
    }

    /// <summary>奖励只用于显示，查不到时不影响签到结果。</summary>
    private async Task<string?> GetRewardAsync(Credentials x, int days, CancellationToken ct)
    {
        try
        {
            var request = Get($"{Luna}home?lang=zh-cn&act_id={P.SignActId}", x);
            AddSignHeaders(request, x);
            var home = await SendAsync<SignHome>(request, ct).ConfigureAwait(false);
            return days > 0 && home.Awards?.ElementAtOrDefault(days - 1) is { } award ? $"{award.Name} ×{award.Cnt}" : null;
        }
        catch (ApiException)
        {
            return null;
        }
    }

    // ---- 请求 ----
    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        using (request)
            return await MihoyoApi.SendAsync<T>(http, request, ct).ConfigureAwait(false);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static string Sign(string salt, string query, string body)
        => P.Sign(salt, query, body, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), P.NewNonce(salt));

    private HttpRequestMessage Get(string url, Credentials x)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        Add(request, ("User-Agent", P.UserAgent), ("Cookie", x.Cookie));
        AddDevice(request);
        return request;
    }

    private void AddSignHeaders(HttpRequestMessage request, Credentials x)
    {
        Add(request, ("Referer", "https://act.mihoyo.com/"), ("Origin", "https://act.mihoyo.com"), ("x-rpc-signgame", "hk4e"));
        if (request.Method != HttpMethod.Post)
            return;
        Add(request, ("User-Agent", P.UserAgent), ("Cookie", x.Cookie));
        AddDevice(request);
    }

    private void AddDevice(HttpRequestMessage request)
    {
        Add(request, ("x-rpc-device_id", deviceId));
        if (DeviceFingerprint is { } value)
            Add(request, ("x-rpc-device_fp", value));
    }

    private static void AddWebHeaders(HttpRequestMessage request, string clientType, string salt, string query, string body)
        => Add(request, ("DS", Sign(salt, query, body)), ("x-rpc-app_version", P.AppVersion), ("x-rpc-client_type", clientType),
            ("X-Requested-With", "com.mihoyo.hyperion"));

    private HttpRequestMessage QrRequest(string path, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Passport}ma-cn-passport/app/{path}") { Content = Json(body) };
        Add(request, ("User-Agent", $"Mozilla/5.0 miHoYoBBS/{P.AppVersion} Capture/2.2.0"), ("DS", Sign(P.SaltX4, "", body)),
            ("x-rpc-client_type", "3"), ("x-rpc-app_version", P.AppVersion), ("x-rpc-sdk_version", P.AppVersion), ("x-rpc-account_version", P.AppVersion),
            ("x-rpc-app_id", P.PassportAppId), ("x-rpc-game_biz", "bbs_cn"), ("x-rpc-device_id", deviceId),
            ("x-rpc-device_name", "HutaoLauncher"), ("x-rpc-device_model", "Windows"));
        return request;
    }

    private HttpRequestMessage PassportRequest(string path, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Passport + path) { Content = Json(body) };
        Add(request, ("User-Agent", P.UserAgent), ("DS", Sign(P.SaltPassport, "", body)),
            ("x-rpc-client_type", "2"), ("x-rpc-app_version", P.AppVersion), ("x-rpc-sdk_version", P.PassportSdkVersion), ("x-rpc-account_version", P.PassportSdkVersion),
            ("x-rpc-app_id", P.PassportAppId), ("x-rpc-game_biz", "bbs_cn"), ("x-rpc-device_id", deviceId), ("x-rpc-lifecycle_id", LifecycleId),
            ("x-rpc-device_name", "HutaoLauncher"), ("x-rpc-device_model", "Windows"), ("x-rpc-sys_version", "12"));
        return request;
    }

    private static void Add(HttpRequestMessage request, params (string Name, string Value)[] headers)
    {
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
    }
}
