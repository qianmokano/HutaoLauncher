using System.Data.Common;
using System.Security;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Accounts;

namespace HutaoLauncher.ViewModels;

/// <summary>启动页的游戏账号切换，跟随选中的客户端。</summary>
public sealed partial class AccountViewModel(GameAccounts accounts) : ObservableObject
{
    private string? _biz;

    public IReadOnlyList<GameAccount> Accounts { get; private set; } = [];

    /// <summary>游戏当前登录的角色；没有登录时为 null，无法确定时为空。</summary>
    public string? CurrentUid { get; private set; }

    /// <summary>B 服不支持。</summary>
    [ObservableProperty]
    public partial bool IsSupported { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial string Text { get; private set; } = DefaultText;

    private const string DefaultText = "账号";

    /// <summary>用于朗读。</summary>
    public string AutomationName => Text == DefaultText ? "切换游戏账号" : $"切换游戏账号，当前是 {Text}";

    /// <summary>切换后会丢失、需要重新登录的账号。</summary>
    public bool IsCurrentUnsaved => CurrentUid is not null && Accounts.All(x => x.Uid != CurrentUid);

    /// <summary>重新读取，不联网。</summary>
    public void Refresh(GameInstall? game)
    {
        _biz = game?.GameBiz;
        IsSupported = _biz is not null && RegistryGameLogin.IsSupported(_biz);
        (Accounts, CurrentUid) = ([], null);
        if (IsSupported)
            Try(() => (Accounts, CurrentUid) = (accounts.Load(_biz!), accounts.CurrentUid(_biz!)));
        Text = Accounts.FirstOrDefault(x => x.Uid == CurrentUid) is { } current ? current.Name.Length > 0 ? current.Name : current.Uid : DefaultText;
    }

    public void SaveCurrent() => Change(() => accounts.SaveCurrent(_biz!));

    /// <summary>切换后，这个账号原来的上一份登录信息会被替换。</summary>
    public bool SwitchDiscardsPrevious(GameAccount account) => Check(() => accounts.SwitchDiscardsPrevious(account));

    /// <summary>恢复后，这个账号现在保存的登录信息会丢失，不能再换回。</summary>
    public bool RestoreDiscardsSaved(GameAccount account) => Check(() => accounts.RestoreDiscardsSaved(account));

    public void Switch(GameAccount account) => Change(() => accounts.Switch(account));

    public void RestorePrevious(GameAccount account) => Change(() => accounts.RestorePrevious(account));

    public void Rename(GameAccount account, string name) => Change(() => accounts.Rename(account, name));

    public void Delete(GameAccount account) => Change(() => accounts.Delete(account));

    private void Change(Action action)
    {
        App.ViewModel.ClearWarning();
        Try(action);
        Refresh(App.ViewModel.SelectedGame);
    }

    /// <summary>读取失败时按会丢失处理，让用户确认。</summary>
    private static bool Check(Func<bool> check)
    {
        var result = true;
        Try(() => result = check());
        return result;
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is InvalidOperationException or DbException or IOException or UnauthorizedAccessException or SecurityException
            or System.Security.Cryptography.CryptographicException)
        {
            App.ViewModel.WarnAccount(e.Message);
        }
    }
}
