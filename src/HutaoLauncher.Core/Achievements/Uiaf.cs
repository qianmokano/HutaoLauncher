using System.Text.Json;
using System.Text.Json.Serialization;

namespace HutaoLauncher.Core.Achievements;

/// <summary>统一可交换成就标准（https://uigf.org/zh/standards/uiaf.html ）。导入 v1.0 和 v1.1，导出 v1.1。文件里没有 UID。</summary>
public static class Uiaf
{
    private const string Version = "v1.1";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        WriteIndented = true,
    };

    private sealed record Document(Info? Info, List<Entry?>? List);

    private sealed record Info(string? ExportApp, string? ExportAppVersion, string? UiafVersion, long? ExportTimestamp = null);

    /// <param name="Status">v1.1 才加入；v1.0 只包含已达成的。</param>
    private sealed record Entry(int Id, int Current, int? Status, long Timestamp);

    /// <summary>读取并校验整个文件，有任何一条无效就拒绝，不会导入一半。</summary>
    public static List<AchievementRecord> Parse(string json)
    {
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(json, Options);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("文件不是有效的 UIAF 格式。");
        }
        if (document?.Info?.UiafVersion?.StartsWith("v1.", StringComparison.Ordinal) != true)
            throw new InvalidDataException("只支持 UIAF v1 格式的成就文件。");
        if (document.List is not { Count: > 0 } list)
            throw new InvalidDataException("文件里没有成就。");
        return [.. list.Select(x =>
        {
            var status = (AchievementStatus)(x?.Status ?? (int)AchievementStatus.Finished);
            if (x is not { Id: > 0, Current: >= 0 } || !Enum.IsDefined(status))
                throw new InvalidDataException($"文件中有无效的成就（ID {x?.Id}），没有导入。");
            return new AchievementRecord(x.Id, x.Current, status, x.Timestamp is > 0 and < AchievementRecord.UnknownTime ? x.Timestamp : AchievementRecord.UnknownTime);
        }).Where(x => x.Status != AchievementStatus.Invalid)];
    }

    public static string Export(IEnumerable<AchievementRecord> records, string appVersion, DateTimeOffset now)
        => JsonSerializer.Serialize(new Document(new Info("HutaoLauncher", appVersion, Version, now.ToUnixTimeSeconds()),
            [.. records.OrderBy(x => x.Id).Select(x => new Entry(x.Id, x.Current, (int)x.Status, x.Timestamp))]), Options);
}
