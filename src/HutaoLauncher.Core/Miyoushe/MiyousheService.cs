using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HutaoLauncher.Core.Characters;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Miyoushe;

/// <summary>使用战绩接口的功能。人机验证按功能分开记录，否则一个页面的验证会提交到另一个页面的接口。</summary>
public enum RecordGroup { Battle, Character }

/// <summary>登录、便笺和签到流程，负责保存和更新凭据。国服使用米游社，国际服使用 HoYoLAB。</summary>
public sealed class MiyousheService(HttpClient http, AccountStore store)
{
    public static string SignPageOf(GameRole role) => role.IsGlobal ? HoyolabClient.SignPage : MiyousheProtocol.SignPage;

    private const int MaxQrCodes = 5;
    private const int Expired = -100;

    private static readonly TimeSpan RegisterRetryDelay = TimeSpan.FromMinutes(5);

    private MiyousheClient? _client;
    private readonly HoyolabClient _hoyolab = new(http);

    private readonly SemaphoreSlim _deviceLock = new(1);
    private DateTime _nextRegister;

    /// <summary>每个角色上次被要求验证的请求编号。</summary>
    private readonly ConcurrentDictionary<string, string?> _traces = [];

    /// <summary>测试用：替换轮询间隔。</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>数据库不可用时推迟到真正使用才报错。</summary>
    private MiyousheClient Client => _client ??= new MiyousheClient(http, store.GetDeviceId());

    public List<GameRole> LoadRoles() => store.LoadRoles();

    internal LoginSession SessionOf(GameRole role) => store.SessionOf(role);

    /// <summary>扫码登录并保存。二维码过期时自动换新的，多次无人扫描后停止。</summary>
    public async Task LoginAsync(IProgress<(QrCode Code, QrState State)> progress, CancellationToken ct)
    {
        for (var i = 0; i < MaxQrCodes; i++)
        {
            var code = await Client.CreateQrAsync(ct).ConfigureAwait(false);
            try
            {
                while (true)
                {
                    var (state, credentials) = await Client.QueryQrAsync(code, ct).ConfigureAwait(false);
                    progress.Report((code, state));
                    if (credentials is not null)
                    {
                        await FinishLoginAsync(credentials, ct).ConfigureAwait(false);
                        return;
                    }
                    await Delay(TimeSpan.FromSeconds(1.5), ct).ConfigureAwait(false);
                }
            }
            catch (ApiException e) when (e.Code is -3501 or -106)
            {
                // 二维码过期
            }
        }
        throw new ApiException(ApiException.Network, "长时间没有扫码，请重新登录。");
    }

    private async Task FinishLoginAsync(Credentials credentials, CancellationToken ct)
    {
        credentials = await Client.RefreshAsync(credentials, ct).ConfigureAwait(false);
        var roles = await Client.GetRolesAsync(credentials, ct).ConfigureAwait(false);
        if (roles.Count == 0)
            throw new ApiException(ApiException.Network, "这个米游社账号没有绑定国服原神角色。");
        store.Save(credentials, roles);
    }

    /// <summary>保存 HoYoLAB 网页登录的结果。</summary>
    public async Task LoginHoyolabAsync(Credentials credentials, CancellationToken ct = default)
    {
        var roles = await _hoyolab.GetRolesAsync(credentials, ct).ConfigureAwait(false);
        if (roles.Count == 0)
            throw new ApiException(ApiException.Network, "这个 HoYoLAB 账号没有国际服原神角色。");
        store.Save(credentials, roles);
    }

    /// <summary>删除本地凭据，并尽力通知官方作废；通知失败不影响本地删除。</summary>
    public async Task LogoutAsync(string aid, CancellationToken ct = default)
    {
        var credentials = store.LoadCredentials(aid);
        store.Delete(aid);
        // HoYoLAB 没有对应的接口，只删除本地的
        if (credentials is null || Credentials.IsHoyolab(aid))
            return;
        try
        {
            await Client.LogoutAsync(credentials, ct).ConfigureAwait(false);
        }
        catch (ApiException)
        {
        }
    }

    /// <summary>查询便笺并保存，供首页和短时间内重复打开时使用。</summary>
    public Task<DailyNote> GetNoteAsync(GameRole role, CancellationToken ct = default) => QueryNoteAsync(role, null, ct);

