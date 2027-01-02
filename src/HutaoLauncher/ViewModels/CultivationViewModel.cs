using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Cultivation;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Web;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <param name="From">当前等级和箭头；已达到目标时为空。</param>
public sealed record GoalStep(string From, string To, bool IsDone)
{
    public static GoalStep Of(int current, int target) => target > current ? new($"{current} →", $"{target}", false) : new("", $"{current}", true);
}

public sealed record GoalRow(string Label, IReadOnlyList<GoalStep> Steps);

/// <summary>养成列表中的一个角色。</summary>
public sealed class GoalItem(CultivationPlan plan, CultivationAvatar? avatar)
{
    public CultivationPlan Plan => plan;
    public ItemIcon Icon { get; } = new(plan.AvatarId, avatar?.Icon ?? "");
    public string Name => avatar?.Name ?? "未知角色";
    public bool IsEnabled => plan.Enabled;
    public double Opacity => plan.Enabled ? 1 : 0.5;
    public string ToggleGlyph => plan.Enabled ? "\uE7B3" : "\uED1A";
    public string ToggleText => plan.Enabled ? "暂不计入" : "重新计入";
    public string EditText => $"修改{Name}的目标";
    public string DeleteText => $"删除{Name}的目标";
    public string Status => avatar is not null && plan.IsDone(avatar) ? "已完成" : plan.Enabled ? "" : "暂不计入";

    public string Note => avatar is null ? "" : plan.IsWeaponChanged(avatar) ? "已更换武器，请重新设定武器目标"
        : avatar.Weapon is { IsPromoteUnknown: true } weapon && weapon.Id == plan.WeaponId && plan.WeaponLevel > weapon.Level ? "武器如果已经突破，会多算一次突破材料" : "";

    public bool HasNote => Note.Length > 0;

    public IReadOnlyList<GoalRow> Rows { get; } = avatar is null ? [] :
    [
        new("等级", [GoalStep.Of(avatar.Level, plan.Level)]),
        new("天赋", [.. avatar.Skills.Zip(plan.Skills).Select(x => GoalStep.Of(x.First.Level, x.Second))]),
        .. plan.WeaponId != 0 && avatar.Weapon is { } x && !plan.IsWeaponChanged(avatar) ? new[] { new GoalRow(x.Name, [GoalStep.Of(x.Level, plan.WeaponLevel)]) } : [],
    ];
}

/// <summary>一种材料，数量分成三段显示：说明、突出的数字和总数。</summary>
public sealed class MaterialItem(CultivationMaterial x, bool hasBag)
{
    private readonly bool _isEnough = hasBag && x.Lack <= 0;

    public ItemIcon Icon { get; } = new(x.Id, x.Icon);
    public string Name => x.Name;
    public string Prefix => _isEnough ? "已足够" : hasBag ? "缺 " : "共 ";
    public string Number => _isEnough ? "" : Format(hasBag ? x.Lack : x.Need);
    public string Suffix => _isEnough ? $" · 共 {Format(x.Need)}" : hasBag ? $" / 共 {Format(x.Need)}" : "";
    public bool HasProgress => hasBag && !_isEnough;
    public double Percent => x.Need > 0 ? 100.0 * (x.Need - x.Lack) / x.Need : 0;
    public string Description => $"{Name}：{Prefix}{Number}{Suffix}";

    /// <summary>摩拉动辄几百万，精确到个位没有意义。向上取整，避免显示的比实际缺的少。</summary>
    private static string Format(long value) => value >= 100_000 ? $"{(value + 9999) / 10000:N0} 万" : $"{value:N0}";
}

public sealed record MaterialBox(string Title, string Days, IReadOnlyList<ItemIcon> Avatars, IReadOnlyList<MaterialItem> Materials)
{
    public bool HasTitle => Title.Length > 0;
}

public sealed record MaterialSection(string Title, string Detail, IReadOnlyList<MaterialBox> Boxes);

