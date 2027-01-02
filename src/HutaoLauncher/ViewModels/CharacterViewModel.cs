using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Characters;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Web;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <summary>角色列表中的一项。</summary>
public sealed partial class CharacterItem(Character x) : ObservableObject
{
    public Character Character => x;
    public ItemIcon Icon { get; } = new(x.Id, x.Icon);
    public string Name => x.Name;
    public string Level => $"Lv.{x.Level}";
    public string Constellation => $"{x.Constellation} 命";

    /// <summary>已经加入养成。</summary>
    [ObservableProperty]
    public partial bool HasPlan { get; set; }

    /// <summary>屏幕阅读器用它朗读列表中的一项。</summary>
    public override string ToString() => $"{x.Name}，{x.Level} 级，{x.Constellation} 命{(HasPlan ? "，已加入养成" : "")}";
}

public sealed record RelicItem(ItemIcon Icon, string Name, string Level, string Main, IReadOnlyList<CharacterStat> Subs);

public sealed record CharacterDetail(ItemIcon Icon, string Name, string Summary, ItemIcon WeaponIcon, string WeaponName, string WeaponLevel, string WeaponStats,
    IReadOnlyList<NoteTile> Skills, IReadOnlyList<CharacterStat> Stats, IReadOnlyList<RelicItem> Relics, string Sets)
{
    public static CharacterDetail Empty { get; } = new(new(0, ""), "", "", new(0, ""), "", "", "", [], [], [], "");

    public bool HasRelics => Relics.Count > 0;

    public IEnumerable<ItemIcon> Icons => [Icon, WeaponIcon, .. Relics.Select(x => x.Icon)];

    public static CharacterDetail From(CharacterItem item)
    {
        var x = item.Character;
        var element = CharacterViewModel.ElementNameOf(x.Element);
        return new CharacterDetail(item.Icon, x.Name,
            // 旁边有按钮，固定分成两行
            $"{x.Rarity} 星 · {element}\n" + string.Join(" · ", new[] { $"Lv.{x.Level}", $"{x.Constellation} 命", x.Fetter > 0 ? $"好感 {x.Fetter}" : "" }.Where(s => s.Length > 0)),
            new ItemIcon(x.Weapon?.Id ?? 0, x.Weapon?.Icon ?? ""), x.Weapon?.Name ?? "没有武器信息",
            x.Weapon is { } weapon ? $"Lv.{weapon.Level} · 精炼 {weapon.Refinement}" : "",
            string.Join("  ", (x.Weapon?.Stats ?? []).Select(s => $"{s.Name} {s.Value}")),
            [.. x.Skills.Select(s => new NoteTile(s.Name, $"{s.Level}", "级", ""))],
            x.Stats,
            [.. x.Relics.Select(r => new RelicItem(new ItemIcon(r.Id, r.Icon), $"{r.PositionName} · {r.Name}", $"+{r.Level}", r.Main is { } main ? $"{main.Name} {main.Value}" : "", r.Subs))],
            string.Join("  ", x.Sets.Select(s => $"{s.Name} {s.Count} 件套")));
    }
}

public sealed partial class CharacterViewModel : PageViewModel
{
    private readonly MiyousheService _miyoushe;
    private readonly CharacterService _service;
    private readonly GachaIcons _icons;

    public CharacterViewModel(MiyousheService miyoushe, CharacterService service, CultivationViewModel cultivation, GachaIcons icons)
    {
        (_miyoushe, _service, Cultivation, _icons) = (miyoushe, service, cultivation, icons);
        cultivation.PlansChanged += MarkPlans;
    }

    /// <summary>养成部分，单独显示提示和忙碌状态。</summary>
    public CultivationViewModel Cultivation { get; }

    /// <summary>0 是角色，1 是养成。</summary>
    [ObservableProperty]
    public partial int Tab { get; private set; }

    public async Task SelectTabAsync(int tab)
    {
        if (tab == Tab)
            return;
        Tab = tab;
        await ActivateTabAsync();
    }

    /// <summary>下次打开页面时要选中的账号。</summary>
    private string? _nextUid;

    /// <summary>在打开页面之前调用，直接显示这个账号的养成。</summary>
    public void ShowCultivation(GameRole role) => (Tab, _nextUid) = (1, role.Uid);

