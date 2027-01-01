namespace HutaoLauncher.Core.Tests;

public sealed class AspectRatioTests
{
    [Theory]
    // 边框宽 16、高 8，客户区 1600x900 时窗口是 1616x908
    [InlineData(WindowEdge.Right, 100, 100, 1716, 500, 100, 100, 1716, 1008)]
    [InlineData(WindowEdge.Left, 100, 100, 1716, 500, 100, 100, 1716, 1008)]
    [InlineData(WindowEdge.BottomRight, 100, 100, 1716, 500, 100, 100, 1716, 1008)]
    [InlineData(WindowEdge.TopLeft, 100, 700, 1716, 1008, 100, 100, 1716, 1008)]
    [InlineData(WindowEdge.Bottom, 100, 100, 300, 1008, 100, 100, 1716, 1008)]
    [InlineData(WindowEdge.Top, 100, 100, 300, 1008, 100, 100, 1716, 1008)]
    public void Keeps_client_area_ratio(WindowEdge edge, int l, int t, int r, int b, int left, int top, int right, int bottom)
        => Assert.Equal(new WindowRect(left, top, right, bottom), AspectRatio.Fit(new WindowRect(l, t, r, b), edge, 16.0 / 9, 16, 8));
}
