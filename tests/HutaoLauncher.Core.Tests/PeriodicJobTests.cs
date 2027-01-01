namespace HutaoLauncher.Core.Tests;

public sealed class PeriodicJobTests
{
    [Fact]
    public async Task Starts_once_and_cancels_running_work()
    {
        using var stop = new CancellationTokenSource();
        var count = 0;
        var errors = new List<Exception>();
        var job = new PeriodicJob(TimeSpan.FromMinutes(1), ct =>
        {
            count++;
            return Task.Delay(Timeout.Infinite, ct);
        }, errors.Add);
        var running = job.Start(stop.Token);
        Assert.Same(running, job.Start(stop.Token));
        job.Trigger();
        Assert.Equal(1, count);
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        job.Trigger();
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Failure_is_logged_and_trigger_wakes_the_next_run()
    {
        using var stop = new CancellationTokenSource();
        var errors = new List<Exception>();
        var job = new PeriodicJob(TimeSpan.FromMinutes(1), _ =>
        {
            if (errors.Count == 0)
                throw new IOException();
            stop.Cancel();
            return Task.CompletedTask;
        }, errors.Add);
        var running = job.Start(stop.Token);
        job.Trigger();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsType<IOException>(Assert.Single(errors));
    }

    [Fact]
    public async Task Runs_again_after_interval_and_stops_while_waiting()
    {
        using var stop = new CancellationTokenSource();
        var twice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var job = new PeriodicJob(TimeSpan.FromMilliseconds(10), _ =>
        {
            if (++count == 2)
                twice.SetResult();
            return Task.CompletedTask;
        }, e => Assert.Fail(e.Message));
        var running = job.Start(stop.Token);
        await twice.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
