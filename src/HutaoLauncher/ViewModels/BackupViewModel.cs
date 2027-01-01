using HutaoLauncher.Core.Storage;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

public sealed class BackupViewModel(DataBackup service) : PageViewModel
{
    public Task ExportAsync(string file) => RunAsync(async () =>
    {
        await Task.Run(() => service.Export(file, DateTimeOffset.Now));
        Show($"已备份到 {file}", InfoBarSeverity.Success);
    });

    /// <param name="confirm">检查文件后调用，返回 false 时不恢复。</param>
    public Task RestoreAsync(string file, Func<BackupFile, Task<bool>> confirm) => RunAsync(async () =>
    {
        using var backup = await Task.Run(() => DataBackup.Open(file));
        if (!await confirm(backup))
            return;
        var changed = (await Task.Run(() => service.Restore(backup))).Where(x => x.Added + x.Updated > 0).Select(Describe).ToList();
        Show(changed.Count > 0 ? $"恢复完成。{string.Join("；", changed)}。" : "备份里的记录本机都有，没有需要恢复的内容。", InfoBarSeverity.Success);
    });

    private static string Describe(RestoreCount x) => (x.Added, x.Updated) switch
    {
        (_, 0) => $"{x.Name}新增 {x.Added} 条",
        (0, _) => $"{x.Name}更新 {x.Updated} 条",
        _ => $"{x.Name}新增 {x.Added} 条、更新 {x.Updated} 条",
    };
}