    /// <summary>用户完成 <see cref="CreateCaptchaAsync"/> 的验证后，提交结果并查询便笺。</summary>
    public async Task<DailyNote> GetNoteAsync(GameRole role, CaptchaResult captcha, CancellationToken ct = default)
    {
        // 验证结果只能提交一次，不能和查询一起重试
        var challenge = await WithCredentialsAsync(role.Aid, x => Client.VerifyCaptchaAsync(x, captcha, MiyousheClient.NotePath, _traces.GetValueOrDefault(role.Uid), ct), ct).ConfigureAwait(false);
        return await QueryNoteAsync(role, challenge, ct).ConfigureAwait(false);
    }

    /// <summary>查询便笺时出现的错误，可以通过人机验证解决。</summary>
    public static bool NeedsCaptcha(ApiException e) => MiyousheClient.NeedsCaptcha(e);

    public Task<Captcha> CreateCaptchaAsync(GameRole role, CancellationToken ct = default)
        => WithCredentialsAsync(role.Aid, x => Client.CreateCaptchaAsync(x, MiyousheClient.NotePath, _traces.GetValueOrDefault(role.Uid), ct), ct);

    // ---- 战绩 ----
    /// <summary>每个角色的每项功能上次被要求验证的接口和请求编号。</summary>
    private readonly ConcurrentDictionary<(string Uid, RecordGroup Group), (string Path, string? TraceId)> _recordTraces = [];

