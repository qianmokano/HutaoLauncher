using System.Runtime.InteropServices;

namespace HutaoLauncher.Core;

internal static class Native
{
    public const int WH_GETMESSAGE = 3;

    public delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint FindWindowExW(nint parent, nint after, string className, string title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassNameW(nint hWnd, [Out] char[] name, int maxCount);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint hWnd);

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] path, ref uint length);

    /// <summary>开机以来的时间，不含睡眠和休眠，单位是 100 纳秒。</summary>
    [DllImport("kernel32.dll")]
    public static extern bool QueryUnbiasedInterruptTime(out ulong time);

    /// <summary>开机以来的时间，含睡眠和休眠，单位是 100 纳秒。</summary>
    [DllImport("kernelbase.dll")]
    private static extern void QueryInterruptTime(out ulong time);

    /// <summary>POWER_INFORMATION_LEVEL 的 LastWakeTime，返回唤醒时的 <see cref="QueryInterruptTime"/>。</summary>
    private const int LastWakeTime = 14;

    [DllImport("powrprof.dll")]
    private static extern int CallNtPowerInformation(int level, nint input, uint inputLength, out ulong output, uint outputLength);

    /// <summary>最近一次从睡眠或休眠唤醒后过了多久；开机后没有睡眠过或取不到时为 null。</summary>
    public static TimeSpan? SinceLastWake()
    {
        if (CallNtPowerInformation(LastWakeTime, 0, 0, out var wake, sizeof(ulong)) != 0 || wake == 0)
            return null;
        QueryInterruptTime(out var now);
        return wake <= now ? TimeSpan.FromTicks((long)(now - wake)) : null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int MessageBoxW(nint owner, string text, string caption, uint type);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetWindowsHookExW(int hook, nint proc, nint module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostThreadMessageW(uint threadId, uint message, nint wParam, nint lParam);
}
