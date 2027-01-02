using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Web;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HutaoLauncher.ViewModels;

/// <param name="Uid">没有账号时保存的成就为空。</param>
/// <param name="Role">退出账号后只剩存档时为 null。</param>
public sealed record RecordOwner(string Uid, GameRole? Role)
{
    public string DisplayName => Role?.DisplayName ?? (Uid.Length == 0 ? "未指定账号" : Uid);

    /// <summary>列表项默认用它作为朗读的名称。</summary>
    public override string ToString() => DisplayName;
}

public sealed record RecordPeriod(BattleRecord Record, string Title, string Summary)
{
    /// <summary>列表项默认用它作为朗读的名称。</summary>
    public override string ToString() => Summary.Length == 0 ? Title : $"{Title}，{Summary}";
}

/// <summary>阵容或排行中的一个角色。</summary>
public sealed partial class RecordAvatar(int id, string? iconUrl, string? name, string text) : ObservableObject
{
    public string ItemId { get; } = $"{id}";
    public string? IconUrl => iconUrl;
    public string Text => text;

    /// <summary>旅行者不在物品对照表里。</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = id is 10000005 or 10000007 ? "旅行者" : name ?? "";

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }
}

public sealed record RecordRank(string Label, RecordAvatar Avatar);

public sealed record RecordRow(string Title, string Detail, IReadOnlyList<RecordAvatar> Avatars);

public sealed record RecordSection(string Title, string Detail, IReadOnlyList<RecordRow> Rows, IReadOnlyList<RecordRank> Ranks)
{
    public bool HasRanks => Ranks.Count > 0;
}

public sealed record RecordDetail(IReadOnlyList<NoteTile> Tiles, IReadOnlyList<RecordRank> Ranks, IReadOnlyList<RecordSection> Sections)
{
    public static RecordDetail Empty { get; } = new([], [], []);

    public IEnumerable<RecordAvatar> Avatars => Ranks.Select(x => x.Avatar).Concat(Sections.SelectMany(x => x.Rows).SelectMany(x => x.Avatars))
        .Concat(Sections.SelectMany(x => x.Ranks).Select(x => x.Avatar));
}

public sealed partial class RecordViewModel(MiyousheService miyoushe, BattleRecordStore store, BattleRecordService service, GachaIcons icons) : PageViewModel
{
    /// <summary>战绩接口容易触发风控，这段时间内重复进入页面不再请求。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    /// <summary>头像的显示大小，与 RecordPage 中的 Image 一致。</summary>
    private const int IconSize = 40;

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
    [NotifyPropertyChangedFor(nameof(CanChooseMode))]
    public partial BattleKind Kind { get; private set; }

    /// <summary>幽境危战显示联机的成绩，否则显示单人的。</summary>
    [ObservableProperty]
    public partial bool ShowCoop { get; set; }

    public bool CanChooseMode => Kind == BattleKind.Onslaught && Periods.Count > 0;

    /// <summary>选中的一期没有当前模式的成绩。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResult))]
    public partial string NoResultText { get; private set; } = "";

