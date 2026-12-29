using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Gacha;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <param name="BarWidth">抽数短线的长度，最多 <see cref="FullBar"/>。</param>
public sealed record GachaFiveStarRow(string Name, string Pulls, string Tip, double BarWidth, Style PullsStyle, Style BarStyle)
{
    public const double FullBar = 112;

    public static GachaFiveStarRow From(GachaFiveStar x, int? limit)
    {
        var ratio = Math.Min(1, (double)x.Pulls / (limit ?? 90));
        // 抽数不完整时不评价早晚
        var kind = x.IsLowerBound ? "" : ratio <= 0.45 ? "Early" : ratio >= 0.82 ? "Late" : "";
        return new GachaFiveStarRow(x.Name, x.IsLowerBound ? $"≥{x.Pulls}" : $"{x.Pulls}",
            x.IsLowerBound ? $"{x.Name}，至少 {x.Pulls} 抽（更早的记录缺失），{x.Time}" : $"{x.Name}，{x.Pulls} 抽，{x.Time}",
            FullBar * ratio, Find($"Pulls{kind}Style"), Find($"PullsBar{kind}Style"));
    }

    private static Style Find(string key) => (Style)Application.Current.Resources[key];
}

/// <param name="PityPercent">负数表示这个卡池没有保底进度。</param>
public sealed record GachaPoolRow(string Name, string Summary, string PityLabel, string Pity, string Limit, double PityPercent, IReadOnlyList<GachaFiveStarRow> FiveStars)
{
    public bool HasLimit => PityPercent >= 0;

    public static GachaPoolRow From(GachaPoolStats x)
    {
        var limit = GachaPools.HardPityOf(x.Pool);
        return new GachaPoolRow(
            GachaPools.NameOf(x.Pool),
            $"共 {x.Total} 抽" + (x.Average is { } average ? $" · 平均 {average:0.0} 抽一个五星" : ""),
            x.PityIsLowerBound ? "至少已垫" : "已垫", $"{x.Pity}", limit is null ? " 抽" : $" / {limit}",
            limit is null ? -1 : Math.Min(100, 100.0 * x.Pity / limit.Value),
            [.. x.FiveStars.Select(s => GachaFiveStarRow.From(s, limit))]);
    }
}

public sealed record GachaTotals(string Total, string FiveStars, string Average, string AverageUnit, string Latest)
{
    public static GachaTotals From(IReadOnlyList<GachaPoolStats> pools)
    {
        var fives = pools.SelectMany(x => x.FiveStars).ToList();
        var complete = fives.Where(x => !x.IsLowerBound).ToList();
        return new GachaTotals($"{pools.Sum(x => x.Total)}", $"{fives.Count}",
            complete.Count == 0 ? "—" : $"{complete.Average(x => x.Pulls):0.0}", complete.Count == 0 ? "" : "抽",
            // 时间格式固定，可以直接按文本比较
            fives.MaxBy(x => x.Time, StringComparer.Ordinal)?.Name ?? "—");
    }
}

public sealed partial class GachaViewModel(GachaStore store, GachaClient client) : PageViewModel
{
    [ObservableProperty]
    public partial IReadOnlyList<string> Uids { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUid))]
    public partial string? Uid { get; set; }

    public bool HasUid => Uid is not null;
    public bool IsEmpty => !HasUid && IsLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private partial bool IsLoaded { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<GachaPoolRow> Pools { get; private set; } = [];

    [ObservableProperty]
    public partial GachaTotals Totals { get; private set; } = GachaTotals.From([]);

    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    public string SourceText => App.ViewModel.SelectedGame is { } game
        ? $"先在游戏内打开祈愿历史记录，再点击同步（{game.RegionName}）"
        : "请先在“启动”页选择游戏客户端";

    async partial void OnUidChanged(string? value)
    {
        OnPropertyChanged(nameof(IsEmpty));
        try
        {
            var items = value is null ? [] : await Task.Run(() => store.Load(value));
            // 快速切换账号时丢弃过期的结果
            if (value != Uid)
                return;
            var stats = GachaStats.Analyze(items);
            Totals = GachaTotals.From(stats);
            Pools = [.. stats.Select(GachaPoolRow.From)];
        }
        catch (System.Data.Common.DbException e)
        {
            Show(e.Message, InfoBarSeverity.Error);
        }
    }

    public Task RefreshAsync() => RunAsync(() => ReloadAsync(Uid));

    private async Task ReloadAsync(string? uid)
    {
        Uids = await Task.Run(store.LoadUids);
        IsLoaded = true;
        // 先清空，同一个 UID 有新记录时也会重新统计
        Uid = null;
        Uid = uid is not null && Uids.Contains(uid) ? uid : Uids.FirstOrDefault();
    }

    public Task SyncAsync(bool full) => RunAsync(async () =>
    {
        if (App.ViewModel.SelectedGame is not { } game)
        {
            Show("请先在“启动”页选择游戏客户端。", InfoBarSeverity.Warning);
            return;
        }
        var url = await Task.Run(() => GachaUrl.Find(game));
        if (url is null)
        {
            Show("没有找到祈愿链接。请在游戏内打开祈愿历史记录，然后再同步。", InfoBarSeverity.Warning);
            return;
        }
        var uid = Uid;
        try
        {
            var progress = new Progress<string>(x => Progress = IsBusy ? x : "");
            (uid, var added) = await Task.Run(() => client.SyncAsync(url, full, progress));
            Show(uid is null ? "这个账号近期没有祈愿记录。" : $"同步完成，新增 {added} 条记录。", InfoBarSeverity.Success);
        }
        finally
        {
            Progress = "";
            // 中途失败时，已完成的卡池也已保存
            await ReloadAsync(uid ?? Uid);
        }
    });

    public Task ImportAsync(string file) => RunAsync(async () =>
    {
        var (uid, added, content) = await Task.Run(async () =>
        {
            var content = Uigf.Parse(await File.ReadAllTextAsync(file));
            var items = (await client.TryLoadMetadataAsync(content.Items)).Complete(content.Items);
            Uigf.EnsureComplete(items);
            return (items[0].Uid, store.Save(items), content);
        });
        await ReloadAsync(uid);
        Show($"读取 {content.Items.Count} 条，新增 {added} 条。" + (content.HasOtherGames ? "文件中其他游戏和千星奇域的记录没有导入。" : ""), InfoBarSeverity.Success);
    });

    public Task ExportAsync(string uid, string file) => RunAsync(async () =>
    {
        await Task.Run(async () =>
        {
            var items = store.Load(uid);
            if (items.Any(x => x.ItemId.Length == 0))
                items = (await client.TryLoadMetadataAsync(items)).Complete(items);
            await File.WriteAllTextAsync(file, Uigf.Export(uid, items, App.ViewModel.AppVersion, DateTimeOffset.Now));
        });
        Show($"已导出到 {file}", InfoBarSeverity.Success);
    });
}
