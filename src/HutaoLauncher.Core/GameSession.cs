using System.ComponentModel;
using System.Diagnostics;

namespace HutaoLauncher.Core;

public enum LaunchStage { Starting, WaitingForWindow, Unlocking, StartingBetterGi, Running }

/// <summary>
/// 一次完整的游戏会话：启动游戏 → 记录时长 → 解锁帧率 → 启动 BetterGI → 等待退出。
/// 附加功能失败只产生警告，不影响游戏运行。
/// </summary>
public sealed class GameSession(FpsUnlocker unlocker, LauncherSettings settings)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>本次打开开关后是否已尝试解锁。失败后不自动重试，关闭再打开开关才会重试。</summary>
    private bool _unlockTried;

    /// <summary>测试用：替换打开 starward:// 链接的方式。</summary>
    internal Action<string> OpenStarward { get; init; } = uri =>
    {
        if (!Starward.IsProtocolRegistered)
            throw new InvalidOperationException("请先在 Starward 的设置中开启“URL 协议”");
        Starward.Open(uri);
    };

    public event Action<LaunchStage>? StageChanged;
    public event Action<string>? Warning;

    public static Process? FindRunningGame()
        => GameInstall.ProcessNames.SelectMany(Process.GetProcessesByName).FirstOrDefault();

    /// <summary>运行到游戏退出为止。游戏已在运行时直接附加，不会重复启动。</summary>
    public async Task RunAsync(GameInstall game, CancellationToken ct = default)
    {
        StageChanged?.Invoke(LaunchStage.Starting);
        var running = FindRunningGame();
        using var process = running ?? StartGame(game);

        if (settings.RecordPlayTime)
            Try("Starward 时长记录未启动", () =>
            {
                // 已在运行的可能不是界面选中的客户端，按实际路径识别，避免记到别的区服
                var actual = running is null ? game : GameInstall.FromProcess(running.Id);
                if (actual is null)
                    throw new InvalidOperationException("无法识别正在运行的客户端");
                OpenStarward(Starward.PlayTimeUri(actual, process.Id));
            });

        try
        {
            // 启动器重开前可能已经解锁过，关闭开关时也要接管，才能恢复默认帧率
            if (!settings.UnlockFps)
                Try("帧率未恢复", () => unlocker.Adopt(settings));

            if (settings.UnlockFps || settings.StartBetterGi)
                await PrepareAsync(process, ct);

            if (!process.HasExited)
                StageChanged?.Invoke(LaunchStage.Running);

            var exit = process.WaitForExitAsync(ct);
            while (await Task.WhenAny(exit, Task.Delay(PollInterval, ct)) != exit)
                await UnlockIfTurnedOnAsync(process, ct);
            await exit;
        }
        finally
        {
            if (process.HasExited)
                unlocker.OnGameExited();
        }
    }

    /// <summary>游戏运行中才打开解锁开关时，补做附加。</summary>
    private async Task UnlockIfTurnedOnAsync(Process process, CancellationToken ct)
    {
        if (!settings.UnlockFps)
        {
            _unlockTried = false;
            return;
        }
        if (_unlockTried || unlocker.IsReady)
            return;
        var window = FpsUnlocker.FindGameWindow(process.Id);
        if (window == 0)
            return;

        await UnlockAsync(window, process, ct);
        if (!process.HasExited)
            StageChanged?.Invoke(LaunchStage.Running);
    }

    private async Task UnlockAsync(nint window, Process process, CancellationToken ct)
    {
        _unlockTried = true;
        StageChanged?.Invoke(LaunchStage.Unlocking);
        await Task.Run(() => Try("帧率未解锁", () => unlocker.Attach(window, process, settings)), ct);
    }

    private async Task PrepareAsync(Process process, CancellationToken ct)
    {
        StageChanged?.Invoke(LaunchStage.WaitingForWindow);
        nint window;
        while ((window = FpsUnlocker.FindGameWindow(process.Id)) == 0)
        {
            if (process.HasExited)
                return;
            await Task.Delay(PollInterval, ct);
        }

        if (settings.UnlockFps)
            await UnlockAsync(window, process, ct);

        if (settings.StartBetterGi && !process.HasExited)
        {
            StageChanged?.Invoke(LaunchStage.StartingBetterGi);
            Try("BetterGI 未启动", () =>
            {
                var exe = File.Exists(settings.BetterGiPath) ? settings.BetterGiPath : BetterGi.Find();
                BetterGi.Start(exe ?? throw new FileNotFoundException("没有找到 BetterGI，请在设置中选择 BetterGI.exe"));
            });
        }
    }

    private Process StartGame(GameInstall game)
        => Process.Start(new ProcessStartInfo(game.ExePath, settings.BuildArguments())
        {
            WorkingDirectory = Path.GetDirectoryName(game.ExePath),
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("游戏进程没有启动");

    private void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is UnlockException or Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Warning?.Invoke($"{what}：{e.Message}");
        }
    }
}
