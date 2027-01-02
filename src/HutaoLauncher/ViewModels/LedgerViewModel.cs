using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Ledger;
using HutaoLauncher.Core.Miyoushe;

namespace HutaoLauncher.ViewModels;

/// <param name="Short">柱子上方的简短数值。</param>
/// <param name="Text">鼠标悬停和朗读时的完整说明。</param>
public sealed record LedgerBar(LedgerMonth Month, string Label, string Short, string Text, double Height)
{
    /// <summary>列表项默认用它作为朗读的名称。</summary>
    public override string ToString() => Text;
}

/// <param name="Percent">相对最多的来源，用于显示长度。</param>
public sealed record LedgerRow(string Name, string Amount, string Share, double Percent);

public sealed partial class LedgerViewModel(MiyousheService miyoushe, LedgerStore store, LedgerService service) : PageViewModel
{
    /// <summary>这段时间内重复进入页面不再请求。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    /// <summary>与 LedgerPage 中柱状图的高度一致。</summary>
    private const double ChartHeight = 120;

    private List<LedgerMonth> _months = [];

    [ObservableProperty]
    public partial IReadOnlyList<RecordOwner> Owners { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwner), nameof(CanRefresh))]
    public partial RecordOwner? Owner { get; private set; }

    public bool HasOwner => Owner is not null;
    public bool CanRefresh => Owner?.Role is not null;

    [ObservableProperty]
    public partial bool NeedsLogin { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool HasMonths { get; private set; }

    /// <summary>显示摩拉，否则显示原石。</summary>
    [ObservableProperty]
    public partial bool ShowMora { get; set; }

    /// <summary>从旧到新。</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LedgerBar> Bars { get; private set; } = [];

    [ObservableProperty]
    public partial LedgerBar? Bar { get; set; }

    [ObservableProperty]
    public partial string ChartTitle { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<NoteTile> Tiles { get; private set; } = [];

    [ObservableProperty]
    public partial string SourceTitle { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<LedgerRow> Sources { get; private set; } = [];

    /// <summary>没有来源时的说明。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSourceNote))]
    public partial string SourceNote { get; private set; } = "";

    public bool HasSourceNote => SourceNote.Length > 0;

    // ---- 读取和查询 ----
    public Task OpenAsync()
    {
        if (!IsBusy)
            return OpenAsync(deferred: false);
        // 上次的查询还没结束，期间账号可能变化了
        RunNext(() => OpenAsync(deferred: true));
        return Task.CompletedTask;
    }

    /// <summary>当前账号的存档已经读取成功。</summary>
    private bool _isLoaded;

    /// <param name="deferred">在另一项操作之后补做，账号没有变化时不用处理。</param>
    private Task OpenAsync(bool deferred) => RunAsync(async () =>
    {
        var (previous, wasLoaded) = (Owner, _isLoaded);
        _isLoaded = false;
        var owners = await Task.Run(() =>
        {
            var roles = miyoushe.LoadRoles();
            return roles.Select(x => new RecordOwner(x.Uid, x))
                .Concat(store.LoadUids().Where(x => roles.All(r => r.Uid != x)).Select(x => new RecordOwner(x, null))).ToList();
        });
        if (deferred && wasLoaded && owners.SequenceEqual(Owners))
        {
            _isLoaded = true;
            return;
        }
        // 先清空：替换列表会清掉下拉框的选择
        Owner = null;
        Owners = owners;
        Owner = owners.FirstOrDefault(x => x.Uid == previous?.Uid) ?? owners.FirstOrDefault();
        // 离开页面期间出现的提示要留到回来后；换了账号或上次只是读取失败时不再适用
        if (Owner != previous || !wasLoaded)
            ClearMessage();
        if (Owner?.Uid != previous?.Uid)
            ClearData();
        NeedsLogin = Owner is null;
        await LoadAsync();
        await SyncIfOldAsync();
    }, keepMessage: true);

    public Task SelectAsync(RecordOwner owner) => owner == Owner ? Task.CompletedTask : RunAsync(async () =>
    {
        Owner = owner;
        ClearData();
        await LoadAsync();
        await SyncIfOldAsync();
    });

    public Task RefreshAsync() => RunAsync(SyncAsync);

    /// <summary>每个角色上次查询的时间。失败后也不自动反复查询，用户可以手动刷新。</summary>
    private readonly Dictionary<string, DateTimeOffset> _attempts = [];

    private async Task SyncIfOldAsync()
    {
        var now = DateTimeOffset.Now;
        if (Owner?.Role is not { } role || now - _attempts.GetValueOrDefault(role.Uid) < CacheTime)
            return;
        _attempts[role.Uid] = now;
        if (_months.Count == 0 || now - _months.Max(x => x.FetchedAt) >= CacheTime)
        {
            ClearMessage();
            await SyncAsync();
        }
    }

    private async Task SyncAsync()
    {
        if (Owner?.Role is not { } role)
            return;
        _attempts[role.Uid] = DateTimeOffset.Now;
        try
        {
            await Task.Run(() => service.SyncAsync(role, DateTimeOffset.Now));
        }
        finally
        {
            // 中途失败时，已取回的月份也已保存
            await LoadAsync();
        }
    }

    /// <summary>切换账号后撤下旧账号的札记时，记住选中的月份。</summary>
    private DateOnly? _lastMonth;

    /// <summary>在读取新账号之前撤下旧账号的札记，读取失败时也不会留下。</summary>
    private void ClearData()
    {
        _lastMonth = Bar?.Month.Month ?? _lastMonth;
        _months = [];
        HasMonths = false;
        IsEmpty = false;
        ShowBars();
    }

    private async Task LoadAsync()
    {
        _isLoaded = false;
        var owner = Owner;
        _months = owner is null ? [] : await Task.Run(() => store.Load(owner.Uid));
        _isLoaded = true;
        HasMonths = _months.Count > 0;
        IsEmpty = owner is not null && _months.Count == 0;
        ShowBars();
    }

    // ---- 显示 ----
    partial void OnShowMoraChanged(bool value) => ShowBars();

    partial void OnBarChanged(LedgerBar? value) => ShowMonth();

    private string Currency => ShowMora ? "摩拉" : "原石";

    private long AmountOf(LedgerMonth x) => ShowMora ? x.Income.CurrentMora : x.Income.CurrentPrimogems;

    private void ShowBars()
    {
        var selected = Bar?.Month.Month ?? _lastMonth;
        var max = Math.Max(1, _months.Select(AmountOf).DefaultIfEmpty().Max());
        var bars = _months.Select(x =>
        {
            var amount = AmountOf(x);
            return new LedgerBar(x, $"{x.Month:yyyy/MM}", amount >= 100_000 ? $"{amount / 10_000.0:N0} 万" : $"{amount:N0}", $"{x.Month:yyyy 年 M 月}：{amount:N0} {Currency}",
                amount == 0 ? 0 : Math.Max(3, ChartHeight * amount / max));
        }).ToList();
        ChartTitle = $"每月{Currency}";
        // 先清空：替换列表会清掉选择
        Bar = null;
        Bars = bars;
        Bar = bars.FirstOrDefault(x => x.Month.Month == selected) ?? bars.LastOrDefault();
    }

    private void ShowMonth()
    {
        if (Bar?.Month is not { } month || Owner is not { } owner)
        {
            (Tiles, Sources, SourceTitle, SourceNote) = ([], [], "", "");
            return;
        }
        var (income, amount) = (month.Income, AmountOf(month));
        var last = ShowMora ? income.LastMora : income.LastPrimogems;
        var complete = month.IsComplete(owner.Uid);
        var days = month.DaysCovered(owner.Uid);
        Tiles =
        [
            new($"{month.Month:M 月}{Currency}", $"{amount:N0}", "", last == 0 ? "" : complete ? Compare(amount, last) : $"上月共 {last:N0}"),
            .. ShowMora ? Array.Empty<NoteTile>() : [new NoteTile("折合祈愿", $"{amount / LedgerMonth.PrimogemsPerWish:N0}", "抽", "不含直接获得的纠缠之缘")],
            new("平均每天", $"{Math.Round((double)amount / days):N0}", "", complete ? $"共 {days} 天" : $"截至 {month.Month.Month} 月 {days} 日"),
        ];

        var sources = ShowMora ? [] : income.Sources.ToList();
        var (top, total) = (sources.Select(x => x.Num).DefaultIfEmpty(1).Max(), Math.Max(1, sources.Sum(x => x.Num)));
        SourceTitle = $"{month.Month:M 月}来源";
        Sources = [.. sources.Select(x => new LedgerRow(string.IsNullOrEmpty(x.Action) ? "其他" : x.Action, $"{x.Num:N0}", $"{100.0 * x.Num / total:0.#}%", 100.0 * x.Num / top))];
        SourceNote = ShowMora ? "官方只统计原石的来源，没有提供摩拉的。" : sources.Count == 0 ? "这个月还没有原石收入。" : "";
    }

    private static string Compare(long amount, long last)
    {
        var percent = Math.Round(100.0 * (amount - last) / last);
        return percent == 0 ? "和上月基本相同" : $"比上月{(percent > 0 ? "增加" : "减少")} {Math.Abs(percent):N0}%";
    }
}
