namespace HutaoLauncher.Core;

/// <summary>在调用方的同步上下文中串行执行。首次立即运行，之后可提前唤醒。</summary>
public sealed class PeriodicJob(TimeSpan interval, Func<CancellationToken, Task> action, Action<Exception> log)
{
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private bool _waiting;

    public Task Start(CancellationToken ct) => _loop ??= RunAsync(ct);

    public void Trigger()
    {
        if (!_waiting)
            return;
        _waiting = false;
        _wake.Release();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await action(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    log(e);
                }
                _waiting = true;
                await _wake.WaitAsync(interval, ct);
                _waiting = false;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            _waiting = false;
            _wake.Dispose();
        }
    }
}