/// <summary>“角色”页的养成部分。</summary>
public sealed partial class CultivationViewModel(CultivationService service, CultivationStore store, GachaIcons icons) : PageViewModel
{
    /// <summary>这段时间内重复打开不再读取练度，用户可以手动刷新。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    private GameRole? _role;
    private CultivationData? _data;
    private IReadOnlyList<CultivationPlan> _plans = [];

    /// <summary>目标增加或删除后触发。</summary>
    public event Action? PlansChanged;

    public bool HasPlan(int avatarId) => _plans.Any(x => x.AvatarId == avatarId);

    [ObservableProperty]
    public partial IReadOnlyList<GoalItem> Goals { get; private set; } = [];

    /// <summary>没有任何目标。</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool HasGoals { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<MaterialSection> Sections { get; private set; } = [];

    /// <summary>没有材料可以显示的原因。</summary>
    [ObservableProperty]
    public partial string MaterialsText { get; private set; } = "";

    [ObservableProperty]
    public partial string UpdatedText { get; private set; } = "";

    // ---- 读取和计算 ----
    /// <summary>正在进行的操作属于切换前的账号，它的结果不会使用。</summary>
    private bool _isBusyForOther;

    /// <summary>切换账号，只读取本地数据。</summary>
    public async Task SetRoleAsync(GameRole? role)
    {
        if (role != _role)
        {
            ClearMessage();
            _role = role;
            _isBusyForOther = IsBusy;
            _plans = [];
            _data = null;
            Apply();
        }
        if (role is not null)
            await ReloadAsync();
    }

    /// <summary>为一个账号执行操作。期间切换了账号时丢弃它的错误，不能显示在新账号下。</summary>
    private Task RunForAsync(GameRole role, Func<Task> action) => RunAsync(async () =>
    {
        try
        {
            await action();
        }
        catch (Exception e) when (role != _role && IsExpected(e))
        {
        }
    });

    /// <summary>每个账号上次自动读取的时间。失败后也不反复读取。</summary>
    private readonly Dictionary<string, DateTimeOffset> _attempts = [];

    /// <summary>打开养成时调用：练度过时了就重新读取，目标变化过就重新计算。</summary>
    public Task ActivateAsync()
    {
        if (_role is not { } role || _plans.Count == 0)
            return Task.CompletedTask;
        // 可能已经过了 4 点
        Apply();
        if (IsBusy)
        {
            // 等它结束后再查询现在的账号，否则会一直没有数据
            if (_isBusyForOther)
                RunNext(ActivateAsync);
            return Task.CompletedTask;
        }
        _isBusyForOther = false;
        // 不需要联网时不执行操作，否则会清掉还没处理的提示
        if (_data is { } data && !IsOld(data))
            return CultivationService.IsCurrent(data, _plans) && !data.IsResultOld ? Task.CompletedTask : RunForAsync(role, () => ComputeAsync(role, force: false));
        return DateTimeOffset.Now - _attempts.GetValueOrDefault(role.Uid) < CacheTime ? Task.CompletedTask : RunForAsync(role, () => SyncAsync(role));
    }

    private static bool IsOld(CultivationData data) => DateTimeOffset.Now - data.FetchedAt >= CacheTime;

    public Task RefreshAsync() => _role is not { } role ? Task.CompletedTask : RunForAsync(role, async () =>
    {
        // 切换账号时读取失败也能在这里重试。
        await ReloadAsync();
        if (_role == role)
            await SyncAsync(role);
    });

    private async Task SyncAsync(GameRole role)
    {
        _attempts[role.Uid] = DateTimeOffset.Now;
        var data = await CallAsync(role, () => service.SyncAsync(role));
        if (role != _role)
            return;
        _data = data;
        Apply();
        // 背包可能变化了，目标没有变化也要重新计算
        if (_plans.Count > 0)
            await ComputeAsync(role, force: true);
    }

