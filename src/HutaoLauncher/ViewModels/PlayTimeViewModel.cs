using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Controls;
using HutaoLauncher.Core;
using HutaoLauncher.Core.PlayTime;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

public sealed record PlayStat(string Label, string Value, string Detail);

/// <param name="Height">柱高，纵轴上限对应整个图表。</param>
public sealed record PlayBar(string Label, string Text, double Height);

public sealed partial class PlayTimeViewModel(PlayTimeStore store) : PageViewModel
{
    public const double ChartHeight = 100;
    private const int HeatWeeks = 53;

    private static readonly GameRegion[] Regions = Enum.GetValues<GameRegion>();

    private List<PlaySession> _all = [];
    private SortedDictionary<DateOnly, TimeSpan> _byDay = [];

    public IReadOnlyList<string> RegionNames { get; } = ["全部区服", .. Regions.Select(GameInstall.NameOf)];

    [ObservableProperty]
    public partial int RegionIndex { get; set; }

    [ObservableProperty]
    public partial PlayRange Range { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PlayStat> Stats { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PlayBar> Bars { get; private set; } = [];

    [ObservableProperty]
    public partial string BarsTotal { get; private set; } = "";

    [ObservableProperty]
    public partial string AxisTop { get; private set; } = "";

    [ObservableProperty]
    public partial string AxisMiddle { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<HeatDay>? Heat { get; private set; }

    partial void OnRegionIndexChanged(int value) => Update();

    partial void OnRangeChanged(PlayRange value) => UpdateBars();

    public Task RefreshAsync() => RunAsync(LoadAsync);

    public Task ImportAsync(string file) => RunAsync(async () =>
    {
        var result = await Task.Run(() => StarwardImporter.Import(file, store));
        await LoadAsync();
        Show($"导入了 {result.Imported} 条记录，跳过 {result.Skipped} 条重复记录。", InfoBarSeverity.Success);
    });

    private async Task LoadAsync()
    {
        _all = await Task.Run(store.Load);
        Update();
    }

    private void Update()
    {
        // 切换区服时下拉框可能短暂变为 -1
        var sessions = RegionIndex <= 0 ? _all : [.. _all.Where(x => x.Biz == GameInstall.BizOf(Regions[RegionIndex - 1]))];
        _byDay = PlayTimeStats.ByDay(sessions);
        var x = PlayTimeStats.Records(sessions, _byDay);
        Stats =
        [
            new("总游戏时长", PlayTimeStats.Format(x.Total), $"已启动 {x.Sessions} 次"),
            new("平均每天时长", PlayTimeStats.Format(x.AverageDay), $"已游玩 {x.PlayedDays} 天"),
            new("最长连续天数", $"{x.LongestStreak?.Days ?? 0} 天", x.LongestStreak is { } s ? $"{s.Start:yyyy-MM-dd} ~ {s.End:MM-dd}" : "—"),
            new("最长单次时长", PlayTimeStats.Format(x.LongestSession?.Duration ?? default), At(x.LongestSession)),
            new("最长单日时长", PlayTimeStats.Format(x.LongestDay?.Duration ?? default), x.LongestDay is { } d ? $"{d.Date:yyyy-MM-dd}" : "—"),
            new("上次启动", PlayTimeStats.Format(x.Last?.Duration ?? default), At(x.Last)),
        ];
        UpdateBars();
        UpdateHeat();

        static string At(PlaySession? session) => session is null ? "—" : $"{session.Start.LocalDateTime:yyyy-MM-dd HH:mm}";
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private void UpdateBars()
    {
        var buckets = PlayTimeStats.Group(_byDay, Range, Today);
        var axis = PlayTimeStats.AxisHours(buckets.Select(x => x.Duration));
        AxisTop = $"{axis} 小时";
        AxisMiddle = $"{axis / 2.0:0.#}";
        BarsTotal = $"总计 {PlayTimeStats.Format(new TimeSpan(buckets.Sum(x => x.Duration.Ticks)))}";
        Bars =
        [
            .. buckets.Select(x => new PlayBar(
                Range == PlayRange.Months12 ? $"{x.Start.Month} 月" : $"{x.Start.Month}/{x.Start.Day}",
                $"{Describe(x)}：{Played(x.Duration)}",
                x.Duration == TimeSpan.Zero ? 0 : Math.Max(3, ChartHeight * x.Duration.TotalHours / axis))),
        ];

        string Describe(PlayBucket x) => Range switch
        {
            PlayRange.Days15 => $"{x.Start:M 月 d 日 ddd}",
            PlayRange.Weeks12 => $"{x.Start:M 月 d 日} – {x.End:M 月 d 日}",
            _ => $"{x.Start:yyyy 年 M 月}",
        };
    }

    private void UpdateHeat()
    {
        var today = Today;
        var start = today.AddDays(-(int)today.DayOfWeek - 7 * (HeatWeeks - 1));
        Heat =
        [
            .. Enumerable.Range(0, today.DayNumber - start.DayNumber + 1).Select(i =>
            {
                var date = start.AddDays(i);
                var time = _byDay.GetValueOrDefault(date);
                var level = time == TimeSpan.Zero ? 0 : Math.Min(4, 1 + (int)time.TotalHours);
                return new HeatDay(date, level, $"{date:yyyy 年 M 月 d 日}：{Played(time)}");
            }),
        ];
    }

    private static string Played(TimeSpan time) => time == TimeSpan.Zero ? "没有玩" : PlayTimeStats.Format(time);
}
