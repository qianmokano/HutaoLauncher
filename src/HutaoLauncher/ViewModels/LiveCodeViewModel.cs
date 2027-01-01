using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Events;

namespace HutaoLauncher.ViewModels;

/// <summary>启动页的前瞻兑换码。只有国服和 B 服有可用的查询接口。</summary>
public sealed partial class LiveCodeViewModel(LiveCodeClient client) : ObservableObject
{
    private LiveCodeList? _list;

    [ObservableProperty]
    public partial IReadOnlyList<LiveCode> Codes { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasCodes { get; private set; }

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    /// <summary>页面打开时每分钟调用，没有到查询时间时不联网。</summary>
    public async Task RefreshAsync()
    {
        if (!IsEnabled)
        {
            Show(null);
            return;
        }
        var list = await Task.Run(() => client.GetAsync(DateTimeOffset.Now));
        // 查询期间切换过客户端或关闭了显示
        Show(IsEnabled ? list : null);
    }

    private static bool IsEnabled => App.ViewModel.ShowCodes && App.ViewModel.SelectedGame?.Region is GameRegion.China or GameRegion.Bilibili;

    private void Show(LiveCodeList? list)
    {
        _list = list;
        var codes = list is not null && list.IsAvailableAt(DateTimeOffset.Now) && list.ActId != App.ViewModel.DismissedCodes ? list.Codes : [];
        // 没有变化时保留“已复制”的提示
        if (codes.SequenceEqual(Codes))
            return;
        Codes = codes;
        HasCodes = codes.Count > 0;
        Detail = !HasCodes ? "" : $"{(list!.ExpireAt is { } time ? $"{NoteViewModel.Describe(time)}失效" : "几天后失效，请尽快兑换")}。点击复制，在游戏的“设置 → 账号 → 前往兑换”里使用";
    }

    public void MarkCopied(LiveCode code) => Detail = $"已复制“{code.Code}”，在游戏的“设置 → 账号 → 前往兑换”里使用";

    /// <summary>这次节目的兑换码不再显示。</summary>
    public void Dismiss()
    {
        if (_list is not { } list)
            return;
        App.ViewModel.DismissedCodes = list.ActId;
        Show(list);
    }
}
