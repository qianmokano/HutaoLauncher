using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;

namespace HutaoLauncher.ViewModels;

/// <param name="Name">秘境。</param>
/// <param name="Avatars">需要材料的角色。</param>
public sealed record TodayPlace(string Name, IReadOnlyList<ItemIcon> Avatars, IReadOnlyList<MaterialItem> Materials)
{
    public string Description => $"{string.Join('、', Materials.Select(x => x.Description))}，{string.Join(" · ", new[] { Name, string.Join('、', Avatars.Select(x => x.Name)) }.Where(x => x.Length > 0))}";

    public IEnumerable<ItemIcon> Icons => Avatars.Concat(Materials.Select(x => x.Icon));
}

/// <summary>一个账号今天可以刷的材料。</summary>
public sealed record TodayCard(GameRole Role, string Detail, IReadOnlyList<TodayPlace> Places)
{
    /// <summary>按钮朗读的名称。</summary>
    public string Description => $"今天可以刷：{string.Join("；", Places.Select(x => x.Description))}。打开养成";
}

/// <summary>启动页上养成目标今天可以刷的材料，跟随选中的客户端。只读取养成上次计算的结果，不联网。</summary>
public sealed partial class TodayMaterialViewModel(MiyousheService miyoushe, CultivationService service, CultivationStore store, GachaIcons icons) : ObservableObject
{
    private sealed record Source(GameRole Role, CultivationData Data, List<CultivationPlan> Plans);

    private List<Source> _sources = [];
    private List<int> _days = [];
    private GameRegion? _region;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAny))]
    public partial IReadOnlyList<TodayCard> Cards { get; private set; } = [];

    public bool HasAny => Cards.Count > 0;

    public async Task RefreshAsync()
    {
        var region = App.ViewModel.SelectedGame?.Region;
        _region = region;
        var sources = await Task.Run(() => Load(region));
        // 读取期间切换过客户端
        if (_region != region)
            return;
        _sources = sources;
        Apply();
    }

    /// <summary>过了凌晨 4 点就更新，页面打开时每分钟调用。</summary>
    public void Tick()
    {
        if (!Days().SequenceEqual(_days))
            Apply();
    }

    private List<int> Days() => [.. _sources.Select(x => CultivationMaterials.DayOf(x.Role.Uid, DateTimeOffset.Now))];

    private List<Source> Load(GameRegion? region)
    {
        try
        {
            return [.. from role in miyoushe.LoadRoles()
                       where region is null || RegionOf(role) == region
                       let plans = store.Load(role.Uid)
                       where plans.Count > 0
                       let data = service.Load(role)
                       where data is not null
                       select new Source(role, data, plans)];
        }
        catch (DbException)
        {
            // 具体原因在“角色”页显示
            return [];
        }
    }

    private static GameRegion RegionOf(GameRole role) => role.IsGlobal ? GameRegion.Global : role.Region == "cn_qd01" ? GameRegion.Bilibili : GameRegion.China;

    private void Apply()
    {
        _days = Days();
        var cards = _sources.Zip(_days).Select(x => (x.First, Places: CultivationMaterials.Today(x.First.Data, x.First.Plans, x.Second))).Where(x => x.Places.Count > 0).ToList();
        Cards = [.. cards.Select(x => ToCard(x.First, x.Places, cards.Count > 1))];
        // 图标在养成页算材料时已经下载过，这里只用缓存，启动页不为它联网
        foreach (var icon in Cards.SelectMany(x => x.Places).SelectMany(x => x.Icons))
            icon.LoadCached(icons);
    }

    private static TodayCard ToCard(Source x, List<MaterialPlace> places, bool showRole) => new(x.Role,
        // 数量是上次计算的，可能已经过时
        $"{(showRole ? $"{x.Role.DisplayName} · " : "")}更新于 {x.Data.UpdatedAt.LocalDateTime:MM/dd HH:mm}",
        [.. places.Select(p => new TodayPlace(p.Name,
            [.. x.Data.Avatars.Where(a => p.AvatarIds.Contains(a.Id)).Select(a => new ItemIcon(a.Id, a.Icon, a.Name))],
            [.. p.Materials.Select(m => new MaterialItem(m, x.Data.Result!.HasBag))]))]);
}
