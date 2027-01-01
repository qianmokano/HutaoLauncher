using System.Text.Json;

namespace HutaoLauncher.Core.Achievements;

/// <param name="Id">游戏里的成就编号，同一个成就的每个阶段各有一个。</param>
/// <param name="Target">达成需要的进度。</param>
public sealed record AchievementStage(int Id, string Text, int Target, int Primogems);

/// <param name="Stages">从低到高，大多数成就只有一个阶段。</param>
/// <param name="Hidden">达成前在游戏里不显示。</param>
public sealed record Achievement(string Name, List<AchievementStage> Stages, bool Hidden = false);

/// <summary>成就的分类，例如“天地万象”。</summary>
public sealed record AchievementGoal(int Id, string Name, List<Achievement> Items);

/// <summary>内置的成就列表，由 tools/sync-achievements.py 生成。</summary>
/// <param name="Version">列表对应的游戏版本。</param>
public sealed record AchievementCatalog(string Version, List<AchievementGoal> Goals)
{
    private static readonly Lazy<AchievementCatalog> Lazy = new(() =>
    {
        using var stream = typeof(AchievementCatalog).Assembly.GetManifestResourceStream("achievements.json")!;
        return JsonSerializer.Deserialize<AchievementCatalog>(stream, JsonSerializerOptions.Web)!;
    });

    public static AchievementCatalog Current => Lazy.Value;
}
