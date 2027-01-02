using System.ComponentModel;
using System.Diagnostics;
using HutaoLauncher.Core.PlayTime;

namespace HutaoLauncher.Core;

public enum LaunchStage
{
    Starting, WaitingForWindow, Unlocking, StartingBetterGi, Running,
    /// <summary>游戏不是从启动器打开的，只记录时长。</summary>
    Recording,
}

/// <summary>
/// 一次完整的游戏会话：启动游戏 → 记录时长 → 解锁帧率 → 启动 BetterGI → 等待退出。
/// 附加功能失败只产生警告，不影响游戏运行。
/// </summary>
public sealed class GameSession(FpsUnlocker unlocker, LauncherSettings settings, PlayTimeStore? playTime = null)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>本次打开开关后是否已尝试解锁。失败后不自动重试，关闭再打开开关才会重试。</summary>
    private bool _unlockTried;

    public event Action<LaunchStage>? StageChanged;
    public event Action<string>? Warning;

    /// <summary>当前 Windows 会话里正在运行的游戏。切换用户后，别人的游戏不能记录时长，也不能解锁。</summary>
    public static Process? FindRunningGame()
    {
        using var current = Process.GetCurrentProcess();
        var session = current.SessionId;
        Process? found = null;
        foreach (var process in GameInstall.ProcessNames.SelectMany(Process.GetProcessesByName))
        {
            if (found is null && IsInSession(process, session))
                found = process;
            else
                process.Dispose();
        }
        return found;
    }

    /// <summary>任何 Windows 会话里有游戏在运行。别人的游戏也可能在使用启动器的文件，替换文件前用这个检查。</summary>
    public static bool IsGameRunningInAnySession()
    {
        var isRunning = false;
        foreach (var process in GameInstall.ProcessNames.SelectMany(Process.GetProcessesByName))
        {
            process.Dispose();
            isRunning = true;
        }
        return isRunning;
    }

    private static bool IsInSession(Process process, int session)
    {
        try
        {
            return process.SessionId == session;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            // 已经退出
            return false;
        }
    }

    /// <summary>运行到游戏退出为止。游戏已在运行时直接附加，不会重复启动。</summary>
    public async Task RunAsync(GameInstall game, CancellationToken ct = default)
    {
        StageChanged?.Invoke(LaunchStage.Starting);
        var running = FindRunningGame();
        using var process = running ?? StartGame(game);
        // 只能登记一次：两个线程同时调用 WaitForExitAsync 时，其中一个可能永远等不到游戏退出
        var exit = process.WaitForExitAsync(ct);

        // 已在运行的可能不是界面选中的客户端，按实际路径识别，避免记到别的区服
        var recording = RecordAsync(running is null ? game : GameInstall.FromProcess(running.Id), process, exit, ct);

        try
        {
            // 启动器重开前可能已经解锁过，关闭开关时也要接管，才能恢复默认帧率
            if (!settings.UnlockFps)
                Try("帧率未恢复", () => unlocker.Adopt(settings));

            if (settings.UnlockFps || settings.StartBetterGi)
                await PrepareAsync(process, ct);

            if (!process.HasExited)
                StageChanged?.Invoke(LaunchStage.Running);

            while (await Task.WhenAny(exit, Task.Delay(PollInterval, ct)) != exit)
                await UnlockIfTurnedOnAsync(process, ct);
            await exit;
        }
        finally
        {
            await recording;
            if (process.HasExited)
                unlocker.OnGameExited();
        }
    }

    /// <summary>
    /// 只为已在运行的游戏记录时长，直到游戏退出；不载入解锁组件，也不启动 BetterGI。
    /// 取消后可以再用 <see cref="RunAsync"/> 接管，时长会接着记在同一条记录里。
    /// </summary>
    public async Task WatchAsync(Process process, CancellationToken ct = default)
    {
        StageChanged?.Invoke(LaunchStage.Recording);
        var exit = process.WaitForExitAsync(ct);
        await RecordAsync(GameInstall.FromProcess(process.Id), process, exit, ct);
        await exit;
        unlocker.OnGameExited();
    }

    private Task RecordAsync(GameInstall? game, Process process, Task exit, CancellationToken ct)
    {
        if (playTime is null)
            return Task.CompletedTask;
        if (game is null)
        {
            if (settings.TrackPlayTime)
                Warning?.Invoke("时长没有记录：无法识别正在运行的客户端");
            return Task.CompletedTask;
        }
        var recorder = new PlayTimeRecorder(playTime, settings) { Warn = x => Warning?.Invoke(x) };
        return Task.Run(() => recorder.RunAsync(game.GameBiz, process, exit, ct), CancellationToken.None);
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
