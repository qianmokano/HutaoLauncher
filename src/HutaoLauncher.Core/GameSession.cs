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
        using var process = FindRunningGame() ?? StartGame(game);

        if (settings.RecordPlayTime)
            Try("Starward 时长记录未启动", () => OpenStarward(Starward.PlayTimeUri(game, process.Id)));

        try
        {
            if (settings.UnlockFps || settings.StartBetterGi)
                await PrepareAsync(process, ct);

            if (!process.HasExited)
                StageChanged?.Invoke(LaunchStage.Running);
            await process.WaitForExitAsync(ct);
        }
        finally
        {
            if (process.HasExited)
                unlocker.OnGameExited();
        }
    }

    private async Task PrepareAsync(Process process, CancellationToken ct)
    {
        StageChanged?.Invoke(LaunchStage.WaitingForWindow);
        nint window;
        while ((window = FpsUnlocker.FindGameWindow(process.Id)) == 0)
        {
            if (process.HasExited)
                return;
            await Task.Delay(500, ct);
        }

        if (settings.UnlockFps)
        {
            StageChanged?.Invoke(LaunchStage.Unlocking);
            await Task.Run(() => Try("帧率未解锁", () => unlocker.Attach(window, process, settings)), ct);
        }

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