    /// <summary>只更新正在看的部分，减少请求。</summary>
    private Task ActivateTabAsync() => Tab != 0 ? Cultivation.ActivateAsync() : IsOld ? RunAsync(SyncIfOldAsync) : Task.CompletedTask;

    public Task RefreshTabAsync() => Tab == 0 ? RefreshAsync() : Cultivation.RefreshAsync();

    private void MarkPlans()
    {
        foreach (var x in _all)
            x.HasPlan = Cultivation.HasPlan(x.Character.Id);
    }

    /// <summary>和战绩一样容易触发风控，这段时间内重复进入页面不再请求。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    private static readonly (string Id, string Name)[] ElementNames =
        [("Pyro", "火元素"), ("Hydro", "水元素"), ("Anemo", "风元素"), ("Electro", "雷元素"), ("Dendro", "草元素"), ("Cryo", "冰元素"), ("Geo", "岩元素")];

    /// <summary>不认识的元素显示原名。</summary>
    public static string ElementNameOf(string id) => ElementNames.FirstOrDefault(x => x.Id == id).Name ?? id;

    public IReadOnlyList<string> Elements { get; } = ["全部元素", .. ElementNames.Select(x => x.Name)];

    /// <summary><see cref="Elements"/> 中的序号，0 是全部。</summary>
    public int ElementIndex { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<GameRole> Roles { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRole))]
    public partial GameRole? Role { get; private set; }

    public bool HasRole => Role is not null;

    [ObservableProperty]
    public partial bool NeedsLogin { get; private set; }

    /// <summary>筛选前的全部角色。</summary>
    private IReadOnlyList<CharacterItem> _all = [];

    [ObservableProperty]
    public partial IReadOnlyList<CharacterItem> Characters { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial CharacterItem? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    /// <summary>当前筛选没有结果，或者还没有查询过。</summary>
    [ObservableProperty]
    public partial string EmptyText { get; private set; } = "";

    [ObservableProperty]
    public partial string UpdatedText { get; private set; } = "";

    [ObservableProperty]
    public partial CharacterDetail Detail { get; private set; } = CharacterDetail.Empty;

    // ---- 读取和查询 ----
    public async Task OpenAsync()
    {
        if (IsBusy)
        {
            // 上次的查询还没结束，期间账号可能变化了，也可能要显示另一个账号
            RunNext(() => OpenAsync(deferred: true));
            // 同一个账号的养成不用等
            if (Tab != 0 && (_nextUid is null || _nextUid == Role?.Uid))
                await Cultivation.ActivateAsync();
            return;
        }
        await OpenAsync(deferred: false);
    }

    /// <summary>当前账号的角色和目标已经读取成功。</summary>
    private bool _isLoaded;

    /// <param name="deferred">在另一项操作之后补做，账号没有变化时不用处理。</param>
    private async Task OpenAsync(bool deferred)
    {
        await RunAsync(() => LoadRolesAsync(deferred), keepMessage: true);
        // 读取失败时保留错误提示。之前留下的提示不影响更新
        if (_isLoaded)
            await ActivateTabAsync();
    }

    private async Task LoadRolesAsync(bool deferred)
    {
        var (previous, wasLoaded) = (Role, _isLoaded);
        _isLoaded = false;
        var uid = _nextUid ?? previous?.Uid;
        _nextUid = null;
        var roles = await Task.Run(_miyoushe.LoadRoles);
        if (deferred && wasLoaded && uid == previous?.Uid && roles.SequenceEqual(Roles))
        {
            _isLoaded = true;
            return;
        }
        // 先清空：替换列表会清掉下拉框的选择
        Role = null;
        Roles = roles;
        Role = roles.FirstOrDefault(x => x.Uid == uid) ?? roles.FirstOrDefault();
        // 离开页面期间出现的提示要留到回来后；换了账号或上次只是读取失败时不再适用
        if (Role != previous || !wasLoaded)
            ClearMessage();
        NeedsLogin = Role is null;
        await LoadAsync(previous);
    }

    public async Task SelectAsync(GameRole role)
    {
        if (role == Role)
            return;
        await RunAsync(async () =>
        {
            var previous = Role;
            Role = role;
            await LoadAsync(previous);
        });
        if (!HasMessage)
            await ActivateTabAsync();
    }

    private Task RefreshAsync() => RunAsync(() => SyncAsync(null));

    /// <summary>每个账号上次查询的时间。失败后也不自动反复查询，避免加重风控，用户可以手动刷新。</summary>
    private readonly Dictionary<string, DateTimeOffset> _attempts = [];

    private DateTimeOffset? _fetchedAt;

    /// <summary>显示上次的结果，不联网。</summary>
    private async Task LoadAsync(GameRole? previous)
    {
        _isLoaded = false;
        var role = Role;
        // 两部分共用账号选择，在第一次异步读取前撤下旧账号的角色和目标。
        if (role != previous)
            Apply(null);
        await Cultivation.SetRoleAsync(role);
        if (role is not null)
            Apply(await Task.Run(() => _service.Load(role)));
        _isLoaded = true;
    }

    /// <summary>需要自动查询。不需要时不能执行操作，否则会清掉还没处理的提示。</summary>
    private bool IsOld => Role is { } role && !(DateTimeOffset.Now - _fetchedAt < CacheTime) && DateTimeOffset.Now - _attempts.GetValueOrDefault(role.Uid) >= CacheTime;

    private async Task SyncIfOldAsync()
    {
        if (IsOld)
            await SyncAsync(null);
    }

    private async Task SyncAsync(CaptchaResult? captcha)
    {
        if (Role is not { } role)
            return;
        _attempts[role.Uid] = DateTimeOffset.Now;
        try
        {
            Apply(await Task.Run(() => _service.SyncAsync(role, captcha)));
        }
        catch (ApiException e)
        {
            CanVerify = MiyousheService.NeedsCaptcha(e);
            throw;
        }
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
    public Task VerifyAsync(Func<Captcha, Task<CaptchaResult?>> verify) => Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
    {
        try
        {
            var captcha = await Task.Run(() => _miyoushe.CreateRecordCaptchaAsync(role, RecordGroup.Character));
            if (await verify(captcha) is { } result)
            {
                await SyncAsync(result);
                return;
            }
            Show("没有完成验证，角色没有更新。", InfoBarSeverity.Warning);
            CanVerify = true;
        }
        catch (Exception e) when (e is ApiException or IOException)
        {
            CanVerify = true;
            throw;
        }
    });

    // ---- 显示 ----
    private void Apply(CharacterBox? box)
    {
        _all = [.. (box?.Characters ?? []).OrderByDescending(x => x.Level).ThenByDescending(x => x.Rarity).ThenByDescending(x => x.Constellation).ThenBy(x => x.Id)
            .Select(x => new CharacterItem(x))];
        _fetchedAt = box?.FetchedAt;
        MarkPlans();
        UpdatedText = box is null ? "" : $"更新于 {box.FetchedAt.LocalDateTime:MM/dd HH:mm}";
        Filter();
        var all = _all;
        _ = ItemIcon.LoadAsync(_icons, all.Select(x => x.Icon), () => _all == all);
    }

    public void SelectElement(int index)
    {
        if (index < 0 || index == ElementIndex)
            return;
        ElementIndex = index;
        Filter();
    }

    private void Filter()
    {
        var selected = Selected?.Character.Id;
        var element = ElementIndex == 0 ? null : ElementNames[ElementIndex - 1].Id;
        IReadOnlyList<CharacterItem> list = element is null ? _all : [.. _all.Where(x => x.Character.Element == element)];
        // 先清空：替换列表会清掉选择
        Selected = null;
        Characters = list;
        Selected = list.FirstOrDefault(x => x.Character.Id == selected) ?? list.FirstOrDefault();
        EmptyText = list.Count > 0 || Role is null ? "" : _all.Count > 0 ? "没有这个元素的角色" : "还没有角色数据";
    }

    partial void OnSelectedChanged(CharacterItem? value)
    {
        var detail = value is null ? CharacterDetail.Empty : CharacterDetail.From(value);
        Detail = detail;
        if (value is not null)
            _ = ItemIcon.LoadAsync(_icons, detail.Icons, () => Detail == detail);
    }
}
