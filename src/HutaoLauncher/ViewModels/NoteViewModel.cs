using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Miyoushe;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

public sealed record NoteTile(string Label, string Value, string Detail);

public sealed partial class NoteViewModel(MiyousheService service) : PageViewModel
{
    /// <summary>便笺接口请求过多会触发风控，这段时间内重复进入页面不再请求。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, DailyNote> _notes = [];

    [ObservableProperty]
    public partial IReadOnlyList<GameRole> Roles { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRole), nameof(NeedsLogin))]
    public partial GameRole? Role { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsLogin))]
    private partial bool IsLoaded { get; set; }

    public bool HasRole => Role is not null;
    public bool NeedsLogin => IsLoaded && !HasRole;

    [ObservableProperty]
    public partial IReadOnlyList<NoteTile> Tiles { get; private set; } = [];

    [ObservableProperty]
    public partial string UpdatedText { get; private set; } = "";

    [ObservableProperty]
    public partial string SignText { get; private set; } = SignHint;

    [ObservableProperty]
    public partial bool CanSign { get; private set; } = true;

    private const string SignHint = "在米游社签到，领取每日奖励";

    public bool AutoSign
    {
        get => App.ViewModel.AutoSign;
        set => App.ViewModel.AutoSign = value;
    }

    // ---- 账号 ----
    public Task OpenAsync() => RunAsync(async () =>
    {
        await LoadRolesAsync(Role?.Uid);
        await LoadRoleAsync(force: false);
    });

    /// <summary>用户在列表中切换角色。</summary>
    public Task SelectAsync(GameRole role) => role == Role ? Task.CompletedTask : RunAsync(async () =>
    {
        Role = role;
        await LoadRoleAsync(force: false);
    });

    public Task RefreshAsync() => RunAsync(() => LoadRoleAsync(force: true));

    public Task LoginAsync(IProgress<(QrCode, QrState)> progress, CancellationToken ct) => RunAsync(async () =>
    {
        try
        {
            await Task.Run(() => service.LoginAsync(progress, ct), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await LoadRolesAsync(Role?.Uid);
        await LoadRoleAsync(force: true);
    });

    public Task LogoutAsync() => Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
    {
        await Task.Run(() => service.LogoutAsync(role.Aid));
        _notes.Clear();
        await LoadRolesAsync(null);
        await LoadRoleAsync(force: false);
    });

    private async Task LoadRolesAsync(string? uid)
    {
        var roles = await Task.Run(service.LoadRoles);
        // 先清空：替换列表会清掉下拉框的选择，角色没变时不会再次通知
        Role = null;
        Roles = roles;
        Role = Roles.FirstOrDefault(x => x.Uid == uid) ?? Roles.FirstOrDefault();
        IsLoaded = true;
    }

    private async Task LoadRoleAsync(bool force)
    {
        Tiles = [];
        UpdatedText = "";
        (SignText, CanSign) = (SignHint, true);
        if (Role is not { } role)
            return;

        // 签到状态和便笺是两个接口，一个失败时仍显示另一个
        Core.Web.ApiException? signError = null;
        try
        {
            if (await Task.Run(() => service.GetSignedAsync(role)) is { } signed)
                ShowSign(signed);
        }
        catch (Core.Web.ApiException e)
        {
            signError = e;
        }
        if (force || !_notes.TryGetValue(role.Uid, out var note) || DateTimeOffset.Now - note.FetchedAt > CacheTime)
            _notes[role.Uid] = note = await Task.Run(() => service.GetNoteAsync(role));
        Tiles = ToTiles(note);
        UpdatedText = $"更新于 {note.FetchedAt.LocalDateTime:HH:mm}";
        if (signError is not null)
            Show($"签到状态查询失败：{signError.Message}", InfoBarSeverity.Warning);
    }

    // ---- 签到 ----
    public Task SignAsync() => Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
        ShowSign(await Task.Run(() => service.SignAsync(role))));

    private void ShowSign(SignResult result)
    {
        SignText = Describe(result);
        CanSign = result.State is not (SignState.Signed or SignState.AlreadySigned);
        if (CanSign)
            Show(SignText, InfoBarSeverity.Warning);
    }

    private static string Describe(SignResult x) => x.State switch
    {
        SignState.NeedVerification => "官方要求人机验证，没有签到成功。请打开签到页手动完成。",
        SignState.NotBound => "请先打开签到页绑定角色。",
        _ => $"今天已签到，本月累计 {x.Days} 天" + (x.Reward is null ? "" : $"，获得 {x.Reward}"),
    };

    /// <summary>打开了自动签到时，每天首次启动为全部角色签到一次。失败时返回说明，不会再次尝试。</summary>
    public async Task<string?> AutoSignAsync()
    {
        if (!AutoSign)
            return null;
        var problems = new List<string>();
        try
        {
            var roles = await Task.Run(service.LoadRoles);
            if (roles.Count == 0 || !await Task.Run(() => service.TryBeginAutoSign(DateTimeOffset.Now)))
                return null;
            foreach (var role in roles)
            {
                try
                {
                    var result = await Task.Run(() => service.SignAsync(role));
                    if (result.State is SignState.NeedVerification or SignState.NotBound)
                        problems.Add($"{role.DisplayName}：{Describe(result)}");
                }
                catch (Core.Web.ApiException e)
                {
                    problems.Add($"{role.DisplayName}：{e.Message}");
                }
                await Task.Delay(1000);
            }
        }
        catch (System.Data.Common.DbException e)
        {
            problems.Add(e.Message);
        }
        return problems.Count == 0 ? null : $"自动签到没有完成，今天不会再自动尝试，可以在“便笺”页手动签到。\n{string.Join('\n', problems)}";
    }

    // ---- 便笺 ----
    private static List<NoteTile> ToTiles(DailyNote x)
    {
        var expeditions = x.Expeditions ?? [];
        var finished = expeditions.Count(e => e.Status == "Finished");
        return
        [
            new("原粹树脂", $"{x.CurrentResin} / {x.MaxResin}",
                x.CurrentResin >= x.MaxResin ? "已回满" : $"{At(x, x.ResinRecoveryTime)}回满"),
            new("每日委托", $"{x.FinishedTaskNum} / {x.TotalTaskNum}",
                x.IsExtraTaskRewardReceived ? "奖励已领取" : x.FinishedTaskNum >= x.TotalTaskNum ? "奖励还没有领取" : "还没有完成"),
            new("探索派遣", $"{x.CurrentExpeditionNum} / {x.MaxExpeditionNum}",
                expeditions.Count == 0 ? "没有派遣" : finished == expeditions.Count ? "全部完成"
                    : $"完成 {finished} 个，{At(x, expeditions.Max(e => e.RemainedTime))}全部完成"),
            new("洞天宝钱", $"{x.CurrentHomeCoin} / {x.MaxHomeCoin}",
                x.MaxHomeCoin == 0 ? "没有开启" : x.CurrentHomeCoin >= x.MaxHomeCoin ? "已存满" : $"{At(x, x.HomeCoinRecoveryTime)}存满"),
            new("周本减半", $"{x.RemainResinDiscountNum} / {x.ResinDiscountNumLimit}", "本周剩余次数"),
            new("参量质变仪", x.Transformer switch
            {
                { Obtained: false } or null => "没有获得",
                { RecoveryTime: { Reached: false } t } => t.Day > 0 ? $"还需 {t.Day} 天" : t.Hour > 0 ? $"还需 {t.Hour} 小时" : $"还需 {t.Minute} 分钟",
                _ => "可以使用",
            }, ""),
        ];
    }

    private static string At(DailyNote note, int seconds)
    {
        var time = note.FetchedAt.LocalDateTime.AddSeconds(seconds);
        var days = (time.Date - DateTime.Today).Days;
        return days switch { 0 => "今天", 1 => "明天", 2 => "后天", _ => $"{time:M 月 d 日}" } + $" {time:HH:mm} ";
    }
}
