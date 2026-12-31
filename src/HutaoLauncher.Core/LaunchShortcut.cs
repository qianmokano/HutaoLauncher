using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace HutaoLauncher.Core;

/// <summary>直接启动游戏的快捷方式，用命令行参数告诉启动器要启动哪个客户端。</summary>
public static class LaunchShortcut
{
    private const string Argument = "--launch";

    /// <summary>启动器支持的客户端，对应 <see cref="GameInstall.GameBiz"/>。</summary>
    public static readonly IReadOnlyList<string> Clients = [.. Enum.GetValues<GameRegion>().Select(GameInstall.BizOf)];

    /// <summary>从快捷方式打开时返回要启动的客户端，否则返回 null。</summary>
    public static string? Parse(string[] args) => args is [Argument, var biz] && Clients.Contains(biz) ? biz : null;

    /// <summary>在桌面创建快捷方式，已有同名的会覆盖。</summary>
    /// <returns>快捷方式的位置。</returns>
    /// <exception cref="IOException">无法创建。</exception>
    public static string CreateOnDesktop(GameInstall game, string launcherExe)
        => Create(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), game, launcherExe);

    internal static string Create(string folder, GameInstall game, string launcherExe)
    {
        var file = Path.Combine(folder, $"原神（{game.RegionName}）.lnk");
        try
        {
            // 不用 WScript.Shell，它在非中文系统上不能保存中文文件名
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(launcherExe);
                link.SetArguments($"{Argument} {game.GameBiz}");
                link.SetWorkingDirectory(Path.GetDirectoryName(launcherExe)!);
                link.SetIconLocation(game.ExePath, 0);
                link.SetDescription("用 HutaoLauncher 直接启动游戏");
                ((IPersistFile)link).Save(file, true);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException or IOException)
        {
            throw new IOException($"无法创建快捷方式：{e.Message}", e);
        }
        return file;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    /// <summary>方法的顺序不能改变，没有用到的只占位置。</summary>
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath();
        void GetIDList();
        void SetIDList();
        void GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments();
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd();
        void SetShowCmd();
        void GetIconLocation();
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath();
        void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
