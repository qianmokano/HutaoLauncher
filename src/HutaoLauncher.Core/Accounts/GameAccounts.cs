using System.Security.Cryptography;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Accounts;

/// <param name="Name">用户起的名字，可能为空。</param>
public sealed record GameAccount(string Biz, string Uid, string Name)
{
    public string DisplayName => Name.Length > 0 ? $"{Name}（{Uid}）" : Uid;
}

/// <summary>
/// 保存和切换游戏账号。登录信息用 DPAPI 加密，只有当前 Windows 用户能解开。
/// 不能完成时抛出 <see cref="InvalidOperationException"/>，消息可以直接显示。
/// </summary>
public sealed class GameAccounts(Database database, IGameLoginSource source)
{
    private static readonly byte[] Entropy = "HutaoLauncher.GameAccount"u8.ToArray();

    /// <summary>测试用：替换加密方式和对游戏进程的检查。</summary>
    internal Func<byte[], byte[]> Protect { get; init; } = x => ProtectedData.Protect(x, Entropy, DataProtectionScope.CurrentUser);
    internal Func<byte[], byte[]> Unprotect { get; init; } = x => ProtectedData.Unprotect(x, Entropy, DataProtectionScope.CurrentUser);
    internal Func<bool> IsGameRunning { get; init; } = () =>
    {
        using var process = GameSession.FindRunningGame();
        return process is not null;
    };

    public List<GameAccount> Load(string biz)
    {
        using var connection = database.Open();
        return connection.Query("SELECT biz, uid, name FROM game_account WHERE biz = $biz ORDER BY saved_ms",
            x => new GameAccount(x.GetString(0), x.GetString(1), x.GetString(2)), ("$biz", biz));
    }

    /// <summary>游戏当前登录的账号。Uid 为空表示登录过，但不知道是哪个角色；没有登录时返回 null。</summary>
    public string? CurrentUid(string biz) => ReadCurrent(biz)?.Uid;

    /// <summary>保存游戏当前的登录信息；已保存过的更新登录信息，名字不变。</summary>
    public string SaveCurrent(string biz)
    {
        var login = ReadCurrent(biz) ?? throw new InvalidOperationException("游戏还没有登录过账号，请先在游戏内登录。");
        if (login.Uid.Length == 0)
            throw new InvalidOperationException("无法确定当前登录的角色，请先用这个账号进入一次游戏世界，再退出游戏保存。");
        Save(biz, login);
        return login.Uid;
    }

    /// <summary>切换到已保存的账号，下次启动游戏时生效。当前账号保存过时，先更新它的登录信息。</summary>
    public void Switch(GameAccount account)
    {
        if (IsGameRunning())
            throw new InvalidOperationException("游戏正在运行，请先退出游戏再切换账号。");
        var target = LoadToken(account)
            ?? throw new InvalidOperationException($"{account.DisplayName} 的登录信息无法读取，请在游戏内重新登录后再保存。");
        // 游戏会更换登录信息，保留旧的可能要重新登录。切换到同一个角色是为了还原，不能先覆盖
        if (ReadCurrent(account.Biz) is { Uid.Length: > 0 } current && current.Uid != account.Uid && Load(account.Biz).Any(x => x.Uid == current.Uid))
            Save(account.Biz, current);
        source.Write(account.Biz, new GameLogin(target, account.Uid));
    }

    public void Rename(GameAccount account, string name)
    {
        using var connection = database.Open();
        connection.Execute("UPDATE game_account SET name = $name WHERE biz = $biz AND uid = $uid",
            ("$name", name.Trim()), ("$biz", account.Biz), ("$uid", account.Uid));
    }

    /// <summary>只删除保存的登录信息，不影响游戏当前的登录。</summary>
    public void Delete(GameAccount account)
    {
        using var connection = database.Open();
        // 覆盖被删除的内容，避免登录信息留在文件里
        connection.Execute("PRAGMA secure_delete = ON");
        connection.Execute("DELETE FROM game_account WHERE biz = $biz AND uid = $uid", ("$biz", account.Biz), ("$uid", account.Uid));
    }

    private GameLogin? ReadCurrent(string biz)
    {
        if (source.Read(biz) is not { } login)
            return null;
        // B 服和国服共用上次角色的记录，最后玩的是 B 服时，登录信息和角色对不上
        return biz == "hk4e_cn" && login.Uid.Length >= 9 && login.Uid[^9] == '5' ? login with { Uid = "" } : login;
    }

    private void Save(string biz, GameLogin login)
    {
        using var connection = database.Open();
        connection.Execute("PRAGMA secure_delete = ON");
        connection.Execute("""
            INSERT INTO game_account (biz, uid, name, secret, saved_ms) VALUES ($biz, $uid, '', $secret, $now)
            ON CONFLICT (biz, uid) DO UPDATE SET secret = excluded.secret
            """, ("$biz", biz), ("$uid", login.Uid), ("$secret", Protect(login.Token)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    private byte[]? LoadToken(GameAccount account)
    {
        using var connection = database.Open();
        var secret = connection.Query("SELECT secret FROM game_account WHERE biz = $biz AND uid = $uid", x => x.GetFieldValue<byte[]>(0),
            ("$biz", account.Biz), ("$uid", account.Uid)).FirstOrDefault();
        try
        {
            return secret is null ? null : Unprotect(secret);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
