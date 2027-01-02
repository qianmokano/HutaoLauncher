using System.ComponentModel;
using System.Diagnostics;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Update;

/// <summary>
/// 更新的最后一步，由解压出的新版程序在加载界面之前执行：
/// 等旧版退出 → 替换文件 → 启动新版 → 新版没有正常打开时还原。
/// </summary>
public static class Updater
{
    private const string ApplyArgument = "--apply-update";
    private const string ReadyArgument = "--update-ready";
    public const string FailedArgument = "--update-failed";
    /// <summary>与 HutaoLauncher.iss 共用，安装、卸载或更新期间持有。</summary>
    private const string MaintenanceName = @"Global\HutaoLauncher.Maintenance";

    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(60);
    /// <summary>首次启动要等杀毒软件扫描，留得宽一些。</summary>
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(60);

    /// <summary>旧版调用：启动新版程序来替换自己。返回后应尽快退出。</summary>
    public static void Start(UpdateLayout layout) => Launch(layout.New, ApplyArgument, $"{Environment.ProcessId}");

    /// <summary>是更新模式时执行并返回 true，调用方应直接退出。</summary>
    public static bool TryRun(string[] args, string baseDirectory, string databasePath, Action<Exception> log)
    {
        if (args is not [ApplyArgument, var id] || !int.TryParse(id, out var processId))
            return false;
        if (UpdateLayout.FromNew(baseDirectory) is not { } layout)
            return true;
        try
        {
            // 旧版退出后安装和卸载也不能同时修改程序文件。
            using var maintenance = new Mutex(false, MaintenanceName);
            try
            {
                if (!maintenance.WaitOne(0))
                    throw new IOException("正在安装、卸载或更新启动器，请稍后重试。");
            }
            catch (AbandonedMutexException)
            {
                // 前一个进程意外退出，当前线程已取得互斥锁。
            }
            try
            {
                using var _ = layout.Lock();
                Run(layout, processId, new Database(databasePath), log);
            }
            finally
            {
                maintenance.ReleaseMutex();
            }
        }
        catch (Exception e)
        {
            log(e);
            ShowError($"更新没有完成，启动器可能无法打开。请重新下载并运行安装程序；如果用的是压缩包，请解压覆盖到 {layout.Target}。\n\n{e.Message}");
        }
        return true;
    }

    /// <summary>正在安装、卸载或更新。只检查，不会一直占用。</summary>
    /// <param name="timeout">最多等它结束多久。</param>
    public static bool IsUnderMaintenance(TimeSpan timeout, string name = MaintenanceName)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var maintenance))
                return false;
            using (maintenance)
            {
                try
                {
                    if (!maintenance.WaitOne(timeout))
                        return true;
                }
                catch (AbandonedMutexException)
                {
                    // 上次意外退出，当前线程已取得互斥锁。
                }
                maintenance.ReleaseMutex();
                return false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // 只在安装、卸载或更新期间存在，没有权限打开也说明正在进行
            return true;
        }
    }

    private static void Run(UpdateLayout layout, int processId, Database database, Action<Exception> log)
    {
        var swap = new FileSwap(layout);
        var backedUp = false;
        try
        {
            WaitForExit(processId);
            // 游戏可能仍在使用旧版的解锁组件
            if (GameSession.IsGameRunningInAnySession())
                throw new InvalidOperationException("游戏正在运行，没有更新。");
            database.Backup();
            database.BeginUpdate();
            backedUp = true;
            swap.Apply();
            StartNew(layout);
        }
        catch (Exception e)
        {
            log(e);
            if (backedUp)
                Rollback(swap.Rollback, database);
            Launch(layout.Target, FailedArgument).Dispose();
            return;
        }
        // 新版已经启动，清理失败也不能再替换运行中的文件。
        database.FinishUpdate();
        InstalledApp.SetVersion(layout.Target, typeof(Updater).Assembly.GetName().Version!, log);
    }

    internal static void Rollback(Action restoreFiles, Database database)
    {
        var errors = new List<Exception>();
        foreach (var restore in new Action[] { restoreFiles, database.RestoreIfUpgraded })
        {
            try { restore(); }
            catch (Exception e) { errors.Add(e); }
        }
        if (errors.Count > 0)
            throw new AggregateException("还原未完成，已保留更新备份。", errors);
        database.FinishUpdate();
    }

    /// <summary>
    /// 更新曾经中断（例如断电）时，由正在运行的启动器调用。程序完整、数据也能使用，说明已经重新安装，
    /// 或只差最后的收尾，可以结束这次更新；否则返回 false，保留备份。
    /// </summary>
    public static bool TryFinishInterrupted(UpdateLayout layout, Database database)
    {
        if (!layout.IsComplete() || !database.IsSupported())
            return false;
        try
        {
            database.FinishUpdate();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.WaitForExit(ExitTimeout))
                throw new TimeoutException("旧版启动器没有退出。");
        }
        catch (ArgumentException)
        {
            // 已经退出
        }
    }

    private static void StartNew(UpdateLayout layout)
    {
        var name = $@"Local\HutaoLauncher.Ready.{Guid.NewGuid():N}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        using var process = Launch(layout.Target, ReadyArgument, name);
        var clock = Stopwatch.StartNew();
        while (!ready.WaitOne(200))
        {
            // 退出前可能刚发出信号
            if (process.HasExited && !ready.WaitOne(0))
                throw new InvalidOperationException($"新版启动后立即退出（0x{process.ExitCode:X8}）。");
            if (clock.Elapsed < ReadyTimeout)
                continue;
            process.Kill();
            process.WaitForExit();
            throw new TimeoutException("新版没有正常打开。");
        }
    }

    /// <summary>新版打开窗口后调用，告诉更新程序不用还原。</summary>
    public static void SignalReady(string[] args)
    {
        if (args is not [ReadyArgument, var name])
            return;
        try
        {
            using var ready = EventWaitHandle.OpenExisting(name);
            ready.Set();
        }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
        {
            // 更新程序已经退出
        }
    }

    /// <summary>由更新程序启动。这时它还没有退出，不能清理更新目录。</summary>
    public static bool IsStartedByUpdater(string[] args) => args is [ReadyArgument, _] or [FailedArgument];

    /// <summary>更新程序没有界面，用系统对话框显示错误。</summary>
    public static void ShowError(string message) => Native.MessageBoxW(0, message, "HutaoLauncher", 0x10);

    private static Process Launch(string folder, params string[] args)
        => Process.Start(new ProcessStartInfo(Path.Combine(folder, UpdateLayout.ExeName), args)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
        }) ?? throw new Win32Exception("启动器进程没有启动");
}