    public bool HasNoResult => NoResultText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseMode))]
    public partial IReadOnlyList<RecordPeriod> Periods { get; private set; } = [];

    [ObservableProperty]
    public partial RecordPeriod? Period { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial RecordDetail Detail { get; private set; } = RecordDetail.Empty;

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

    /// <summary>只读取存档，查询进行中也可以切换。</summary>
    public async Task SelectAsync(BattleKind kind)
    {
        if (kind == Kind)
            return;
        Kind = kind;
        try
        {
            await LoadAsync();
        }
        catch (System.Data.Common.DbException e)
        {
            Show(e.Message, InfoBarSeverity.Error);
        }
    }

    public Task RefreshAsync() => RunAsync(() => SyncAsync(null));

    /// <summary>每个角色上次查询的时间。失败后也不自动反复查询，避免加重风控，用户可以手动刷新。</summary>
    private readonly Dictionary<string, DateTimeOffset> _attempts = [];

    private async Task SyncIfOldAsync()
    {
        if (Owner?.Role is not { } role || DateTimeOffset.Now - _attempts.GetValueOrDefault(role.Uid) < CacheTime)
            return;
        _attempts[role.Uid] = DateTimeOffset.Now;
        if (!(DateTimeOffset.Now - await Task.Run(() => miyoushe.GetRecordSyncTime(role)) < CacheTime))
        {
            ClearMessage();
            await SyncAsync(null);
        }
    }

    private async Task SyncAsync(CaptchaResult? captcha)
    {
        if (Owner?.Role is not { } role)
            return;
        _attempts[role.Uid] = DateTimeOffset.Now;
        try
        {
            await Task.Run(() => service.SyncAsync(role, captcha));
            await App.Note.UpdateBattleRemindersAsync();
        }
        catch (ApiException e)
        {
            CanVerify = MiyousheService.NeedsCaptcha(e);
            throw;
        }
        finally
        {
            // 中途失败时，已取回的部分也已保存
            await LoadAsync();
        }
    }

    /// <summary>切换账号后撤下旧账号的战绩时，记住选中的一期。</summary>
    private int? _lastSchedule;

    /// <summary>在读取新账号之前撤下旧账号的战绩，读取失败时也不会留下。</summary>
    private void ClearData()
    {
        _lastSchedule = Period?.Record.ScheduleId ?? _lastSchedule;
        Period = null;
        Periods = [];
        IsEmpty = false;
    }

    private async Task LoadAsync()
    {
        _isLoaded = false;
        var (owner, kind) = (Owner, Kind);
        var periods = owner is null ? [] : await Task.Run(() => store.Load(owner.Uid, kind).Select(x => ToPeriod(x, owner.Uid)).ToList());
        // 读取期间切换过
        if (owner != Owner || kind != Kind)
            return;
        _isLoaded = true;
        var selected = Period?.Record.ScheduleId ?? _lastSchedule;
        Periods = periods;
        // 即使还是同一期，内容也可能更新了，所以先清空
        Period = null;
        Period = periods.FirstOrDefault(x => x.Record.ScheduleId == selected) ?? periods.FirstOrDefault();
        IsEmpty = owner is not null && periods.Count == 0;
    }

    // ---- 人机验证 ----
    /// <summary>当前提示是米游社要求验证。</summary>
    [ObservableProperty]
    public partial bool CanVerify { get; private set; }

    public override void ClearMessage()
    {
        base.ClearMessage();
        CanVerify = false;
    }

    /// <param name="verify">让用户完成验证，取消时返回 null。</param>
    public Task VerifyAsync(Func<Captcha, Task<CaptchaResult?>> verify) => Owner?.Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
    {
        try
        {
            var captcha = await Task.Run(() => miyoushe.CreateRecordCaptchaAsync(role, RecordGroup.Battle));
            if (await verify(captcha) is { } result)
            {
                await SyncAsync(result);
                return;
            }
            Show("没有完成验证，战绩没有更新。", InfoBarSeverity.Warning);
            CanVerify = true;
        }
        catch (Exception e) when (e is ApiException or IOException)
        {
            CanVerify = true;
            throw;
        }
    });

    // ---- 显示 ----
    partial void OnPeriodChanged(RecordPeriod? value) => ShowDetail();

    partial void OnShowCoopChanged(bool value) => ShowDetail();

    private async void ShowDetail()
    {
        var detail = Period?.Record switch
        {
            null => RecordDetail.Empty,
            { Kind: BattleKind.Abyss } x => ToDetail(x.Parse<AbyssRecord>()),
            { Kind: BattleKind.Theater } x => ToDetail(x.Parse<TheaterRecord>()),
            var x => ToDetail(x.Parse<OnslaughtRecord>(), ShowCoop),
        };
        Detail = detail;
        NoResultText = Period?.Record.Kind == BattleKind.Onslaught && detail == RecordDetail.Empty ? $"这一期没有{(ShowCoop ? "联机" : "单人")}成绩" : "";
        var pixels = (int)Math.Ceiling(IconSize * (App.Window.Content.XamlRoot?.RasterizationScale ?? 1));
        // 先显示文字，头像和名字陆续补上
        foreach (var group in detail.Avatars.GroupBy(x => x.ItemId))
        {
            var url = group.Select(x => x.IconUrl).FirstOrDefault(x => !string.IsNullOrEmpty(x));
            var needsName = group.Any(x => x.Name.Length == 0);
            var (file, name) = await Task.Run(async () =>
            {
                try
                {
                    return (await icons.GetAsync(group.Key, url), needsName ? await icons.GetNameAsync(group.Key) : null);
                }
                catch (System.Data.Common.DbException)
                {
                    return (null, null);
                }
            });
            if (Detail != detail)
                return;
            var image = file is null ? null : new BitmapImage(new Uri(file)) { DecodePixelWidth = pixels };
            foreach (var avatar in group)
            {
                avatar.Icon = image;
                if (avatar.Name.Length == 0)
                    avatar.Name = name ?? "";
            }
        }
    }

    private static RecordPeriod ToPeriod(BattleRecord x, string uid)
    {
        var zone = TimeSpan.FromHours(GachaTime.ZoneOf(uid));
        // 每期在凌晨 4 点结束，按前一天显示
        var title = $"{x.Start.ToOffset(zone):yyyy/MM/dd} - {x.End.ToOffset(zone).AddHours(-4):MM/dd}";
        return new RecordPeriod(x, title, x.Kind switch
        {
            BattleKind.Abyss => x.Parse<AbyssRecord>() is { } abyss ? $"{abyss.MaxFloor} · {abyss.TotalStar} 星" : "无法识别",
            BattleKind.Theater => x.Parse<TheaterRecord>()?.Stat is { } stat ? $"{DifficultyOf(stat.DifficultyId)} · 第 {stat.Rounds} 幕" : "无法识别",
            _ => x.Parse<OnslaughtRecord>() is { } onslaught ? SummaryOf(onslaught) : "无法识别",
        });
    }

    private static string DifficultyOf(int id) => id switch
    {
        1 => "轻简模式", 2 => "普通模式", 3 => "困难模式", 4 => "卓越模式", 5 => "月谕模式", _ => $"难度 {id}",
    };

    /// <summary>优先显示单人的成绩。</summary>
    private static string SummaryOf(OnslaughtRecord x)
        => x.Single?.Best is { } single ? $"{OnslaughtDifficultyOf(single.Difficulty)} · {single.Second} 秒"
        : x.Mp?.Best is { } mp ? $"联机 {OnslaughtDifficultyOf(mp.Difficulty)} · {mp.Second} 秒"
        : x.Mp is { HasData: true } ? "只有联机成绩" : "";

    private static string OnslaughtDifficultyOf(int id) => id switch
    {
        1 => "普通", 2 => "进阶", 3 => "困难", 4 => "险恶", 5 => "无畏", 6 => "绝境", _ => $"难度 {id}",
    };

    private static RecordDetail ToDetail(AbyssRecord? x)
    {
        if (x is null)
            return RecordDetail.Empty;
        var ranks = new (string Label, List<AbyssRank>? List)[]
        {
            ("最强一击", x.DamageRank), ("最多击破", x.DefeatRank), ("承受伤害", x.TakeDamageRank), ("元素战技", x.NormalSkillRank), ("元素爆发", x.EnergySkillRank),
        };
        return new RecordDetail(
            [
                new("最深抵达", x.MaxFloor ?? "—", "", ""),
                new("获得渊星", $"{x.TotalStar}", "星", ""),
                new("挑战次数", $"{x.TotalBattleTimes}", "次", $"胜利 {x.TotalWinTimes} 次"),
            ],
            [.. ranks.Where(r => r.List is { Count: > 0 }).Select(r => (r.Label, Top: r.List![0]))
                .Select(r => new RecordRank(r.Label, new RecordAvatar(r.Top.AvatarId, r.Top.AvatarIcon, null, $"{r.Top.Value}")))],
            [.. (x.Floors ?? []).OrderByDescending(f => f.Index).Select(f => new RecordSection($"第 {f.Index} 层", $"{f.Star} / {f.MaxStar} 星",
                [.. (f.Levels ?? []).SelectMany(l => (l.Battles ?? []).Select(b => new RecordRow($"第 {l.Index} 间 · {(b.Index == 1 ? "上半" : "下半")}", b.Index == 1 ? $"{l.Star} 星" : "",
                    [.. (b.Avatars ?? []).Select(a => new RecordAvatar(a.Id, a.Icon, null, $"Lv.{a.Level}"))])))], []))]);
    }

    private static RecordDetail ToDetail(TheaterRecord? x)
    {
        if (x?.Stat is not { } stat)
            return RecordDetail.Empty;
        var fight = x.Detail?.FightStatisic;
        var ranks = new (string Label, TheaterRank? Rank)[] { ("最高伤害", fight?.MaxDamageAvatar), ("最多击败", fight?.MaxDefeatAvatar), ("承受伤害", fight?.MaxTakeDamageAvatar) };
        var rounds = x.Detail?.RoundsData ?? [];
        return new RecordDetail(
            [
                new("难度", DifficultyOf(stat.DifficultyId), "", ""),
                new("最远抵达", $"{stat.Rounds}", "幕", ""),
                new("明星挑战星章", $"{stat.Medals}", "枚", ""),
                new("消耗幻剧之花", $"{stat.CoinNum}", "", ""),
                .. fight is { TotalUseTime: > 0 } ? new[] { new NoteTile("演出总时长", PlayTimeStats.Format(TimeSpan.FromSeconds(fight.TotalUseTime)), "", "") } : [],
            ],
            [.. ranks.Where(r => r.Rank is { AvatarId: > 0 }).Select(r => new RecordRank(r.Label, new RecordAvatar(r.Rank!.AvatarId, r.Rank.AvatarIcon, null, r.Rank.Value ?? "")))],
            rounds.Count == 0 ? [] :
            [
                new RecordSection("演出详情", "", [.. rounds.Select(r => new RecordRow(r.IsTarot ? $"圣牌挑战 {r.TarotSerialNo}" : $"第 {r.RoundId} 幕", r.IsGetMedal ? "获得星章" : "",
                    [.. (r.Avatars ?? []).Select(a => new RecordAvatar(a.AvatarId, a.Image, a.Name, a.AvatarType switch { 2 => "试用", 3 => "助演", _ => $"Lv.{a.Level}" }))]))], []),
            ]);
    }

    private static RecordDetail ToDetail(OnslaughtRecord? x, bool coop)
    {
        if ((coop ? x?.Mp : x?.Single) is not { HasData: true } mode)
            return RecordDetail.Empty;
        return new RecordDetail(
            mode.Best is not { } best ? [] :
            [
                new("最高难度", OnslaughtDifficultyOf(best.Difficulty), "", ""),
                new("总用时", $"{best.Second}", "秒", ""),
            ],
            [],
            [.. (mode.Challenge ?? []).Select(c => new RecordSection(c.Name ?? "", $"用时 {c.Second} 秒",
                [new RecordRow("队伍", "", [.. (c.Teams ?? []).Select(a => new RecordAvatar(a.AvatarId, a.Image, a.Name, $"Lv.{a.Level}"))])],
                // 这里的图标是侧脸，不传入，使用队伍里同一个角色的头像
                [.. (c.BestAvatar ?? []).Where(d => d.Type is 1 or 2).Select(d => new RecordRank(d.Type == 1 ? "最强一击" : "最高总伤害",
                    new RecordAvatar(d.AvatarId, null, c.Teams?.FirstOrDefault(a => a.AvatarId == d.AvatarId)?.Name, $"{d.Dps:N0}")))]))]);
    }
}
