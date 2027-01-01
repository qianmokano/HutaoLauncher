using System.Text.Json;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Records;

public enum BattleKind { Abyss, Theater, Onslaught }

/// <summary>一期战绩。保存接口的原始内容，以后要显示更多数据时旧存档仍可使用。</summary>
public sealed record BattleRecord(BattleKind Kind, int ScheduleId, DateTimeOffset Start, DateTimeOffset End, string Json)
{
    /// <summary>内容无法识别时返回 null。</summary>
    public T? Parse<T>() where T : class => Parse<T>(Json);

    private static T? Parse<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, MihoyoApi.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // 同一期的旧存档可能比新摘要更完整。危战单人、联机的详情分别判断，不能丢掉任何一种。
    internal static bool PreferBackup(string kind, string local, string backup, bool newer)
    {
        var before = Details(local);
        var after = Details(backup);
        return before == after ? newer : (before & after) == before;

        int Details(string json)
        {
            if (kind == "theater")
                return Parse<TheaterRecord>(json)?.HasDetailData == true ? 1 : 0;
            if (kind == "onslaught")
            {
                var record = Parse<OnslaughtRecord>(json);
                return (record?.Single?.Challenge is { Count: > 0 } ? 1 : 0) | (record?.Mp?.Challenge is { Count: > 0 } ? 2 : 0);
            }
            return Parse<AbyssRecord>(json)?.Floors is { Count: > 0 } ? 1 : 0;
        }
    }
}

// ---- 深境螺旋 ----
public sealed record AbyssRecord(int ScheduleId, long StartTime, long EndTime, int TotalBattleTimes, int TotalWinTimes, string? MaxFloor, int TotalStar,
    List<AbyssRank>? DamageRank, List<AbyssRank>? DefeatRank, List<AbyssRank>? TakeDamageRank, List<AbyssRank>? NormalSkillRank, List<AbyssRank>? EnergySkillRank,
    List<AbyssFloor>? Floors, bool IsUnlock = true)
{
    public bool HasData => TotalBattleTimes > 0;
}

public sealed record AbyssRank(int AvatarId, string? AvatarIcon, long Value, int Rarity);

public sealed record AbyssFloor(int Index, int Star, int MaxStar, List<AbyssLevel>? Levels);

public sealed record AbyssLevel(int Index, int Star, int MaxStar, List<AbyssBattle>? Battles);

/// <param name="Index">1 是上半，2 是下半。</param>
public sealed record AbyssBattle(int Index, long Timestamp, List<AbyssAvatar>? Avatars);

public sealed record AbyssAvatar(int Id, string? Icon, int Level, int Rarity);

// ---- 幻想真境剧诗 ----
public sealed record TheaterRecord(TheaterDetail? Detail, TheaterStat? Stat, TheaterSchedule? Schedule, bool HasData, bool HasDetailData);

public sealed record TheaterSchedule(int ScheduleId, long StartTime, long EndTime);

/// <param name="DifficultyId">从 1 开始：轻简、普通、困难、卓越、月谕。</param>
/// <param name="MaxRoundId">不包含圣牌挑战。</param>
/// <param name="GetMedalRoundList">每一幕是否获得星章，1 为获得。</param>
public sealed record TheaterStat(int DifficultyId, int MaxRoundId, List<int>? GetMedalRoundList, int MedalNum, int CoinNum, int AvatarBonusNum, int RentCnt, int TarotFinishedCnt)
{
    public int Rounds => MaxRoundId + TarotFinishedCnt;
    public int Medals => GetMedalRoundList?.Count(x => x == 1) ?? MedalNum;
}

public sealed record TheaterDetail(List<TheaterRound>? RoundsData, TheaterFight? FightStatisic);

public sealed record TheaterRound(List<TheaterAvatar>? Avatars, bool IsGetMedal, int RoundId, bool IsTarot, int TarotSerialNo);

/// <param name="AvatarType">1 是自己的角色，2 是试用，3 是助演。</param>
public sealed record TheaterAvatar(int AvatarId, int AvatarType, string? Name, string? Image, int Level, int Rarity);

public sealed record TheaterFight(TheaterRank? MaxDefeatAvatar, TheaterRank? MaxDamageAvatar, TheaterRank? MaxTakeDamageAvatar, int TotalUseTime);

public sealed record TheaterRank(int AvatarId, string? AvatarIcon, string? Value, int Rarity);

// ---- 幽境危战 ----
/// <param name="Mp">联机。</param>
public sealed record OnslaughtRecord(OnslaughtSchedule? Schedule, OnslaughtMode? Single, OnslaughtMode? Mp);

public sealed record OnslaughtSchedule(int ScheduleId, long StartTime, long EndTime, string? Name);

/// <param name="Best">有成绩时也可能为 null，尤其是联机。</param>
public sealed record OnslaughtMode(OnslaughtBest? Best, List<OnslaughtChallenge>? Challenge, bool HasData);

/// <param name="Difficulty">从 1 开始：普通、进阶、困难、险恶、无畏、绝境。</param>
public sealed record OnslaughtBest(int Difficulty, int Second);

/// <param name="Name">首领的名字。</param>
public sealed record OnslaughtChallenge(string? Name, int Second, List<OnslaughtAvatar>? Teams, List<OnslaughtDamage>? BestAvatar);

public sealed record OnslaughtAvatar(int AvatarId, string? Name, string? Image, int Level, int Rarity);

/// <param name="Dps">伤害数值，不是每秒伤害。</param>
/// <param name="Type">1 是最强一击，2 是最高总伤害。</param>
public sealed record OnslaughtDamage(int AvatarId, long Dps, int Type);
