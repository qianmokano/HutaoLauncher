using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Gacha;

/// <param name="HasOtherGames">文件里还有其他游戏或千星奇域的记录，没有读取。</param>
public sealed record UigfContent(IReadOnlyList<GachaItem> Items, bool HasOtherGames);

/// <summary>统一可交换抽卡记录标准 v4，见 https://uigf.org/zh/standards/uigf.html 。只处理原神（hk4e）。</summary>
public static class Uigf
{
    private const string Version = "v4.2";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new FlexibleStringConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private sealed record Document(Info? Info, [property: JsonPropertyName("hk4e")] List<Account>? Genshin)
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Others { get; set; }
    }

    private sealed record Info(string? ExportTimestamp, string? ExportApp, string? ExportAppVersion, string? Version);

    private sealed record Account(string? Uid, int Timezone, string? Lang, List<Entry>? List);

    private sealed record Entry(string? UigfGachaType, string? GachaType, string? ItemId, string? Count, string? Time,
        string? Name, string? ItemType, string? RankType, string? Id);

    /// <summary>读取并校验整个文件，有任何一条无效就拒绝，不会导入一半。</summary>
    public static UigfContent Parse(string json)
    {
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(json, Options);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("文件不是有效的 UIGF v4 格式。");
        }
        if (document?.Info?.Version?.StartsWith("v4.", StringComparison.Ordinal) != true)
            throw new InvalidDataException("只支持 UIGF v4 格式，请在原来的工具中重新导出为 v4。");

        var items = (document.Genshin ?? []).SelectMany(ToItems).ToList();
        var others = document.Others?.Values.Any(x => x.ValueKind == JsonValueKind.Array && x.GetArrayLength() > 0) == true;
        if (items.Count == 0)
            throw new InvalidDataException("文件里没有原神的抽卡记录。");
        return new UigfContent(items, others);
    }

    private static IEnumerable<GachaItem> ToItems(Account account)
    {
        var uid = account.Uid ?? "";
        if (uid.Length is < 9 or > 10 || !uid.All(char.IsAsciiDigit) || account.Timezone is < -12 or > 14)
            throw new InvalidDataException("文件中的账号信息无效。");
        var offset = GachaTime.ZoneOf(uid) - account.Timezone;
        foreach (var x in account.List ?? [])
        {
            if (!long.TryParse(x.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || !int.TryParse(x.GachaType, NumberStyles.None, CultureInfo.InvariantCulture, out var type)
                || !GachaPools.All.Contains(GachaPools.PoolOf(type))
                || !DateTime.TryParseExact(x.Time, GachaTime.Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                || (string.IsNullOrEmpty(x.ItemId) && string.IsNullOrEmpty(x.Name)))
                throw new InvalidDataException($"文件中有无效的记录（ID {x.Id}），没有导入。");
            _ = int.TryParse(x.RankType, NumberStyles.None, CultureInfo.InvariantCulture, out var rank);
            yield return new GachaItem(uid, id, type, x.ItemId ?? "", x.Name ?? "", x.ItemType ?? "", rank,
                time.AddHours(offset).ToString(GachaTime.Format, CultureInfo.InvariantCulture));
        }
    }

    /// <summary>检查补全后的记录，缺少名称或星级时统计会出错，不能导入。</summary>
    public static void EnsureComplete(IEnumerable<GachaItem> items)
    {
        if (items.Count(x => x.Name.Length == 0 || x.Rank is < 3 or > 5) is > 0 and var count)
            throw new InvalidDataException($"有 {count} 条记录缺少名称或星级，并且查不到对应的物品，没有导入。请检查网络后重试。");
    }

    /// <summary>导出一个账号的记录；标准要求每条都有物品 ID，缺少时拒绝导出。</summary>
    public static string Export(string uid, IReadOnlyCollection<GachaItem> items, string appVersion, DateTimeOffset now)
    {
        if (items.Count(x => x.ItemId.Length == 0) is > 0 and var count)
            throw new InvalidDataException($"有 {count} 条记录查不到物品 ID，没有导出。请检查网络后重试。");
        var list = items.OrderBy(x => x.Id).Select(x => new Entry(x.Pool.ToString(), x.GachaType.ToString(), x.ItemId, "1", x.Time,
            x.Name, x.ItemType, x.Rank.ToString(), x.Id.ToString())).ToList();
        return JsonSerializer.Serialize(new Document(
            new Info(now.ToUnixTimeSeconds().ToString(), "HutaoLauncher", appVersion, Version),
            [new Account(uid, GachaTime.ZoneOf(uid), "zh-cn", list)]), Options);
    }
}
