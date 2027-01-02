using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Gacha;

/// <param name="Icon">头像地址，可能为空。</param>
public sealed record GachaMetaItem(string ItemId, string Name, string ItemType, int Rank, string Icon = "");

/// <summary>物品名称与 ID 的对照。</summary>
public sealed class GachaMetadata(IEnumerable<GachaMetaItem> items)
{
    private readonly Dictionary<string, GachaMetaItem> _byId = items.GroupBy(x => x.ItemId).ToDictionary(x => x.Key, x => x.First());
    private readonly Dictionary<string, GachaMetaItem> _byName = items.GroupBy(x => x.Name).ToDictionary(x => x.Key, x => x.First());

    /// <summary>补全缺少的 ID、名称、类型和星级。</summary>
    public GachaItem Complete(GachaItem item)
    {
        var meta = Find(item);
        return meta is null ? item : item with
        {
            ItemId = meta.ItemId,
            // 其他工具的导出可能是别的语言，统一成中文
            Name = meta.Name,
            ItemType = meta.ItemType,
            Rank = item.Rank > 0 ? item.Rank : meta.Rank,
        };
    }

    private GachaMetaItem? Find(GachaItem item) => item.ItemId.Length > 0 ? _byId.GetValueOrDefault(item.ItemId) : _byName.GetValueOrDefault(item.Name);

    internal bool Contains(GachaItem item) => Find(item) is not null;

    /// <summary>没有时返回 null。</summary>
    internal string? NameOf(string itemId) => _byId.GetValueOrDefault(itemId)?.Name;

    internal string IconOf(string itemId) => _byId.GetValueOrDefault(itemId)?.Icon ?? "";

    public List<GachaItem> Complete(IEnumerable<GachaItem> items) => [.. items.Select(Complete)];

    /// <summary>全部能对照上。内容完整但对照不上的，名称可能是别的语言，也不算。</summary>
    internal bool Covers(IEnumerable<GachaItem> items) => items.All(x => Contains(x) && IsComplete(Complete(x)));

    internal static bool IsComplete(GachaItem x) => x.ItemId.Length > 0 && x.Name.Length > 0 && x.Rank > 0;
}

public sealed class GachaStore(Database database)
{
    public List<string> LoadUids()
    {
        using var connection = database.Open();
        return connection.Query("SELECT uid FROM gacha_item GROUP BY uid ORDER BY MAX(id) DESC", x => x.GetString(0));
    }

    /// <summary>一个账号的全部记录，从旧到新。</summary>
    public List<GachaItem> Load(string uid)
    {
        using var connection = database.Open();
        return connection.Query("SELECT uid, id, gacha_type, item_id, name, item_type, rank, time FROM gacha_item WHERE uid = $uid ORDER BY id",
            x => new GachaItem(x.GetString(0), x.GetInt64(1), x.GetInt32(2), x.GetString(3), x.GetString(4), x.GetString(5), x.GetInt32(6), x.GetString(7)),
            ("$uid", uid));
    }

    private static string Cursor(string uid, int pool) => $"gacha.cursor.{uid}.{pool}";

    /// <summary>只信任完整同步的进度，导入和恢复的数据可能有缺口。</summary>
    internal long LastId(string uid, int pool)
    {
        using var connection = database.Open();
        return connection.Query("SELECT CAST(value AS INTEGER) FROM kv WHERE key = $key",
            x => x.GetInt64(0), ("$key", Cursor(uid, pool))).FirstOrDefault();
    }

    /// <summary>在一个事务里保存，返回新增数量。已有的记录只补上缺少的物品 ID，再按对照表把名称和类型统一成中文。</summary>
    public int Save(IEnumerable<GachaItem> items) => Save(items, null);

    internal int Save(IEnumerable<GachaItem> items, GachaItem? newest)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var added = 0;
        var uids = new HashSet<string>();
        foreach (var x in items)
        {
            uids.Add(x.Uid);
            added += connection.Execute("""
                INSERT OR IGNORE INTO gacha_item (uid, id, gacha_type, item_id, name, item_type, rank, time)
                VALUES ($uid, $id, $type, $item, $name, $kind, $rank, $time)
                """, ("$uid", x.Uid), ("$id", x.Id), ("$type", x.GachaType), ("$item", x.ItemId), ("$name", x.Name),
                ("$kind", x.ItemType), ("$rank", x.Rank), ("$time", x.Time));
            if (x.ItemId.Length > 0)
                connection.Execute("UPDATE gacha_item SET item_id = $item WHERE uid = $uid AND id = $id AND item_id = ''",
                    ("$item", x.ItemId), ("$uid", x.Uid), ("$id", x.Id));
        }
        // 对照表里没有的保留原来的名称，以后有了再改
        foreach (var uid in uids)
            connection.Execute("""
                UPDATE gacha_item SET name = m.name, item_type = m.item_type FROM gacha_meta AS m
                WHERE gacha_item.uid = $uid AND m.item_id = gacha_item.item_id AND (gacha_item.name <> m.name OR gacha_item.item_type <> m.item_type)
                """, ("$uid", uid));
        if (newest is not null)
            connection.Execute("""
                INSERT INTO kv (key, value) VALUES ($key, $id)
                ON CONFLICT(key) DO UPDATE SET value = $id WHERE CAST(value AS INTEGER) < $id
                """, ("$key", Cursor(newest.Uid, newest.Pool)), ("$id", newest.Id));
        transaction.Commit();
        return added;
    }

    internal GachaMetadata LoadMetadata()
    {
        using var connection = database.Open();
        return new GachaMetadata(connection.Query("SELECT item_id, name, item_type, rank, icon FROM gacha_meta",
            x => new GachaMetaItem(x.GetString(0), x.GetString(1), x.GetString(2), x.GetInt32(3), x.GetString(4))));
    }

    internal void SaveMetadata(IEnumerable<GachaMetaItem> items)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var x in items)
            connection.Execute("INSERT OR REPLACE INTO gacha_meta (item_id, name, item_type, rank, icon) VALUES ($id, $name, $type, $rank, $icon)",
                ("$id", x.ItemId), ("$name", x.Name), ("$type", x.ItemType), ("$rank", x.Rank), ("$icon", x.Icon));
        transaction.Commit();
    }
}
