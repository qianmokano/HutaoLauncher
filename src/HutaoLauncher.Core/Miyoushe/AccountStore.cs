using System.Security.Cryptography;
using System.Text.Json;
using HutaoLauncher.Core.Characters;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Miyoushe;

internal readonly record struct LoginSession(string Uid, string Aid, string Token);

/// <summary>保存账号、角色和签到状态。凭据用 DPAPI 加密，只有当前 Windows 用户能解开。</summary>
public sealed class AccountStore(Database database)
{
    private static readonly byte[] Entropy = "HutaoLauncher.Miyoushe"u8.ToArray();

    /// <summary>测试用：替换加密方式。</summary>
    internal Func<byte[], byte[]> Protect { get; init; } = x => ProtectedData.Protect(x, Entropy, DataProtectionScope.CurrentUser);
    internal Func<byte[], byte[]> Unprotect { get; init; } = x => ProtectedData.Unprotect(x, Entropy, DataProtectionScope.CurrentUser);

    /// <summary>首次使用时随机生成，之后固定不变。</summary>
    public string GetDeviceId()
    {
        if (GetValue("device_id") is { } id)
            return id;
        id = Guid.NewGuid().ToString();
        SetValue("device_id", id);
        return id;
    }

    /// <summary>米哈游为这台设备签发的标识。验证结果和它绑定，所以取得后固定不变。</summary>
    internal string? DeviceFingerprint
    {
        get => GetValue("device_fp");
        set => SetValue("device_fp", value ?? "");
    }

    /// <summary>这个角色上次自动签到有结果的日期（北京时间），以官方返回的为准。</summary>
    internal string? GetAutoSignDate(string uid) => GetValue(AutoSignKey(uid));

    internal void SetAutoSignDate(LoginSession session, string date) => SetCache(session, AutoSignKey(session.Uid), date);

    private static string AutoSignKey(string uid) => $"auto_sign:{uid}";

    /// <summary>这个角色上次自动同步祈愿记录有结果的日期（北京时间）。</summary>
    internal string? GetGachaSyncDate(string uid) => GetValue(GachaSyncKey(uid));

    internal void SetGachaSyncDate(LoginSession session, string date) => SetCache(session, GachaSyncKey(session.Uid), date);

    /// <summary>上次查询战绩的时间，短时间内不再重复查询。</summary>
    internal DateTimeOffset? GetRecordSyncTime(string uid)
        => long.TryParse(GetValue(RecordSyncKey(uid)), out var value) ? DateTimeOffset.FromUnixTimeMilliseconds(value) : null;

    internal void SetRecordSyncTime(LoginSession session, DateTimeOffset time) => SetCache(session, RecordSyncKey(session.Uid), $"{time.ToUnixTimeMilliseconds()}");

    private static string RecordSyncKey(string uid) => $"record_sync:{uid}";

    private static string GachaSyncKey(string uid) => $"gacha_sync:{uid}";

    /// <summary>上次在后台查询战绩或旅行札记有结果的日期（北京时间）。</summary>
    internal string? GetArchiveDate(string uid, ArchiveKind kind) => GetValue(ArchiveKey(uid, kind));

    internal void SetArchiveDate(LoginSession session, ArchiveKind kind, string date) => SetCache(session, ArchiveKey(session.Uid, kind), date);

    private static string ArchiveKey(string uid, ArchiveKind kind) => $"archive_{kind}:{uid}";

    /// <summary>上次查询到的各期完成情况，用于提醒。</summary>
    internal BattleStatusList? LoadBattleStatus(string uid) => LoadJson<BattleStatusList>(BattleStatusKey(uid));

    internal void SaveBattleStatus(LoginSession session, BattleStatusList x) => SetCache(session, BattleStatusKey(session.Uid), JsonSerializer.Serialize(x));

    private static string BattleStatusKey(string uid) => $"battle_status:{uid}";

    /// <summary>上次查询到的便笺；没有或格式已变化时返回 null。</summary>
    public DailyNote? LoadNote(string uid) => LoadJson<DailyNote>(NoteKey(uid));

    internal void SaveNote(LoginSession session, DailyNote note) => SetCache(session, NoteKey(session.Uid), JsonSerializer.Serialize(note));

    private static string NoteKey(string uid) => $"note:{uid}";

    /// <summary>上次查询到的角色；没有或格式已变化时返回 null。</summary>
    internal CharacterBox? LoadCharacters(string uid) => LoadJson<CharacterBox>(CharactersKey(uid));

    internal void SaveCharacters(LoginSession session, CharacterBox box) => SetCache(session, CharactersKey(session.Uid), JsonSerializer.Serialize(box));

    private static string CharactersKey(string uid) => $"characters:{uid}";

    /// <summary>养成计算器上次返回的练度和材料，不含养成目标。</summary>
    internal CultivationData? LoadCultivation(string uid) => LoadJson<CultivationData>(CultivationKey(uid));

    internal void SaveCultivation(LoginSession session, CultivationData data) => SetCache(session, CultivationKey(session.Uid), JsonSerializer.Serialize(data));

    private static string CultivationKey(string uid) => $"cultivation:{uid}";

