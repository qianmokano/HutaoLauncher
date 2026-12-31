using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Gacha;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HutaoLauncher.ViewModels;

/// <summary>陆续加载的物品图标。</summary>
public sealed partial class ItemIcon(int id, string url, string name = "") : ObservableObject
{
    /// <summary>图标的最大显示大小，与各页面中的 Image 一致。</summary>
    private const int MaxSize = 64;

    public string ItemId { get; } = $"{id}";
    public string Url => url;
    public string Name => name;

    [ObservableProperty]
    public partial ImageSource? Image { get; set; }

    /// <param name="isCurrent">返回 false 时不再继续，例如已经切换到别的角色。</param>
    public static async Task LoadAsync(GachaIcons icons, IEnumerable<ItemIcon> items, Func<bool> isCurrent)
    {
        var pixels = (int)Math.Ceiling(MaxSize * (App.Window.Content.XamlRoot?.RasterizationScale ?? 1));
        foreach (var item in items.Where(x => x.Url.Length > 0).ToList())
        {
            if (item.Image is not null)
                continue;
            var file = await Task.Run(async () =>
            {
                try
                {
                    return await icons.GetAsync(item.ItemId, item.Url);
                }
                catch (System.Data.Common.DbException)
                {
                    return null;
                }
            });
            if (!isCurrent())
                return;
            if (file is not null)
                item.Image ??= new BitmapImage(new Uri(file)) { DecodePixelWidth = pixels };
        }
    }
}
