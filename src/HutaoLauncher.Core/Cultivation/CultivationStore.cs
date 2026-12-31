using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Cultivation;

/// <summary>养成目标。退出账号后保留，重新登录后继续使用。</summary>
public sealed class CultivationStore(Database database)
{
    /// <summary>按添加的顺序。</summary>
    public List<CultivationPlan> Load(string uid)
    {
        using var connection = database.Open();
        return connection.Query("""
            SELECT avatar_id, level, attack, skill, burst, weapon_id, weapon_level, enabled
            FROM cultivation_plan WHERE uid = $uid ORDER BY created_ms, avatar_id
            """,
            x => new CultivationPlan(x.GetInt32(0), x.GetInt32(1), x.GetInt32(2), x.GetInt32(3), x.GetInt32(4), x.GetInt32(5), x.GetInt32(6), x.GetBoolean(7)),
            ("$uid", uid));
    }

    /// <summary>已有这个角色的目标时更新，位置不变。</summary>
    public void Save(string uid, CultivationPlan x)
    {
        using var connection = database.Open();
        connection.Execute("""
            INSERT INTO cultivation_plan (uid, avatar_id, level, attack, skill, burst, weapon_id, weapon_level, enabled, created_ms)
            VALUES ($uid, $avatar, $level, $attack, $skill, $burst, $weapon, $weaponLevel, $enabled, $now)
            ON CONFLICT (uid, avatar_id) DO UPDATE SET level = $level, attack = $attack, skill = $skill, burst = $burst,
                weapon_id = $weapon, weapon_level = $weaponLevel, enabled = $enabled
            """, ("$uid", uid), ("$avatar", x.AvatarId), ("$level", x.Level), ("$attack", x.Attack), ("$skill", x.Skill), ("$burst", x.Burst),
            ("$weapon", x.WeaponId), ("$weaponLevel", x.WeaponLevel), ("$enabled", x.Enabled), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    public void Delete(string uid, int avatarId)
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM cultivation_plan WHERE uid = $uid AND avatar_id = $avatar", ("$uid", uid), ("$avatar", avatarId));
    }
}
