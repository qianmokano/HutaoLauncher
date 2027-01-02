using System.Text.Json;

namespace HutaoLauncher.Core.Miyoushe;

/// <summary>米游社或 HoYoLAB 的登录凭据。不能写入日志或显示，所以不生成包含内容的 ToString。</summary>
public sealed record Credentials(string Aid, string Mid, string SToken, string LToken = "", string CookieToken = "")
{
    public override string ToString() => $"Credentials({Aid})";

    /// <summary>HoYoLAB 的 <see cref="Aid"/> 带这个前缀，避免和米游社的账号编号重复。</summary>
    internal const string HoyolabPrefix = "os:";

    internal static bool IsHoyolab(string aid) => aid.StartsWith(HoyolabPrefix, StringComparison.Ordinal);

    internal string Cookie
    {
        get
        {
            var id = IsHoyolab(Aid) ? Aid[HoyolabPrefix.Length..] : Aid;
            return $"account_id_v2={id};account_mid_v2={Mid};cookie_token_v2={CookieToken};ltuid_v2={id};ltmid_v2={Mid};ltoken_v2={LToken}";
        }
    }

    /// <summary>从 HoYoLAB 网页的 Cookie 中取出需要的几个；还没有登录或含有异常字符时返回 null。</summary>
    public static Credentials? FromHoyolabCookies(IEnumerable<(string Name, string Value)> cookies)
    {
        var values = new Dictionary<string, string>();
        foreach (var (name, value) in cookies)
        {
            // 值会放进请求头
            if (value.Length is > 0 and <= 4096 && value.All(x => char.IsAscii(x) && !char.IsControl(x) && x is not (';' or ',' or ' ' or '"')))
                values[name] = value;
        }
        return Find("account_id_v2", "ltuid_v2") is { } id && id.All(char.IsAsciiDigit) && Find("account_mid_v2", "ltmid_v2") is { } mid
            && Find("ltoken_v2") is { } ltoken && Find("cookie_token_v2") is { } cookieToken
            ? new Credentials(HoyolabPrefix + id, mid, "", ltoken, cookieToken)
            : null;

        string? Find(params string[] names) => names.Select(x => values.GetValueOrDefault(x)).FirstOrDefault(x => x is not null);
    }
}

public sealed record GameRole(string Uid, string Aid, string Region, string Nickname, int Level)
{
    /// <summary>国际服角色，使用 HoYoLAB 的接口。</summary>
    public bool IsGlobal => Region.StartsWith("os_", StringComparison.Ordinal);

    public string DisplayName => $"{Nickname}（{RegionName}{Uid}）";

    /// <summary>读屏朗读列表项时使用。</summary>
    public override string ToString() => DisplayName;

    private string RegionName => Region switch
    {
        "cn_qd01" => "B 服 ",
        "os_usa" => "美服 ",
        "os_euro" => "欧服 ",
        "os_asia" => "亚服 ",
        "os_cht" => "港澳台服 ",
        _ => "",
    };
}

public sealed record QrCode(string Url, string Ticket);

public enum QrState { Created, Scanned, Confirmed }

public sealed record Expedition(string Status, int RemainedTime);

public sealed record TransformerTime(int Day, int Hour, int Minute, int Second, bool Reached);

public sealed record Transformer(bool Obtained, TransformerTime? RecoveryTime);

/// <summary>实时便笺。时间单位都是秒，从 <see cref="FetchedAt"/> 算起。</summary>
public sealed record DailyNote(
    int CurrentResin, int MaxResin, int ResinRecoveryTime,
    int FinishedTaskNum, int TotalTaskNum, bool IsExtraTaskRewardReceived,
    int RemainResinDiscountNum, int ResinDiscountNumLimit,
    int CurrentExpeditionNum, int MaxExpeditionNum, List<Expedition>? Expeditions,
    int CurrentHomeCoin, int MaxHomeCoin, int HomeCoinRecoveryTime,
    Transformer? Transformer)
{
    /// <summary>每点树脂的恢复时间。</summary>
    private const double SecondsPerResin = 8 * 60;

    public DateTimeOffset FetchedAt { get; init; }

    public DateTimeOffset ResinFullAt => FetchedAt.AddSeconds(ResinRecoveryTime);

    /// <summary>树脂恢复到 <paramref name="value"/> 的时间；已经达到时是过去的时间。</summary>
    public DateTimeOffset ReachesResinAt(int value) => ResinFullAt.AddSeconds(-(MaxResin - value) * SecondsPerResin);

    /// <summary>按恢复速度推算的树脂，查询后又消耗过时会偏高。</summary>
    public int ResinAt(DateTimeOffset now)
    {
        if (CurrentResin >= MaxResin)
            return CurrentResin;
        var missing = (int)Math.Ceiling(Math.Max(0, (ResinFullAt - now).TotalSeconds) / SecondsPerResin);
        return Math.Clamp(MaxResin - missing, CurrentResin, MaxResin);
    }
}

/// <summary>米游社要求的一次人机验证，由极验提供。</summary>
public sealed record Captcha(string Gt, string Challenge);

/// <summary>用户完成验证后，极验返回的结果。</summary>
public sealed record CaptchaResult(string Challenge, string Validate, string Seccode)
{
    /// <summary>内容不完整或含有异常字符时返回 null，这些值会放进请求头。</summary>
    public static CaptchaResult? Parse(JsonElement x)
    {
        return Read("geetest_challenge") is { } challenge && Read("geetest_validate") is { } validate && Read("geetest_seccode") is { } seccode
            ? new CaptchaResult(challenge, validate, seccode)
            : null;

        string? Read(string name) => x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 and <= 256 } text && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '|' or '-') ? text : null;
    }
}

public enum SignState
{
    Signed, AlreadySigned,
    /// <summary>官方要求人机验证，没有签到成功。</summary>
    NeedVerification,
    /// <summary>需要先在官方签到页绑定角色。</summary>
    NotBound,
}

/// <param name="Days">本月累计签到天数。</param>
/// <param name="Reward">最近一次签到的奖励，例如“原石 ×20”。</param>
/// <param name="Captcha">需要验证时，官方给出的验证；没有给出时为 null。</param>
public sealed record SignResult(SignState State, int Days = 0, string? Reward = null, Captcha? Captcha = null)
{
    /// <summary>官方返回的当天日期，格式是 yyyy-MM-dd；没有返回时为 null。</summary>
    public string? Date { get; init; }
}

/// <summary>一个角色的祈愿记录自动同步结果。</summary>
public sealed record AutoSyncAttempt(GameRole Role, int Added, Web.ApiException? Error)
{
    public bool WillRetry => Error is { IsTransient: true };
}

/// <summary>一个角色的自动签到结果，<paramref name="Result"/> 和 <paramref name="Error"/> 只有一个不为 null。</summary>
public sealed record AutoSignAttempt(GameRole Role, SignResult? Result, Web.ApiException? Error)
{
    public bool WillRetry => Error is { IsTransient: true };
}
