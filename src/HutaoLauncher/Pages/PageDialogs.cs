using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Pages;

internal static class PageDialogs
{
    // 请求返回时用户可能已经切页。过渡动画期间旧页仍可能有 XamlRoot。
    public static XamlRoot? DialogRoot(this Page page) => page.IsLoaded && ReferenceEquals(page.Frame?.Content, page) ? page.XamlRoot : null;
}
