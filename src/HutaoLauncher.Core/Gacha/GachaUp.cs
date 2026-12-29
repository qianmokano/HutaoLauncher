namespace HutaoLauncher.Core.Gacha;

/// <summary>
/// 判断角色活动祈愿的五星是不是当期 UP。没抽中 UP 时只会得到常驻角色，所以只需要常驻名单。
/// 名单和时间取自 Scighost/Starward 的 GachaNoUp（MIT），以后有新角色加入常驻时在这里补充。
/// </summary>
internal static class GachaUp
{
    /// <summary>各角色不是 UP 的时间段，服务器当地时间；End 为 null 表示至今。</summary>
    private static readonly Dictionary<string, (string Start, string? End)[]> Standard = new()
    {
        ["10000003"] = [("2020-09-01 00:00:00", null)], // 琴
        ["10000016"] = [("2020-09-01 00:00:00", null)], // 迪卢克
        ["10000035"] = [("2020-09-01 00:00:00", null)], // 七七
        ["10000041"] = [("2020-09-01 00:00:00", null)], // 莫娜
        // 刻晴在 2021 年 2 月当过一次 UP
        ["10000042"] = [("2020-09-01 00:00:00", "2021-02-17 17:59:59"), ("2021-03-02 16:00:00", null)],
        ["10000069"] = [("2022-09-27 18:00:00", null)], // 提纳里
        ["10000079"] = [("2023-04-11 18:00:00", null)], // 迪希雅
        ["10000109"] = [("2025-03-25 18:00:00", null)], // 梦见月瑞希
    };

    /// <summary>不是角色活动祈愿，或者缺少物品 ID 时返回 null。</summary>
    public static bool? IsUp(GachaItem item)
    {
        if (item.Pool != 301 || item.ItemId.Length == 0)
            return null;
        // 时间格式固定，可以直接按文本比较
        return !Standard.TryGetValue(item.ItemId, out var periods)
            || !periods.Any(x => string.CompareOrdinal(item.Time, x.Start) >= 0 && (x.End is null || string.CompareOrdinal(item.Time, x.End) <= 0));
    }
}
