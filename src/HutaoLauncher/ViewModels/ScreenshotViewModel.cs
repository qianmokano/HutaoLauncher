using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HutaoLauncher.ViewModels;

/// <summary>图片在列表项显示时才读取，截图很多时也不会占用大量内存。</summary>
public sealed class ScreenshotItem(Screenshot source)
{
    private const int ThumbnailWidth = 480;

    public Screenshot Source => source;
    public string Name => source.Name;
    public string Time => $"{source.Time:yyyy/MM/dd HH:mm}";
    public ImageSource Thumbnail => new BitmapImage { DecodePixelWidth = ThumbnailWidth, UriSource = new Uri(source.File) };
    public ImageSource Image => new BitmapImage(new Uri(source.File));
}

public sealed partial class ScreenshotViewModel : PageViewModel
{
    private GameInstall? _game;

    [ObservableProperty]
    public partial IReadOnlyList<ScreenshotItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool CanOpenFolder { get; private set; }

    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    public Task RefreshAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        _game = App.ViewModel.SelectedGame;
        var game = _game;
        var (items, exists) = game is null ? ([], false) : await Task.Run(() => (Screenshots.Load(game), Directory.Exists(Screenshots.FolderOf(game))));
        // 没有变化时保留滚动位置
        if (!items.SequenceEqual(Items.Select(x => x.Source)))
            Items = [.. items.Select(x => new ScreenshotItem(x))];
        CanOpenFolder = exists;
        IsEmpty = items.Count == 0;
        CountText = game is null ? "请先在“启动”页选择游戏客户端" : $"{game.RegionName}，共 {items.Count} 张";
    }

    public Task RecycleAsync(IReadOnlyList<ScreenshotItem> items) => RunAsync(async () =>
    {
        try
        {
            await Task.Run(() => Screenshots.Recycle([.. items.Select(x => x.Source)]));
        }
        finally
        {
            // 中途失败时，一部分可能已经移走
            await LoadAsync();
        }
        Show($"已把 {items.Count} 张移到回收站。", InfoBarSeverity.Success);
    });

    public void OpenFolder() => Try(() =>
    {
        if (_game is not null)
            Screenshots.OpenFolder(_game);
    });

    public void ShowInFolder(ScreenshotItem item) => Try(() => Screenshots.ShowInFolder(item.Source));

    public void ShowCopied(int count) => Show($"已复制 {count} 张，可以粘贴到文件夹或聊天窗口。", InfoBarSeverity.Success);

    public void ShowError(string message) => Show(message, InfoBarSeverity.Error);

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            ShowError(e.Message);
        }
    }
}
