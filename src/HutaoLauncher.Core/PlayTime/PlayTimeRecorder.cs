using System.Data.Common;
using System.Diagnostics;
using System.Threading.Channels;

namespace HutaoLauncher.Core.PlayTime;

/// <summary>游戏运行期间定时保存时长，意外中断时最多少记一个间隔。</summary>
internal sealed class PlayTimeRecorder(PlayTimeStore store, LauncherSettings settings)
{
    /// <summary>系统时间比实际多走或少走这么久，就是睡眠过或校正过时间。</summary>
    private static readonly TimeSpan MaxDrift = TimeSpan.FromMinutes(1);

    private bool _failed;

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(30);
    public required Action<string> Warn { get; init; }

    /// <summary>系统时间和不含睡眠的运行时间，测试时替换。</summary>
    internal Func<(DateTimeOffset Now, TimeSpan Active)> Clock { get; init; } = () =>
        (DateTimeOffset.Now, Native.QueryUnbiasedInterruptTime(out var time) ? TimeSpan.FromTicks((long)time) : TimeSpan.FromMilliseconds(Environment.TickCount64));

    /// <summary>最近一次唤醒后过了多久，没有睡眠过时为 null，测试时替换。</summary>
    internal Func<TimeSpan?> SinceWake { get; init; } = Native.SinceLastWake;

    /// <summary>记录到游戏退出或取消为止，不会抛出异常。运行中可以随时开关。</summary>
    /// <param name="exit">游戏退出时完成，与调用方共用。</param>
    public async Task RunAsync(string biz, Process process, Task exit, CancellationToken ct)
    {
        DateTimeOffset start;
        try
        {
            start = process.StartTime;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Warn($"时长没有记录：{e.Message}");
            return;
        }

        var last = Clock();
        var sinceWake = SinceWake();
        settings.FixTrackingSince(last.Now);
        Try(() => start = store.FindLastStart(biz, process.Id, start) ?? start);
        // 进程启动后往回调过系统时间
        if (start > last.Now)
            start = last.Now;
        // 启动器没开时睡眠过，从唤醒后开始新的一段，已有的记录不变。用经过的时间换算，校正过系统时间也不受影响。
        // SkipSleep 分出的一段会比唤醒早一点，相差不大时要接着它
        if (sinceWake is { } awake && last.Now - awake > start + MaxDrift)
            start = last.Now - awake;

        var paused = Channel.CreateUnbounded<(DateTimeOffset From, DateTimeOffset To)>();
        void Pause(DateTimeOffset from, DateTimeOffset to) => paused.Writer.TryWrite((from, to));
        settings.TrackingPaused += Pause;
        try
        {
            var changed = paused.Reader.WaitToReadAsync().AsTask();
            while (!exit.IsCompleted && !ct.IsCancellationRequested)
            {
                SaveCurrent();
                if (await Task.WhenAny(exit, Task.Delay(Interval, ct), changed) == changed)
                {
                    SkipSleep();
                    FlushPaused();
                    changed = paused.Reader.WaitToReadAsync().AsTask();
                }
            }
            SaveCurrent();
        }
        finally
        {
            settings.TrackingPaused -= Pause;
            FlushPaused();
        }

        void FlushPaused()
        {
            while (paused.Reader.TryRead(out var segment))
                Save(segment.From, segment.To);
        }

        // 睡眠或校正时间后从新的一段开始，上一段停在最后一次保存的时间
        DateTimeOffset SkipSleep()
        {
            var clock = Clock();
            var active = clock.Active - last.Active;
            if ((clock.Now - last.Now - active).Duration() > MaxDrift)
            {
                start = clock.Now - active;
                settings.FixTrackingSince(clock.Now);
            }
            last = clock;
            return clock.Now;
        }

        void SaveCurrent()
        {
            var now = SkipSleep();
            if (settings.TrackingStart() is { } from)
                Save(from, now);
        }

        void Save(DateTimeOffset from, DateTimeOffset to)
        {
            if (from < start)
                from = start;
            if (to < from)
                return;
            Try(() => store.Save(new PlaySession(biz, process.Id, from, to)));
        }

        void Try(Action action)
        {
            try
            {
                action();
            }
            catch (DbException e)
            {
                // 可能只是暂时被占用，继续尝试，但只提示一次
                if (!_failed)
                    Warn($"时长没有保存：{e.Message}");
                _failed = true;
            }
        }
    }
}
