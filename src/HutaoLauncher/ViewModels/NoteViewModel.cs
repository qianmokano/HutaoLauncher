using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Controls;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.PlayTime;
using HutaoLauncher.Core.Records;
using HutaoLauncher.Core.Reminders;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <param name="Percent">负数时不显示进度条。</param>
public sealed record NoteTile(string Label, string Value, string Unit, string Detail, double Percent = StatTile.NoPercent);

public sealed record ResinInfo(int Value, int Max, string Full, string Detail)
{
    public string ValueText => $"{Value}";
    public string MaxText => $"/ {Max}";
}

public sealed partial class NoteViewModel(MiyousheService service, ToastScheduler toasts) : PageViewModel
{
    /// <summary>便笺接口请求过多会触发风控，这段时间内重复进入页面不再请求。</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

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

    /// <summary>没有查询到便笺时为 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote), nameof(ResinPercent))]
    public partial ResinInfo? Resin { get; private set; }

    public bool HasNote => Resin is not null;
    /// <summary>圆环的上限固定为 100。如果上限也会变，先更新数值时会被旧的上限截断。</summary>
    public double ResinPercent => Resin is { Max: > 0 } x ? 100.0 * x.Value / x.Max : 0;

    [ObservableProperty]
    public partial string UpdatedText { get; private set; } = "";

    [ObservableProperty]
    public partial string SignText { get; private set; } = SignHint;

    [ObservableProperty]
    public partial string SignButtonText { get; private set; } = "签到";

    [ObservableProperty]
    public partial bool CanSign { get; private set; } = true;

    private const string SignHint = "领取每日签到奖励";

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

    /// <param name="login">让用户在网页里登录，取消时返回 null。</param>
    public Task LoginHoyolabAsync(Func<Task<Credentials?>> login) => RunAsync(async () =>
    {
        if (await login() is not { } credentials)
            return;
        await Task.Run(() => service.LoginHoyolabAsync(credentials));
        await LoadRolesAsync(Role?.Uid);
        await LoadRoleAsync(force: true);
    });

    public Task LogoutAsync() => Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
    {
        await App.ViewModel.LogoutAsync(role.Aid);
        ClearNote();
        await LoadRolesAsync(null);
        // 通知出错时也要继续加载其他角色，最后再显示
        string? problem = null;
        try
        {
            await UpdateRemindersAsync();
        }
        catch (Exception e) when (e is IOException or System.Data.Common.DbException)
        {
            problem = e.Message;
        }
        try
        {
            await LoadRoleAsync(force: false);
        }
        catch (Exception e) when (problem is not null && e is Core.Web.ApiException or IOException or System.Data.Common.DbException)
        {
            if (e.Message != problem)
                problem = $"{problem}\n{e.Message}";
        }
        if (problem is not null)
            Show(problem, InfoBarSeverity.Error);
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

    private void ClearNote()
    {
        Tiles = [];
        Resin = null;
        UpdatedText = "";
        (SignText, SignButtonText, CanSign) = (SignHint, "签到", true);
    }

    private async Task LoadRoleAsync(bool force)
    {
        ClearNote();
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
        var note = force ? null : await Task.Run(() => service.LoadNote(role));
        var now = DateTimeOffset.Now;
        // 系统时间往回校正过时也要重新查询
        if (note is null || now < note.FetchedAt || now - note.FetchedAt > CacheTime)
        {
            try
            {
                note = await Task.Run(() => service.GetNoteAsync(role));
            }
            catch (Core.Web.ApiException e) when (MiyousheService.NeedsCaptcha(e))
            {
                CanVerify = true;
                throw;
            }
        }
        ShowNote(note);
        if (signError is not null)
            Show($"签到状态查询失败：{signError.Message}", InfoBarSeverity.Warning);
        // 放在最后，通知出错时便笺仍能显示
        await UpdateRemindersAsync();
    }

    private void ShowNote(DailyNote note)
    {
        Resin = ToResin(note);
        Tiles = ToTiles(note);
        UpdatedText = $"更新于 {note.FetchedAt.LocalDateTime:HH:mm}";
    }

    // ---- 人机验证 ----
    /// <summary>当前提示是便笺要求验证。</summary>
    [ObservableProperty]
    public partial bool CanVerify { get; private set; }

    public override void ClearMessage()
    {
        base.ClearMessage();
        CanVerify = false;
    }

    /// <param name="verify">让用户完成验证，取消时返回 null。</param>
    public Task VerifyAsync(Func<Captcha, Task<CaptchaResult?>> verify) => Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
    {
        DailyNote note;
        try
        {
            var captcha = await Task.Run(() => service.CreateCaptchaAsync(role));
            if (await verify(captcha) is not { } result)
            {
                CanVerify = true;
                Show("没有完成验证，便笺没有更新。", InfoBarSeverity.Warning);
                return;
            }
            note = await Task.Run(() => service.GetNoteAsync(role, result));
        }
        catch (Exception e) when (e is Core.Web.ApiException or IOException)
        {
            CanVerify = true;
            throw;
        }
        ShowNote(note);
        await UpdateRemindersAsync();
    });

