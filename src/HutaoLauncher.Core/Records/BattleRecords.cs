using System.Text.Json;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Records;

/// <summary>战绩存档。退出账号后保留，和祈愿记录一样。</summary>
public sealed class BattleRecordStore(Database database)
{
    public List<string> LoadUids()
    {
        using var connection = database.Open();
        return connection.Query("SELECT uid FROM battle_record GROUP BY uid ORDER BY MAX(fetched_ms) DESC", x => x.GetString(0));
    }

    /// <summary>从新到旧。</summary>
    public List<BattleRecord> Load(string uid, BattleKind kind)
    {
        using var connection = database.Open();
        return connection.Query("SELECT schedule_id, start_ms, end_ms, json FROM battle_record WHERE uid = $uid AND kind = $kind ORDER BY start_ms DESC",
            x => new BattleRecord(kind, x.GetInt32(0), DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(1)), DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(2)), x.GetString(3)),
            ("$uid", uid), ("$kind", NameOf(kind)));
    }

    /// <param name="replace">为 false 时，已有这一期的存档就不更新。</param>
    internal void Save(string uid, BattleRecord x, bool replace = true)
    {
        using var connection = database.Open();
        connection.Execute($"""
            INSERT OR {(replace ? "REPLACE" : "IGNORE")} INTO battle_record (uid, kind, schedule_id, start_ms, end_ms, fetched_ms, json)
            VALUES ($uid, $kind, $id, $start, $end, $now, $json)
            """, ("$uid", uid), ("$kind", NameOf(x.Kind)), ("$id", x.ScheduleId), ("$start", x.Start.ToUnixTimeMilliseconds()), ("$end", x.End.ToUnixTimeMilliseconds()),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("$json", x.Json));
    }

    private static string NameOf(BattleKind kind) => kind switch
    {
        BattleKind.Abyss => "abyss",
        BattleKind.Theater => "theater",
        BattleKind.Onslaught => "onslaught",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

/// <summary>查询并存档深境螺旋、幻想真境剧诗和幽境危战。官方只提供最近两期左右，更早的只能靠存档。</summary>
public sealed class BattleRecordService(MiyousheService miyoushe, BattleRecordStore store)
{
    private const string AbyssPath = "spiralAbyss";
    private const string TheaterPath = "role_combat";
    private const string OnslaughtPath = "hard_challenge";

    /// <summary>剧诗和危战一次返回最近几期。</summary>
    private sealed record PeriodList(List<JsonElement>? Data, bool IsUnlock = true);

    /// <summary>测试用：替换当前时间。</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>每取回一部分就保存，中途失败时已取回的仍然有效。</summary>
    /// <param name="captcha">上次查询要求的验证的结果。</param>
    public async Task SyncAsync(GameRole role, CaptchaResult? captcha = null, CancellationToken ct = default)
    {
        var session = miyoushe.SessionOf(role);
        (string Path, string Challenge)? passed = captcha is null ? null : await miyoushe.VerifyRecordCaptchaAsync(role, RecordGroup.Battle, captcha, ct).ConfigureAwait(false);

        var statuses = new List<BattleStatus>();

        // 1 是本期，2 是上期
        foreach (var schedule in new[] { 1, 2 })
        {
            var json = await miyoushe.GetRecordAsync(role, RecordGroup.Battle, AbyssPath, $"&schedule_type={schedule}", passed, ct).ConfigureAwait(false);
            var x = Read<AbyssRecord>(json);
            if (x.IsUnlock)
                AddStatus(BattleKind.Abyss, x.StartTime, x.EndTime, x.HasData, x.TotalStar);
            // 还没有挑战时返回空内容，不能覆盖存档
            if (x.HasData)
                store.Save(role.Uid, new BattleRecord(BattleKind.Abyss, x.ScheduleId, Time(x.StartTime), Time(x.EndTime), json.GetRawText()));
        }

        var theater = Read<PeriodList>(await miyoushe.GetRecordAsync(role, RecordGroup.Battle, TheaterPath, "&need_detail=true", passed, ct).ConfigureAwait(false));
        foreach (var json in theater.Data ?? [])
        {
            var x = Read<TheaterRecord>(json);
            if (x.Schedule is not { } schedule)
                continue;
            if (theater.IsUnlock)
                AddStatus(BattleKind.Theater, schedule.StartTime, schedule.EndTime, x.HasData);
            // 较早的一期可能只剩统计，不能覆盖带详情的存档
            if (x.HasData)
                store.Save(role.Uid, new BattleRecord(BattleKind.Theater, schedule.ScheduleId, Time(schedule.StartTime), Time(schedule.EndTime), json.GetRawText()), replace: x.HasDetailData);
        }

        var onslaught = Read<PeriodList>(await miyoushe.GetRecordAsync(role, RecordGroup.Battle, OnslaughtPath, "&need_detail=true", passed, ct).ConfigureAwait(false));
        foreach (var json in onslaught.Data ?? [])
        {
            // 没有开放的一期编号是 0；没有挑战过的不保存
            var x = Read<OnslaughtRecord>(json);
            if (x.Schedule is not { ScheduleId: > 0 } schedule)
                continue;
            var played = x.Single is { HasData: true } || x.Mp is { HasData: true };
            if (onslaught.IsUnlock)
                AddStatus(BattleKind.Onslaught, schedule.StartTime, schedule.EndTime, played);
            if (played)
                store.Save(role.Uid, new BattleRecord(BattleKind.Onslaught, schedule.ScheduleId, Time(schedule.StartTime), Time(schedule.EndTime), json.GetRawText()),
                    replace: x.Single?.Challenge is { Count: > 0 } || x.Mp?.Challenge is { Count: > 0 });
        }
        var now = Clock.GetUtcNow();
        miyoushe.SaveBattleStatus(session, new BattleStatusList(now, statuses));
        miyoushe.SetRecordSyncTime(session, now);

        void AddStatus(BattleKind kind, long start, long end, bool played, int stars = 0)
        {
            if (start > 0 && end > start)
                statuses.Add(new BattleStatus(kind, Time(start), Time(end), played, stars));
        }
    }

    private static DateTimeOffset Time(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds);

    private static T Read<T>(JsonElement json)
    {
        try
        {
            return json.Deserialize<T>(MihoyoApi.Options) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ApiException(ApiException.Network, "无法识别官方返回的战绩，接口可能已经变化。");
        }
    }
}
