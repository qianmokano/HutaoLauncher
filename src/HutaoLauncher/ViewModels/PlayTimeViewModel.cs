using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.PlayTime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <param name="Height">柱高，纵轴上限对应整个图表。</param>
public sealed record PlayDayBar(string Text, double Height, double Opacity);

/// <param name="BarWidth">时长下方短线的长度，列表中最长的一次为 <see cref="PlayTimeViewModel.RowBarWidth"/>。</param>
/// <param name="Line">与上一行之间的分隔线。</param>
public sealed record PlaySessionRow(string Time, string Region, string Duration, double BarWidth, Thickness Line);

/// <summary>大号数字和单位。</summary>
public sealed record Amount(string Value, string Unit)
{
    public static Amount From(TimeSpan time)
    {
        var (value, unit) = PlayTimeStats.Short(time);
        return new Amount(value, unit);
    }
}

public sealed partial class PlayTimeViewModel(PlayTimeStore store) : PageViewModel
{
    public const double ChartHeight = 130;
    public const double RowBarWidth = 110;
    private const int RecentCount = 50;

    private static readonly GameRegion[] Regions = Enum.GetValues<GameRegion>();

    private List<PlaySession> _sessions = [];

    public IReadOnlyList<string> RegionNames { get; } = ["全部区服", .. Regions.Select(GameInstall.NameOf)];

    [ObservableProperty]
    public partial int RegionIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Today), nameof(Last7Days), nameof(Last30Days), nameof(Total), nameof(Bars), nameof(FirstDay), nameof(AxisTop), nameof(AxisMiddle), nameof(AverageMargin), nameof(HasAverage), nameof(ChartHint))]
    public partial PlaySummary Summary { get; private set; } = PlayTimeStats.Summarize([], DateTimeOffset.Now);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<PlaySessionRow> Recent { get; private set; } = [];

    public bool IsEmpty => Recent.Count == 0;
    public Amount Today => Amount.From(Summary.Today);
    public Amount Last7Days => Amount.From(Summary.Last7Days);
    public Amount Last30Days => Amount.From(Summary.Last30Days);
    public Amount Total => Amount.From(Summary.Total);
    public string FirstDay => $"{Summary.Daily[0].Date:M 月 d 日}";
    public string ChartHint => $"近 {PlayTimeStats.ChartDays} 天，日均 {PlayTimeStats.Format(Average)}";

    private TimeSpan Average => Summary.Last30Days / PlayTimeStats.ChartDays;
    private int AxisHours => PlayTimeStats.AxisHours(Summary.Daily);
    public string AxisTop => $"{AxisHours} 小时";
    public string AxisMiddle => $"{AxisHours / 2.0:0.#}";
    public Thickness AverageMargin => new(0, 0, 0, HeightOf(Average));
    public bool HasAverage => Average > TimeSpan.Zero;

    private double HeightOf(TimeSpan time) => ChartHeight * time.TotalHours / AxisHours;

    // 没有游戏的日期也留一条细线，方便看出位置；最后一根是今天，用实色突出
    public IReadOnlyList<PlayDayBar> Bars =>
    [
        .. Summary.Daily.Select((x, i) => new PlayDayBar(
            $"{x.Date:M 月 d 日}：{PlayTimeStats.Format(x.Duration)}",
            Math.Max(2, HeightOf(x.Duration)),
            i == Summary.Daily.Count - 1 ? 1 : 0.45)),
    ];

    partial void OnRegionIndexChanged(int value) => Update();

    public Task RefreshAsync() => RunAsync(LoadAsync);

    public Task ImportAsync(string file) => RunAsync(async () =>
    {
        var result = await Task.Run(() => StarwardImporter.Import(file, store));
        await LoadAsync();
        Show($"导入了 {result.Imported} 条记录，跳过 {result.Skipped} 条重复记录。", InfoBarSeverity.Success);
    });

    private async Task LoadAsync()
    {
        _sessions = await Task.Run(store.Load);
        Update();
    }

    private void Update()
    {
        var sessions = RegionIndex <= 0 ? _sessions
            : [.. _sessions.Where(x => x.Biz == GameInstall.BizOf(Regions[RegionIndex - 1]))];
        Summary = PlayTimeStats.Summarize(sessions, DateTimeOffset.Now);
        var recent = sessions.Take(RecentCount).ToList();
        var longest = recent.Count == 0 ? 1 : Math.Max(1, recent.Max(x => x.Duration.Ticks));
        Recent = [.. recent.Select((x, i) => new PlaySessionRow(
            $"{x.Start.LocalDateTime:yyyy-MM-dd HH:mm} – {x.End.LocalDateTime:HH:mm}",
            GameInstall.NameOf(Regions.First(r => GameInstall.BizOf(r) == x.Biz)),
            PlayTimeStats.Format(x.Duration),
            RowBarWidth * Math.Max(0, x.Duration.Ticks) / longest,
            new Thickness(0, i == 0 ? 0 : 1, 0, 0)))];
    }
}
