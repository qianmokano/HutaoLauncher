using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Events;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace HutaoLauncher.ViewModels;

public sealed record BannerItem(ImageSource Image, string Url);

/// <summary>启动页的官方背景和资讯，跟随选中的客户端。</summary>
public sealed partial class NewsViewModel(LauncherNewsClient client) : ObservableObject
{
    private LauncherNews? _news;
    private string? _backgroundFile;
    private int _version;

    /// <summary>没有时显示启动器自己的背景。</summary>
    [ObservableProperty]
    public partial ImageSource? Background { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<BannerItem> Banners { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LauncherPost> Activities { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LauncherPost> Announcements { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LauncherPost> Infos { get; private set; } = [];

    /// <summary>先显示缓存，过期时再联网更新。</summary>
    public async Task RefreshAsync()
    {
        // 查询期间切换过客户端或关闭了显示时，旧的结果不再使用
        var version = ++_version;
        if (!App.ViewModel.ShowNews)
        {
            Show(null, null);
            App.ViewModel.Accent = null;
            return;
        }
        // 没有找到游戏时显示国服的
        var isGlobal = App.ViewModel.SelectedGame?.Region == GameRegion.Global;
        var (news, file) = await Task.Run(() => client.Load(isGlobal) is { } x ? (x, client.FindBackground(x)) : (null, null));
        if (version != _version)
            return;
        Show(news, file);
        news = await Task.Run(() => client.GetAsync(isGlobal, DateTimeOffset.Now));
        if (version != _version || news is null)
            return;
        // 新背景下载完之前继续显示原来的
        Show(news, _backgroundFile);
        file = await Task.Run(() => client.GetBackgroundAsync(news, DateTimeOffset.Now));
        if (version == _version && file is not null)
            Show(news, file);
    }

    private void Show(LauncherNews? news, string? background)
    {
        // 没有变化时不重新加载，避免闪烁
        if (background != _backgroundFile)
        {
            _backgroundFile = background;
            Background = background is null ? null : new BitmapImage(new Uri(background));
            if (background is not null)
                _ = UpdateAccentAsync(background);
        }
        if (ReferenceEquals(news, _news))
            return;
        _news = news;
        Banners = [.. (news?.Banners ?? []).Select(x => new BannerItem(new BitmapImage(new Uri(x.ImageUrl)), x.Url))];
        Activities = news?.Activities ?? [];
        Announcements = news?.Announcements ?? [];
        Infos = news?.Infos ?? [];
    }

    private async Task UpdateAccentAsync(string file)
    {
        Rgb? color;
        try
        {
            color = await Task.Run(() => PickColorAsync(file));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            // 图片打不开时也显示不出来，与没有背景时一样
            color = null;
        }
        if (file == _backgroundFile)
            App.ViewModel.Accent = color;
    }

    private static async Task<Rgb?> PickColorAsync(string file)
    {
        using var stream = File.OpenRead(file);
        var decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());
        // 缩小后颜色已经够用，也快得多
        var transform = new BitmapTransform { ScaledWidth = 96, ScaledHeight = 54, InterpolationMode = BitmapInterpolationMode.Fant };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return AccentPalette.Pick(pixels.DetachPixelData());
    }
}
