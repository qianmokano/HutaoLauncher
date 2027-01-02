using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Achievements;
using HutaoLauncher.Core.Gacha;
using HutaoLauncher.Core.Miyoushe;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <summary>成就的一个阶段，每个阶段单独一行。</summary>
public sealed partial class AchievementRow(int goalId, Achievement achievement, AchievementStage stage) : ObservableObject
{
    public int GoalId => goalId;
    public Achievement Achievement => achievement;
    public AchievementStage Stage => stage;
    public string Title { get; } = achievement.Stages.Count == 1 ? achievement.Name : $"{achievement.Name}（{achievement.Stages.IndexOf(stage) + 1}/{achievement.Stages.Count}）";
    public string Text => stage.Text;
    public string Primogems => $"{stage.Primogems} 原石";

    private AchievementRecord? _record;

    public bool IsFinished => _record is { IsFinished: true };
    public bool? IsChecked => IsFinished;
    public string Detail => _record switch
    {
        { IsFinished: true, FinishedAt: { } time } => $"{time.LocalDateTime:yyyy/MM/dd}",
        { IsFinished: false, Current: > 0 } x => $"{x.Current} / {stage.Target}",
        _ => "",
    };

    public void Update(AchievementRecord? record)
    {
        if (record == _record)
            return;
        _record = record;
        Reset();
    }

    /// <summary>点击勾选框时它会先自行改变，没有保存成功时要恢复。</summary>
    public void Reset()
    {
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(Detail));
    }

    public bool Matches(string text) => achievement.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || stage.Text.Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>列表项默认用它作为朗读的名称。</summary>
    public override string ToString() => Title;
}

/// <param name="id">null 表示全部。</param>
public sealed partial class AchievementGoalItem(int? id, string name) : ObservableObject
{
    public int? Id => id;
    public string Name => name;

    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    [ObservableProperty]
    public partial double Percent { get; private set; }

    public void Update(int finished, int total)
    {
        Progress = $"{finished} / {total}";
        // 没有全部完成时不显示成 100%
        Percent = total == 0 ? 0 : Math.Floor(100.0 * finished / total);
    }

    /// <summary>还没有读取当前账号的记录。</summary>
    public void Clear() => (Progress, Percent) = ("", 0);

    public override string ToString() => Progress.Length == 0 ? Name : $"{Name}，{Progress}";
}

public sealed partial class AchievementViewModel(AchievementStore store, GachaStore gacha, MiyousheService miyoushe) : PageViewModel
{
    private readonly List<AchievementRow> _rows = [.. AchievementCatalog.Current.Goals.SelectMany(g => g.Items.SelectMany(x => x.Stages.Select(s => new AchievementRow(g.Id, x, s))))];

    public string VersionText => $"成就列表对应 {AchievementCatalog.Current.Version} 版本";

    [ObservableProperty]
    public partial IReadOnlyList<RecordOwner> Owners { get; private set; } = [];

    [ObservableProperty]
    public partial RecordOwner? Owner { get; private set; }

    /// <summary>每次进入页面都会新建，所以单独记住上次查看的账号，否则可能改到另一个账号。</summary>
    private static string? _lastUid;

    /// <summary><see cref="_rows"/> 现在是哪个账号的记录，还没有读取成功时为 null。</summary>
    private string? _loadedUid;

    /// <summary>显示的记录属于当前账号，可以修改。</summary>
    private bool IsLoaded => Owner is { } owner && owner.Uid == _loadedUid;

    public IReadOnlyList<AchievementGoalItem> Goals { get; } = [new(null, "全部"), .. AchievementCatalog.Current.Goals.Select(x => new AchievementGoalItem(x.Id, x.Name))];

