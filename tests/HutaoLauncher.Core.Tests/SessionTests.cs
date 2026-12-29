using System.Diagnostics;
using System.Runtime.InteropServices;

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
    public async Task Turning_unlock_on_while_running_attaches()
    {
        var settings = new LauncherSettings { UnlockFps = false, TargetFps = 120 };
        var run = Run(settings);
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "running");
        await WaitFor(() => Read("framerate.txt") == "60", "still 60");
        Assert.DoesNotContain(LaunchStage.Unlocking, _stages);

        settings.UnlockFps = true;
        _unlocker.Update(settings);
        await WaitFor(() => Read("framerate.txt") == "120", "120 fps");
        await WaitFor(() => _stages.Count == 4, "running again");
        await Stop(run);
        Assert.Empty(_warnings);
        Assert.Equal([LaunchStage.Starting, LaunchStage.Running, LaunchStage.Unlocking, LaunchStage.Running], _stages);
    }

    [Fact]
    public async Task Reopened_launcher_with_unlock_off_restores_default()
    {
        var game = GameInstall.FromExe(PathOf("YuanShen.exe"))!;
        using (var closing = new CancellationTokenSource())
        using (var previous = new FpsUnlocker())
        {
            var first = new GameSession(previous, new LauncherSettings { TargetFps = 120 }).RunAsync(game, closing.Token);
            await WaitFor(() => Read("framerate.txt") == "120", "120 fps");
            closing.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }

        var settings = new LauncherSettings { UnlockFps = false, TargetFps = 120 };
        var run = Run(settings);
        await WaitFor(() => Read("framerate.txt") == "60", "restored to 60");

        settings.UnlockFps = true;
        _unlocker.Update(settings);
        await WaitFor(() => Read("framerate.txt") == "120", "120 fps again");
        await Stop(run);
        Assert.Empty(_warnings);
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

    [Fact]
    public async Task Incompatible_game_only_warns_and_next_launch_recovers()
    {
        var settings = new LauncherSettings
        {
            TargetFps = 120, ExtraArguments = "--incompatible",
            StartBetterGi = true, BetterGiPath = PathOf("BetterGI.exe"),
        };
        var run = Run(settings);
        // 解锁失败不影响后续步骤，游戏保持 60 帧
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "running");
        await WaitFor(() => Read("bettergi-args.txt") == "start", "BetterGI start");
        await WaitFor(() => Read("framerate.txt") == "60", "still 60");
        var warning = Assert.Single(_warnings);
        Assert.StartsWith("帧率未解锁", warning);
        Assert.Contains("不兼容", warning);

        // 不用等用户关闭错误框就能给出提示；关闭后组件才写入 Error 状态
        using (var game = GameSession.FindRunningGame()!)
        {
            var dialog = FpsUnlocker.FindErrorDialog(game.Id);
            Assert.NotEqual(0, dialog);
            PostMessageW(dialog, WM_CLOSE, 0, 0);
            await WaitFor(() => FpsUnlocker.FindErrorDialog(game.Id) == 0, "dialog closed");
        }

        // 运行中重新打开开关会再试一次，仍应提示不兼容，而不是等到超时
        settings.UnlockFps = false;
        await Task.Delay(1500);
        settings.UnlockFps = true;
        await WaitFor(() => _warnings.Count == 2, "second warning");
        Assert.Contains("不兼容", _warnings[1]);
        await Stop(run);

        // 错误状态不能带到下一次启动
        settings.ExtraArguments = "";
        _warnings.Clear();
        _stages.Clear();
        var second = Run(settings);
        await WaitFor(() => Read("framerate.txt") == "120", "second launch");
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "second running");
        await Stop(second);
        Assert.Empty(_warnings);
    }

    [Fact]
    public async Task Reopened_launcher_reports_incompatible_without_timeout()
    {
        var settings = new LauncherSettings { TargetFps = 120, ExtraArguments = "--incompatible" };
        using (var closing = new CancellationTokenSource())
        using (var previous = new FpsUnlocker())
        {
            var session = new GameSession(previous, settings);
            session.Warning += _warnings.Add;
            var first = session.RunAsync(GameInstall.FromExe(PathOf("YuanShen.exe"))!, closing.Token);
            await WaitFor(() => _warnings.Count == 1, "first warning");
            using (var game = GameSession.FindRunningGame()!)
            {
                PostMessageW(FpsUnlocker.FindErrorDialog(game.Id), WM_CLOSE, 0, 0);
                await WaitFor(() => FpsUnlocker.FindErrorDialog(game.Id) == 0, "dialog closed");
            }
            closing.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }

        _warnings.Clear();
        var run = Run(settings);
        await WaitFor(() => _warnings.Count == 1, "second warning");
        Assert.Contains("不兼容", _warnings[0]);
        await Stop(run);
    }

    [Fact]
    public async Task Play_time_uses_region_of_running_game()
    {
        File.Copy(PathOf("YuanShen.exe"), PathOf("GenshinImpact.exe"));
        using var running = Process.Start(PathOf("GenshinImpact.exe"));
        // 界面选中的是国服，实际在运行的是国际服
        var run = Run(new LauncherSettings { UnlockFps = false, RecordPlayTime = true });
        await WaitFor(() => _uris.Count == 1, "play time");
        await WaitFor(() => _stages.Contains(LaunchStage.Running), "running");
        await Stop(run);
        Assert.Equal($"starward://playtime/hk4e_global?pid={running.Id}", _uris[0]);
        Assert.Empty(_warnings);
    }

    private const uint WM_CLOSE = 0x0010;

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hWnd, uint message, nint wParam, nint lParam);

    public void Dispose()
    {
        foreach (var p in GameInstall.ProcessNames.SelectMany(Process.GetProcessesByName))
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
