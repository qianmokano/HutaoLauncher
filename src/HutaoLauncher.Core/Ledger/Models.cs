using System.Text.Json;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Ledger;

/// <summary>一个月的收入。</summary>
/// <param name="Month">这个月的第一天。</param>
/// <param name="Json">接口里 month_data 的原始内容，以后要显示更多数据时旧存档仍可使用。</param>
public sealed record LedgerMonth(DateOnly Month, DateTimeOffset FetchedAt, string Json)
{
    /// <summary>一次祈愿需要的原石。</summary>
    public const int PrimogemsPerWish = 160;

    private LedgerIncome? _income;

    /// <summary>内容无法识别时全部为 0。</summary>
    public LedgerIncome Income => _income ??= Parse(Json);

    internal static LedgerIncome Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<LedgerIncome>(json, MihoyoApi.Options) ?? new LedgerIncome();
        }
        catch (JsonException)
        {
            return new LedgerIncome();
        }
    }

    /// <summary>取回时这个月已经过去，数据是整月的。</summary>
    public bool IsComplete(string uid) => ServerDate(FetchedAt, uid) >= Month.AddMonths(1);

    /// <summary>取回时这个月已经过去几天，之后的内容不会再变，不用重新查询。</summary>
    internal bool IsFinal(string uid) => ServerDate(FetchedAt, uid) >= Month.AddMonths(1).AddDays(FinalDay - 1);

    /// <summary>到下个月的这一天，内容就不会再变了。</summary>
    internal const int FinalDay = 3;

    /// <summary>存档包含的天数，用于计算平均值。</summary>
    public int DaysCovered(string uid) => IsComplete(uid) ? DateTime.DaysInMonth(Month.Year, Month.Month) : Math.Max(1, ServerDate(FetchedAt, uid).Day);

    internal static DateOnly ServerDate(DateTimeOffset time, string uid) => DateOnly.FromDateTime(time.ToOffset(TimeSpan.FromHours(GachaTime.ZoneOf(uid))).DateTime);
}

/// <param name="LastPrimogems">再上一个月的总数，没有时为 0。</param>
/// <param name="GroupBy">原石的来源。官方没有提供摩拉的。</param>
public sealed record LedgerIncome(long CurrentPrimogems = 0, long CurrentMora = 0, long LastPrimogems = 0, long LastMora = 0, List<LedgerSource>? GroupBy = null)
{
    internal bool CanReplace(LedgerIncome old) => CurrentPrimogems >= old.CurrentPrimogems && CurrentMora >= old.CurrentMora;

    /// <summary>从多到少，“其他”排在最后。</summary>
    public IEnumerable<LedgerSource> Sources => (GroupBy ?? []).Where(x => x.Num > 0).OrderBy(x => x.ActionId == 0).ThenByDescending(x => x.Num);
}

/// <param name="ActionId">0 是其他。</param>
/// <param name="Action">来源的名称。</param>
public sealed record LedgerSource(int ActionId, string? Action, long Num);
