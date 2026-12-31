using System.Text.Json;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Records;

public enum BattleKind { Abyss, Theater }

/// <summary>一期战绩。保存接口的原始内容，以后要显示更多数据时旧存档仍可使用。</summary>
public sealed record BattleRecord(BattleKind Kind, int ScheduleId, DateTimeOffset Start, DateTimeOffset End, string Json)
{
    /// <summary>内容无法识别时返回 null。</summary>
    public T? Parse<T>() where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(Json, MihoyoApi.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

// ---- 深境螺旋 ----
public sealed record AbyssRecord(int ScheduleId, long StartTime, long EndTime, int TotalBattleTimes, int TotalWinTimes, string? MaxFloor, int TotalStar,
    List<AbyssRank>? DamageRank, List<AbyssRank>? DefeatRank, List<AbyssRank>? TakeDamageRank, List<AbyssRank>? NormalSkillRank, List<AbyssRank>? EnergySkillRank,
    List<AbyssFloor>? Floors)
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
