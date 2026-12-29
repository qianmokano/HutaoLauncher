using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Controls;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;

namespace HutaoLauncher.ViewModels;

public sealed record Glance(string Value, string Unit, string Detail, double Percent)
{
    public static Glance Empty(string detail) => new("—", "", detail, StatTile.NoPercent);
}

/// <summary>启动页底部的概览。只读取本地数据，不联网。</summary>
public sealed partial class HomeViewModel(PlayTimeStore playTime, GachaStore gacha, MiyousheService miyoushe) : ObservableObject
{
    [ObservableProperty]
    public partial Glance Time { get; private set; } = Glance.Empty("");

    [ObservableProperty]
    public partial Glance Resin { get; private set; } = Glance.Empty("");

    [ObservableProperty]
    public partial Glance Wish { get; private set; } = Glance.Empty("");

    public async Task RefreshAsync()
    {
        Time = await LoadAsync(LoadTime);
        Resin = await LoadAsync(LoadResin);
        Wish = await LoadAsync(LoadWish);
    }

    private static Task<Glance> LoadAsync(Func<Glance> load) => Task.Run(() =>
    {
        try
        {
            return load();
        }
        catch (DbException)
        {
            // 具体原因在对应的页面显示
            return Glance.Empty("读取失败");
        }
    });

    private Glance LoadTime()
    {
        var summary = PlayTimeStats.Summarize(playTime.Load(), DateTimeOffset.Now);
        var (value, unit) = PlayTimeStats.Short(summary.Today);
        var week = PlayTimeStats.Short(summary.Last7Days);
        // 与近 30 天里最长的一天比较
        var longest = Math.Max(1, summary.Daily.Max(x => x.Duration.Ticks));
        return new Glance(value, unit, $"近 7 天 {week.Value} {week.Unit}", 100.0 * summary.Today.Ticks / longest);
    }

    private Glance LoadResin()
    {
        var roles = miyoushe.LoadRoles();
        if (roles.Count == 0)
            return Glance.Empty("登录后查看");
        // 多个角色时显示最近查询过的
        if (roles.Select(miyoushe.LoadNote).OfType<DailyNote>().MaxBy(x => x.FetchedAt) is not { } note)
            return Glance.Empty("打开便笺页查询");
        var now = DateTimeOffset.Now;
        var resin = note.ResinAt(now);
        return new Glance($"{resin}", $"/ {note.MaxResin}",
            resin >= note.MaxResin ? "已回满" : $"{NoteViewModel.Describe(note.ResinFullAt)}回满",
            100.0 * Math.Min(resin, note.MaxResin) / Math.Max(1, note.MaxResin));
    }

    private Glance LoadWish()
    {
        if (gacha.LoadUids().FirstOrDefault() is not { } uid)
            return Glance.Empty("同步后查看");
        const int pool = 301;
        var stats = GachaStats.Analyze(gacha.Load(uid)).FirstOrDefault(x => x.Pool == pool);
        var limit = GachaPools.HardPityOf(pool)!.Value;
        var pity = stats?.Pity ?? 0;
        return new Glance($"{pity}", $"/ {limit}", stats?.PityIsLowerBound == true ? "至少已垫抽数" : "已垫抽数", Math.Min(100, 100.0 * pity / limit));
    }
}
