namespace HutaoLauncher.Core.Update;

/// <summary>
/// 更新用到的目录。都放在安装目录里，与程序文件受同样的权限保护，
/// 普通权限的程序不能在校验之后替换它们。
/// </summary>
public sealed class UpdateLayout(string target)
{
    public const string ExeName = "HutaoLauncher.exe";
    /// <summary>发布时生成的文件清单，每行一个相对路径。更新只处理清单里的文件。</summary>
    public const string ListName = "files.txt";
    private const string FolderName = ".update";

    public string Target { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
    private string Root => Path.Combine(Target, FolderName);
    public string New => Path.Combine(Root, "new");
    public string Old => Path.Combine(Root, "old");
    public string Package => Path.Combine(Root, "package.zip");
    private string LockFile => Path.Combine(Root, "lock");

    /// <summary>自己编译的程序没有清单，不能自动更新。</summary>
    public bool CanUpdate => File.Exists(Path.Combine(Target, ListName)) && File.Exists(Path.Combine(Target, ExeName));

    /// <summary>从 <see cref="New"/> 里运行的新版程序找到要更新的安装目录；位置不对时返回 null。</summary>
    public static UpdateLayout? FromNew(string baseDirectory)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
        if (Path.GetDirectoryName(Path.GetDirectoryName(folder)) is not { } target)
            return null;
        var layout = new UpdateLayout(target);
        return layout.New.Equals(folder, StringComparison.OrdinalIgnoreCase) && layout.CanUpdate ? layout : null;
    }

    /// <summary>替换文件期间持有，防止这时打开的启动器删除备份。</summary>
    public FileStream Lock()
    {
        Directory.CreateDirectory(Root);
        return new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>另一个进程正在替换文件。</summary>
    public bool IsLocked()
    {
        if (!File.Exists(LockFile))
            return false;
        try
        {
            using var _ = File.Open(LockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>删除上次更新留下的文件。删不掉时下次再试。</summary>
    public void CleanUp()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal void ResetDownload()
    {
        Directory.CreateDirectory(Root);
        if (Directory.Exists(New))
            Directory.Delete(New, true);
    }

    /// <summary>确认解压出的文件完整。</summary>
    internal void CheckPackage()
    {
        var files = ReadList(New);
        if (!files.Contains(ExeName, StringComparer.OrdinalIgnoreCase) || files.Any(x => !File.Exists(Path.Combine(New, x))))
            throw new InvalidDataException("安装包不完整。");
    }

    /// <summary>安装目录里的程序文件都在。替换文件时先移走旧文件，清单最后复制，所以中断后至少会缺一个。</summary>
    internal bool IsComplete()
    {
        try
        {
            return CanUpdate && ReadList(Target).All(x => File.Exists(Path.Combine(Target, x)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>读取清单，结果包含清单本身。</summary>
    internal static List<string> ReadList(string folder)
    {
        var path = Path.Combine(folder, ListName);
        if (!File.Exists(path))
            throw new InvalidDataException("安装包不完整。");
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var files = File.ReadAllLines(path)
            .Where(x => x.Length > 0)
            .Append(ListName)
            .Select(x => x.Replace('/', Path.DirectorySeparatorChar))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Any(x => Path.IsPathRooted(x) || !Path.GetFullPath(Path.Combine(folder, x)).StartsWith(root, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("文件清单包含安装目录以外的路径。");
        return files;
    }
}
