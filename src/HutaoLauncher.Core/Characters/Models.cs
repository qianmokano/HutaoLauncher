namespace HutaoLauncher.Core.Characters;

/// <summary>一个账号上次查询到的全部角色。</summary>
public sealed record CharacterBox(DateTimeOffset FetchedAt, List<Character> Characters);

/// <param name="Element">英文元素名，例如 Pyro。</param>
/// <param name="Constellation">已激活的命座数。</param>
/// <param name="Skills">可以升级的天赋，不含固有天赋；等级和官方显示的一致，可能包含命座的加成。</param>
/// <param name="Stats">不为零的属性。</param>
public sealed record Character(int Id, string Name, string Icon, string Element, int Rarity, int Level, int Fetter, int Constellation,
    CharacterWeapon? Weapon, List<CharacterSkill> Skills, List<Relic> Relics, List<CharacterStat> Stats)
{
    /// <summary>已经生效的套装和件数，例如 4 件套只返回 4。</summary>
    public IEnumerable<(string Name, int Count)> Sets => Relics.GroupBy(x => x.SetName)
        .Select(x => (x.Key, Count: x.First().SetCounts.Where(count => count <= x.Count()).DefaultIfEmpty().Max())).Where(x => x.Count > 0);
}

/// <param name="Refinement">精炼等级。</param>
public sealed record CharacterWeapon(int Id, string Name, string Icon, int Rarity, int Level, int Refinement, List<CharacterStat> Stats);

public sealed record CharacterSkill(int Id, string Name, int Level);

/// <param name="Base">白值，和 <paramref name="Add"/> 一样，没有时为空。</param>
public sealed record CharacterStat(string Name, string Value, string Base = "", string Add = "");

/// <param name="SetCounts">套装效果需要的件数。</param>
public sealed record Relic(int Id, string Name, string Icon, int Position, string PositionName, int Rarity, int Level,
    string SetName, List<int> SetCounts, CharacterStat? Main, List<CharacterStat> Subs);