    [ObservableProperty]
    public partial AchievementGoalItem? Goal { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial bool OnlyUnfinished { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AchievementRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial string SummaryText { get; private set; } = "";

    public Task OpenAsync() => RunAsync(async () =>
    {
        var (owners, saved) = await Task.Run(() =>
        {
            var roles = miyoushe.LoadRoles();
            var saved = store.LoadUids();
            var others = saved.Union(gacha.LoadUids()).Where(x => roles.All(r => r.Uid != x));
            return (roles.Select(x => new RecordOwner(x.Uid, x)).Concat(others.Select(x => new RecordOwner(x, null))).ToList(), saved);
        });
        // 没有登录也可以使用，先存在没有 UID 的一份里
        if (owners.Count == 0)
            owners.Add(new RecordOwner("", null));
        var uid = Owner?.Uid ?? _lastUid;
        // 先清空：替换列表会清掉下拉框的选择
        Owner = null;
        Owners = owners;
        Owner = owners.Find(x => x.Uid == uid) ?? owners.Find(x => saved.Contains(x.Uid)) ?? owners[0];
        if (!IsLoaded)
            ClearData();
        Goal ??= Goals[0];
        await LoadAsync();
        Filter();
    });

    public Task SelectAsync(RecordOwner owner) => owner == Owner ? Task.CompletedTask : RunAsync(async () =>
    {
        Owner = owner;
        ClearData();
        await LoadAsync();
        Filter();
    });

    /// <summary>在读取新账号之前撤下旧账号的记录。所有账号共用这些行，读取失败时不能留下。</summary>
    private void ClearData()
    {
        _loadedUid = null;
        foreach (var row in _rows)
            row.Update(null);
        foreach (var goal in Goals)
            goal.Clear();
        SummaryText = "";
        Filter();
    }

    private async Task LoadAsync()
    {
        if (Owner is not { } owner)
            return;
        _lastUid = owner.Uid;
        var records = await Task.Run(() => store.Load(owner.Uid));
        _loadedUid = owner.Uid;
        foreach (var row in _rows)
            row.Update(records.GetValueOrDefault(row.Stage.Id));
        var goals = _rows.ToLookup(x => x.GoalId);
        foreach (var goal in Goals)
        {
            var rows = goal.Id is { } id ? goals[id].ToList() : _rows;
            goal.Update(rows.Count(x => x.IsFinished), rows.Count);
        }
        var unknown = records.Values.Count(x => x.IsFinished) - _rows.Count(x => x.IsFinished);
        SummaryText = $"已达成 {_rows.Count(x => x.IsFinished)} / {_rows.Count}，获得 {_rows.Where(x => x.IsFinished).Sum(x => x.Stage.Primogems):N0} 原石"
            + (unknown > 0 ? $"；另有 {unknown} 个不在列表里，导出时会保留" : "");
    }

    // ---- 筛选 ----
    partial void OnGoalChanged(AchievementGoalItem? value) => Filter();

    partial void OnSearchTextChanged(string value) => Filter();

    partial void OnOnlyUnfinishedChanged(bool value) => Filter();

    private void Filter()
    {
        // 还不知道是否达成，不能显示成未达成
        if (!IsLoaded)
        {
            Rows = [];
            IsEmpty = false;
            return;
        }
        var text = SearchText.Trim();
        Rows = [.. _rows.Where(x => (Goal?.Id is not { } id || x.GoalId == id) && (!OnlyUnfinished || !x.IsFinished) && (text.Length == 0 || x.Matches(text)))];
        IsEmpty = Rows.Count == 0;
    }

    // ---- 修改 ----
    /// <summary>不重新筛选，刚勾选的仍留在原处，点错了可以马上取消。</summary>
    public async Task MarkAsync(AchievementRow row, bool finished)
    {
        // 没有读取成功时，行里不是这个账号的记录，不能修改
        if (!IsBusy && IsLoaded && Owner is { } owner)
        {
            await RunAsync(async () =>
            {
                await Task.Run(() => store.Mark(owner.Uid, row.Achievement, row.Stage, finished, DateTimeOffset.Now));
                await LoadAsync();
            });
        }
        row.Reset();
    }

    public Task ImportAsync(string file) => Owner is not { } owner ? Task.CompletedTask : RunAsync(async () =>
    {
        var (count, added) = await Task.Run(async () =>
        {
            var records = Uiaf.Parse(await File.ReadAllTextAsync(file));
            return (records.Count, store.Import(owner.Uid, records));
        });
        await LoadAsync();
        Filter();
        Show($"读取 {count} 个成就，新达成 {added} 个，已保存到 {owner.DisplayName}。", InfoBarSeverity.Success);
    });

    public Task ExportAsync(string file) => Owner is not { } owner ? Task.CompletedTask : RunAsync(async () =>
    {
        await Task.Run(async () => await File.WriteAllTextAsync(file, Uiaf.Export(store.Load(owner.Uid).Values, App.ViewModel.AppVersion, DateTimeOffset.Now)));
        Show($"已导出到 {file}", InfoBarSeverity.Success);
    });
}
