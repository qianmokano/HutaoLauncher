using HutaoLauncher.Core.Update;

namespace HutaoLauncher.Core;

internal static class AppData
{
    // 更新测试只修改发布副本的 runtimeconfig，更新程序和新旧启动器共用该副本的数据目录。
    internal static string Folder { get; } = Resolve(AppContext.BaseDirectory,
        AppContext.TryGetSwitch("HutaoLauncher.UpdateTest", out var test) && test);

    internal static string Resolve(string folder, bool test) => test
        ? Path.Combine(UpdateLayout.FromNew(folder)?.Target ?? folder, ".test-data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoLauncher");
}
