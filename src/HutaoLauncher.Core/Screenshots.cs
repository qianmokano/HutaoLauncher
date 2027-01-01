using System.Diagnostics;
using System.Runtime.InteropServices;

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

    /// <summary>移到回收站。所在的硬盘没有回收站时，由系统询问是否永久删除。</summary>
    /// <exception cref="IOException">有文件没有移走。</exception>
    public static void Recycle(IReadOnlyCollection<Screenshot> items)
    {
        // 已经不存在的不算失败
        var files = items.Select(x => x.File).Where(File.Exists).ToList();
        if (files.Count == 0)
            return;
        var operation = new FileOperation
        {
            Function = FileOperation.Delete,
            // 以空字符分隔，最后要有两个
            From = string.Concat(files.Select(x => x + '\0')) + '\0',
            Flags = FileOperation.AllowUndo | FileOperation.NoConfirmation | FileOperation.WarnIfPermanent | FileOperation.Silent | FileOperation.NoErrorUi,
        };
        var code = SHFileOperationW(ref operation);
        if (files.Count(File.Exists) is > 0 and var left)
            throw new IOException(operation.Aborted ? $"已取消，还有 {left} 张没有删除。" : $"有 {left} 张没有移到回收站（错误码 {code}），可能正在使用。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public const uint Delete = 3;
        public const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400, WarnIfPermanent = 0x4000;

        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Aborted;
        public nint Mappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHFileOperationW(ref FileOperation operation);

    // 使用完整路径，启动器以管理员身份运行，不能从当前目录查找程序
    private static void Explore(string arguments)
        => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arguments) { UseShellExecute = false })?.Dispose();
}
