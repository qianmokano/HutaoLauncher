using HutaoLauncher.Core.Gacha;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Controls;

public sealed record GachaSharePool(string Name, string Total, string Detail, IReadOnlyList<GachaRow> FiveStars)
{
    public bool HasFiveStars => FiveStars.Count > 0;
}

/// <summary>祈愿统计的分享图，由 <see cref="GachaShareDialog"/> 转换成图片。</summary>
public sealed partial class GachaShareCard : UserControl
{
    /// <summary>每个卡池最多显示的五星数量，避免图片过长。</summary>
    private const int MaxFiveStars = 12;

    public string Header { get; }
    public IReadOnlyList<GachaSharePool> Pools { get; }

    public GachaShareCard(string uid, IReadOnlyList<GachaPoolCard> pools, bool hideUid, bool showFiveStars)
    {
        Header = $"UID {(hideUid ? MaskedUid.Of(uid) : uid)} · 截至 {DateTime.Now:yyyy/MM/dd}";
        Pools = [.. pools.Select(x => new GachaSharePool(x.Name, $"{x.Total} 抽",
            $"{x.AverageLabel} {x.Average}　五星 {x.FiveStar}" + (x.HasWinRate ? $"　小保底不歪 {x.WinRate}" : ""),
            showFiveStars ? [.. x.FiveStars.Where(r => !r.IsPity).Take(MaxFiveStars)] : []))];
        InitializeComponent();
    }
}
