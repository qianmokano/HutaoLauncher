namespace HutaoLauncher.Core.Miyoushe;

/// <summary>登录凭据。不能写入日志或显示，所以不生成包含内容的 ToString。</summary>
public sealed record Credentials(string Aid, string Mid, string SToken, string LToken = "", string CookieToken = "")
{
    public override string ToString() => $"Credentials({Aid})";

    internal string Cookie => $"account_id_v2={Aid};account_mid_v2={Mid};cookie_token_v2={CookieToken};ltuid_v2={Aid};ltmid_v2={Mid};ltoken_v2={LToken}";
}

public sealed record GameRole(string Uid, string Aid, string Region, string Nickname, int Level)
{
    public string DisplayName => $"{Nickname}（{(Region == "cn_qd01" ? "B 服 " : "")}{Uid}）";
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
    public DateTimeOffset FetchedAt { get; init; }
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
public sealed record SignResult(SignState State, int Days = 0, string? Reward = null);
