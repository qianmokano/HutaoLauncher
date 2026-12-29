namespace HutaoLauncher.Core.Update;

/// <summary>
/// 把安装目录换成新版，并能还原。旧文件先移到备份目录，清单以外的文件不动。
/// </summary>
public sealed class FileSwap(UpdateLayout layout)
{
    /// <summary>杀毒软件扫描时会短暂占用文件。</summary>
    private const int Attempts = 20;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly List<string> _moved = [];
    private readonly List<string> _copied = [];

    /// <summary>失败时抛出异常，由调用方决定还原。</summary>
    public void Apply()
    {
        layout.CheckPackage();
        var added = UpdateLayout.ReadList(layout.New);
        var removed = UpdateLayout.ReadList(layout.Target);
        if (Directory.Exists(layout.Old))
            Directory.Delete(layout.Old, true);

        foreach (var file in removed.Union(added, StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(Path.Combine(layout.Target, file)))
                continue;
            Move(layout.Target, layout.Old, file);
            _moved.Add(file);
        }
        foreach (var file in added)
        {
            // 先记录再复制，只复制了一半的文件也要在还原时删除
            _copied.Add(file);
            var destination = Prepare(layout.Target, file);
            Retry(() => File.Copy(Path.Combine(layout.New, file), destination, overwrite: true));
        }
    }

    /// <summary>尽量还原每个文件，最后再报告没有还原的。</summary>
    public void Rollback()
    {
        var errors = new List<Exception>();
        void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                errors.Add(e);
            }
        }

        foreach (var file in _copied)
            Try(() => Retry(() => File.Delete(Path.Combine(layout.Target, file))));
        foreach (var file in _moved)
            Try(() => Move(layout.Old, layout.Target, file));
        if (errors.Count > 0)
            throw new AggregateException("部分文件没有还原。", errors);
    }

    private static void Move(string from, string to, string file)
    {
        var destination = Prepare(to, file);
        Retry(() => File.Move(Path.Combine(from, file), destination, overwrite: true));
    }

    private static string Prepare(string folder, string file)
    {
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static void Retry(Action action)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (i < Attempts && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }
}
