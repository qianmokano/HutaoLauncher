using System.Runtime.InteropServices;
using HutaoLauncher.Core;
using Microsoft.UI.Xaml;

namespace HutaoLauncher;

/// <summary>拖动边框时保持窗口的比例。WinUI 没有对应的设置，只能处理窗口消息。最大化和贴靠不受影响。</summary>
internal static class WindowAspectRatio
{
    private const uint WM_SIZING = 0x0214;

    private delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);

    /// <summary>系统只保存函数指针，要自己留住委托，否则会被回收。</summary>
    private static SubclassProc? _proc;

    public static void Lock(Window window, double ratio)
    {
        var appWindow = window.AppWindow;
        _proc = (handle, message, wParam, lParam, _, _) =>
        {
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
