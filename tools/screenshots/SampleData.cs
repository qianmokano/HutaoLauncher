using System.Text.Json;
using HutaoLauncher.Core.Achievements;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;

namespace HutaoLauncher;

internal static class SampleData
{
    private const string Uid = "100000000";

    internal static void Create()
    {
        var today = new DateTimeOffset(DateTime.Today);
        var random = new Random(899);
        App.PlayTime.Import(Sessions(today, random), "sample");
        App.Achievements.Import(Uid, Achievements(today, random));
        App.GachaRecords.Save(Enumerable.Range(0, 49).Select(i => new GachaItem(
            Uid, 10000 + i, 301, i == 0 ? "10000046" : "11301", i == 0 ? "胡桃" : "冷刃",
            i == 0 ? "角色" : "武器", i == 0 ? 5 : 3, today.AddDays(-2).ToString("yyyy-MM-dd HH:mm:ss"))));

        // 只填角色和便笺缓存，不创建登录凭据。
        var note = new DailyNote(136, 200, 64 * 480, 4, 4, true, 2, 3, 5, 5, [], 1250, 2400, 6000, null) { FetchedAt = DateTimeOffset.Now };
        using var connection = App.Database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO game_role (uid, aid, region, nickname, level) VALUES ($uid, 'demo', 'cn_gf01', '旅行者', 60);
            INSERT INTO kv (key, value) VALUES ('note:' || $uid, $note);
            """;
        command.Parameters.AddWithValue("$uid", Uid);
        command.Parameters.AddWithValue("$note", JsonSerializer.Serialize(note));
        command.ExecuteNonQuery();
    }

    private static IEnumerable<PlaySession> Sessions(DateTimeOffset today, Random random)
    {
        int[] recent = [76, 129, 45, 93, 157, 63, 108];
        for (var i = 0; i < 365; i++)
        {
            if (i >= recent.Length && random.Next(5) == 0)
                continue;
            var start = today.AddDays(-i).AddHours(i == 0 ? 9 : random.Next(15, 21)).AddMinutes(random.Next(48));
            var minutes = i < recent.Length ? recent[i] : random.Next(16, 180);
            yield return new PlaySession("hk4e_cn", 800 + i, start, start.AddMinutes(minutes));
        }
    }

    private static IEnumerable<AchievementRecord> Achievements(DateTimeOffset today, Random random)
    {
        foreach (var item in AchievementCatalog.Current.Goals.SelectMany(x => x.Items))
        {
            if (random.Next(100) >= 68)
                continue;
            var date = today.AddDays(-random.Next(60, 300));
            foreach (var stage in item.Stages)
            {
                yield return new AchievementRecord(stage.Id, stage.Target, AchievementStatus.RewardTaken, date.ToUnixTimeSeconds());
                date = date.AddDays(14);
            }
        }
    }
}