    private T? LoadJson<T>(string key) where T : class
    {
        try
        {
            return GetValue(key) is { } json ? JsonSerializer.Deserialize<T>(json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public List<GameRole> LoadRoles()
    {
        using var connection = database.Open();
        return connection.Query("SELECT uid, aid, region, nickname, level FROM game_role ORDER BY aid, level DESC",
            x => new GameRole(x.GetString(0), x.GetString(1), x.GetString(2), x.GetString(3), x.GetInt32(4)));
    }

    /// <summary>账号不存在或凭据无法解密时返回 null。</summary>
    internal Credentials? LoadCredentials(string aid) => LoadCredentials(aid, out _);

    internal Credentials? LoadCredentials(string aid, out byte[]? secret)
    {
        using var connection = database.Open();
        secret = connection.Query("SELECT secret FROM account WHERE aid = $aid", x => x.GetFieldValue<byte[]>(0), ("$aid", aid)).FirstOrDefault();
        if (secret is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<Credentials>(Unprotect(secret));
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            // 换了 Windows 用户或重置过密码，重新登录即可
            return null;
        }
    }

    // 网络请求期间可能已退出、重新登录或由另一个请求刷新。
    internal bool TryRefreshCredentials(Credentials x, byte[] previous)
    {
        using var connection = database.Open();
        // 覆盖被替换的内容，避免旧凭据留在文件里
        connection.Execute("PRAGMA secure_delete = ON");
        return connection.Execute("UPDATE account SET secret = $secret WHERE aid = $aid AND secret = $previous",
            ("$aid", x.Aid), ("$secret", Encrypt(x)), ("$previous", previous)) == 1;
    }

    /// <summary>登录成功后一起保存账号和它的全部角色。</summary>
    internal void Save(Credentials x, IEnumerable<GameRole> roles)
    {
        using var connection = database.Open();
        // 覆盖被替换的内容，避免旧凭据留在文件里
        connection.Execute("PRAGMA secure_delete = ON");
        using var transaction = connection.BeginTransaction();
        connection.Execute("INSERT OR REPLACE INTO account (aid, secret) VALUES ($aid, $secret)", ("$aid", x.Aid), ("$secret", Encrypt(x)));
        connection.Execute("INSERT OR REPLACE INTO kv (key, value) VALUES ($key, $token)", ("$key", SessionKey(x.Aid)), ("$token", Guid.NewGuid().ToString("N")));
        connection.Execute("DELETE FROM game_role WHERE aid = $aid", ("$aid", x.Aid));
        foreach (var role in roles)
            connection.Execute("INSERT OR REPLACE INTO game_role (uid, aid, region, nickname, level) VALUES ($uid, $aid, $region, $nickname, $level)",
                ("$uid", role.Uid), ("$aid", role.Aid), ("$region", role.Region), ("$nickname", role.Nickname), ("$level", role.Level));
        transaction.Commit();
    }

    internal void Delete(string aid)
    {
        using var connection = database.Open();
        // 覆盖被删除的内容，避免凭据留在文件里
        connection.Execute("PRAGMA secure_delete = ON");
        using var transaction = connection.BeginTransaction();
        foreach (var prefix in new[] { NoteKey(""), AutoSignKey(""), GachaSyncKey(""), RecordSyncKey(""), CharactersKey(""), CultivationKey(""),
            ArchiveKey("", ArchiveKind.Battle), ArchiveKey("", ArchiveKind.Ledger), BattleStatusKey("") })
            connection.Execute("DELETE FROM kv WHERE key IN (SELECT $prefix || uid FROM game_role WHERE aid = $aid)", ("$prefix", prefix), ("$aid", aid));
        connection.Execute("DELETE FROM game_role WHERE aid = $aid", ("$aid", aid));
        connection.Execute("DELETE FROM account WHERE aid = $aid", ("$aid", aid));
        connection.Execute("DELETE FROM kv WHERE key = $key", ("$key", SessionKey(aid)));
        transaction.Commit();
    }

    private byte[] Encrypt(Credentials x) => Protect(JsonSerializer.SerializeToUtf8Bytes(x));

    private static string SessionKey(string aid) => $"login_session:{aid}";

    // 旧版登录的账号还没有标记，用空字符串表示。刷新凭据不改变登录会话。
    internal LoginSession SessionOf(GameRole role) => new(role.Uid, role.Aid, GetValue(SessionKey(role.Aid)) ?? "");

    private void SetCache(LoginSession session, string key, string value)
    {
        // 在同一条语句中确认角色仍属于原登录会话，避免退出或重新登录后写回旧请求的结果。
        using var connection = database.Open();
        connection.Execute("""
            INSERT OR REPLACE INTO kv (key, value)
            SELECT $key, $value FROM game_role WHERE uid = $uid AND aid = $aid
                AND COALESCE((SELECT value FROM kv WHERE key = $session), '') = $token
            """, ("$key", key), ("$value", value), ("$uid", session.Uid), ("$aid", session.Aid),
            ("$session", SessionKey(session.Aid)), ("$token", session.Token));
    }

    private string? GetValue(string key)
    {
        using var connection = database.Open();
        return connection.Query("SELECT value FROM kv WHERE key = $key", x => x.GetString(0), ("$key", key)).FirstOrDefault();
    }

    private void SetValue(string key, string value)
    {
        using var connection = database.Open();
        connection.Execute("INSERT OR REPLACE INTO kv (key, value) VALUES ($key, $value)", ("$key", key), ("$value", value));
    }
}