    // ---- 签到 ----
    /// <param name="verify">官方要求验证时让用户完成，取消时返回 null。</param>
    public Task SignAsync(Func<Captcha, Task<CaptchaResult?>> verify) => Role is not { } role ? Task.CompletedTask : RunAsync(async () =>
    {
        var signed = await Task.Run(() => service.SignAsync(role));
        if (signed is { State: SignState.NeedVerification, Captcha: { } captcha } && await verify(captcha) is { } result)
            signed = await Task.Run(() => service.SignAsync(role, result));
        ShowSign(signed);
    });

    private void ShowSign(SignResult result)
    {
        SignText = Describe(result);
        CanSign = result.State is not (SignState.Signed or SignState.AlreadySigned);
        SignButtonText = CanSign ? "签到" : "已签到";
        if (CanSign)
            Show(SignText, InfoBarSeverity.Warning);
    }

    private static string Describe(SignResult x) => x.State switch
    {
        SignState.NeedVerification => "官方要求人机验证，没有签到成功。可以在“便笺”页点“签到”完成验证，或打开签到页签到。",
        SignState.NotBound => "请先打开签到页绑定角色。",
        _ => $"今天已签到，本月累计 {x.Days} 天" + (x.Reward is null ? "" : $"，获得 {x.Reward}"),
    };

    /// <summary>为今天还没有处理过的角色签到，由 <see cref="MainViewModel"/> 定时调用。</summary>
    /// <returns>Problem 是当天不再尝试的失败，没有时为 null；WillRetry 表示有角色因为网络问题要稍后重试。</returns>
    public async Task<(string? Problem, bool WillRetry)> AutoSignAsync(CancellationToken ct)
    {
        var attempts = await Task.Run(() => service.AutoSignAsync(DateTimeOffset.Now, ct), ct);
        ct.ThrowIfCancellationRequested();
        var problems = attempts.Where(x => !x.WillRetry && x.Result?.State is not (SignState.Signed or SignState.AlreadySigned))
            .Select(x => $"{x.Role.DisplayName}：{x.Error?.Message ?? Describe(x.Result!)}").ToList();
        return (problems.Count == 0 ? null : $"自动签到没有完成，今天不会再自动尝试，可以在“便笺”页手动签到。\n{string.Join('\n', problems)}",
            attempts.Any(x => x.WillRetry));
    }

    // ---- 提醒 ----
    private const string ReminderHint = "由 Windows 发送通知，启动器不用一直开着";

    /// <summary>游戏退出后更新提醒的总时限，避免启动器迟迟不能退出。</summary>
    private static readonly TimeSpan ReminderRefreshTimeout = TimeSpan.FromSeconds(15);

    /// <summary>便笺更新和连续修改设置可能同时触发，依次执行才不会重复登记。</summary>
    private readonly SemaphoreSlim _reminderLock = new(1);

    [ObservableProperty]
    public partial string ReminderText { get; private set; } = ReminderHint;

    public bool RemindResin
    {
        get => App.ViewModel.RemindResin;
        set
        {
            if (App.ViewModel.RemindResin == value)
                return;
            App.ViewModel.RemindResin = value;
            OnPropertyChanged();
            ApplyReminderSettings();
        }
    }

