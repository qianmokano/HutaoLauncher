// 按 34736384/genshin-fps-unlock (MIT) 的 IpcService 移植。
// 协议的另一端是 external/genshin-fps-unlock/UnlockerStub/dllmain.cpp。
using System.ComponentModel;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HutaoLauncher.Core;

public sealed class UnlockException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>把上游的 UnlockerStub 载入游戏，并通过共享内存传递目标帧率。</summary>
public sealed class FpsUnlocker : IDisposable
{
    // 以下常量必须和上游源码一致，由 StubContractTests 校验
    internal const string SharedMemoryName = @"Global\2DE95FDC-6AB7-4593-BFE6-760DD4AB422B";
    internal const string WindowClass = "UnityWndClass";
    internal const string HookExport = "WndProc";
    internal const string ErrorTitle = "[FPS Unlocker] Error";
    internal const int StatusOffset = 0;
    internal const int FramerateOffset = 4;
    internal const int PowerSaveOffset = 8;
    internal const int MobileUiOffset = 9;
    internal const byte StatusError = 1;
    internal const byte StatusReady = 2;

    /// <summary>关闭解锁后写回的游戏默认上限。</summary>
    public const int DefaultFps = 60;

    private static readonly TimeSpan StubTimeout = TimeSpan.FromSeconds(20);

    private readonly string _stubPath;
    private readonly Lock _lock = new();
    private MemoryMappedFile? _memory;
    private MemoryMappedViewAccessor? _view;
    private nint _module;

    public FpsUnlocker(string? stubPath = null)
        => _stubPath = stubPath ?? Path.Combine(AppContext.BaseDirectory, "UnlockerStub.dll");

    /// <summary>发布新的目标帧率。尚未附加到游戏时不做任何事。</summary>
    public void Update(LauncherSettings settings)
    {
        lock (_lock)
        {
            if (_view is null)
                return;
            _view.Write(FramerateOffset, settings.UnlockFps ? settings.TargetFps : DefaultFps);
            _view.Write(PowerSaveOffset, settings.UnlockFps && settings.PowerSave);
            _view.Write(MobileUiOffset, false);
        }
    }

    /// <summary>组件是否正在游戏里运行。</summary>
    public bool IsReady => Status == StatusReady;

    /// <summary>接管上一个启动器留在游戏里的组件并写入当前设置；没有时不做任何事，也不会载入组件。</summary>
    public void Adopt(LauncherSettings settings)
    {
        lock (_lock)
        {
            if (_view is null)
            {
                try
                {
                    _memory ??= MemoryMappedFile.OpenExisting(SharedMemoryName);
                }
                catch (FileNotFoundException)
                {
                    return;
                }
                _view = _memory.CreateViewAccessor();
            }
        }
        Update(settings);
    }

    /// <summary>阻塞直到组件在游戏内就绪，失败时抛出 <see cref="UnlockException"/>。</summary>
    public void Attach(nint window, Process game, LauncherSettings settings)
    {
        lock (_lock)
        {
            _memory ??= MemoryMappedFile.CreateOrOpen(SharedMemoryName, 4096);
            _view ??= _memory.CreateViewAccessor();
        }
        Update(settings);

        // 启动器重开而游戏没关：组件还在游戏里运行，直接接管
        if (Status == StatusReady)
            return;
        // 组件在这个游戏进程里已经失败过，它不会再次初始化，重试只会等到超时
        if (Status == StatusError || FindErrorDialog(game.Id) != 0)
            throw Incompatible();
        // 组件由上一个启动器载入却没有就绪，说明它已经失败并停止，状态随那个启动器一起丢失了
        if (_module == 0 && IsStubLoaded(game))
            throw Incompatible();
        Status = 0;

        if (_module == 0)
        {
            try
            {
                _module = NativeLibrary.Load(_stubPath);
            }
            catch (Exception e) when (e is DllNotFoundException or BadImageFormatException)
            {
                throw new UnlockException("无法加载 UnlockerStub.dll，可能被杀毒软件隔离了。", e);
            }
        }

        var threadId = Native.GetWindowThreadProcessId(window, out _);
        if (threadId == 0 || !NativeLibrary.TryGetExport(_module, HookExport, out var proc))
            throw new UnlockException("找不到游戏窗口线程或组件入口。");

        var hook = Native.SetWindowsHookExW(Native.WH_GETMESSAGE, proc, _module, threadId);
        if (hook == 0)
            throw new UnlockException($"安装窗口钩子失败：{new Win32Exception().Message}");

        try
        {
            // 唤醒窗口线程，让系统立刻把组件载入游戏
            if (!Native.PostThreadMessageW(threadId, 0, 0, 0))
                throw new UnlockException($"通知游戏窗口失败：{new Win32Exception().Message}");
            WaitForStub(game);
        }
        finally
        {
            Native.UnhookWindowsHookEx(hook);
        }
    }

    private void WaitForStub(Process game)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            switch (Status)
            {
                case StatusReady: return;
                case StatusError: throw Incompatible();
            }
            // 组件先弹错误框，用户关闭后才写入 Error；框可能被全屏游戏挡住，所以不等它关闭
            if (FindErrorDialog(game.Id) != 0)
                throw Incompatible();
            if (game.HasExited)
                throw new UnlockException("游戏已退出。");
            if (clock.Elapsed > StubTimeout)
                throw new UnlockException("解锁组件没有响应。");
            Thread.Sleep(200);
        }
    }

    private bool IsStubLoaded(Process game)
    {
        try
        {
            game.Refresh();
            var name = Path.GetFileName(_stubPath);
            return game.Modules.Cast<ProcessModule>().Any(x => name.Equals(x.ModuleName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Win32Exception)
        {
            // 读不到模块列表时照常尝试，最坏只是等到超时
            return false;
        }
    }

    private static UnlockException Incompatible() => new("解锁组件与当前游戏版本不兼容，需要等待上游适配。");

    /// <summary>查找组件在游戏进程里弹出的错误框。</summary>
    internal static nint FindErrorDialog(int processId)
    {
        nint dialog = 0;
        while ((dialog = Native.FindWindowExW(0, dialog, "#32770", ErrorTitle)) != 0)
        {
            Native.GetWindowThreadProcessId(dialog, out var pid);
            if (pid == processId)
                break;
        }
        return dialog;
    }

    /// <summary>游戏退出后清除状态，否则下次启动会误以为组件已就绪。</summary>
    public void OnGameExited() => Status = 0;

    private byte Status
    {
        get { lock (_lock) return _view?.ReadByte(StatusOffset) ?? 0; }
        set { lock (_lock) _view?.Write(StatusOffset, value); }
    }

    /// <summary>查找进程中可见的 Unity 主窗口。</summary>
    public static nint FindGameWindow(int processId)
    {
        nint result = 0;
        var name = new char[64];
        Native.EnumWindows((hWnd, _) =>
        {
            Native.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != processId || !Native.IsWindowVisible(hWnd))
                return true;
            var length = Native.GetClassNameW(hWnd, name, name.Length);
            if (!name.AsSpan(0, length).SequenceEqual(WindowClass))
                return true;
            result = hWnd;
            return false;
        }, 0);
        return result;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _view?.Dispose();
            _memory?.Dispose();
            _view = null;
            _memory = null;
        }
        if (_module != 0)
            NativeLibrary.Free(_module);
        _module = 0;
    }
}
