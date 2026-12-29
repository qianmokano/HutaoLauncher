using System.Security;
using Microsoft.Win32;

namespace HutaoLauncher.Core.Update;

/// <summary>安装程序（installer/HutaoLauncher.iss）在 Windows“已安装的应用”里的登记。</summary>
internal static class InstalledApp
{
    private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\HutaoLauncher_is1";

    /// <summary>自动更新后同步显示的版本号。用压缩包安装的没有登记，不处理。</summary>
    public static void SetVersion(string folder, Version version, Action<Exception> log)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(Key, writable: true);
            if (key?.GetValue("InstallLocation") is not string location
                || !Path.TrimEndingDirectorySeparator(location).Equals(folder, StringComparison.OrdinalIgnoreCase))
                return;
            key.SetValue("DisplayVersion", version.ToString(3));
            key.SetValue("VersionMajor", version.Major, RegistryValueKind.DWord);
            key.SetValue("VersionMinor", version.Minor, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            // 只影响显示，不值得还原更新
            log(e);
        }
    }
}
