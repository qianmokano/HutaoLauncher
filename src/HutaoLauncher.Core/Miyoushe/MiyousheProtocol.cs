using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HutaoLauncher.Core.Miyoushe;

/// <summary>
/// 米游社接口中会随官方更新变化的内容，失效时先检查这里。
/// 取值参考 Scighost/Starward、BTMuli/TeyvatGuide 和 bcmdy/mihoyo-bbs-tools-rs（均为 MIT）。
/// 尽量使用长期不变的 X4、X6 和通行证 salt。只有 <see cref="SaltLK2"/> 会随 App 版本更换，要和 <see cref="AppVersion"/> 一起更新。
/// </summary>
internal static class MiyousheProtocol
{
    public const string AppVersion = "2.121.0";
    public const string UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) miHoYoBBS/{AppVersion}";
    public const string PassportAppId = "bll8iq97cem8";
    public const string PassportSdkVersion = "2.44.0";
    /// <summary>设备标识接口里代表电脑网页。</summary>
    public const string FingerprintPlatform = "5";
    public const string GameBiz = "hk4e_cn";
    public const string SignActId = "e202311201442471";
    public const string SignPage = $"https://act.mihoyo.com/bbs/event/signin/hk4e/index.html?act_id={SignActId}&bbs_auth_required=true";

    public const string SaltX4 = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    public const string SaltX6 = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";
    public const string SaltPassport = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";

    /// <summary>对应 <see cref="AppVersion"/>，只用于换取祈愿记录的 authkey，那个接口不接受其他 salt。</summary>
    public const string SaltLK2 = "d07ea534b4de60624e6fdeaab893c2f6";

    public const int TokenSToken = 1;
    public const int TokenLToken = 2;
    public const int TokenCookieToken = 4;

    /// <summary>通行证的 salt 要求随机数是 6 位字母数字，其余是 100001–200000 的整数。</summary>
    public static string NewNonce(string salt) => salt == SaltPassport
        ? NewTextNonce()
        : RandomNumberGenerator.GetInt32(100001, 200001).ToString(CultureInfo.InvariantCulture);

    private static string NewTextNonce() => RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 6);

    /// <summary>第一代签名，不包含请求内容。</summary>
    public static string SignV1(string salt, long time, string nonce)
        => $"{time},{nonce},{Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes($"salt={salt}&t={time}&r={nonce}")))}";

    public static string SignV1(string salt) => SignV1(salt, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), NewTextNonce());

    /// <param name="query">不含问号；签名要求参数按字母顺序排列。</param>
    /// <param name="body">必须和实际发送的内容完全一致。</param>
    public static string Sign(string salt, string query, string body, long time, string nonce)
    {
        var sorted = string.Join('&', query.Split('&').Order(StringComparer.Ordinal));
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"salt={salt}&t={time}&r={nonce}&b={body}&q={sorted}"));
        return $"{time},{nonce},{Convert.ToHexStringLower(hash)}";
    }
}
