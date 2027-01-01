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
    private readonly Stack<string> _created = [];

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
            var destination = Path.Combine(layout.Target, file);
            if (Directory.Exists(destination))
                RemoveOldDirectory(file);
            CreateParent(destination);
            // 先记录再复制，只复制了一半的文件也要在还原时删除
            _copied.Add(file);
            Retry(() => File.Copy(Path.Combine(layout.New, file), destination, overwrite: true));
        }
    }

    private void CreateParent(string path)
    {
        var parent = Path.GetDirectoryName(path)!;
        if (Directory.Exists(parent))
            return;
        CreateParent(parent);
        Directory.CreateDirectory(parent);
        _created.Push(parent);
    }

    // 旧版目录变为新版文件时，只移除刚迁走文件的空父目录，不能递归删除用户内容。
    private void RemoveOldDirectory(string file)
    {
        var prefix = file + Path.DirectorySeparatorChar;
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in _moved.Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            for (var folder = Path.GetDirectoryName(old); folder is not null && folder.Length >= file.Length; folder = Path.GetDirectoryName(folder))
                folders.Add(folder);
        }
        if (folders.Count == 0)
            throw new IOException($"安装目录中已有同名文件夹：{file}");
        foreach (var folder in folders.OrderByDescending(x => x.Length))
            Directory.Delete(Path.Combine(layout.Target, folder));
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
        foreach (var folder in _created)
        {
            // 新版可能已经在里面写了别的文件。留下文件夹不影响旧版；挡住旧文件时，下面的移动会报告错误。
            try { Directory.Delete(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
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
