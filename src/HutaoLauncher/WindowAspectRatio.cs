using System.Runtime.InteropServices;
using HutaoLauncher.Core;
using Microsoft.UI.Xaml;

namespace HutaoLauncher;

/// <summary>拖动边框时保持窗口的比例，并通知显示缩放的变化。WinUI 没有对应的设置，只能处理窗口消息。最大化和贴靠不受影响。</summary>
internal static class WindowAspectRatio
{
    private const uint WM_SIZING = 0x0214;
    private const uint WM_DPICHANGED = 0x02E0;

    private delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);

    /// <summary>系统只保存函数指针，要自己留住委托，否则会被回收。</summary>
    private static SubclassProc? _proc;

    /// <param name="scaleChanging">显示缩放变化、窗口还没有调整大小时调用。</param>
    /// <param name="scaleChanged">窗口调整大小后调用，参数是新的缩放。</param>
    public static void Lock(Window window, double ratio, Action scaleChanging, Action<double> scaleChanged)
    {
        var appWindow = window.AppWindow;
        _proc = (handle, message, wParam, lParam, _, _) =>
        {
            if (message == WM_DPICHANGED)
            {
                scaleChanging();
                var result = DefSubclassProc(handle, message, wParam, lParam);
                scaleChanged((wParam & 0xFFFF) / 96.0);
                return result;
            }
            if (message != WM_SIZING)
                return DefSubclassProc(handle, message, wParam, lParam);
            var (size, client) = (appWindow.Size, appWindow.ClientSize);
            var rect = AspectRatio.Fit(Marshal.PtrToStructure<WindowRect>(lParam), (WindowEdge)wParam, ratio, size.Width - client.Width, size.Height - client.Height);
            Marshal.StructureToPtr(rect, lParam, false);
            return 1;
        };
        SetWindowSubclass(WinRT.Interop.WindowNative.GetWindowHandle(window), _proc, 1, 0);
    }

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);
}
