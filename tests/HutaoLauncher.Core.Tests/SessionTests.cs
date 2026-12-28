using System.Diagnostics;

namespace HutaoLauncher.Core.Tests;

/// <summary>用假游戏跑真实的启动、注入和联动流程。需要管理员权限，且真游戏没有在运行。</summary>
public sealed class SessionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly FpsUnlocker _unlocker = new();
    private readonly List<string> _warnings = [];
    private readonly List<LaunchStage> _stages = [];
    private readonly List<string> _uris = [];

    public SessionTests()
    {
        // 防止误把组件载入真游戏
        Assert.Null(GameSession.FindRunningGame());
        var fake = Path.Combine(AppContext.BaseDirectory, "FakeGame.exe");
        File.Copy(fake, PathOf("YuanShen.exe"));
        File.Copy(fake, PathOf("BetterGI.exe"));
    }

    private string PathOf(string name) => Path.Combine(_dir, name);

    private string Read(string name)
    {
        try { return File.ReadAllText(PathOf(name)); }
        catch (IOException) { return ""; }
    }

    private async Task WaitFor(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"等待超时：{what}；警告：{string.Join(" | ", _warnings)}");
            await Task.Delay(50);
        }
    }

    private Task Run(LauncherSettings settings)
    {
        var session = new GameSession(_unlocker, settings) { OpenStarward = _uris.Add };
        session.StageChanged += _stages.Add;
        session.Warning += _warnings.Add;
        return session.RunAsync(GameInstall.FromExe(PathOf("YuanShen.exe"))!);
    }

    private async Task Stop(Task run)
    {
        File.WriteAllText(PathOf("stop.txt"), "");
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        File.Delete(PathOf("stop.txt"));
    }

    [Fact]
    public async Task Full_flow_unlocks_updates_and_links()
    {
        var settings = new LauncherSettings
        {
            TargetFps = 120, StartBetterGi = true, BetterGiPath = PathOf("BetterGI.exe"),
            RecordPlayTime = true, WindowMode = WindowMode.Windowed,
        };
        var run = Run(settings);
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "running");
        await WaitFor(() => Read("framerate.txt") == "120", "120 fps");
        await WaitFor(() => Read("bettergi-args.txt") == "start", "BetterGI start");
        Assert.Equal("-screen-fullscreen 0", Read("game-args.txt"));
        Assert.StartsWith("starward://playtime/hk4e_cn?pid=", Assert.Single(_uris));

        // 运行中改帧率、关闭解锁
        settings.TargetFps = 90;
        _unlocker.Update(settings);
        await WaitFor(() => Read("framerate.txt") == "90", "90 fps");
        settings.UnlockFps = false;
        _unlocker.Update(settings);
        await WaitFor(() => Read("framerate.txt") == "60", "60 fps");
        await Stop(run);

        // 同一个启动器第二次启动，仍要重新附加
        settings.UnlockFps = true;
        settings.TargetFps = 144;
        _stages.Clear();
        var second = Run(settings);
        await WaitFor(() => Read("framerate.txt") == "144", "second launch");
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "second running");
        await Stop(second);
        Assert.Empty(_warnings);
        Assert.Equal([LaunchStage.Starting, LaunchStage.WaitingForWindow, LaunchStage.Unlocking, LaunchStage.StartingBetterGi, LaunchStage.Running], _stages);
    }

    [Fact]
    public async Task Missing_stub_and_BetterGi_only_warn()
    {
        using var broken = new FpsUnlocker(PathOf("missing.dll"));
        var settings = new LauncherSettings { StartBetterGi = true, BetterGiPath = PathOf("BetterGI.exe") };
        File.WriteAllText(PathOf("BetterGI.exe"), "not an exe");
        var session = new GameSession(broken, settings);
        session.StageChanged += _stages.Add;
        session.Warning += _warnings.Add;
        var run = session.RunAsync(GameInstall.FromExe(PathOf("YuanShen.exe"))!);
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "running");
        await WaitFor(() => Read("framerate.txt") == "60", "still 60");
        await Stop(run);
        Assert.Contains(_warnings, x => x.StartsWith("帧率未解锁"));
        Assert.Contains(_warnings, x => x.StartsWith("BetterGI 未启动"));
    }

    public void Dispose()
    {
        foreach (var p in Process.GetProcessesByName("YuanShen"))
        {
            // 只结束测试目录里的假游戏
            using (p)
                if (p.MainModule?.FileName.StartsWith(_dir, StringComparison.OrdinalIgnoreCase) == true)
                {
                    p.Kill();
                    p.WaitForExit();
                }
        }
        _unlocker.Dispose();
        Directory.Delete(_dir, true);
    }
}
