using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher;

/// <summary>WinUI 不允许同时打开两个对话框，否则会抛出异常。所有对话框都从这里显示，后来的等前一个关闭。</summary>
internal static class DialogQueue
{
    private static readonly SemaphoreSlim Turn = new(1, 1);

    /// <summary>代替 <see cref="ContentDialog.ShowAsync()"/>，只能在界面线程调用。没有其他对话框时立即显示。</summary>
    public static async Task<ContentDialogResult> ShowInTurnAsync(this ContentDialog dialog)
    {
        await Turn.WaitAsync();
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            Turn.Release();
        }
    }
}
