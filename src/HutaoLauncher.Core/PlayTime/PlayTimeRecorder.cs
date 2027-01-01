using System.Data.Common;
using System.Diagnostics;
using System.Threading.Channels;

namespace HutaoLauncher.Core.PlayTime;

/// <summary>游戏运行期间定时保存时长，意外中断时最多少记一个间隔。</summary>
internal sealed class PlayTimeRecorder(PlayTimeStore store, LauncherSettings settings)
{
    private bool _failed;

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(30);
    public required Action<string> Warn { get; init; }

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

        void SaveCurrent()
        {
            var now = DateTimeOffset.Now;
            if (settings.TrackingStart() is { } from)
                Save(from, now);
        }

        void Save(DateTimeOffset from, DateTimeOffset to)
        {
            if (from < start)
                from = start;
            if (to < from)
                return;
            try
            {
                store.Save(new PlaySession(biz, process.Id, from, to));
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