    /// <param name="passed">完成验证后得到的值，只用于触发验证的那个接口。</param>
    /// <param name="body">不为 null 时用 POST 提交，内容是角色以外的参数。</param>
    internal async Task<JsonElement> GetRecordAsync(GameRole role, RecordGroup group, string path, string query, (string Path, string Challenge)? passed, CancellationToken ct, JsonObject? body = null)
    {
        if (role.IsGlobal)
            return await WithHoyolabAsync(role, x => _hoyolab.GetRecordAsync(x, role, path, query, ct, body)).ConfigureAwait(false);
        try
        {
            var challenge = passed?.Path == path ? passed.Value.Challenge : null;
            return await WithCredentialsAsync(role.Aid, x => Client.GetRecordAsync(x, role, path, query, challenge, ct, body), ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (NeedsCaptcha(e))
        {
            _recordTraces[(role.Uid, group)] = (path, e.TraceId);
            throw;
        }
    }

    /// <summary>查询战绩被要求验证后调用。</summary>
    public Task<Captcha> CreateRecordCaptchaAsync(GameRole role, RecordGroup group, CancellationToken ct = default)
    {
        var (path, traceId) = RecordTraceOf(role, group);
        return WithCredentialsAsync(role.Aid, x => Client.CreateCaptchaAsync(x, path, traceId, ct), ct);
    }

    internal async Task<(string Path, string Challenge)> VerifyRecordCaptchaAsync(GameRole role, RecordGroup group, CaptchaResult captcha, CancellationToken ct)
    {
        var (path, traceId) = RecordTraceOf(role, group);
        return (path, await WithCredentialsAsync(role.Aid, x => Client.VerifyCaptchaAsync(x, captcha, path, traceId, ct), ct).ConfigureAwait(false));
    }

    private (string Path, string? TraceId) RecordTraceOf(GameRole role, RecordGroup group)
        => _recordTraces.TryGetValue((role.Uid, group), out var value) ? value : throw new ApiException(ApiException.Network, "请先刷新一次。");

    public DateTimeOffset? GetRecordSyncTime(GameRole role) => store.GetRecordSyncTime(role.Uid);

    internal void SetRecordSyncTime(LoginSession session, DateTimeOffset time) => store.SetRecordSyncTime(session, time);

    /// <summary>上次查询到的各期完成情况，不联网。</summary>
    public BattleStatusList? LoadBattleStatus(GameRole role) => store.LoadBattleStatus(role.Uid);

    internal void SaveBattleStatus(LoginSession session, BattleStatusList x) => store.SaveBattleStatus(session, x);

    internal string? GetArchiveDate(GameRole role, ArchiveKind kind) => store.GetArchiveDate(role.Uid, kind);

    internal void SetArchiveDate(LoginSession session, ArchiveKind kind, string date) => store.SetArchiveDate(session, kind, date);

    internal CharacterBox? LoadCharacters(GameRole role) => store.LoadCharacters(role.Uid);

    internal void SaveCharacters(LoginSession session, CharacterBox box) => store.SaveCharacters(session, box);

    // ---- 旅行札记 ----
    /// <param name="month">0 是本月。</param>
    internal Task<JsonElement> GetLedgerAsync(GameRole role, int month, CancellationToken ct)
        => role.IsGlobal ? WithHoyolabAsync(role, x => _hoyolab.GetLedgerAsync(x, role, month, ct))
            : WithCredentialsAsync(role.Aid, x => Client.GetLedgerAsync(x, role, month, ct), ct);

    // ---- 养成计算器 ----
    internal Task<JsonElement> PostCalculatorAsync(GameRole role, string path, JsonObject body, CancellationToken ct)
        => role.IsGlobal ? WithHoyolabAsync(role, x => _hoyolab.PostCalculatorAsync(x, path, body, ct))
            : WithCredentialsAsync(role.Aid, x => Client.PostCalculatorAsync(x, path, body, ct), ct);

    internal CultivationData? LoadCultivation(GameRole role) => store.LoadCultivation(role.Uid);

    internal void SaveCultivation(LoginSession session, CultivationData data) => store.SaveCultivation(session, data);

    private async Task<DailyNote> QueryNoteAsync(GameRole role, string? challenge, CancellationToken ct)
    {
        try
        {
            var session = SessionOf(role);
            var note = role.IsGlobal ? await WithHoyolabAsync(role, x => _hoyolab.GetNoteAsync(x, role, ct)).ConfigureAwait(false)
                : await WithCredentialsAsync(role.Aid, x => Client.GetNoteAsync(x, role, challenge, ct), ct).ConfigureAwait(false);
            store.SaveNote(session, note);
            return note;
        }
        catch (ApiException e) when (NeedsCaptcha(e))
        {
            _traces[role.Uid] = e.TraceId;
            throw;
        }
    }

    /// <summary>上次查询到的便笺，不联网。</summary>
    public DailyNote? LoadNote(GameRole role) => store.LoadNote(role.Uid);

    public Task<SignResult?> GetSignedAsync(GameRole role, CancellationToken ct = default)
        => role.IsGlobal ? WithHoyolabAsync(role, x => _hoyolab.GetSignedAsync(x, ct))
            : WithCredentialsAsync(role.Aid, x => Client.GetSignedAsync(x, role, ct), ct);

    /// <summary>凭据失效时接口会拒绝请求，不会签到，所以换新凭据后再试一次是安全的。</summary>
    /// <param name="captcha">上次签到返回 <see cref="SignState.NeedVerification"/> 时，用户完成验证的结果。</param>
    public async Task<SignResult> SignAsync(GameRole role, CaptchaResult? captcha = null, CancellationToken ct = default)
        => (await SignAsync(role, captcha, null, ct).ConfigureAwait(false))!;

    /// <param name="handledDate">官方仍是这一天时不提交，返回 null。</param>
    private Task<SignResult?> SignAsync(GameRole role, CaptchaResult? captcha, string? handledDate, CancellationToken ct)
        => role.IsGlobal ? WithHoyolabAsync(role, x => _hoyolab.SignAsync(x, handledDate, ct))
            : WithCredentialsAsync(role.Aid, x => Client.SignAsync(x, role, captcha, handledDate, ct), ct);

    /// <summary>
    /// 为今天（北京时间）还没有处理过的角色签到，可以反复调用。
    /// 只有断网这类暂时的失败会在下次调用时重试；需要人机验证等情况当天不再尝试，避免加重风控。
    /// </summary>
    public async Task<List<AutoSignAttempt>> AutoSignAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var today = BeijingDate(now);
        var attempts = new List<AutoSignAttempt>();
        // 已经处理过的账号和处理的日期，要重试时日期为 null。国际服按账号签到，同一账号的其他角色不再重复
        var accounts = new Dictionary<string, string?>();
        foreach (var role in store.LoadRoles())
        {
            var handled = store.GetAutoSignDate(role.Uid);
            if (handled == today)
                continue;
            var session = SessionOf(role);
            if (role.IsGlobal && accounts.TryGetValue(role.Aid, out var known))
            {
                if (known is not null)
                    store.SetAutoSignDate(session, known);
                continue;
            }
            if (accounts.Count > 0)
                await Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            AutoSignAttempt attempt;
            try
            {
                if (await SignAsync(role, null, handled, ct).ConfigureAwait(false) is not { } result)
                {
                    // 本机时钟偏快，官方还在上次处理过的那一天
                    accounts[role.Aid] = handled;
                    continue;
                }
                attempt = new AutoSignAttempt(role, result, null);
            }
            catch (ApiException e)
            {
                attempt = new AutoSignAttempt(role, null, e);
            }
            // 超时的请求可能已经签到成功，重试前会先查询状态，不会重复提交
            var date = DateOf(attempt);
            if (date is not null)
                store.SetAutoSignDate(session, date);
            accounts[role.Aid] = date;
            attempts.Add(attempt);
        }
        return attempts;

        // 本机时钟不准时，官方可能还在前一天，所以优先用官方的日期
        string? DateOf(AutoSignAttempt x) => x.WillRetry ? null : (x.Result?.Date ?? x.Error?.SignDate) is { Length: > 0 } value ? value : today;
    }

    private static string BeijingDate(DateTimeOffset now) => now.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>不用打开游戏，直接取得查询祈愿记录的链接，只支持国服。</summary>
    public async Task<GachaUrl> CreateGachaUrlAsync(GameRole role, CancellationToken ct = default)
        => GachaUrl.FromAuthKey(await WithCredentialsAsync(role.Aid, x => Client.CreateAuthKeyAsync(x, role, ct), ct).ConfigureAwait(false));

    /// <summary>
    /// 为今天（北京时间）还没有同步过的角色同步祈愿记录，可以反复调用。
    /// 和自动签到一样，只有暂时的失败会在下次调用时重试。
    /// </summary>
    public async Task<List<AutoSyncAttempt>> AutoSyncGachaAsync(GachaClient gacha, DateTimeOffset now, CancellationToken ct = default)
    {
        var today = BeijingDate(now);
        var attempts = new List<AutoSyncAttempt>();
        foreach (var role in store.LoadRoles())
        {
            if (role.IsGlobal || store.GetGachaSyncDate(role.Uid) == today)
                continue;
            var session = SessionOf(role);
            AutoSyncAttempt attempt;
            try
            {
                var url = await CreateGachaUrlAsync(role, ct).ConfigureAwait(false);
                attempt = new AutoSyncAttempt(role, (await gacha.SyncAsync(url, ct: ct).ConfigureAwait(false)).Added, null);
            }
            catch (ApiException e)
            {
                attempt = new AutoSyncAttempt(role, 0, e);
            }
            if (!attempt.WillRetry)
                store.SetGachaSyncDate(session, today);
            attempts.Add(attempt);
        }
        return attempts;
    }

    /// <summary>网页登录的凭据无法换新，失效后只能重新登录。</summary>
    private async Task<T> WithHoyolabAsync<T>(GameRole role, Func<Credentials, Task<T>> action)
    {
        try
        {
            if (store.LoadCredentials(role.Aid) is { } credentials)
                return await action(credentials).ConfigureAwait(false);
        }
        catch (ApiException e) when (IsExpired(e) || e.Code == 10103)
        {
        }
        throw new ApiException(Expired, "HoYoLAB 登录已失效，请重新登录。");
    }

    private async Task<T> WithCredentialsAsync<T>(string aid, Func<Credentials, Task<T>> action, CancellationToken ct)
    {
        if (store.LoadCredentials(aid, out var previous) is not { } credentials || previous is null)
            throw LoginExpired();
        await EnsureDeviceAsync(ct).ConfigureAwait(false);
        try
        {
            return await action(credentials).ConfigureAwait(false);
        }
        catch (ApiException e) when (IsExpired(e))
        {
        }
        try
        {
            credentials = await Client.RefreshAsync(credentials, ct).ConfigureAwait(false);
            if (!store.TryRefreshCredentials(credentials, previous))
                credentials = store.LoadCredentials(aid) ?? throw LoginExpired();
            return await action(credentials).ConfigureAwait(false);
        }
        catch (ApiException e) when (IsExpired(e))
        {
            throw LoginExpired();
        }
    }

    /// <summary>首次使用时登记设备，之后一直用同一个标识。登记失败时不影响请求，过一会儿再试。</summary>
    private async Task EnsureDeviceAsync(CancellationToken ct)
    {
        if (Client.DeviceFingerprint is not null)
            return;
        await _deviceLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Client.DeviceFingerprint is not null || DateTime.UtcNow < _nextRegister)
                return;
            if (store.DeviceFingerprint is not { Length: > 0 } value)
            {
                _nextRegister = DateTime.UtcNow + RegisterRetryDelay;
                value = await Client.RegisterDeviceAsync(ct).ConfigureAwait(false);
                store.DeviceFingerprint = value;
            }
            Client.DeviceFingerprint = value;
        }
        catch (ApiException)
        {
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    private static bool IsExpired(ApiException e) => e.Code is Expired or 10001;

    private static ApiException LoginExpired() => new(Expired, "米游社登录已失效，请重新扫码登录。");
}
