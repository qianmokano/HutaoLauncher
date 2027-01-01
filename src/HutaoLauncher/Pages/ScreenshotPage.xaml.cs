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

    // ---- 多选 ----
    private bool CanSelect(bool isEmpty, bool isIdle) => !isEmpty && isIdle;

    private List<ScreenshotItem> Selected => [.. Gallery.SelectedItems.OfType<ScreenshotItem>()];

    private void BeginSelection_Click(object sender, RoutedEventArgs e) => SetSelecting(true);

    private void EndSelection_Click(object sender, RoutedEventArgs e) => SetSelecting(false);

    private void SetSelecting(bool value)
    {
        Gallery.SelectionMode = value ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
        // 多选时点击是选中，不打开大图
        Gallery.IsItemClickEnabled = !value;
        SelectionBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        NormalBar.Visibility = RefreshButton.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        UpdateSelection();
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var count = Gallery.SelectedItems.Count;
        CopySelectedButton.IsEnabled = RecycleButton.IsEnabled = count > 0;
        CopySelectedButton.Content = count > 0 ? $"复制（{count}）" : "复制";
        SelectAllButton.Content = count > 0 && count == ViewModel.Items.Count ? "取消全选" : "全选";
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (Gallery.SelectedItems.Count == ViewModel.Items.Count)
            Gallery.SelectedItems.Clear();
        else
            Gallery.SelectAll();
    }

    private async void CopySelected_Click(object sender, RoutedEventArgs e)
    {
        var items = Selected;
        if (items.Count > 0 && await CopyAsync(items))
            ViewModel.ShowCopied(items.Count);
    }

    private async void Recycle_Click(object sender, RoutedEventArgs e)
    {
        var items = Selected;
        if (items.Count == 0 || !ViewModel.IsIdle)
            return;
        SetSelecting(false);
        await ViewModel.RecycleAsync(items);
    }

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

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } item)
            return;
        if (!await CopyAsync([item]))
            CloseViewer();
        else if (Current == item)
            CopyButton.Content = "已复制";
    }

    /// <summary>复制文件；只有一张时同时复制图片，既能粘贴到聊天窗口，也能粘贴到文件夹。</summary>
    private async Task<bool> CopyAsync(IReadOnlyList<ScreenshotItem> items)
    {
        try
        {
            var files = new List<StorageFile>();
            foreach (var item in items)
                files.Add(await StorageFile.GetFileFromPathAsync(item.Source.File));
            var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            if (files is [var file])
                data.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
            data.SetStorageItems(files);
            Clipboard.SetContent(data);
            // 启动器关闭后仍能粘贴
            Clipboard.Flush();
            return true;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or COMException)
        {
            ViewModel.ShowError($"没有复制：{x.Message}");
            return false;
        }
    }
}
