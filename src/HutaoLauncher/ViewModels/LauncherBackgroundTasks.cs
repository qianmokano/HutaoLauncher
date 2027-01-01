using HutaoLauncher.Core;
using HutaoLauncher.Core.Records;

namespace HutaoLauncher.ViewModels;

internal sealed class LauncherBackgroundTasks
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private readonly MainViewModel _main;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly PeriodicJob _find;
    private CancellationTokenSource? _accounts;
    private PeriodicJob? _sync;
    private PeriodicJob? _archive;
    private Task _running = Task.CompletedTask;
    private Task? _watch;

    public LauncherBackgroundTasks(MainViewModel main)
    {
        _main = main;
        _find = new(TimeSpan.FromSeconds(5), main.FindGameAsync, App.Log);
    }

    public void Start()
    {
        if (_shutdown.IsCancellationRequested || _accounts is not null)
            return;
        _watch ??= _find.Start(_shutdown.Token);
        _accounts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        var ct = _accounts.Token;
        var sign = new PeriodicJob(CheckInterval, AutoSignAsync, App.Log);
        _sync = new(CheckInterval, AutoSyncGachaAsync, App.Log);
        _archive = new(CheckInterval, AutoArchiveAsync, App.Log);
        _running = Task.WhenAll(sign.Start(ct), _sync.Start(ct), _archive.Start(ct));
    }

    public void SyncGacha() => _sync?.Trigger();
    public void Archive() => _archive?.Trigger();

    // 每次批处理会遍历所有角色。等旧批次结束再删除账号，避免缓存被写回。
    public async Task LogoutAsync(string aid)
    {
        var batch = _accounts;
        try
        {
            batch?.Cancel();
            await _running;
            await Task.Run(() => App.Miyoushe.LogoutAsync(aid));
        }
        finally
        {
            if (batch is not null)
            {
                batch.Dispose();
                _accounts = null;
                Start();
            }
        }
    }

    public Task StopAsync()
    {
        _shutdown.Cancel();
        return Task.WhenAll(_running, _watch ?? Task.CompletedTask);
    }

    private async Task AutoSignAsync(CancellationToken ct)
    {
        if (!_main.AutoSign)
            return;
        try
        {
            var (problem, willRetry) = await App.Note.AutoSignAsync(ct);
            _main.SetAutoSignNotice(willRetry ? "自动签到没有连上服务器，稍后会自动重试。" : null);
            if (problem is not null)
                _main.AddWarning(problem);
        }
        catch (System.Data.Common.DbException e)
        {
            _main.SetAutoSignNotice($"自动签到没有完成，稍后会自动重试：{e.Message}");
        }
    }

    private async Task AutoSyncGachaAsync(CancellationToken ct)
    {
        if (!_main.AutoSyncGacha)
            return;
        try
        {
            if (await App.Gacha.AutoSyncAsync(ct) is { } problem)
                _main.AddWarning(problem);
        }
        catch (System.Data.Common.DbException e)
        {
            // 下次还会再试，不反复打扰
            App.Log(e);
        }
    }

    private async Task AutoArchiveAsync(CancellationToken ct)
    {
        // 用户正在查询时等下一次
        if (!_main.AutoArchive && !_main.RemindBattle || App.Record.IsBusy || App.Ledger.IsBusy)
            return;
        try
        {
            var (archive, remind) = (_main.AutoArchive, _main.RemindBattle);
            var attempts = await Task.Run(() => App.Archive.RunAsync(archive, remind, DateTimeOffset.Now, ct), ct);
            ct.ThrowIfCancellationRequested();
            if (attempts.Any(x => x.Kind == ArchiveKind.Battle && x.Error is null))
                await App.Note.UpdateBattleRemindersAsync();
            var problems = attempts.Where(x => x.Error is not null && !x.WillRetry)
                .Select(x => $"{x.Role.DisplayName}的{(x.Kind == ArchiveKind.Battle ? "战绩" : "旅行札记")}：{x.Error!.Message}").ToList();
            if (problems.Count > 0)
                _main.AddWarning($"战绩或旅行札记没有自动更新，今天不会再自动尝试，可以在对应的页面手动刷新。\n{string.Join('\n', problems)}");
        }
        catch (System.Data.Common.DbException e)
        {
            // 下次还会再试，不反复打扰
            App.Log(e);
        }
    }
}
