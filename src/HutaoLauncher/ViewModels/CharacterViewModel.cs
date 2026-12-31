using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Characters;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Web;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HutaoLauncher.ViewModels;

/// <summary>陆续加载的物品图标。</summary>
public sealed partial class ItemIcon(int id, string url) : ObservableObject
{
    public string ItemId { get; } = $"{id}";
    public string Url => url;

    [ObservableProperty]
    public partial ImageSource? Image { get; set; }
}

/// <summary>角色列表中的一项。</summary>
public sealed class CharacterItem(Character x)
{
    public Character Character => x;
    public ItemIcon Icon { get; } = new(x.Id, x.Icon);
    public string Name => x.Name;
    public string Level => $"Lv.{x.Level}";
    public string Constellation => $"{x.Constellation} 命";

    /// <summary>屏幕阅读器用它朗读列表中的一项。</summary>
    public override string ToString() => $"{x.Name}，{x.Level} 级，{x.Constellation} 命";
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
            string.Join(" · ", new[] { $"{x.Rarity} 星", element, $"Lv.{x.Level}", $"{x.Constellation} 命", x.Fetter > 0 ? $"好感 {x.Fetter}" : "" }.Where(s => s.Length > 0)),
            new ItemIcon(x.Weapon?.Id ?? 0, x.Weapon?.Icon ?? ""), x.Weapon?.Name ?? "没有武器信息",
            x.Weapon is { } weapon ? $"Lv.{weapon.Level} · 精炼 {weapon.Refinement}" : "",
            string.Join("  ", (x.Weapon?.Stats ?? []).Select(s => $"{s.Name} {s.Value}")),
            [.. x.Skills.Select(s => new NoteTile(s.Name, $"{s.Level}", "级", ""))],
            x.Stats,
            [.. x.Relics.Select(r => new RelicItem(new ItemIcon(r.Id, r.Icon), $"{r.PositionName} · {r.Name}", $"+{r.Level}", r.Main is { } main ? $"{main.Name} {main.Value}" : "", r.Subs))],
            string.Join("  ", x.Sets.Select(s => $"{s.Name} {s.Count} 件套")));
    }
}

public sealed partial class CharacterViewModel(MiyousheService miyoushe, CharacterService service, GachaIcons icons) : PageViewModel
{
    /// <summary>和战绩一样容易触发风控，这段时间内重复进入页面不再请求。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    /// <summary>图标的最大显示大小，与 CharacterPage 中的 Image 一致。</summary>
    private const int IconSize = 64;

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
    public Task OpenAsync() => RunAsync(async () =>
    {
        var uid = Role?.Uid;
        var roles = await Task.Run(miyoushe.LoadRoles);
        // 先清空：替换列表会清掉下拉框的选择
        Role = null;
        Roles = roles;
        Role = roles.FirstOrDefault(x => x.Uid == uid) ?? roles.FirstOrDefault();
        NeedsLogin = Role is null;
        await LoadAsync();
    });

    public Task SelectAsync(GameRole role) => role == Role ? Task.CompletedTask : RunAsync(async () =>
    {
        Role = role;
        await LoadAsync();
    });

    public Task RefreshAsync() => RunAsync(() => SyncAsync(null));

    /// <summary>每个账号上次自动查询的时间。失败后也不反复查询，避免加重风控，用户可以手动刷新。</summary>
    private readonly Dictionary<string, DateTimeOffset> _attempts = [];

    /// <summary>先显示上次的结果，过时了再查询。</summary>
    private async Task LoadAsync()
    {
        var role = Role;
        var box = role is null ? null : await Task.Run(() => service.Load(role));
        Apply(box);
        if (role is null || DateTimeOffset.Now - box?.FetchedAt < CacheTime || DateTimeOffset.Now - _attempts.GetValueOrDefault(role.Uid) < CacheTime)
            return;
        _attempts[role.Uid] = DateTimeOffset.Now;
        await SyncAsync(null);
    }

    private async Task SyncAsync(CaptchaResult? captcha)
    {
        if (Role is not { } role)
            return;
        try
        {
            Apply(await Task.Run(() => service.SyncAsync(role, captcha)));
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
            var captcha = await Task.Run(() => miyoushe.CreateRecordCaptchaAsync(role, RecordGroup.Character));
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
        UpdatedText = box is null ? "" : $"更新于 {box.FetchedAt.LocalDateTime:MM/dd HH:mm}";
        Filter();
        var all = _all;
        _ = LoadIconsAsync(all.Select(x => x.Icon), () => _all == all);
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
            _ = LoadIconsAsync(detail.Icons, () => Detail == detail);
    }

    /// <param name="isCurrent">返回 false 时不再继续，例如已经切换到别的角色。</param>
    private async Task LoadIconsAsync(IEnumerable<ItemIcon> items, Func<bool> isCurrent)
    {
        var pixels = (int)Math.Ceiling(IconSize * (App.Window.Content.XamlRoot?.RasterizationScale ?? 1));
        foreach (var item in items.Where(x => x.Url.Length > 0).ToList())
        {
            if (item.Image is not null)
                continue;
            var file = await Task.Run(async () =>
            {
                try
                {
                    return await icons.GetAsync(item.ItemId, item.Url);
                }
                catch (System.Data.Common.DbException)
                {
                    return null;
                }
            });
            if (!isCurrent())
                return;
            if (file is not null)
                item.Image ??= new BitmapImage(new Uri(file)) { DecodePixelWidth = pixels };
        }
    }
}
