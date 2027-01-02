using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Update;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace HutaoLauncher;

public static class Program
{
    public static string[] Arguments { get; private set; } = [];

    [STAThread]
    private static void Main(string[] args)
    {
        Arguments = args;
        // 不能依赖界面，新版界面打不开时还要靠这里还原
        if (Updater.TryRun(args, AppContext.BaseDirectory, Database.DefaultPath, App.Log))
            return;
        if (!Updater.IsStartedByUpdater(args) && CleanUp() is { } blocker)
        {
            Updater.ShowError(blocker);
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    /// <summary>安装程序打开启动器后，还要一小会儿才退出。</summary>
    private static readonly TimeSpan MaintenanceTimeout = TimeSpan.FromSeconds(5);

    /// <summary>删除上次更新留下的文件；正在安装、卸载或更新，不能打开时返回原因。</summary>
    private static string? CleanUp()
    {
        // 已有启动器在运行时，它可能正在下载更新
        if (EventWaitHandle.TryOpenExisting(App.InstanceName, out var running))
        {
            running.Dispose();
            return null;
        }
        var layout = new UpdateLayout(AppContext.BaseDirectory);
        if (layout.IsLocked())
            return "正在更新启动器，请稍候。更新完成后会自动打开。";
        // 这时打开会占用程序文件，使安装中断
        if (Updater.IsUnderMaintenance(MaintenanceTimeout))
            return "正在安装、卸载或更新启动器，请等它完成后再打开。";
        var database = new Database(Database.DefaultPath);
        if (database.UpdatePending && !Updater.TryFinishInterrupted(layout, database))
            return null;
        layout.CleanUp();
        try
        {
            database.DeleteBackup();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.Log(e);
        }
        return null;
    }
}
