using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace HutaoLauncher;

/// <summary>只截启动器窗口，保留系统合成的亚克力效果，不截桌面、光标或其他窗口。</summary>
internal sealed class WindowCapture(MainWindow window) : IDisposable
{
    private readonly GraphicsCaptureItem _item = ForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
    private readonly CanvasDevice _device = new();

    internal async Task SaveAsync(string name)
    {
        // 等页面切换和侧栏动画结束。
        await Task.Delay(900);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _item.Size);
        using var session = pool.CreateCaptureSession(_item);
        session.IsCursorCaptureEnabled = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += (_, _) => ready.TrySetResult();
        session.StartCapture();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
        using var frame = pool.TryGetNextFrame() ?? throw new InvalidOperationException("没有捕获到窗口画面。");
        using var image = CanvasBitmap.CreateFromDirect3D11Surface(_device, frame.Surface);
        await image.SaveAsync(Path.Combine(AppContext.BaseDirectory, name), CanvasBitmapFileFormat.Png);
    }

    public void Dispose() => _device.Dispose();

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint hwnd, in Guid iid);
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern nint WindowsCreateString(string value, int length);

    [DllImport("combase.dll", PreserveSig = false)]
    private static extern void WindowsDeleteString(nint value);

    [DllImport("combase.dll", PreserveSig = false)]
    private static extern void RoGetActivationFactory(nint name, in Guid iid, out IGraphicsCaptureItemInterop factory);

    private static GraphicsCaptureItem ForWindow(nint hwnd)
    {
        const string type = "Windows.Graphics.Capture.GraphicsCaptureItem";
        var name = WindowsCreateString(type, type.Length);
        try
        {
            RoGetActivationFactory(name, typeof(IGraphicsCaptureItemInterop).GUID, out var factory);
            var item = factory.CreateForWindow(hwnd, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
            try
            {
                return GraphicsCaptureItem.FromAbi(item);
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            WindowsDeleteString(name);
        }
    }
}
