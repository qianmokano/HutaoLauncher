using System.Text.Json.Serialization;

namespace HutaoLauncher.Core.Cultivation;

/// <summary>养成计算器里的一个已有角色。天赋等级不含命座的加成。</summary>
/// <param name="Element">计算器使用的元素编号，旅行者换元素后会变化。</param>
/// <param name="Promote">已突破的次数。</param>
/// <param name="Skills">可以升级的天赋，依次是普通攻击、元素战技和元素爆发。</param>
public sealed record CultivationAvatar(int Id, string Name, string Icon, int Element, int Level, int MaxLevel, int Promote,
    List<CultivationSkill> Skills, CultivationWeapon? Weapon);

public sealed record CultivationSkill(int GroupId, string Name, int Level, int MaxLevel);

public sealed record CultivationWeapon(int Id, string Name, int Level, int MaxLevel)
{
    /// <summary>等级正好在突破的位置。计算器不区分武器是否已经突破，可能多算一次突破材料。</summary>
    public bool IsPromoteUnknown => Level < MaxLevel && Level is 20 or 40 or 50 or 60 or 70 or 80;
}

/// <summary>一个角色的养成目标。只保存目标，当前等级始终取自官方。</summary>
/// <param name="WeaponId">设定目标时装备的武器；为 0 时没有武器目标。</param>
/// <param name="Enabled">为 false 时不计入材料。</param>
public sealed record CultivationPlan(int AvatarId, int Level, int Attack, int Skill, int Burst, int WeaponId, int WeaponLevel, bool Enabled = true)
{
    /// <summary>与 <see cref="CultivationAvatar.Skills"/> 的顺序一致。</summary>
    public IReadOnlyList<int> Skills => [Attack, Skill, Burst];

    /// <summary>换了武器，原来的武器目标不再适用。</summary>
    public bool IsWeaponChanged(CultivationAvatar x) => WeaponId != 0 && x.Weapon?.Id != WeaponId;

    /// <summary>有没有还没达到、可以计算的目标。</summary>
    public bool HasRemaining(CultivationAvatar x) => x.Level < Math.Min(Level, x.MaxLevel)
        || x.Skills.Zip(Skills).Any(s => s.First.Level < Math.Min(s.Second, s.First.MaxLevel))
        || HasWeaponRemaining(x);

    internal bool HasWeaponRemaining(CultivationAvatar x) => x.Weapon is { } weapon && weapon.Id == WeaponId && weapon.Level < Math.Min(WeaponLevel, weapon.MaxLevel);

    public bool IsDone(CultivationAvatar x) => !IsWeaponChanged(x) && !HasRemaining(x);
}

public enum MaterialSource { Other, Domain, WeeklyBoss, Enemy }

/// <param name="Lack">扣除背包后还缺的数量；没有背包信息时等于 <paramref name="Need"/>。</param>
/// <param name="Place">秘境或敌人的名称，没有时为空。</param>
/// <param name="Days">秘境开放的日子，1 是周一，7 是周日。</param>
/// <param name="AvatarIds">需要它的角色。</param>
public sealed record CultivationMaterial(int Id, string Name, string Icon, int Rarity, long Need, long Lack, MaterialSource Source, string Place,
    List<int> Days, List<int> AvatarIds);

/// <param name="Key">计算时提交的内容，用来判断目标或练度之后有没有变化。</param>
/// <param name="HasBag">官方是否返回了背包里的数量。</param>
/// <param name="ComputedAt">旧版本保存的没有，与读取练度的时间相同。</param>
public sealed record CultivationResult(string Key, bool HasBag, List<CultivationMaterial> Materials, DateTimeOffset? ComputedAt = null);

/// <summary>上次查询到的练度和材料。</summary>
public sealed record CultivationData(DateTimeOffset FetchedAt, List<CultivationAvatar> Avatars, CultivationResult? Result)
{
    /// <summary>材料的计算时间，还没有计算过时是读取练度的时间。</summary>
    [JsonIgnore]
    public DateTimeOffset UpdatedAt => Result?.ComputedAt ?? FetchedAt;

    /// <summary>重新读取练度后还没有重新计算，背包里的数量可能已经变化。</summary>
    [JsonIgnore]
    public bool IsResultOld => UpdatedAt < FetchedAt;
}

/// <summary>没有材料的原因。</summary>
public enum EmptyMaterialsReason
{
    /// <summary>提交过目标，官方没有返回材料。</summary>
    None,
    /// <summary>计入的目标都已经完成。</summary>
    Done,
    /// <summary>没有计入的目标。</summary>
    AllDisabled,
    /// <summary>有武器目标因为更换武器而没有计算。</summary>
    WeaponChanged,
    /// <summary>养成计算器里没有目标中的角色。</summary>
    AvatarMissing,
}

public enum MaterialGroupKind { Today, OtherDomains, WeeklyBoss, Enemy, Other, Enough }

/// <summary>同一个秘境或首领的材料；不按地点分的只有一项，名称为空。</summary>
public sealed record MaterialPlace(string Name, List<int> Days, List<int> AvatarIds, List<CultivationMaterial> Materials);

public sealed record MaterialGroup(MaterialGroupKind Kind, List<MaterialPlace> Places);
