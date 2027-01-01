using System.Runtime.InteropServices;

namespace HutaoLauncher.Core;

/// <summary>与 Win32 的 RECT 相同。</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct WindowRect(int Left, int Top, int Right, int Bottom);

/// <summary>拖动的是哪条边或哪个角，数值与 WM_SIZING 的 wParam 相同。</summary>
public enum WindowEdge { Left = 1, Right, Top, TopLeft, TopRight, Bottom, BottomLeft, BottomRight }

public static class AspectRatio
{
    /// <summary>调整正在拖动的窗口，让客户区保持比例。对面的边不动。</summary>
    /// <param name="borderWidth">左右边框的总宽度，不算在比例里。</param>
    /// <param name="borderHeight">上下边框的总高度。</param>
    public static WindowRect Fit(WindowRect rect, WindowEdge edge, double ratio, int borderWidth, int borderHeight)
    {
        if (edge is WindowEdge.Top or WindowEdge.Bottom)
            return rect with { Right = rect.Left + (int)Math.Round((rect.Bottom - rect.Top - borderHeight) * ratio) + borderWidth };
        var height = (int)Math.Round((rect.Right - rect.Left - borderWidth) / ratio) + borderHeight;
        return edge is WindowEdge.TopLeft or WindowEdge.TopRight ? rect with { Top = rect.Bottom - height } : rect with { Bottom = rect.Top + height };
    }
}
