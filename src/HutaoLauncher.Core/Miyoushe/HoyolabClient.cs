using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Miyoushe;

/// <summary>
/// 国际服使用的 HoYoLAB 接口，不保存任何状态。失效时先检查这里的地址、版本号和活动 ID。
/// 取值参考 Scighost/Starward 和 seriaati/genshin.py（均为 MIT）。
/// </summary>
public sealed class HoyolabClient(HttpClient http)
{
    private const string Record = "https://sg-act-public-api.hoyolab.com/event/game_record/app/genshin/api/";
    private const string Calculator = "https://sg-public-api.hoyolab.com/event/e20200928calculate/";
    private const string Ledger = "https://sg-hk4e-api.hoyolab.com/event/ysledgeros/";
    private const string Sol = "https://sg-hk4e-api.hoyolab.com/event/sol/";
    private const string SignActId = "e202102251931481";
    private const string AppVersion = "4.24.0";
    private const string UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) miHoYoBBSOversea/{AppVersion}";
    internal const string SignPage = $"https://act.hoyolab.com/ys/event/signin-sea-v3/index.html?act_id={SignActId}";

    /// <summary>账号没有创建过角色。</summary>
    private const int NoRole = -10002;
    private const int AlreadySigned = -5003;

    private sealed record RoleData(string GameUid, string Region, string Nickname, int Level);

    private sealed record RoleList(List<RoleData>? List);

    private sealed record SignInfo(int TotalSignDay, bool IsSign, string? Today);

    private sealed record Award(string Name, int Cnt);

    private sealed record SignHome(List<Award>? Awards);

    private sealed record Risk(string? Gt, bool IsRisk);

    private sealed record SignData(string? Code, Risk? GtResult);

    public async Task<List<GameRole>> GetRolesAsync(Credentials x, CancellationToken ct = default)
    {
        var data = await SendAsync<RoleList>(Get("https://api-account-os.hoyolab.com/binding/api/getUserGameRolesByCookieToken?game_biz=hk4e_global", x), ct).ConfigureAwait(false);
        return [.. (data.List ?? []).Select(r => new GameRole(r.GameUid, x.Aid, r.Region, r.Nickname, r.Level))];
    }

    public async Task<DailyNote> GetNoteAsync(Credentials x, GameRole role, CancellationToken ct = default)
    {
        try
        {
            var note = await SendAsync<DailyNote>(Get($"{Record}dailyNote?server={role.Region}&role_id={role.Uid}", x), ct).ConfigureAwait(false);
            return note with { FetchedAt = DateTimeOffset.Now };
        }
        catch (ApiException e) when (MiyousheClient.NeedsCaptcha(e))
        {
            throw NeedsCaptcha(e);
        }
        catch (ApiException e) when (e.Code is 10102 or 10104)
        {
            throw new ApiException(e.Code, $"实时便笺没有开启，请在 HoYoLAB 的战绩设置中开启。（{e.Code}）");
        }
    }

    /// <summary>查询战绩，返回原始内容。</summary>
    /// <param name="query">角色以外的参数，以 &amp; 开头。</param>
    /// <param name="body">不为 null 时用 POST 提交，内容是角色以外的参数。</param>
    public async Task<JsonElement> GetRecordAsync(Credentials x, GameRole role, string path, string query, CancellationToken ct = default, JsonObject? body = null)
    {
        try
        {
            if (body is null)
                return await SendAsync<JsonElement>(Get($"{Record}{path}?server={role.Region}&role_id={role.Uid}{query}", x), ct).ConfigureAwait(false);
            var request = Request(HttpMethod.Post, Record + path, x);
            request.Content = new StringContent(MiyousheClient.RecordBody(role, body), Encoding.UTF8, "application/json");
            return await SendAsync<JsonElement>(request, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (MiyousheClient.NeedsCaptcha(e))
        {
            throw NeedsCaptcha(e);
        }
        catch (ApiException e) when (e.Code == 10102)
        {
            throw new ApiException(e.Code, $"战绩没有公开，请在 HoYoLAB 的战绩设置中开启。（{e.Code}）");
        }
    }

    /// <summary>换成别的错误码，避免界面提供只支持米游社的验证。</summary>
    private static ApiException NeedsCaptcha(ApiException e, string page = "战绩")
        => new(ApiException.Network, $"HoYoLAB 要求验证，请在 HoYoLAB App 或网页里查看一次{page}，完成验证后再刷新。（{e.Code}）");

    // ---- 旅行札记 ----
    /// <param name="month">0 是本月。</param>
    public async Task<JsonElement> GetLedgerAsync(Credentials x, GameRole role, int month, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync<JsonElement>(Get($"{Ledger}month_info?month={month}&region={role.Region}&uid={role.Uid}&lang=zh-cn", x), ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (MiyousheClient.NeedsCaptcha(e))
        {
            throw NeedsCaptcha(e, "旅行札记");
        }
    }

    // ---- 养成计算器 ----
    public Task<JsonElement> PostCalculatorAsync(Credentials x, string path, JsonObject data, CancellationToken ct = default)
    {
        var request = Request(HttpMethod.Post, Calculator + path, x);
        request.Content = new StringContent(data.ToJsonString(), Encoding.UTF8, "application/json");
        return SendAsync<JsonElement>(request, ct);
    }

    // ---- 签到 ----
    // 国际服按 HoYoLAB 账号签到，不区分角色

    /// <summary>只查询，不会签到。</summary>
    public async Task<SignResult?> GetSignedAsync(Credentials x, CancellationToken ct = default)
    {
        try
        {
            var info = await GetSignInfoAsync(x, ct).ConfigureAwait(false);
            return info.IsSign ? new SignResult(SignState.AlreadySigned, info.TotalSignDay, await GetRewardAsync(x, info.TotalSignDay, ct).ConfigureAwait(false)) : null;
        }
        catch (ApiException e) when (e.Code == NoRole)
        {
            return new SignResult(SignState.NotBound);
        }
    }

    /// <summary>签到一次。先查询状态，已签到时不再提交；提交后无论结果如何都不重试。</summary>
    /// <param name="handledDate">官方仍是这一天时不提交，返回 null。</param>
    public async Task<SignResult?> SignAsync(Credentials x, string? handledDate = null, CancellationToken ct = default)
    {
        var days = 0;
        string? today = null;
        try
        {
            var info = await GetSignInfoAsync(x, ct).ConfigureAwait(false);
            days = info.TotalSignDay;
            today = info.Today;
            if (handledDate is not null && today == handledDate)
                return null;
            if (info.IsSign)
                return new SignResult(SignState.AlreadySigned, days) { Date = today };
            var request = Request(HttpMethod.Post, Sol + "sign?lang=zh-cn", x);
            request.Content = new StringContent(new JsonObject { ["act_id"] = SignActId }.ToJsonString(), Encoding.UTF8, "application/json");
            var data = await SendAsync<SignData>(AddSign(request), ct).ConfigureAwait(false);
            // 触发风控时 retcode 仍是 0，不能当成签到成功
            if (data.GtResult is { } risk && (risk.IsRisk || !string.IsNullOrEmpty(risk.Gt)))
                return new SignResult(SignState.NeedVerification, days) { Date = today };
        }
        catch (ApiException e) when (e.Code == AlreadySigned)
        {
            return new SignResult(SignState.AlreadySigned, days) { Date = today };
        }
        catch (ApiException e) when (e.Code == NoRole)
        {
            return new SignResult(SignState.NotBound) { Date = today };
        }
        catch (ApiException e)
        {
            e.SignDate = today;
            throw;
        }
        return new SignResult(SignState.Signed, days + 1, await GetRewardAsync(x, days + 1, ct).ConfigureAwait(false)) { Date = today };
    }

    private Task<SignInfo> GetSignInfoAsync(Credentials x, CancellationToken ct)
        => SendAsync<SignInfo>(AddSign(Get($"{Sol}info?lang=zh-cn&act_id={SignActId}", x)), ct);

    /// <summary>奖励只用于显示，查不到时不影响签到结果。</summary>
    private async Task<string?> GetRewardAsync(Credentials x, int days, CancellationToken ct)
    {
        try
        {
            var home = await SendAsync<SignHome>(AddSign(Get($"{Sol}home?lang=zh-cn&act_id={SignActId}", x)), ct).ConfigureAwait(false);
            return home.Awards?.ElementAtOrDefault(days - 1) is { } award ? $"{award.Name} ×{award.Cnt}" : null;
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

    private static HttpRequestMessage AddSign(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("x-rpc-signgame", "hk4e");
        return request;
    }

    private static HttpRequestMessage Get(string url, Credentials x) => Request(HttpMethod.Get, url, x);

    private static HttpRequestMessage Request(HttpMethod method, string url, Credentials x)
    {
        var request = new HttpRequestMessage(method, url);
        foreach (var (name, value) in new[]
        {
            ("User-Agent", UserAgent), ("Cookie", x.Cookie), ("Referer", "https://act.hoyolab.com/"), ("Origin", "https://act.hoyolab.com"),
            ("x-rpc-app_version", AppVersion), ("x-rpc-client_type", "5"), ("x-rpc-lang", "zh-cn"), ("x-rpc-language", "zh-cn"),
            ("X-Requested-With", "com.mihoyo.hoyolab"),
        })
            request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }
}
