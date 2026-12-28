using System.Diagnostics;
using Microsoft.Win32;

namespace HutaoLauncher.Core;

public static class BetterGi
{
    public const string ExeName = "BetterGI.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BetterGI";

    public static string? Find()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(UninstallKey);
            if (key?.GetValue("InstallLocation") is string { Length: > 0 } folder)
            {
                var exe = Path.Combine(folder, ExeName);
                if (File.Exists(exe))
                    return exe;
            }
        }
        return null;
    }

    /// <summary>
    /// 带 start 参数启动，BetterGI 会自动开始识别。
    /// 必须在游戏窗口出现之后调用，否则它的“同时启动原神”会再启动一次游戏。
    /// </summary>
    public static void Start(string exePath)
    {
        using var _ = Process.Start(new ProcessStartInfo(exePath, "start")
        {
            WorkingDirectory = Path.GetDirectoryName(exePath),
            UseShellExecute = true,
        });
    }
}

public static class Starward
{
    /// <summary>Starward 只有在设置里开启“URL 协议”后才会注册。</summary>
    public static bool IsProtocolRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Starward\Shell\Open\Command");
            return key?.GetValue("") is string { Length: > 0 };
        }
    }

    public static string PlayTimeUri(GameInstall game, int processId)
        => $"starward://playtime/{game.GameBiz}?pid={processId}";

    public static void Open(string uri)
    {
        using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }
}