    /// <summary>供 NumberBox 绑定，清空时会传入 NaN。</summary>
    public double ResinReminderAt
    {
        get => App.ViewModel.ResinReminderAt;
        set
        {
            var changed = !double.IsNaN(value) && (int)Math.Round(value) != App.ViewModel.ResinReminderAt;
            if (changed)
                App.ViewModel.ResinReminderAt = (int)Math.Round(value);
            OnPropertyChanged();
            if (changed)
                ApplyReminderSettings();
        }
    }

    public bool RemindExpedition
    {
        get => App.ViewModel.RemindExpedition;
        set
        {
            if (App.ViewModel.RemindExpedition == value)
                return;
            App.ViewModel.RemindExpedition = value;
            OnPropertyChanged();
            ApplyReminderSettings();
        }
    }

    public bool RemindHomeCoin
    {
        get => App.ViewModel.RemindHomeCoin;
        set
        {
            if (App.ViewModel.RemindHomeCoin == value)
                return;
            App.ViewModel.RemindHomeCoin = value;
            OnPropertyChanged();
            ApplyReminderSettings();
        }
    }

    public bool RemindTransformer
    {
        get => App.ViewModel.RemindTransformer;
        set
        {
            if (App.ViewModel.RemindTransformer == value)
                return;
            App.ViewModel.RemindTransformer = value;
            OnPropertyChanged();
            ApplyReminderSettings();
        }
    }

    public bool RemindBattle
    {
        get => App.ViewModel.RemindBattle;
        set
        {
            if (App.ViewModel.RemindBattle == value)
                return;
            App.ViewModel.RemindBattle = value;
            OnPropertyChanged();
            ApplyReminderSettings();
        }
    }

    private static ReminderOptions ReminderOptions => new(App.ViewModel.RemindResin, App.ViewModel.ResinReminderAt, App.ViewModel.RemindExpedition,
        App.ViewModel.RemindHomeCoin, App.ViewModel.RemindTransformer, App.ViewModel.RemindBattle);

