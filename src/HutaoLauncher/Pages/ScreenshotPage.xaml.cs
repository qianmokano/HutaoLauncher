using System.Runtime.InteropServices;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace HutaoLauncher.Pages;

public sealed partial class ScreenshotPage : Page
{
    public ScreenshotViewModel ViewModel { get; } = new();

    public ScreenshotPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.RefreshAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => ViewModel.OpenFolder();

    // ---- 查看大图 ----
    private ScreenshotItem? Current => Flip.SelectedItem as ScreenshotItem;

    private void Item_Click(object sender, ItemClickEventArgs e)
    {
        Flip.ItemsSource = ViewModel.Items;
        Flip.SelectedItem = e.ClickedItem;
        Viewer.Visibility = Visibility.Visible;
        // 之后可以用方向键切换，Esc 关闭
        Flip.Focus(FocusState.Programmatic);
    }

    private void Flip_Changed(object sender, SelectionChangedEventArgs e)
    {
        ViewerTitle.Text = Current is { } item ? $"{item.Time} · {item.Name}" : "";
        CopyButton.Content = "复制";
    }

    private void CloseViewer()
    {
        var item = Current;
        Viewer.Visibility = Visibility.Collapsed;
        // 释放大图
        Flip.ItemsSource = null;
        if (item is not null)
            Gallery.ScrollIntoView(item);
        Gallery.Focus(FocusState.Programmatic);
    }

    private void CloseViewer_Click(object sender, RoutedEventArgs e) => CloseViewer();

    private void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = Viewer.Visibility == Visibility.Visible;
        if (args.Handled)
            CloseViewer();
    }

    private void ShowInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } item)
            ViewModel.ShowInFolder(item);
    }

    /// <summary>同时复制图片和文件，既能粘贴到聊天窗口，也能粘贴到文件夹。</summary>
    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } item)
            return;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(item.Source.File);
            var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            data.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
            data.SetStorageItems([file]);
            Clipboard.SetContent(data);
            // 启动器关闭后仍能粘贴
            Clipboard.Flush();
            if (Current == item)
                CopyButton.Content = "已复制";
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or COMException)
        {
            CloseViewer();
            ViewModel.ShowError($"没有复制：{x.Message}");
        }
    }
}
