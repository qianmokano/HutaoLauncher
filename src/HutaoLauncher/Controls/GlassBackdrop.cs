using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HutaoLauncher.Controls;

/// <summary>
/// 透出窗口后面内容的亚克力背景。自带的 DesktopAcrylicBackdrop 几乎不透明，而且窗口失去焦点后会变成纯色。
/// 系统关闭了透明效果或打开节电模式时，仍会自动换成纯色。
/// </summary>
public sealed partial class GlassBackdrop : SystemBackdrop
{
    private readonly SystemBackdropConfiguration _configuration = new() { IsInputActive = true };
    /// <summary>框架维护的配置，主题变化时会更新。</summary>
    private SystemBackdropConfiguration? _default;
    private DesktopAcrylicController? _controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        _default = GetDefaultSystemBackdropConfiguration(target, root);
        _controller = new DesktopAcrylicController();
        Update();
        _controller.SetSystemBackdropConfiguration(_configuration);
        _controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        _controller?.Dispose();
        _controller = null;
        _default = null;
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root)
        // 这时不能再用 target 查询配置，会抛出异常
        => Update();

    /// <summary>主题和高对比度跟随窗口，只有焦点状态固定。</summary>
    private void Update()
    {
        if (_default is null || _controller is null)
            return;
        _configuration.Theme = _default.Theme;
        _configuration.IsHighContrast = _default.IsHighContrast;
        // 设置过颜色后不再跟随主题，切换主题时先还原
        _controller.ResetProperties();
        _controller.Kind = DesktopAcrylicKind.Thin;
        if (_default.Theme != SystemBackdropTheme.Dark)
            return;
        // 深色的默认值偏亮，后面是浅色内容时白字看不清
        _controller.TintColor = Color.FromArgb(255, 0x20, 0x20, 0x20);
        _controller.FallbackColor = Color.FromArgb(255, 0x20, 0x20, 0x20);
        _controller.TintOpacity = 0.5f;
        _controller.LuminosityOpacity = 0.6f;
    }
}
