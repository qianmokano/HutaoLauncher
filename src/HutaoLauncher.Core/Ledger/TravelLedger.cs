using System.Globalization;
using System.Text.Json;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Ledger;

/// <summary>旅行札记存档。退出账号后保留，和战绩一样。</summary>
public sealed class LedgerStore(Database database)
{
    private const string MonthFormat = "yyyy-MM";

    public List<string> LoadUids()
    {
        using var connection = database.Open();
        return connection.Query("SELECT uid FROM travel_ledger GROUP BY uid ORDER BY MAX(fetched_ms) DESC", x => x.GetString(0));
    }

    /// <summary>从旧到新。</summary>
    public List<LedgerMonth> Load(string uid)
    {
        using var connection = database.Open();
        return connection.Query("SELECT month, fetched_ms, json FROM travel_ledger WHERE uid = $uid ORDER BY month",
            x => new LedgerMonth(DateOnly.ParseExact(x.GetString(0), MonthFormat, CultureInfo.InvariantCulture), DateTimeOffset.FromUnixTimeMilliseconds(x.GetInt64(1)), x.GetString(2)),
            ("$uid", uid));
    }

    internal void Save(string uid, LedgerMonth x)
    {
        using var connection = database.Open();
        connection.Execute("INSERT OR REPLACE INTO travel_ledger (uid, month, fetched_ms, json) VALUES ($uid, $month, $now, $json)",
            ("$uid", uid), ("$month", x.Month.ToString(MonthFormat, CultureInfo.InvariantCulture)), ("$now", x.FetchedAt.ToUnixTimeMilliseconds()), ("$json", x.Json));
    }
}

/// <summary>查询并存档旅行札记。官方只提供最近三个月，更早的只能靠存档。</summary>
public sealed class LedgerService(MiyousheService miyoushe, LedgerStore store)
{
    /// <param name="Month">官方的当前月份。</param>
    /// <param name="DataMonth">返回的是哪个月，只有月份，没有年份。</param>
    /// <param name="OptionalMonth">可以查询的月份。</param>
    private sealed record LedgerData(int Month, int DataMonth, List<int>? OptionalMonth, JsonElement MonthData);

    /// <summary>先查本月，再补上其他还会变化的月份。每取回一个月就保存，中途失败时已取回的仍然有效。</summary>
    public async Task SyncAsync(GameRole role, DateTimeOffset now, CancellationToken ct = default)
    {
        var saved = store.Load(role.Uid).ToDictionary(x => x.Month);
        // 0 是本月
        var current = await QueryAsync(0).ConfigureAwait(false);
        foreach (var month in (current.OptionalMonth ?? []).Where(x => x is >= 1 and <= 12 && x != current.DataMonth).Distinct())
        {
            if (saved.GetValueOrDefault(MonthOf(month, now, role.Uid))?.IsFinal(role.Uid) != true)
                await QueryAsync(month).ConfigureAwait(false);
        }

        async Task<LedgerData> QueryAsync(int month)
        {
            var data = Read<LedgerData>(await miyoushe.GetLedgerAsync(role, month, ct).ConfigureAwait(false));
            if (data.DataMonth is < 1 or > 12 || data.MonthData.ValueKind != JsonValueKind.Object)
                throw Unrecognized();
            var income = Read<LedgerIncome>(data.MonthData);
            var x = new LedgerMonth(MonthOf(data.DataMonth, now, role.Uid), now, data.MonthData.GetRawText());
            // 同一个月的收入只会增加，变少说明返回的内容不完整，不能覆盖存档
            if (saved.GetValueOrDefault(x.Month)?.Income is not { } old || income.CurrentPrimogems >= old.CurrentPrimogems && income.CurrentMora >= old.CurrentMora)
                store.Save(role.Uid, x);
            return data;
        }
    }

    /// <summary>
    /// 接口只返回月份，按服务器日期补上年份。只能查到最近几个月，所以取最近的一个；
    /// 允许比今天晚一个月，避免本机时间稍慢时在跨年时算错。
    /// </summary>
    internal static DateOnly MonthOf(int month, DateTimeOffset now, string uid)
    {
        var today = LedgerMonth.ServerDate(now, uid);
        var offset = month - today.Month;
        if (offset > 1)
            offset -= 12;
        else if (offset < -10)
            offset += 12;
        return new DateOnly(today.Year, today.Month, 1).AddMonths(offset);
    }

    private static T Read<T>(JsonElement json)
    {
        try
        {
            return json.Deserialize<T>(MihoyoApi.Options) ?? throw Unrecognized();
        }
        catch (JsonException)
        {
            throw Unrecognized();
        }
    }

    private static ApiException Unrecognized() => new(ApiException.Network, "无法识别官方返回的旅行札记，接口可能已经变化。");
}
