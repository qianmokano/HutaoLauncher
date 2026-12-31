using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace HutaoLauncher.Setup;

/// <summary>安装流程。更换位置时先卸载旧的，两处共用同一份卸载登记，不能同时存在。</summary>
internal static class Installer
{
    private static readonly TimeSpan UninstallTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(15);

    public static void Run(string path, bool desktopIcon, IntPtr window, Action<string> status)
    {
        if (InstallLocation.Check(path) is { } problem)
            throw new IOException(problem);
        var installed = InstallLocation.GetInstalled();
        // 没有登记时，也可能正在运行压缩包里的启动器
        var current = installed ?? path;
        if (IsUpdating(current))
            throw new IOException("启动器正在更新，请等它完成，再点“重试”。");
        if (IsInUse(current))
        {
            status("正在关闭启动器…");
            CloseLauncher(current);
        }

        status("正在准备…");
        using var package = new Package();
        if (installed is not null && !InstallLocation.Same(installed, path))
        {
            status("正在移除旧位置的程序，设置和数据会保留…");
            Uninstall(installed);
        }
        status("正在安装…");
        package.Install(path, desktopIcon, window);
    }

    private static void Uninstall(string installed)
    {
        const string failed = "没有移除旧位置的程序。请在 Windows“已安装的应用”里卸载后重试，设置和数据会保留。";
        var exe = Path.Combine(installed, "unins000.exe");
        if (!File.Exists(exe) || Package.Run(exe, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"]) != 0)
            throw new IOException(failed);
        // 卸载程序会复制自己再继续，先返回的不一定已经做完
        var deadline = DateTime.UtcNow + UninstallTimeout;
        while (InstallLocation.GetInstalled() is not null || File.Exists(exe))
        {
            if (DateTime.UtcNow > deadline)
                throw new IOException(failed);
            Thread.Sleep(300);
        }
    }

    /// <summary>
    /// 像用户点关闭按钮一样关闭启动器，让它保存设置。不强行结束进程。
    /// 游戏运行时不关闭：启动器可能在记录时长，游戏也可能在使用解锁组件。
    /// </summary>
    private static void CloseLauncher(string folder)
    {
        if (IsGameRunning())
            throw new IOException("游戏正在运行，请先退出游戏，再点“重试”。");
        foreach (var process in Process.GetProcessesByName(InstallLocation.App))
        {
            using (process)
            {
                try
                {
                    process.CloseMainWindow();
                }
                catch (InvalidOperationException)
                {
                    // 已经退出
                }
            }
        }
        // 窗口关闭后，文件还会被占用一小会儿
        var deadline = DateTime.UtcNow + CloseTimeout;
        while (IsInUse(folder))
        {
            if (DateTime.UtcNow > deadline)
                throw new IOException("启动器没有自动关闭，请手动关闭，再点“重试”。");
            Thread.Sleep(300);
        }
    }

    /// <summary>与 GameInstall.ProcessNames 一致。</summary>
    private static bool IsGameRunning()
    {
        var isRunning = false;
        foreach (var name in new[] { "YuanShen", "GenshinImpact" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                process.Dispose();
                isRunning = true;
            }
        }
        return isRunning;
    }

    /// <summary>与 UpdateLayout.IsLocked 一致。这时关闭刚打开的新版，更新程序会当作更新失败并还原文件。</summary>
    private static bool IsUpdating(string folder)
    {
        var file = Path.Combine(folder, ".update", "lock");
        if (!File.Exists(file))
            return false;
        try
        {
            using var _ = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>与 HutaoLauncher.iss 的 GetBlocker 一致，提前检查才能在卸载旧位置之前停下。</summary>
    private static bool IsInUse(string folder)
    {
        if (EventWaitHandle.TryOpenExisting(@"Local\HutaoLauncher.Activate", out var running))
        {
            running.Dispose();
            return true;
        }
        foreach (var name in new List<string> { InstallLocation.Exe, "UnlockerStub.dll" })
        {
            var file = Path.Combine(folder, name);
            if (!File.Exists(file))
                continue;
            try
            {
                using var _ = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
        return false;
    }
}
