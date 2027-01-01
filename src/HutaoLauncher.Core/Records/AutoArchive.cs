using System.Globalization;
using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Records;

public enum ArchiveKind { Battle, Ledger }

/// <summary>一次自动查询的结果；成功时 <paramref name="Error"/> 为 null。</summary>
public sealed record ArchiveAttempt(GameRole Role, ArchiveKind Kind, ApiException? Error)
{
    public bool WillRetry => Error is { IsTransient: true };
}

/// <summary>
/// 在后台查询战绩和旅行札记。战绩接口容易触发风控，所以只在有新内容需要保存，或者提醒需要最新情况时查询，
/// 每个角色每天最多一次；只有断网这类暂时的失败会在下次调用时重试。
/// </summary>
public sealed class AutoArchiveService(MiyousheService miyoushe, BattleRecordService battles, LedgerService ledger, LedgerStore ledgerStore)
{
    /// <summary>游戏退出后的查询间隔，与战绩页一致。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    /// <param name="archive">保存换期后的战绩和上个月的札记。</param>
    /// <param name="remind">打开了战绩提醒。</param>
    public async Task<List<ArchiveAttempt>> RunAsync(bool archive, bool remind, DateTimeOffset now, CancellationToken ct = default)
    {
        var attempts = new List<ArchiveAttempt>();
        foreach (var role in miyoushe.LoadRoles())
        {
            if (IsBattleDue(role, remind, now))
                await TryAsync(role, ArchiveKind.Battle, () => battles.SyncAsync(role, null, ct)).ConfigureAwait(false);
            if (archive && IsLedgerDue(role, now))
                await TryAsync(role, ArchiveKind.Ledger, () => ledger.SyncAsync(role, now, ct)).ConfigureAwait(false);
        }
        return attempts;

        async Task TryAsync(GameRole role, ArchiveKind kind, Func<Task> sync)
        {
            if (miyoushe.GetArchiveDate(role, kind) == DateOf(now))
                return;
            var session = miyoushe.SessionOf(role);
            ArchiveAttempt attempt;
            try
            {
                await sync().ConfigureAwait(false);
                attempt = new ArchiveAttempt(role, kind, null);
            }
            catch (ApiException e)
            {
                attempt = new ArchiveAttempt(role, kind, e);
            }
            if (!attempt.WillRetry)
                miyoushe.SetArchiveDate(session, kind, DateOf(now));
            attempts.Add(attempt);
        }
    }

    /// <summary>游戏里可能刚刚挑战过，临近结束时查询一次，避免完成后仍然提醒。失败时保留原来的提醒。</summary>
    public async Task RefreshAfterGameAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        foreach (var role in miyoushe.LoadRoles())
        {
            var last = miyoushe.GetRecordSyncTime(role);
            if (!NeedsUpdate(role, now) || now - last < CacheTime)
                continue;
            // 今天查询过却没有成功，多半是要求验证，不再重复触发
            if (miyoushe.GetArchiveDate(role, ArchiveKind.Battle) == DateOf(now) && (last is null || DateOf(last.Value) != DateOf(now)))
                continue;
            var session = miyoushe.SessionOf(role);
            try
            {
                await battles.SyncAsync(role, null, ct).ConfigureAwait(false);
            }
            catch (ApiException e)
            {
                if (!e.IsTransient)
                    miyoushe.SetArchiveDate(session, ArchiveKind.Battle, DateOf(now));
            }
        }
    }

    private bool IsBattleDue(GameRole role, bool remind, DateTimeOffset now)
    {
        // 换期后存下上一期；提醒也要知道新的一期什么时候结束
        if (miyoushe.GetRecordSyncTime(role) is not { } last || last < BattleSchedule.LastReset(now, role.Uid))
            return true;
        // 旧版启动器查询的结果里没有完成情况
        return remind && (miyoushe.LoadBattleStatus(role) is null || NeedsUpdate(role, now) && DateOf(last) != DateOf(now));
    }

    private bool NeedsUpdate(GameRole role, DateTimeOffset now) => miyoushe.LoadBattleStatus(role)?.Items.Any(x => x.NeedsUpdateAt(now)) == true;

    /// <summary>上个月的内容确定后还没有存下来。</summary>
    private bool IsLedgerDue(GameRole role, DateTimeOffset now)
    {
        var today = LedgerMonth.ServerDate(now, role.Uid);
        var last = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        return today.Day >= LedgerMonth.FinalDay && ledgerStore.Load(role.Uid).Find(x => x.Month == last)?.IsFinal(role.Uid) != true;
    }

    private static string DateOf(DateTimeOffset time) => time.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
