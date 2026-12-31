using System.Diagnostics;

namespace HutaoLauncher.Core;

/// <param name="Time">文件的修改时间，也就是截图时间。</param>
public sealed record Screenshot(string File, DateTime Time)
{
    public string Name => Path.GetFileName(File);
}

/// <summary>游戏内拍照和截图保存的位置，在游戏目录里。</summary>
public static class Screenshots
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg"];

    public static string FolderOf(GameInstall game) => Path.Combine(Path.GetDirectoryName(game.ExePath)!, "ScreenShot");

    /// <summary>从新到旧；没有截过图时为空。</summary>
    public static List<Screenshot> Load(GameInstall game)
    {
        var folder = new DirectoryInfo(FolderOf(game));
        return !folder.Exists ? [] : [.. folder.EnumerateFiles().Where(x => Extensions.Contains(x.Extension, StringComparer.OrdinalIgnoreCase))
            .Select(x => new Screenshot(x.FullName, x.LastWriteTime)).OrderByDescending(x => x.Time).ThenByDescending(x => x.File, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>在资源管理器中打开文件夹。</summary>
    public static void OpenFolder(GameInstall game) => Explore($"\"{FolderOf(game)}\"");

    /// <summary>在资源管理器中选中文件。</summary>
    public static void ShowInFolder(Screenshot x) => Explore($"/select,\"{x.File}\"");

    // 使用完整路径，启动器以管理员身份运行，不能从当前目录查找程序
    private static void Explore(string arguments)
        => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arguments) { UseShellExecute = false })?.Dispose();
}
