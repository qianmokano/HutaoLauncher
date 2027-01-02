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
        if (!Updater.IsStartedByUpdater(args) && !CleanUp())
        {
            Updater.ShowError("正在更新启动器，请稍候。更新完成后会自动打开。");
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    /// <summary>删除上次更新留下的文件；正在更新时返回 false。</summary>
    private static bool CleanUp()
    {
        // 已有启动器在运行时，它可能正在下载更新
        if (EventWaitHandle.TryOpenExisting(App.InstanceName, out var running))
        {
            running.Dispose();
            return true;
        }
        var layout = new UpdateLayout(AppContext.BaseDirectory);
        if (layout.IsLocked())
            return false;
        var database = new Database(Database.DefaultPath);
        if (database.UpdatePending && !Updater.TryFinishInterrupted(layout, database))
            return true;
        layout.CleanUp();
        try
        {
            database.DeleteBackup();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.Log(e);
        }
        return true;
    }
}