    private async Task ComputeAsync(GameRole role, bool force)
    {
        if (role != _role || _data is not { } current)
            return;
        var plans = _plans;
        var data = await CallAsync(role, () => service.ComputeAsync(role, current, plans, force));
        if (role != _role)
            return;
        _data = data;
        Apply();
    }

    private async Task<T> CallAsync<T>(GameRole role, Func<Task<T>> action)
    {
        try
        {
            return await Task.Run(action);
        }
        catch (ApiException e)
        {
            // 已经切换账号时不能设置，否则会为新账号开启同步
            if (role == _role)
                CanEnableSync = CultivationService.NeedsSync(e);
            throw;
        }
    }

    // ---- 授权 ----
    /// <summary>当前提示是养成计算器没有开启数据同步。</summary>
    [ObservableProperty]
    public partial bool CanEnableSync { get; private set; }

    public override void ClearMessage()
    {
        base.ClearMessage();
        CanEnableSync = false;
    }

    public Task EnableSyncAsync() => _role is not { } role ? Task.CompletedTask : RunForAsync(role, async () =>
    {
        try
        {
            await Task.Run(() => service.EnableSyncAsync(role));
        }
        catch (ApiException)
        {
            if (role == _role)
                CanEnableSync = true;
            throw;
        }
        if (role == _role)
            await SyncAsync(role);
    });

    // ---- 目标 ----
    /// <summary>让用户设定一个角色的目标并保存。</summary>
    /// <param name="edit">显示对话框，参数是练度和现有的目标，取消时返回 null。</param>
    public Task EditAsync(int avatarId, Func<CultivationAvatar, CultivationPlan?, Task<CultivationPlan?>> edit) => _role is not { } role ? Task.CompletedTask : RunForAsync(role, async () =>
    {
        // 角色页的天赋等级包含命座的加成，要用养成计算器的
        var synced = false;
        if (_data is null || IsOld(_data) || _data.Avatars.All(x => x.Id != avatarId))
        {
            var data = await CallAsync(role, () => service.SyncAsync(role));
            if (role != _role)
                return;
            _data = data;
            Apply();
            synced = true;
        }
        if (_data.Avatars.FirstOrDefault(x => x.Id == avatarId) is not { } avatar)
        {
            Show("养成计算器里没有这个角色，可能还没有支持。", InfoBarSeverity.Warning);
            return;
        }
        if (await edit(avatar, _plans.FirstOrDefault(x => x.AvatarId == avatarId)) is { } plan)
        {
            if (role != _role)
                return;
            await Task.Run(() => store.Save(role.Uid, plan));
            await UpdateAsync(role, "目标已保存", force: synced);
            return;
        }
        // 刚重新读取过时，即使取消了修改，背包也可能变化了
        await ComputeAsync(role, force: synced);
    });

    /// <summary>目标保存后更新显示和材料。失败时说明目标已经保存，避免用户以为要重做。</summary>
    private async Task UpdateAsync(GameRole role, string done, bool force)
    {
        if (role != _role)
            return;
        try
        {
            await ReloadAsync();
            await ComputeAsync(role, force);
        }
        catch (Exception e) when (role == _role && IsExpected(e))
        {
            Show($"{done}，材料没有更新：{e.Message}", InfoBarSeverity.Warning);
        }
    }

    public Task ToggleAsync(CultivationPlan plan) => ChangeAsync(plan, "目标已保存", uid => store.Save(uid, plan with { Enabled = !plan.Enabled }));

    public Task DeleteAsync(CultivationPlan plan) => ChangeAsync(plan, "目标已删除", uid => store.Delete(uid, plan.AvatarId));

