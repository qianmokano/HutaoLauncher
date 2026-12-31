using Microsoft.Win32;

namespace HutaoLauncher.Core.Accounts;

/// <summary>游戏保存在本机的登录信息，相当于登录凭据，不能写入日志或显示。</summary>
/// <param name="Uid">上次进入游戏的角色，可能为空。</param>
public sealed record GameLogin(byte[] Token, string Uid)
{
    public override string ToString() => $"GameLogin({Uid})";
}

public interface IGameLoginSource
{
    /// <summary>没有登录过时返回 null。</summary>
    GameLogin? Read(string biz);

    /// <summary>写入失败时保持原来的登录信息。</summary>
    void Write(string biz, GameLogin login);
}

/// <summary>
/// 游戏把登录信息写在注册表里，值名参考 Scighost/Starward（MIT）。
/// B 服用自己的登录方式，又和国服共用同一个位置，所以不支持。
/// </summary>
public sealed class RegistryGameLogin(string root = @"Software\miHoYo") : IGameLoginSource
{
    private const string UidName = "__LastUid___h2153286551";

    public static bool IsSupported(string biz) => biz is "hk4e_cn" or "hk4e_global";

    private static (string Folder, string TokenName) Locate(string biz) => biz switch
    {
        "hk4e_cn" => ("原神", "MIHOYOSDK_ADL_PROD_CN_h3123967166"),
        "hk4e_global" => ("Genshin Impact", "MIHOYOSDK_ADL_PROD_OVERSEA_h1158948810"),
        _ => throw new NotSupportedException("这个客户端不支持切换账号。"),
    };

    public GameLogin? Read(string biz)
    {
        var (folder, name) = Locate(biz);
        using var key = Registry.CurrentUser.OpenSubKey($@"{root}\{folder}");
        return key?.GetValue(name) is byte[] { Length: > 1 } token
            ? new GameLogin(token, ParseUid(key.GetValue(UidName) as byte[]))
            : null;
    }

    public void Write(string biz, GameLogin login)
    {
        var (folder, name) = Locate(biz);
        using var key = Registry.CurrentUser.CreateSubKey($@"{root}\{folder}");
        var old = key.GetValue(name);
        key.SetValue(name, login.Token, RegistryValueKind.Binary);
        try
        {
            // 游戏写入的字符串以 0 结尾
            key.SetValue(UidName, System.Text.Encoding.ASCII.GetBytes(login.Uid + "\0"), RegistryValueKind.Binary);
        }
        catch
        {
            if (old is null)
                key.DeleteValue(name, throwOnMissingValue: false);
            else
                key.SetValue(name, old, RegistryValueKind.Binary);
            throw;
        }
    }

    private static string ParseUid(byte[]? value)
    {
        var text = value is null ? "" : System.Text.Encoding.ASCII.GetString(value).TrimEnd('\0').Trim();
        return text.Length is >= 9 and <= 12 && text.All(char.IsAsciiDigit) ? text : "";
    }
}
