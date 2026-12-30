using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Reminders;
using Windows.UI.Notifications;

namespace HutaoLauncher.Core.Tests;

public sealed class ReminderTests
{
    private static readonly GameRole Role = new("100000001", "42", "cn_gf01", "旅行者", 60);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-29T12:00:00+08:00");
    private static readonly ReminderOptions All = new(true, 180, true);

    private static DailyNote Note(int resin, int max = 200, params int[] expeditions)
        => new(resin, max, (max - resin) * 480, 0, 4, false, 3, 3, expeditions.Length, 5,
            [.. expeditions.Select(x => new Expedition(x == 0 ? "Finished" : "Ongoing", x))], 0, 0, 0, null) { FetchedAt = Now };

    private static List<Reminder> Build(DailyNote note, ReminderOptions options, DateTimeOffset? now = null)
        => ReminderPlan.Build([(Role, note)], options, now ?? Now);

    [Fact]
    public void Resin_time_matches_displayed_value()
    {
        var note = Note(170);
        var at = Assert.Single(Build(note, All)).At;
        Assert.Equal(Now.AddMinutes(80), at);
        Assert.Equal(179, note.ResinAt(at.AddSeconds(-1)));
        Assert.Equal(180, note.ResinAt(at));
    }

    [Theory]
    [InlineData(180, 200)]
    [InlineData(200, 200)]
    [InlineData(0, 0)]
    public void Skips_resin_already_reached(int resin, int max) => Assert.Empty(Build(Note(resin, max), All));

    [Fact]
    public void Resin_target_is_capped_at_maximum()
    {
        var reminder = Assert.Single(Build(Note(150, 160), All));
        Assert.Equal("树脂已到 160", reminder.Title);
        Assert.Contains("已回满", reminder.Text);
        Assert.Equal(Now.AddMinutes(80), reminder.At);
    }

    [Fact]
    public void Expedition_waits_for_the_last_one()
    {
        Assert.Equal(Now.AddHours(2), Assert.Single(Build(Note(200, 200, 0, 3600, 7200), All)).At);
        Assert.Empty(Build(Note(200, 200, 0, 0), All));
        Assert.Empty(Build(Note(200), All));
    }

    [Fact]
    public void Respects_switches_sorts_and_drops_past()
    {
        var note = Note(170, 200, 3600);
        Assert.Equal(["expedition-100000001", "resin-100000001"], Build(note, All).Select(x => x.Id));
        Assert.Equal("resin-100000001", Assert.Single(Build(note, All with { Expedition = false })).Id);
        Assert.Equal("expedition-100000001", Assert.Single(Build(note, All with { Resin = false })).Id);
        Assert.Empty(Build(note, new ReminderOptions(false, 180, false)));
        Assert.Equal("resin-100000001", Assert.Single(Build(note, All, Now.AddMinutes(70))).Id);
    }

    [Fact]
    public void Home_coin_reminds_when_full()
    {
        var options = new ReminderOptions(false, 180, false, HomeCoin: true);
        var note = Note(0) with { CurrentHomeCoin = 1000, MaxHomeCoin = 2400, HomeCoinRecoveryTime = 7200 };
        var reminder = Assert.Single(Build(note, options));
        Assert.Equal(("home-coin-100000001", Now.AddHours(2)), (reminder.Id, reminder.At));
        Assert.Empty(Build(note with { CurrentHomeCoin = 2400, HomeCoinRecoveryTime = 0 }, options));
        Assert.Empty(Build(Note(0), options));
        Assert.Empty(Build(note, new ReminderOptions(false, 180, false)));
    }

    [Theory]
    [InlineData(6, 0, 0, 0, 7 * 24 * 3600)]
    [InlineData(0, 5, 0, 0, 6 * 3600)]
    [InlineData(0, 0, 30, 0, 31 * 60)]
    [InlineData(1, 2, 3, 4, 93784)]
    [InlineData(0, 0, 0, 0, 60)]
    public void Transformer_never_reminds_early(int day, int hour, int minute, int second, int expected)
    {
        var options = new ReminderOptions(false, 180, false, Transformer: true);
        var note = Note(0) with { Transformer = new Transformer(true, new TransformerTime(day, hour, minute, second, false)) };
        Assert.Equal(Now.AddSeconds(expected), Assert.Single(Build(note, options)).At);
        Assert.Empty(Build(note with { Transformer = note.Transformer! with { Obtained = false } }, options));
        Assert.Empty(Build(note with { Transformer = new Transformer(true, new TransformerTime(0, 0, 0, 0, true)) }, options));
        Assert.Empty(Build(Note(0), options));
    }

    [Fact]
    public void Settings_clamp_resin_target()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("hutao").FullName, "settings.json");
        var store = new SettingsStore(path);
        store.Save(new LauncherSettings { ResinReminderAt = 999 });
        Assert.Equal(LauncherSettings.MaxResin, store.Load().ResinReminderAt);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    /// <summary>使用真实的 Windows 通知。测试以管理员身份运行，与启动器相同。</summary>
    [Fact]
    public async Task Windows_schedules_replaces_and_delivers()
    {
        const string appId = "HutaoLauncher.Tests";
        var toasts = new ToastScheduler(appId, Path.Combine(AppContext.BaseDirectory, "none.png"));
        try
        {
            var later = DateTimeOffset.Now.AddHours(1);
            toasts.Replace([new("a", "旧", "", later), new("b", "旧", "", later), new("past", "过去", "", DateTimeOffset.Now.AddHours(-1))]);
            Assert.Equal(["a", "b"], Scheduled().Select(x => x.Tag).Order());

            // 昵称可能包含 XML 特殊字符
            toasts.Replace([new("c", "<树脂> & \"180\"", "说明", DateTimeOffset.Now.AddSeconds(8))]);
            var toast = Assert.Single(Scheduled());
            Assert.Equal("<树脂> & \"180\"", toast.Content.GetElementsByTagName("text")[0].InnerText);

            for (var i = 0; i < 40 && Delivered().Count == 0; i++)
                await Task.Delay(500);
            Assert.Equal("c", Assert.Single(Delivered()).Tag);

            toasts.Replace([]);
            Assert.Empty(Scheduled());
        }
        finally
        {
            ToastNotificationManager.History.Clear(appId);
            toasts.Unregister();
        }

        static IReadOnlyList<ScheduledToastNotification> Scheduled() => ToastNotificationManager.CreateToastNotifier(appId).GetScheduledToastNotifications();
        static IReadOnlyList<ToastNotification> Delivered() => ToastNotificationManager.History.GetHistory(appId);
    }
}
