using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace HutaoLauncher.Pages;

internal static class ExePicker
{
    /// <summary>让用户选择程序，不被接受时说明应该选什么。</summary>
    public static async Task PickAsync(Page page, Func<string, bool> accept, string hint)
    {
        // Windows App SDK 的选择器支持以管理员身份运行的程序
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { FileTypeFilter = { ".exe" } };
        var file = await picker.PickSingleFileAsync();
        if (file is null || page.DialogRoot() is not { } root || accept(file.Path))
            return;
        await new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = "不是正确的程序",
            Content = hint,
            CloseButtonText = "好",
        }.ShowInTurnAsync();
    }
}
