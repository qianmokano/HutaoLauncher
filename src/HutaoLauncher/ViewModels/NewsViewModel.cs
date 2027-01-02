using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Events;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Networking.Connectivity;

namespace HutaoLauncher.ViewModels;

public sealed record BannerItem(ImageSource Image, string Url);

/// <param name="Name">官方没有给出名称，只用于朗读。</param>
public sealed record BackgroundItem(LauncherBackground Background, string Name, ImageSource Thumbnail)
{
    public bool HasVideo => Background.HasVideo;
}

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
            Show(null, null, null);
            App.ViewModel.Accent = null;
            return;
        }
        // 没有找到游戏时显示国服的
        var isGlobal = App.ViewModel.SelectedGame?.Region == GameRegion.Global;
        var (news, file) = await Task.Run(() => client.Load(isGlobal) is { } x ? (x, client.FindBackground(Selected(x))) : (null, null));
        if (version != _version)
            return;
        Show(news, file, file is null ? null : Selected(news!));
        news = await Task.Run(() => client.GetAsync(isGlobal, DateTimeOffset.Now));
        if (version != _version || news is null)
            return;
        // 新背景下载完之前继续显示原来的
        Show(news, _backgroundFile, Current);
        var selected = Selected(news);
        file = await Task.Run(() => client.GetBackgroundAsync(selected, DateTimeOffset.Now));
        // 下载期间用户可能选了另一张
        if (version == _version && file is not null && selected == Selected(news))
            Show(news, file, selected);
    }

    private static LauncherBackground? Selected(LauncherNews news) => news.Select(App.ViewModel.GetBackground(news.IsGlobal));

    // ---- 切换背景 ----
    /// <summary>有其他背景可选，或有动态背景可以开关。</summary>
    [ObservableProperty]
    public partial bool CanSelectBackground { get; private set; }

    [ObservableProperty]
    public partial bool HasVideo { get; private set; }

    /// <summary>正在显示的背景。</summary>
    [ObservableProperty]
    public partial LauncherBackground? Current { get; private set; }

    /// <summary>动态背景没有播放的原因，正常时为空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideoProblem))]
    public partial string VideoProblem { get; set; } = "";

    public bool HasVideoProblem => VideoProblem.Length > 0;

    /// <summary>取得动态背景，按流量计费的网络上只使用已经下载过的。</summary>
    public async Task<BackgroundVideo?> GetVideoAsync(LauncherBackground background, CancellationToken ct)
    {
        VideoProblem = "";
        var (isMetered, video) = await Task.Run(async () =>
        {
            var isMetered = IsMetered();
            return (isMetered, await client.GetVideoAsync(background, !isMetered, DateTimeOffset.Now, ct));
        }, ct);
        if (video is null && !ct.IsCancellationRequested)
            VideoProblem = isMetered ? "当前网络按流量计费，没有下载动态背景。换网络后关掉再打开这个开关" : "动态背景下载失败，可以关掉再打开这个开关重试";
        return video;
    }

    private static bool IsMetered()
    {
        try
        {
            return NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost().NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable;
        }
        catch (COMException)
        {
            return false;
        }
    }

    [ObservableProperty]
    public partial bool IsSelecting { get; private set; }

    [ObservableProperty]
    public partial bool IsSelectFailed { get; private set; }

    private LauncherBackground? _selecting;

    /// <summary>可选的背景和正在使用的一张。打开列表时才调用，平时不下载缩略图。</summary>
    public (IReadOnlyList<BackgroundItem> Items, BackgroundItem? Selected) LoadBackgrounds()
    {
        IsSelectFailed = false;
        if (_news is null)
            return ([], null);
        var items = _news.Backgrounds.Select((x, i) => new BackgroundItem(x, $"背景 {i + 1}", new BitmapImage(new Uri(x.Thumbnail)) { DecodePixelWidth = 480 })).ToList();
        var selected = Selected(_news);
        return (items, items.FirstOrDefault(x => x.Background == selected));
    }

    /// <summary>下载完才切换和保存；失败时返回 false，继续使用原来的。</summary>
    public async Task<bool> SelectBackgroundAsync(LauncherBackground background)
    {
        if (_news is not { } news)
            return false;
        _selecting = background;
        IsSelectFailed = false;
        IsSelecting = true;
        var file = await Task.Run(() => client.GetBackgroundAsync(background, DateTimeOffset.Now, retry: true));
        // 下载期间又选了另一张，由后一次处理
        if (_selecting != background)
            return true;
        IsSelecting = false;
        // 下载期间切换了客户端、关闭了显示，或官方换了背景
        if (_news?.IsGlobal != news.IsGlobal || !_news.Backgrounds.Contains(background))
            return false;
        if (file is null)
        {
            IsSelectFailed = true;
            return false;
        }
        // 选最新的一张时不保存编号，以后官方换了新背景会跟着换
        App.ViewModel.SetBackground(news.IsGlobal, background == _news.Backgrounds[0] ? "" : background.Id);
        Show(_news, file, background);
        return true;
    }

    private void Show(LauncherNews? news, string? background, LauncherBackground? current)
    {
        // 没有变化时不重新加载，避免闪烁
        if (background != _backgroundFile)
        {
            _backgroundFile = background;
            Background = background is null ? null : new BitmapImage(new Uri(background));
            if (background is not null)
                _ = UpdateAccentAsync(background);
        }
        // 在 Background 之后设置，动态背景要等静态图换好
        Current = current;
        if (ReferenceEquals(news, _news))
            return;
        _news = news;
        HasVideo = news?.Backgrounds.Any(x => x.HasVideo) == true;
        CanSelectBackground = news?.Backgrounds.Count > 1 || HasVideo;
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
