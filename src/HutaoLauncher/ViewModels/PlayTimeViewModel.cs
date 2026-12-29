using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.PlayTime;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <param name="Height">柱高，最长的一天占满图表。</param>
public sealed record PlayDayBar(string Text, double Height);

public sealed record PlaySessionRow(string Time, string Region, string Duration);

public sealed partial class PlayTimeViewModel(PlayTimeStore store) : PageViewModel
{
    public const double ChartHeight = 120;
    private const int RecentCount = 50;

    private static readonly GameRegion[] Regions = Enum.GetValues<GameRegion>();

    private List<PlaySession> _sessions = [];

    public IReadOnlyList<string> RegionNames { get; } = ["全部区服", .. Regions.Select(GameInstall.NameOf)];

    [ObservableProperty]
    public partial int RegionIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Today), nameof(Last7Days), nameof(Last30Days), nameof(Total), nameof(Bars), nameof(FirstDay), nameof(LastDay))]
    public partial PlaySummary Summary { get; private set; } = PlayTimeStats.Summarize([], DateTimeOffset.Now);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<PlaySessionRow> Recent { get; private set; } = [];

    public bool IsEmpty => Recent.Count == 0;
    public string Today => PlayTimeStats.Format(Summary.Today);
    public string Last7Days => PlayTimeStats.Format(Summary.Last7Days);
    public string Last30Days => PlayTimeStats.Format(Summary.Last30Days);
    public string Total => PlayTimeStats.Format(Summary.Total);
    public string FirstDay => $"{Summary.Daily[0].Date:M 月 d 日}";
    public string LastDay => "今天";

    public IReadOnlyList<PlayDayBar> Bars
    {
        get
        {
            var max = Math.Max(1, Summary.Daily.Max(x => x.Duration.Ticks));
            return [.. Summary.Daily.Select(x => new PlayDayBar(
                $"{x.Date:M 月 d 日}：{PlayTimeStats.Format(x.Duration)}",
                // 没有游戏的日期也留一条细线，方便看出位置
                Math.Max(2, ChartHeight * x.Duration.Ticks / max)))];
        }
    }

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
        Recent = [.. sessions.Take(RecentCount).Select(x => new PlaySessionRow(
            $"{x.Start.LocalDateTime:yyyy-MM-dd HH:mm} – {x.End.LocalDateTime:HH:mm}",
            GameInstall.NameOf(Regions.First(r => GameInstall.BizOf(r) == x.Biz)),
            PlayTimeStats.Format(x.Duration)))];
    }
}
