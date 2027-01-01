using System.Text.Json;
using HutaoLauncher.Core.Achievements;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Tests;

public sealed class AchievementTests : IDisposable
{
    private const string Uid = "100000001";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1798790000);

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly AchievementStore _store;

    public AchievementTests() => _store = new AchievementStore(new Database(Path.Combine(_dir, "data.db")));

    public void Dispose() => Directory.Delete(_dir, true);

    private static readonly Achievement Staged = new("寻宝者", [new(1, "100 个", 100, 5), new(2, "200 个", 200, 10), new(3, "400 个", 400, 20)]);

    private static string Document(string list, string version = "v1.1") => $$"""{"info":{"export_app":"x","uiaf_version":"{{version}}"},"list":[{{list}}]}""";

    private IEnumerable<int> Finished => _store.Load(Uid).Values.Where(x => x.IsFinished).Select(x => x.Id).Order();

    [Fact]
    public void Catalog_is_complete()
    {
        var goals = AchievementCatalog.Current.Goals;
        var stages = goals.SelectMany(x => x.Items).SelectMany(x => x.Stages).ToList();
        Assert.Matches(@"^\d+\.\d+$", AchievementCatalog.Current.Version);
        Assert.Equal("天地万象", goals[0].Name);
        Assert.True(stages.Count > 1900);
        Assert.Equal(stages.Count, stages.Select(x => x.Id).Distinct().Count());
        Assert.All(stages, x => Assert.True(x is { Id: > 0, Text.Length: > 0, Target: > 0, Primogems: > 0 }));
        Assert.All(goals.SelectMany(x => x.Items), x => Assert.Equal(x.Stages.OrderBy(s => s.Target).Select(s => s.Id), x.Stages.Select(s => s.Id)));
    }

    [Fact]
    public void Reads_both_versions_and_normalizes_time()
    {
        Assert.Equal([new AchievementRecord(80091, 1, AchievementStatus.Finished, 1700000000)], Uiaf.Parse(Document("""{"id":80091,"current":1,"timestamp":1700000000}""", "v1.0")));
        var records = Uiaf.Parse(Document("""{"id":1,"current":0,"status":3,"timestamp":0},{"id":2,"current":7,"status":1,"timestamp":253402271999},{"id":3,"current":0,"status":0,"timestamp":0}"""));
        Assert.Equal([1, 2], records.Select(x => x.Id));
        Assert.Equal((AchievementRecord.UnknownTime, null), (records[0].Timestamp, records[0].FinishedAt));
        Assert.False(records[1].IsFinished);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("x")]
    [InlineData("""{"info":{"uiaf_version":"v1.1"},"list":[]}""")]
    [InlineData("""{"info":{"uiaf_version":"v2.0"},"list":[{"id":1,"current":1,"status":2,"timestamp":1}]}""")]
    [InlineData("""{"info":{"version":"v4.0"},"hk4e":[]}""")]
    [InlineData("""{"info":{"uiaf_version":"v1.1"},"list":[{"id":1,"current":1,"status":2,"timestamp":1},{"id":0,"current":1,"status":2,"timestamp":1}]}""")]
    [InlineData("""{"info":{"uiaf_version":"v1.1"},"list":[{"id":1,"current":1,"status":9,"timestamp":1}]}""")]
    [InlineData("""{"info":{"uiaf_version":"v1.1"},"list":[null]}""")]
    public void Rejects_invalid_files(string json) => Assert.Throws<InvalidDataException>(() => Uiaf.Parse(json));

    [Fact]
    public void Older_import_keeps_progress_rewards_and_known_time()
    {
        _store.Import(Uid, [new(1, 80, AchievementStatus.Unfinished, 0), new(2, 100, AchievementStatus.RewardTaken, 123)]);
        Assert.Equal(0, _store.Import(Uid, [new(1, 30, AchievementStatus.Unfinished, 0), new(2, 90, AchievementStatus.Finished, 456)]));
        var saved = _store.Load(Uid);
        Assert.Equal(80, saved[1].Current);
        Assert.Equal(new AchievementRecord(2, 100, AchievementStatus.RewardTaken, 123), saved[2]);
    }

    [Fact]
    public void Import_never_loses_progress()
    {
        Assert.Equal(1, _store.Import(Uid, [new(1, 1, AchievementStatus.RewardTaken, 1700000000), new(2, 3, AchievementStatus.Unfinished, AchievementRecord.UnknownTime)]));
        Assert.Equal(1, _store.Import(Uid, [new(1, 0, AchievementStatus.Unfinished, AchievementRecord.UnknownTime), new(2, 9, AchievementStatus.Finished, 1700000001)]));
        // 不知道时间的不能覆盖已有的时间
        Assert.Equal(0, _store.Import(Uid, [new(1, 1, AchievementStatus.Finished, AchievementRecord.UnknownTime)]));
        Assert.Equal([1, 2], Finished);
        Assert.Equal(1700000000, _store.Load(Uid)[1].Timestamp);
        Assert.Empty(_store.Load("other"));
        Assert.Equal([Uid], _store.LoadUids());
    }

    [Fact]
    public void Marking_keeps_stages_consistent()
    {
        _store.Import(Uid, [new(1, 100, AchievementStatus.RewardTaken, 1700000000)]);
        _store.Mark(Uid, Staged, Staged.Stages[2], true, Now);
        var saved = _store.Load(Uid);
        Assert.Equal([1, 2, 3], Finished);
        Assert.Equal([1700000000, AchievementRecord.UnknownTime, Now.ToUnixTimeSeconds()], [saved[1].Timestamp, saved[2].Timestamp, saved[3].Timestamp]);
        _store.Mark(Uid, Staged, Staged.Stages[1], false, Now);
        Assert.Equal([1], Finished);
    }

    [Fact]
    public void Exported_file_can_be_imported_again()
    {
        // 包括成就列表里没有的
        AchievementRecord[] records = [new(1, 1, AchievementStatus.RewardTaken, 1700000000), new(99999999, 2, AchievementStatus.Unfinished, AchievementRecord.UnknownTime)];
        _store.Import(Uid, records);
        var json = Uiaf.Export(_store.Load(Uid).Values, "1.0.0", Now);
        Assert.Equal(records, Uiaf.Parse(json));
        // 标准要求这些是数字
        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Number, document.RootElement.GetProperty("info").GetProperty("export_timestamp").ValueKind);
        Assert.All(document.RootElement.GetProperty("list")[0].EnumerateObject(), x => Assert.Equal(JsonValueKind.Number, x.Value.ValueKind));
    }
}