    private async void ApplyReminderSettings()
    {
        try
        {
            await UpdateRemindersAsync(changed: true);
        }
        catch (Exception e) when (e is IOException or System.Data.Common.DbException)
        {
            Show(e.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>按本地保存的便笺和战绩重新登记全部提醒。</summary>
    /// <param name="changed">用户刚修改了设置。关闭全部提醒时也要清除已登记的。</param>
    private async Task UpdateRemindersAsync(bool changed = false)
    {
        await _reminderLock.WaitAsync();
        try
        {
            var options = ReminderOptions;
            if (!options.IsEnabled && !changed)
                return;
            var (reminders, blocked) = await Task.Run(() =>
            {
                var notes = new List<(GameRole, DailyNote)>();
                var battles = new List<(GameRole, BattleStatusList)>();
                foreach (var role in service.LoadRoles())
                {
                    if (service.LoadNote(role) is { } note)
                        notes.Add((role, note));
                    if (service.LoadBattleStatus(role) is { } status)
                        battles.Add((role, status));
                }
                var plan = ReminderPlan.Build(notes, options, DateTimeOffset.Now, battles);
                toasts.Replace(plan);
                return (plan, options.IsEnabled && toasts.IsBlocked());
            });
            ReminderText = !options.IsEnabled ? ReminderHint
                : blocked ? "Windows 通知已关闭，请在系统设置的“通知”中允许 HutaoLauncher"
                : reminders.Count > 0 ? $"下次提醒：{Describe(reminders[0].At)}{reminders[0].Title}"
                : "目前没有需要提醒的，下次更新便笺或战绩后重新计算";
        }
        finally
        {
            _reminderLock.Release();
        }
    }

    /// <summary>战绩更新后调用，没有打开战绩提醒时不处理。</summary>
    public async Task UpdateBattleRemindersAsync()
    {
        if (!App.ViewModel.RemindBattle)
            return;
        try
        {
            await UpdateRemindersAsync();
        }
        catch (Exception e) when (e is IOException or System.Data.Common.DbException)
        {
            App.Log(e);
        }
    }

    /// <summary>游戏里会消耗树脂、重新派遣，所以退出后查询一次便笺，再登记提醒。失败时保留原来的提醒。</summary>
    public async Task RefreshRemindersAsync()
    {
        if (!ReminderOptions.IsEnabled)
            return;
        try
        {
            using var timeout = new CancellationTokenSource(ReminderRefreshTimeout);
            foreach (var role in ReminderOptions.NeedsNote ? await Task.Run(service.LoadRoles) : [])
            {
                try
                {
                    await Task.Run(() => service.GetNoteAsync(role, timeout.Token));
                }
                catch (Core.Web.ApiException)
                {
                }
            }
            if (ReminderOptions.Battle)
                await Task.Run(() => App.Archive.RefreshAfterGameAsync(DateTimeOffset.Now, timeout.Token));
        }
        catch (Exception e) when (e is OperationCanceledException or System.Data.Common.DbException)
        {
        }
        try
        {
            await UpdateRemindersAsync();
        }
        catch (Exception e) when (e is IOException or System.Data.Common.DbException)
        {
            App.Log(e);
        }
    }

    // ---- 便笺 ----
    private static ResinInfo ToResin(DailyNote x)
    {
        var now = DateTimeOffset.Now;
        var resin = x.ResinAt(now);
        return resin >= x.MaxResin
            ? new ResinInfo(resin, x.MaxResin, "已回满", "每 8 分钟恢复 1 点")
            : new ResinInfo(resin, x.MaxResin, $"{Describe(x.ResinFullAt)}回满", $"还需 {PlayTimeStats.Format(x.ResinFullAt - now)} · 每 8 分钟恢复 1 点");
    }

    private static List<NoteTile> ToTiles(DailyNote x)
    {
        var expeditions = x.Expeditions ?? [];
        var finished = expeditions.Count(e => e.Status == "Finished");
        return
        [
            new("每日委托", $"{x.FinishedTaskNum}", $"/ {x.TotalTaskNum}",
                x.IsExtraTaskRewardReceived ? "奖励已领取" : x.FinishedTaskNum >= x.TotalTaskNum ? "奖励还没有领取" : "还没有完成",
                Percent(x.FinishedTaskNum, x.TotalTaskNum)),
            new("探索派遣", $"{finished}", $"/ {expeditions.Count} 完成",
                expeditions.Count == 0 ? "没有派遣" : finished == expeditions.Count ? "全部完成" : $"{At(expeditions.Max(e => e.RemainedTime))}全部完成",
                Percent(finished, expeditions.Count)),
            new("洞天宝钱", $"{x.CurrentHomeCoin}", $"/ {x.MaxHomeCoin}",
                x.MaxHomeCoin == 0 ? "没有开启" : x.CurrentHomeCoin >= x.MaxHomeCoin ? "已存满" : $"{At(x.HomeCoinRecoveryTime)}存满",
                Percent(x.CurrentHomeCoin, x.MaxHomeCoin)),
            new("周本减半", $"{x.RemainResinDiscountNum}", $"/ {x.ResinDiscountNumLimit}", "本周剩余次数",
                Percent(x.RemainResinDiscountNum, x.ResinDiscountNumLimit)),
            ToTile(x.Transformer),
        ];

        string At(int seconds) => Describe(x.FetchedAt.AddSeconds(seconds));
    }

    private static NoteTile ToTile(Transformer? x)
    {
        const string label = "参量质变仪";
        return x switch
        {
            { Obtained: false } or null => new(label, "—", "", "没有获得"),
            { RecoveryTime: { Reached: false } t } => t.Day > 0 ? new(label, $"{t.Day}", "天", "冷却中")
                : t.Hour > 0 ? new(label, $"{t.Hour}", "小时", "冷却中")
                : new(label, $"{t.Minute}", "分钟", "冷却中"),
            _ => new(label, "可用", "", ""),
        };
    }

    private static double Percent(int value, int max) => max <= 0 ? 0 : Math.Clamp(100.0 * value / max, 0, 100);

    /// <summary>例如“明天 08:15 ”，末尾带空格，方便后面接文字。</summary>
    internal static string Describe(DateTimeOffset value)
    {
        var time = value.LocalDateTime;
        var days = (time.Date - DateTime.Today).Days;
        return days switch { 0 => "今天", 1 => "明天", 2 => "后天", _ => $"{time:M 月 d 日}" } + $" {time:HH:mm} ";
    }
}