    private Task ChangeAsync(CultivationPlan plan, string done, Action<string> change)
    {
        // 旧按钮的事件可能在切换后才送达。两个账号的目标即使值相同也不是同一条记录。
        if (_role is not { } role || !_plans.Any(x => ReferenceEquals(x, plan)))
            return Task.CompletedTask;
        return RunForAsync(role, async () =>
        {
            await Task.Run(() => change(role.Uid));
            await UpdateAsync(role, done, force: false);
        });
    }

    // ---- 显示 ----
    private async Task ReloadAsync()
    {
        var role = _role;
        var (plans, data) = role is null ? ([], null) : await Task.Run(() => (store.Load(role.Uid), service.Load(role)));
        if (role != _role)
            return;
        _plans = plans;
        _data = data;
        Apply();
        PlansChanged?.Invoke();
    }

    private void Apply()
    {
        IsEmpty = _role is not null && _plans.Count == 0;
        HasGoals = _plans.Count > 0;
        UpdatedText = _data is null ? "" : $"更新于 {_data.UpdatedAt.LocalDateTime:MM/dd HH:mm}";
        Goals = [.. _plans.Select(x => new GoalItem(x, _data?.Avatars.FirstOrDefault(a => a.Id == x.AvatarId)))];
        // 目标改过但还没有重新计算时，不显示旧的数量
        var result = _data is not null && CultivationService.IsCurrent(_data, _plans) ? _data.Result : null;
        Sections = _role is null || result is null ? [] : ToSections(result, CultivationMaterials.DayOf(_role.Uid, DateTimeOffset.Now));
        MaterialsText = _data is null || result is null ? "还没有计算材料" : result.Materials.Count > 0 ? "" : CultivationService.WhyEmpty(_data, _plans) switch
        {
            EmptyMaterialsReason.AllDisabled => "目标都暂不计入，没有需要计算的材料",
            EmptyMaterialsReason.WeaponChanged => "没有需要的材料。有角色更换了武器，请重新设定武器目标",
            EmptyMaterialsReason.AvatarMissing => "没有需要的材料。养成计算器里没有其中的部分角色，无法计算",
            EmptyMaterialsReason.Done => "计入的目标都已经完成，没有需要的材料",
            _ => "没有需要的材料",
        };
        var (goals, sections) = (Goals, Sections);
        var boxes = sections.SelectMany(x => x.Boxes).ToList();
        _ = ItemIcon.LoadAsync(icons, goals.Select(x => x.Icon).Concat(boxes.SelectMany(x => x.Avatars)).Concat(boxes.SelectMany(x => x.Materials).Select(x => x.Icon)), () => Sections == sections && Goals == goals);
    }

    private IReadOnlyList<MaterialSection> ToSections(CultivationResult result, int day)
    {
        var groups = CultivationMaterials.Group(result, day);
        var sections = groups.Select(x => new MaterialSection(x.Kind switch
        {
            MaterialGroupKind.Today => "今天可刷", MaterialGroupKind.OtherDomains => "其他秘境", MaterialGroupKind.WeeklyBoss => "周本首领",
            MaterialGroupKind.Enemy => "敌人掉落", MaterialGroupKind.Enough => "已足够", _ => "其他",
        }, x.Kind switch
        {
            MaterialGroupKind.Today => $"{DayName(day)} · 凌晨 4 点更新", MaterialGroupKind.OtherDomains => "今天没有开放", _ => "",
        }, [.. x.Places.Select(p => new MaterialBox(p.Name, string.Join('、', p.Days.Select(DayName)),
            p.Name.Length == 0 ? [] : [.. p.AvatarIds.Select(id => _data?.Avatars.FirstOrDefault(a => a.Id == id)).OfType<CultivationAvatar>().Select(a => new ItemIcon(a.Id, a.Icon, a.Name))],
            [.. p.Materials.Select(m => new MaterialItem(m, result.HasBag))]))])).ToList();
        return sections;
    }

    private static string DayName(int day) => day is >= 1 and <= 7 ? $"周{"一二三四五六日"[day - 1]}" : "";
}
