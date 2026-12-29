using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;

namespace HutaoLauncher.Setup;

/// <summary>
/// 内嵌的 Inno Setup 安装包。它以管理员身份运行，所以解压到只有管理员能写入的文件夹，防止运行前被换掉。
/// </summary>
internal sealed class Package : IDisposable
{
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), $"HutaoLauncher.Setup.{Guid.NewGuid():N}");
    private readonly string _exe;
    private readonly FileStream _lock;

    public Package()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(_folder, security);
        try
        {
            _exe = Path.Combine(_folder, "setup.exe");
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.exe") ?? throw new IOException("安装程序不完整，请重新下载。"))
            using (var target = File.Create(_exe))
                source.CopyTo(target);
            _lock = new FileStream(_exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch
        {
            Delete();
            throw;
        }
    }

    /// <summary>安装失败时由 HutaoLauncher.iss 写入原因。</summary>
    private string ErrorFile => Path.Combine(_folder, "error.txt");

    /// <summary>静默安装，失败时抛出异常。</summary>
    /// <param name="window">接收进度的窗口。</param>
    public void Install(string path, bool desktopIcon, IntPtr window)
    {
        File.Delete(ErrorFile);
        var code = Run(["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/DIR={path}", $"/MERGETASKS={(desktopIcon ? "" : "!")}desktopicon",
            $"/UIWND={window.ToInt64()}", $"/UIERROR={ErrorFile}"]);
        if (code != 0)
            throw new IOException(File.Exists(ErrorFile) ? File.ReadAllText(ErrorFile).Trim() : $"安装没有完成（{code}）。请重试。");
    }

    public int Run(IEnumerable<string> args) => Run(_exe, args);

    public static int Run(string exe, IEnumerable<string> args)
    {
        // Windows 路径不含引号，末尾也没有反斜杠，直接加引号就够了
        using var process = Process.Start(new ProcessStartInfo(exe, string.Join(" ", args.Select(x => x.Contains(" ") ? $"\"{x}\"" : x)))
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,
        })!;
        process.WaitForExit();
        return process.ExitCode;
    }

    public void Dispose()
    {
        _lock.Dispose();
        Delete();
    }

    private void Delete()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 留下的只是安装包
        }
    }
}
