using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Gacha;

/// <param name="HasOtherGames">文件里还有其他游戏或千星奇域的记录，没有读取。</param>
public sealed record UigfContent(IReadOnlyList<GachaItem> Items, bool HasOtherGames);

/// <summary>
/// 统一可交换抽卡记录标准，只处理原神。导出 v4（https://uigf.org/zh/standards/uigf.html ），
/// 导入还支持 v2 和 v3（https://uigf.org/zh/standards/uigf-legacy-v3.0.html ）。
/// </summary>
public static class Uigf
{
    private const string Version = "v4.2";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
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

    /// <summary>v2 和 v3：一个文件只有一个账号，账号信息在 info 里。</summary>
    private sealed record LegacyDocument(LegacyInfo? Info, List<Entry>? List);

    /// <param name="RegionTimeZone">v2.4 才加入；没有时按 UID 所在的服务器算。</param>
    private sealed record LegacyInfo(string? Uid, string? UigfVersion, int? RegionTimeZone);

    private sealed record Account(string? Uid, int Timezone, string? Lang, List<Entry>? List);

    private sealed record Entry(string? UigfGachaType, string? GachaType, string? ItemId, string? Count, string? Time,
        string? Name, string? ItemType, string? RankType, string? Id);

    /// <summary>读取并校验整个文件，有任何一条无效就拒绝，不会导入一半。</summary>
    public static UigfContent Parse(string json)
    {
        if (Read<LegacyDocument>(json) is { Info.UigfVersion: { } version } legacy)
            return ParseLegacy(legacy, version);
        var document = Read<Document>(json);
        if (document?.Info?.Version?.StartsWith("v4.", StringComparison.Ordinal) != true)
            throw Unsupported();

        var items = (document.Genshin ?? []).SelectMany(ToItems).ToList();
        var others = document.Others?.Values.Any(x => x.ValueKind == JsonValueKind.Array && x.GetArrayLength() > 0) == true;
        if (items.Count == 0)
            throw new InvalidDataException("文件里没有原神的抽卡记录。");
        return new UigfContent(items, others);
    }

    private static UigfContent ParseLegacy(LegacyDocument document, string version)
    {
        if (!version.StartsWith("v2.", StringComparison.Ordinal) && !version.StartsWith("v3.", StringComparison.Ordinal))
            throw Unsupported();
        var uid = document.Info!.Uid ?? "";
        var zone = document.Info.RegionTimeZone ?? (uid.Length > 0 ? GachaTime.ZoneOf(uid) : 0);
        var items = ToItems(new Account(uid, zone, null, document.List)).ToList();
        if (items.Count == 0)
            throw new InvalidDataException("文件里没有原神的抽卡记录。");
        return new UigfContent(items, HasOtherGames: false);
    }

    private static T? Read<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("文件不是有效的 UIGF 格式。");
        }
    }

    private static InvalidDataException Unsupported() => new("只支持 UIGF v2、v3 和 v4 格式的原神抽卡记录。");

    private static IEnumerable<GachaItem> ToItems(Account account)
    {
        if (account is null)
            throw new InvalidDataException("文件中的账号信息为空。");
        var uid = account.Uid ?? "";
        if (uid.Length is < 9 or > 10 || !uid.All(char.IsAsciiDigit) || account.Timezone is < -12 or > 14)
            throw new InvalidDataException("文件中的账号信息无效。");
        var offset = GachaTime.ZoneOf(uid) - account.Timezone;
        foreach (var x in account.List ?? [])
        {
            if (x is null)
                throw new InvalidDataException("文件中有空的祈愿记录。");
            if (!long.TryParse(x.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0
                || !int.TryParse(x.GachaType, NumberStyles.None, CultureInfo.InvariantCulture, out var type)
                || !GachaPools.All.Contains(GachaPools.PoolOf(type))
                || !DateTime.TryParseExact(x.Time, GachaTime.Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                || (ulong)(time.Ticks + offset * TimeSpan.TicksPerHour) > (ulong)DateTime.MaxValue.Ticks
                || (string.IsNullOrEmpty(x.ItemId) && string.IsNullOrEmpty(x.Name)))
                throw new InvalidDataException($"文件中有无效的记录（ID {x.Id}），没有导入。");
            _ = int.TryParse(x.RankType, NumberStyles.None, CultureInfo.InvariantCulture, out var rank);
            yield return new GachaItem(uid, id, type, x.ItemId ?? "", x.Name ?? "", x.ItemType ?? "", rank,
                time.AddHours(offset).ToString(GachaTime.Format, CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// 检查补全后的记录，缺少名称或星级时统计会出错，不能导入。
    /// 没有物品 ID 时只能按中文名称查，其他语言的以后也补不上，会让整个账号无法导出，同样不能导入；中文的先导入，同步或导出时再补。
    /// </summary>
    public static void EnsureComplete(IReadOnlyCollection<GachaItem> items)
    {
        var foreign = items.Where(x => x.ItemId.Length == 0 && x.Name.Length > 0 && !IsChinese(x.Name)).ToList();
        if (foreign.Count > 0)
            throw new InvalidDataException($"有 {foreign.Count} 条记录没有物品 ID，名称也不是中文（例如“{foreign[0].Name}”），无法确定是什么物品，没有导入。请在原来的工具里把语言改成简体中文，或导出带有物品 ID 的文件，然后再导入。");
        if (items.Count(x => x.Name.Length == 0 || x.Rank is < 3 or > 5) is > 0 and var count)
            throw new InvalidDataException($"有 {count} 条记录缺少名称或星级，并且查不到对应的物品，没有导入。请检查网络后重试。");
    }

    /// <summary>日文的假名不算。</summary>
    private static bool IsChinese(string name) => name.Any(x => x is >= '\u4E00' and <= '\u9FFF') && !name.Any(x => x is >= '\u3040' and <= '\u30FF');

    /// <summary>导出一个账号的记录；标准要求每条都有物品 ID，缺少时拒绝导出。</summary>
    public static string Export(string uid, IReadOnlyCollection<GachaItem> items, string appVersion, DateTimeOffset now)
    {
        var unknown = items.Where(x => x.ItemId.Length == 0).ToList();
        if (unknown.Count > 0)
            throw new InvalidDataException($"有 {unknown.Count} 条记录查不到物品 ID（例如“{unknown[0].Name}”），没有导出，记录仍保存在本机。"
                + "如果没有联网，请联网后重试；仍然查不到时，可以在“更多”里选择“全部更新”，或重新导入带有物品 ID 的 UIGF 文件来补全。");
        var list = items.OrderBy(x => x.Id).Select(x => new Entry(x.Pool.ToString(), x.GachaType.ToString(), x.ItemId, "1", x.Time,
            x.Name, x.ItemType, x.Rank.ToString(), x.Id.ToString())).ToList();
        return JsonSerializer.Serialize(new Document(
            new Info(now.ToUnixTimeSeconds().ToString(), "HutaoLauncher", appVersion, Version),
            [new Account(uid, GachaTime.ZoneOf(uid), "zh-cn", list)]), Options);
    }
}
