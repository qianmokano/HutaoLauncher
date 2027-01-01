using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HutaoLauncher.Core;
using HutaoLauncher.Core.Update;

namespace HutaoLauncher.ViewModels;

/// <summary>检查、下载和安装启动器的新版本。启动页的提示条和设置页共用。</summary>
public sealed partial class UpdateViewModel : PageViewModel
{
    /// <summary>每次启动都检查，只避免反复开关时重复请求。</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private static readonly Version Current = typeof(UpdateViewModel).Assembly.GetName().Version!;

    private readonly UpdateClient _client;
    private readonly UpdateLayout _layout;

    public UpdateViewModel(UpdateClient client, UpdateLayout layout)
    {
        _client = client;
        _layout = layout;
        PropertyChanged += OnChanged;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(Title), nameof(Text), nameof(Status))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private partial UpdateManifest? Available { get; set; }

    /// <summary>下载进度；没有在下载时为 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(Status))]
    private partial int? Percent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    private partial bool IsLatest { get; set; }

    /// <summary>启动页的提示条，用户可以关闭，下次打开启动器时再提示。</summary>
    [ObservableProperty]
    public partial bool IsPromptOpen { get; set; }

    public Uri DownloadPage { get; } = new(UpdateClient.DownloadPage);
    public bool HasUpdate => Available is not null;
    public string Title => $"有新版本 {Available?.Version}";
    public string InstallText => _layout.CanUpdate ? "更新并重启" : "打开下载页";
    public string Text => Percent is { } x ? $"正在下载 {x}%" : HasMessage ? Message : Available?.Notes ?? "";
    public string Status
        => Percent is not null || HasMessage ? Text
        : IsBusy ? "正在检查更新…"
        : HasUpdate ? Title
        : IsLatest ? "已是最新版本"
        : "第三方原神启动器";

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IsBusy) or nameof(Message)))
            return;
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Status));
        CheckCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
    }

    /// <summary>启动后自动检查。失败时不打扰用户，下次打开再试。</summary>
    public async Task AutoCheckAsync()
    {
        var now = DateTimeOffset.Now;
        // 系统时间被调回过去时，记录的时间会在将来，这时也要检查
        if (!App.ViewModel.AutoCheckUpdate || (App.ViewModel.UpdateCheckedAt is { } last && last <= now && now - last < CheckInterval))
            return;
        await RunAsync(FindAsync);
        if (HasMessage)
            ClearMessage();
        else if (!HasUpdate)
            App.ViewModel.UpdateCheckedAt = now;
    }

    private bool CanCheck => IsIdle;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckAsync() => RunAsync(FindAsync);

    private async Task FindAsync()
    {
        IsLatest = false;
        Available = await _client.CheckAsync(Current);
        IsLatest = !HasUpdate;
        IsPromptOpen = HasUpdate;
    }

    private bool CanInstall => IsIdle && HasUpdate;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (!_layout.CanUpdate)
        {
            await Windows.System.Launcher.LaunchUriAsync(DownloadPage);
            return;
        }
        var ready = false;
        await RunAsync(async () =>
        {
            if (App.Database.UpdatePending)
                throw new IOException("上次更新未完成，已暂停自动更新。请保留安装目录中的 .update 和数据目录中的 data.db.bak，确认数据恢复正常后再移走 data.db.bak.pending。");
            CheckGameClosed();
            try
            {
                Percent = 0;
                var progress = new Progress<double>(x =>
                {
                    // 下载结束后仍可能收到排队中的进度
                    if (Percent is not null)
                        Percent = (int)(x * 100);
                });
                var manifest = Available!;
                await Task.Run(() => _client.DownloadAsync(manifest, _layout, progress));
            }
            finally
            {
                Percent = null;
            }
            // 下载期间可能打开了游戏
            CheckGameClosed();
            try
            {
                Updater.Start(_layout);
            }
            catch (Win32Exception e)
            {
                throw new IOException($"无法启动更新程序：{e.Message}", e);
            }
            ready = true;
        });
        if (ready)
            await App.Window.ExitAsync();
    }

    private static void CheckGameClosed()
    {
        using var game = GameSession.FindRunningGame();
        if (game is not null || App.ViewModel.Stage is not null)
            throw new IOException("请退出游戏后再更新，游戏可能正在使用解锁组件。");
    }
}
