namespace HutaoLauncher.Core.Tests;

public sealed class CoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private GameInstall? Detect(string exe, string? ini)
    {
        var path = Path.Combine(_dir, exe);
        File.WriteAllText(path, "");
        if (ini is not null)
            File.WriteAllText(Path.Combine(_dir, "config.ini"), ini);
        return GameInstall.FromExe(path);
    }

    [Theory]
    [InlineData("YuanShen.exe", "[General]\r\nchannel=1\r\ncps=hyp_mihoyo\r\ngame_version=7.3.0", GameRegion.China, "hk4e_cn")]
    [InlineData("YuanShen.exe", "[General]\r\nchannel=14\r\ncps=bilibili\r\ngame_version=7.3.0", GameRegion.Bilibili, "hk4e_bilibili")]
    [InlineData("GenshinImpact.exe", "[General]\r\nchannel=1\r\ngame_version=7.3.0", GameRegion.Global, "hk4e_global")]
    public void Detects_region(string exe, string ini, GameRegion region, string biz)
    {
        var game = Detect(exe, ini)!;
        Assert.Equal(region, game.Region);
        Assert.Equal("7.3.0", game.Version);
        Assert.Equal(biz, game.GameBiz);
    }

    [Fact]
    public void Missing_config_still_detects() => Assert.Null(Detect("YuanShen.exe", null)!.Version);

    [Fact]
    public void Rejects_other_exe() => Assert.Null(Detect("StarRail.exe", null));

    [Theory]
    [InlineData("7.3.0", false)]
    [InlineData("7.2.0", false)]
    [InlineData("7.4.0", true)]
    [InlineData("8.0.0", true)]
    [InlineData(null, false)]
    public void Flags_newer_game(string? version, bool outdated)
        => Assert.Equal(outdated, new UpstreamInfo("", "", "7.3").IsOutdatedFor(version));

    [Fact]
    public void Embedded_upstream_info_is_readable() => Assert.Equal(40, UpstreamInfo.Current.Commit.Length);

    [Fact]
    public void Settings_roundtrip_clamp_and_recover()
    {
        var path = Path.Combine(_dir, "sub", "settings.json");
        var store = new SettingsStore(path);
        Assert.Equal(120, store.Load().TargetFps);

        store.Save(new LauncherSettings { TargetFps = 9999, WindowMode = WindowMode.Borderless });
        var loaded = store.Load();
        Assert.Equal(LauncherSettings.MaxFps, loaded.TargetFps);
        Assert.Equal(WindowMode.Borderless, loaded.WindowMode);

        Assert.Null(store.LoadError);

        File.WriteAllText(path, "{ broken");
        Assert.Equal(120, store.Load().TargetFps);
        Assert.NotNull(store.LoadError);
        store.Save(new LauncherSettings());
        Assert.Equal("{ broken", File.ReadAllText(store.BackupPath));
        store.Load();
        Assert.Null(store.LoadError);
    }

    [Fact]
    public void Tracking_start_in_the_future_is_reset_and_saved()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);
        // 系统时间偏快时打开了记录，之后校正
        var settings = new LauncherSettings { TrackPlayTime = false };
        settings.SetTracking(true, DateTimeOffset.Now.AddDays(1));
        store.Save(settings);

        var loaded = store.Load();
        Assert.True(loaded.TrackingStart() <= DateTimeOffset.Now);
        // 已经写回文件，再次读取不会又改成新的时间
        Assert.Equal(loaded.TrackingStart(), store.Load().TrackingStart());
    }

    [Fact]
    public void Theme_is_dark_unless_chosen()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);
        Assert.Equal(AppTheme.Dark, store.Load().Theme);

        // 旧版的设置里没有主题
        File.WriteAllText(path, "{}");
        Assert.Equal(AppTheme.Dark, store.Load().Theme);

        foreach (var theme in Enum.GetValues<AppTheme>())
        {
            store.Save(new LauncherSettings { Theme = theme });
            Assert.Equal(theme, store.Load().Theme);
        }

        File.WriteAllText(path, """{"Theme":9}""");
        Assert.Equal(AppTheme.Dark, store.Load().Theme);
    }

    [Fact]
    public void Each_client_keeps_its_own_launch_settings()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        // 旧版的设置里没有客户端信息，归第一个选中的客户端
        var settings = new LauncherSettings { TargetFps = 90, ExtraArguments = "-cn", AutoSign = true };
        settings.SwitchProfile("hk4e_cn");
        Assert.Equal((90, "-cn"), (settings.TargetFps, settings.ExtraArguments));

        // 第一次使用的客户端沿用当前设置，之后互不影响
        settings.SwitchProfile("hk4e_global");
        Assert.Equal(90, settings.TargetFps);
        (settings.TargetFps, settings.ExtraArguments, settings.UnlockFps, settings.WindowMode) = (60, "-os", false, WindowMode.Borderless);
        store.Save(settings);

        settings = store.Load();
        settings.SwitchProfile("hk4e_cn");
        Assert.Equal((90, "-cn", true, WindowMode.GameDefault), (settings.TargetFps, settings.ExtraArguments, settings.UnlockFps, settings.WindowMode));
        settings.SwitchProfile("hk4e_global");
        Assert.Equal((60, "-os", false, WindowMode.Borderless), (settings.TargetFps, settings.ExtraArguments, settings.UnlockFps, settings.WindowMode));
        Assert.True(settings.AutoSign);
    }

    [Fact]
    public void Broken_launch_profiles_are_repaired()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"ProfileBiz":"a","Profiles":{"b":{"TargetFps":9999,"WindowSize":"1x1"},"c":null}}""");
        var settings = new SettingsStore(path).Load();
        settings.SwitchProfile("c");
        Assert.Equal(120, settings.TargetFps);
        settings.SwitchProfile("b");
        Assert.Equal((LauncherSettings.MaxFps, "", ""), (settings.TargetFps, settings.WindowSize, settings.ExtraArguments));
    }

    [Fact]
    public void Lists_screenshots_newest_first()
    {
        var game = Detect("YuanShen.exe", null)!;
        Assert.Empty(Screenshots.Load(game));
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "ScreenShot")).FullName;
        foreach (var (name, day) in new[] { ("a.png", 1), ("b.PNG", 3), ("c.jpg", 2), ("d.txt", 4) })
        {
            File.WriteAllText(Path.Combine(folder, name), "");
            File.SetLastWriteTime(Path.Combine(folder, name), new DateTime(2026, 12, day));
        }
        Assert.Equal(["b.PNG", "c.jpg", "a.png"], Screenshots.Load(game).Select(x => x.Name));
    }

    [Fact]
    public void Shortcut_starts_launcher_with_client()
    {
        var exe = Path.Combine(_dir, "HutaoLauncher.exe");
        File.WriteAllText(exe, "");
        var game = new GameInstall(Path.Combine(_dir, "YuanShen.exe"), GameRegion.Bilibili, null);
        var file = LaunchShortcut.Create(_dir, game, exe);
        Assert.Equal("原神（B 服）.lnk", Path.GetFileName(file));
        // 快捷方式里的字符串是 UTF-16
        Assert.Contains("--launch hk4e_bilibili", System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(file)) + System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(file)[1..]));
        LaunchShortcut.Create(_dir, game, exe);
        Assert.Throws<IOException>(() => LaunchShortcut.Create(Path.Combine(_dir, "missing"), game, exe));
    }

    /// <summary>使用真实的任务栏接口，结束后清空。</summary>
    [Fact]
    public void Taskbar_menu_can_be_updated_and_cleared()
    {
        var exe = Path.Combine(_dir, "HutaoLauncher.exe");
        File.WriteAllText(exe, "");
        var game = new GameInstall(Path.Combine(_dir, "YuanShen.exe"), GameRegion.China, null);
        TaskbarMenu.Update([game, game, game with { Region = GameRegion.Global }], exe);
        TaskbarMenu.Update([], exe);
    }

    /// <summary>使用真实的回收站。</summary>
    [Fact]
    public void Screenshots_are_recycled_together()
    {
        var files = new[] { "一 张.png", "b.png", "保留.png" }.Select(x => Path.Combine(_dir, x)).ToList();
        files.ForEach(x => File.WriteAllText(x, ""));
        Screenshots.Recycle([new(files[0], default), new(files[1], default), new(Path.Combine(_dir, "不存在.png"), default)]);
        Assert.Equal([files[2]], Directory.GetFiles(_dir));
        Screenshots.Recycle([]);
    }

    [Fact]
    public void Shortcut_arguments_are_validated()
    {
        Assert.Equal("hk4e_global", LaunchShortcut.Parse(["--launch", "hk4e_global"]));
        Assert.Null(LaunchShortcut.Parse(["--launch", "other"]));
        Assert.Null(LaunchShortcut.Parse(["--launch"]));
        Assert.Null(LaunchShortcut.Parse([]));
    }

    [Fact]
    public void Failed_backup_keeps_original_settings()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);
        File.WriteAllText(path, "{ broken");
        store.Load();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => store.Save(new LauncherSettings()));
        Assert.Equal("{ broken", File.ReadAllText(path));
    }

    [Fact]
    public void Same_exe_is_updated_instead_of_duplicated()
    {
        List<GameInstall> games = [new(@"C:\Game\YuanShen.exe", GameRegion.China, "7.2.0")];
        GameInstall.AddOrUpdate(games, new(@"c:\game\yuanshen.exe", GameRegion.China, "7.3.0"));
        Assert.Equal("7.3.0", Assert.Single(games).Version);
        GameInstall.AddOrUpdate(games, new(@"C:\Other\YuanShen.exe", GameRegion.China, "7.3.0"));
        Assert.Equal(2, games.Count);
    }

    [Fact]
    public void Builds_arguments()
    {
        Assert.Equal("", new LauncherSettings().BuildArguments());
        Assert.Equal("-screen-fullscreen 0 -screen-width 1920",
            new LauncherSettings { WindowMode = WindowMode.Windowed, ExtraArguments = " -screen-width 1920 " }.BuildArguments());
    }

    [Fact]
    public void Window_size_applies_only_in_windowed_mode()
    {
        var settings = new LauncherSettings { WindowSize = "1920x1080" };
        Assert.Equal("", settings.BuildArguments());
        settings.WindowMode = WindowMode.Borderless;
        Assert.DoesNotContain("-screen-width", settings.BuildArguments());
        settings.WindowMode = WindowMode.Windowed;
        Assert.Equal("-screen-fullscreen 0 -screen-width 1920 -screen-height 1080", settings.BuildArguments());

        // 附加参数里的大小优先
        settings.ExtraArguments = "-screen-height 720 -screen-width 1280";
        Assert.Equal("-screen-fullscreen 0 -screen-height 720 -screen-width 1280", settings.BuildArguments());

        settings.ExtraArguments = "";
        settings.WindowSize = "";
        Assert.Equal("-screen-fullscreen 0", settings.BuildArguments());
    }

    [Fact]
    public void Window_size_is_saved_and_validated()
    {
        var store = new SettingsStore(Path.Combine(_dir, "size", "settings.json"));
        foreach (var size in LauncherSettings.WindowSizes)
        {
            store.Save(new LauncherSettings { WindowMode = WindowMode.Windowed, WindowSize = size });
            Assert.Equal(size, store.Load().WindowSize);
            Assert.Matches(@"^-screen-fullscreen 0 -screen-width \d+ -screen-height \d+$", store.Load().BuildArguments());
        }
        store.Save(new LauncherSettings { WindowSize = "1x1 -other" });
        Assert.Equal("", store.Load().WindowSize);
    }
}
