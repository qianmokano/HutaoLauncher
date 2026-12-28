using System.Security;
using Microsoft.Win32;

namespace HutaoLauncher.Core;

public static class GameLocator
{
    // 国服和 B 服写在 miHoYo 下，国际服写在 Cognosphere 下。
    // 子键层级随启动器渠道变化，所以递归查找 GameInstallPath，不写死路径。
    private static readonly string[] Roots = [@"Software\miHoYo\HYP", @"Software\Cognosphere\HYP"];

    public static IReadOnlyList<GameInstall> FindAll()
    {
        var found = new Dictionary<string, GameInstall>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Roots)
        {
            using var key = Registry.CurrentUser.OpenSubKey(root);
            if (key is not null)
                Collect(key, 0, found);
        }
        return [.. found.Values.OrderBy(x => x.Region)];
    }

    private static void Collect(RegistryKey key, int depth, Dictionary<string, GameInstall> found)
    {
        if (key.GetValue("GameInstallPath") is string { Length: > 0 } folder)
        {
            foreach (var exe in new[] { GameInstall.ChinaExe, GameInstall.GlobalExe })
            {
                if (GameInstall.FromExe(Path.Combine(folder, exe)) is { } install)
                    found[install.ExePath] = install;
            }
        }

        if (depth >= 6)
            return;

        foreach (var name in key.GetSubKeyNames())
        {
            try
            {
                using var sub = key.OpenSubKey(name);
                if (sub is not null)
                    Collect(sub, depth + 1, found);
            }
            catch (SecurityException)
            {
            }
        }
    }
}
