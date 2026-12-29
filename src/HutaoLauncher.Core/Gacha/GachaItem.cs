namespace HutaoLauncher.Core.Gacha;

/// <param name="Time">服务器当地时间，格式见 <see cref="GachaTime.Format"/>。</param>
public sealed record GachaItem(string Uid, long Id, int GachaType, string ItemId, string Name, string ItemType, int Rank, string Time)
{
    /// <summary>计算保底时所属的卡池；两个角色活动祈愿（301、400）共用保底。</summary>
    public int Pool => GachaPools.PoolOf(GachaType);
}

public static class GachaPools
{
    public const int Beginner = 100;

    /// <summary>接口按这些类型查询，顺序也是显示顺序。</summary>
    public static readonly int[] All = [301, 302, 500, 200, Beginner];

    public static int PoolOf(int gachaType) => gachaType == 400 ? 301 : gachaType;

    /// <summary>多少抽必出五星；新手祈愿抽不满，没有意义，返回 null。</summary>
    public static int? HardPityOf(int pool) => pool switch
    {
        Beginner => null,
        302 => 80,
        _ => 90,
    };

    /// <summary>从第几抽起算出金偏晚。官方没有公布概率从哪一抽开始提高，这是玩家统计的经验值。</summary>
    public static int SoftPityOf(int pool) => pool == 302 ? 63 : 74;

    public static string NameOf(int pool) => pool switch
    {
        301 => "角色活动祈愿",
        302 => "武器活动祈愿",
        500 => "集录祈愿",
        200 => "常驻祈愿",
        Beginner => "新手祈愿",
        _ => throw new ArgumentOutOfRangeException(nameof(pool)),
    };
}

internal static class GachaTime
{
    public const string Format = "yyyy-MM-dd HH:mm:ss";

    /// <summary>UID 所在服务器的时区：美服 -5，欧服 +1，其余 +8。</summary>
    public static int ZoneOf(string uid) => (uid.Length > 9 ? uid[^9] : uid[0]) switch
    {
        '6' => -5,
        '7' => 1,
        _ => 8,
    };
}
