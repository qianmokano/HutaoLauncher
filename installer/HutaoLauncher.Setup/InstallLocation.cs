using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace HutaoLauncher.Setup;

/// <summary>选择和检查安装位置。</summary>
internal static class InstallLocation
{
    public const string App = "HutaoLauncher";
    public const string Exe = "HutaoLauncher.exe";
    /// <summary>安装后约 270 MB，更新时要同时放下新旧两份和安装包。</summary>
    private const long RequiredSpace = 800L << 20;

    private static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    /// <summary>用安装程序装过的位置；没有时为 null。自动更新中断后可能没有 exe，仍可以原地修复。</summary>
    public static string? GetInstalled()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{App}_is1");
        return key?.GetValue("InstallLocation") is string { Length: > 0 } x && Directory.Exists(x) && (IsProtected(x) || IsOwnedByAdministrators(x)) ? Trim(x) : null;
    }

    /// <summary>与 HutaoLauncher.iss 一致。用户删除安装目录后，普通程序可能在原处重新创建了文件夹，不能当作已安装。</summary>
    private static bool IsOwnedByAdministrators(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return false;
            var owner = (SecurityIdentifier)Directory.GetAccessControl(path, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
            return owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || owner.IsWellKnown(WellKnownSidType.LocalSystemSid);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>已安装时沿用原位置，否则优先 D 盘。</summary>
    public static string GetDefault()
    {
        if (GetInstalled() is { } installed)
            return installed;
        var system = Path.Combine(ProgramFiles, App);
        // 以前手动解压到这里的，由安装程序接管
        if (File.Exists(Path.Combine(system, Exe)))
            return system;
        var preferred = $@"D:\{App}";
        return CheckDrive(preferred) is null ? preferred : system;
    }

    /// <summary>用户选择的是上级文件夹，程序放在其中单独的文件夹里。</summary>
    public static string FromFolder(string folder)
    {
        folder = Trim(folder);
        return Path.GetFileName(folder).Equals(App, StringComparison.OrdinalIgnoreCase) ? folder : Path.Combine(folder, App);
    }

    /// <summary>不能安装时返回原因。</summary>
    public static string? Check(string path)
    {
        var installed = GetInstalled();
        if (Same(path, installed))
            return null;
        if (CheckDrive(path) is { } problem)
            return problem;
        // 与 HutaoLauncher.iss 的 PrepareFolder 一致：Program Files 以外只接受空文件夹
        try
        {
            var occupied = File.Exists(path) || Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
            if (installed is not null && (occupied || Path.GetFullPath(path).StartsWith(installed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                return "移动时请选择原位置以外的空文件夹。";
            if (occupied && !IsProtected(path))
                return $"{path} 里已经有文件。请先删除这个文件夹，或选择别的位置。如果里面是以前解压的启动器，删除后设置和数据仍会保留。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"无法读取 {path}，请选择别的位置。";
        }
        return null;
    }

    public static bool Same(string? x, string? y) => x is not null && y is not null && Trim(x).Equals(Trim(y), StringComparison.OrdinalIgnoreCase);

    /// <summary>Program Files 本来就不允许普通程序修改。</summary>
    private static bool IsProtected(string path) => Path.GetFullPath(path).StartsWith(ProgramFiles + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string? CheckDrive(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (root is not { Length: 3 })
                return "只能安装到本机硬盘。";
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                return "只能安装到本机硬盘。";
            if (drive.DriveFormat != "NTFS")
                return $"{root} 不是 NTFS 格式，不能防止其他程序修改启动器，请选择别的位置。";
            return drive.AvailableFreeSpace < RequiredSpace ? $"{root} 空间不足，至少需要 {RequiredSpace >> 20} MB。" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "无法使用这个位置，请选择别的位置。";
        }
    }

    private static string Trim(string path) => path.Length > 3 ? path.TrimEnd('\\', '/') : path;
}
