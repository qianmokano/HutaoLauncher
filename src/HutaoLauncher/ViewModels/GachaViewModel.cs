using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Gacha;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HutaoLauncher.ViewModels;

/// <summary>五星或四星列表中的一行；没有物品 ID 的是“已垫”。</summary>
public sealed partial class GachaRow(string itemId, string name, string pulls, string tip) : ObservableObject
{
    public string ItemId => itemId;
    public string Name => name;
    public string Pulls => pulls;
    public string Tip => tip;

    /// <summary>名字背后的色条占整行的比例。</summary>
    public GridLength Filled { get; init; } = new(0, GridUnitType.Star);
    public GridLength Rest { get; init; } = new(1, GridUnitType.Star);
    public Style BarStyle { get; init; } = Find("PityEarlyStyle");
    public bool IsPity { get; init; }
    public bool IsUp { get; init; }

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }

    /// <summary>鼠标指向同名物品时高亮。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextStyle))]
    public partial bool IsActive { get; set; }

    public Style TextStyle => Find(IsActive ? "GachaActiveTextStyle" : "GachaTextStyle");

    private static Style Find(string key) => (Style)Application.Current.Resources[key];

    public static GachaRow FourStar(GachaPull x) => new(x.ItemId, x.Name, x.IsLowerBound ? $"≥{x.Pulls}" : $"{x.Pulls}", Describe(x));

    public static GachaRow FiveStar(GachaPull x, int pool) => WithBar(
        x.ItemId, x.Name, x.IsLowerBound ? $"≥{x.Pulls}" : $"{x.Pulls}", Describe(x), x.Pulls, pool, isPity: false, x.IsUp == true);

    public static GachaRow Pity(GachaPoolStats x) => WithBar("", x.IsGuaranteed switch { true => "已垫 · 大保底", false => "已垫 · 小保底", null => "已垫" },
        x.PityIsLowerBound ? $"≥{x.Pity}" : $"{x.Pity}",
        $"最多再抽 {Math.Max(0, GachaPools.HardPityOf(x.Pool)!.Value - x.Pity)} 次必出五星"
            + x.IsGuaranteed switch { true => "，下一个五星必为当期 UP", false => "，下一个五星可能不是当期 UP", null => "" }, x.Pity, x.Pool, isPity: true, isUp: false);

    private static GachaRow WithBar(string itemId, string name, string pulls, string tip, int count, int pool, bool isPity, bool isUp)
    {
        var ratio = Math.Min(1, (double)count / (GachaPools.HardPityOf(pool) ?? 90));
        return new GachaRow(itemId, name, pulls, tip)
        {
            Filled = new GridLength(ratio, GridUnitType.Star),
            Rest = new GridLength(1 - ratio, GridUnitType.Star),
            BarStyle = Find(count < GachaPools.SoftPityOf(pool) ? "PityEarlyStyle" : "PityLateStyle"),
            IsPity = isPity,
            IsUp = isUp,
        };
    }

    private static string Describe(GachaPull x) => $"{x.Name}，{x.Time}" + (x.IsLowerBound ? $"，至少 {x.Pulls} 抽（更早的记录缺失）" : $"，{x.Pulls} 抽")
        + (x.IsUp == false ? "，不是当期 UP" : "");
}

public sealed record GachaPoolCard(string Name, string Total, string Period, string AverageLabel, string Average,
    string FiveStar, string FourStar, string ThreeStar, bool HasWinRate, string WinRate, IReadOnlyList<GachaRow> FiveStars, IReadOnlyList<GachaRow> FourStars)
{
    public static GachaPoolCard From(GachaPoolStats x)
    {
        var hasUp = x.FiveStars.Any(s => s.IsUp is not null);
        var beginner = GachaPools.HardPityOf(x.Pool) is null;
        return new GachaPoolCard(GachaPools.NameOf(x.Pool), $"{x.Total}", $"{Day(x.FirstTime)} - {Day(x.LastTime)}",
            hasUp ? "5★ 平均 / UP" : "5★ 平均", hasUp ? $"{Number(x.Average)} / {Number(x.UpAverage)}" : Number(x.Average),
            Share(x.FiveStars.Count), Share(x.FourStars.Count), Share(x.ThreeStarCount),
            hasUp, x.Chances == 0 ? "—" : $"{x.Wins}/{x.Chances} [{100.0 * x.Wins / x.Chances:0.00}%]",
            // 新手祈愿抽完就结束，不显示已垫
            [.. beginner ? [] : new[] { GachaRow.Pity(x) }, .. x.FiveStars.Select(s => GachaRow.FiveStar(s, x.Pool))],
            [.. beginner ? [] : new[] { new GachaRow("", "已垫", $"{x.FourStarPity}", "距离上一个四星的抽数") { IsPity = true } }, .. x.FourStars.Select(GachaRow.FourStar)]);

        string Share(int count) => $"{count} [{100.0 * count / x.Total:0.00}%]";
        static string Number(double? value) => value is null ? "—" : $"{value:0.00}";
        static string Day(string time) => time[..10].Replace('-', '/');
    }
}

public sealed partial class GachaViewModel(GachaStore store, GachaClient client, GachaIcons icons) : PageViewModel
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

    /// <summary>头像在列表中的显示大小，与 GachaCard 中的 Image 一致。</summary>
    private const int IconSize = 28;

    private readonly Dictionary<string, ImageSource?> _images = [];
    private int _iconPixels;

    [ObservableProperty]
    public partial IReadOnlyList<GachaPoolCard> Pools { get; private set; } = [];

    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    public string SourceText => App.ViewModel.SelectedGame is { } game
        ? $"先在游戏内打开祈愿历史记录，再更新记录（{game.RegionName}）"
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
            Pools = [.. GachaStats.Analyze(items).Select(GachaPoolCard.From)];
            await LoadIconsAsync(Pools);
        }
        catch (System.Data.Common.DbException e)
        {
            Show(e.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>高亮所有卡池中的同名物品；null 表示取消。</summary>
    public void Highlight(string? name)
    {
        foreach (var row in Pools.SelectMany(x => x.FiveStars.Concat(x.FourStars)))
            row.IsActive = row.Name == name && !row.IsPity;
    }

    /// <summary>先显示文字，头像陆续补上；切换账号后停止。</summary>
    private async Task LoadIconsAsync(IReadOnlyList<GachaPoolCard> pools)
    {
        var rows = pools.SelectMany(x => x.FiveStars).Concat(pools.SelectMany(x => x.FourStars)).Where(x => x.ItemId.Length > 0).ToLookup(x => x.ItemId);
        // DecodePixelType.Logical 在桌面程序里不会按显示缩放换算，头像会模糊，所以自己算实际像素
        var pixels = (int)Math.Ceiling(IconSize * (App.Window.Content.XamlRoot?.RasterizationScale ?? 1));
        if (_iconPixels != pixels)
        {
            _images.Clear();
            _iconPixels = pixels;
        }
        foreach (var group in rows)
        {
            if (!_images.TryGetValue(group.Key, out var image))
            {
                var file = await Task.Run(() => icons.GetAsync(group.Key));
                image = file is null ? null : new BitmapImage(new Uri(file)) { DecodePixelWidth = pixels };
                _images[group.Key] = image;
            }
            if (Pools != pools)
                return;
            foreach (var row in group)
                row.Icon = image;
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
