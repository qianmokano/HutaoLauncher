using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Events;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;

namespace HutaoLauncher.ViewModels;

/// <param name="IsUrgent">快要结束，需要突出显示。</param>
public sealed record EventRow(string Name, string Detail, string Remaining, string Tip, double Percent, bool IsStarted, bool IsUrgent)
{
    public bool IsNotUrgent => !IsUrgent;
}

/// <summary>启动页的祈愿和活动倒计时，跟随选中的客户端。</summary>
public sealed partial class EventViewModel(GameEventClient client, MiyousheService miyoushe) : ObservableObject
{
    /// <summary>剩余时间少于它时突出显示。</summary>
    private static readonly TimeSpan UrgentTime = TimeSpan.FromDays(3);

    private GameEventList? _list;
    private string? _server;

    [ObservableProperty]
    public partial IReadOnlyList<EventRow> Wishes { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<EventRow> Events { get; private set; } = [];

    public bool HasAny => HasWishes || HasEvents;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAny))]
    public partial bool HasWishes { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAny))]
    public partial bool HasEvents { get; private set; }

    /// <summary>先显示缓存，过期时再联网更新。</summary>
    public async Task RefreshAsync()
    {
        var game = App.ViewModel.SelectedGame;
        if (!App.ViewModel.ShowEvents || game is null)
        {
            _server = null;
            _list = null;
            Tick();
            return;
        }
        var server = await Task.Run(() => ServerOf(game.Region));
        _server = server;
        _list = await Task.Run(() => client.Load(server));
        Tick();
        var list = await Task.Run(() => client.GetAsync(server, DateTimeOffset.Now));
        // 查询期间切换过客户端或关闭了显示
        if (_server != server)
            return;
        _list = list;
        Tick();
    }

    /// <summary>国际服各区的时间不同，按登录的角色判断，没有登录时按亚服。</summary>
    private string ServerOf(GameRegion region)
    {
        if (region == GameRegion.China)
            return "cn_gf01";
        if (region == GameRegion.Bilibili)
            return "cn_qd01";
        try
        {
            return miyoushe.LoadRoles().Where(x => x.IsGlobal).MaxBy(x => x.Level)?.Region ?? "os_asia";
        }
        catch (System.Data.Common.DbException)
        {
            return "os_asia";
        }
    }

    /// <summary>重新计算剩余时间，页面打开时每分钟调用。</summary>
    public void Tick()
    {
        var now = DateTimeOffset.Now;
        var events = (_list?.Events ?? []).Where(x => x.End > now).ToList();
        Wishes = Rows(events.Where(x => x.IsWish), now);
        Events = Rows(events.Where(x => !x.IsWish), now);
        HasWishes = Wishes.Count > 0;
        HasEvents = Events.Count > 0;
    }

    /// <summary>进行中的按结束时间排列，还没有开始的放在后面。</summary>
    private static List<EventRow> Rows(IEnumerable<GameEvent> events, DateTimeOffset now)
        => [.. events.OrderBy(x => x.Start > now).ThenBy(x => x.Start > now ? x.Start : x.End).Select(x => new EventRow(x.Name, x.Detail,
            x.Start > now ? $"{Describe(x.Start - now)}后开始" : $"剩余 {Describe(x.End - now)}",
            (x.Detail.Length > 0 ? $"{x.Name} · {x.Detail}\n" : $"{x.Name}\n") + $"{x.Start.LocalDateTime:yyyy/MM/dd HH:mm} - {x.End.LocalDateTime:yyyy/MM/dd HH:mm}（本机时间）", x.PercentAt(now),
            x.Start <= now, x.Start <= now && x.End - now < UrgentTime))];

    private static string Describe(TimeSpan x) => x.TotalDays >= 1 ? x.Hours > 0 ? $"{x.Days} 天 {x.Hours} 小时" : $"{x.Days} 天"
        : x.TotalMinutes < 1 ? "不到 1 分钟" : PlayTimeStats.Format(x);
}
