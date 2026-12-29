using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace HutaoLauncher.Setup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var location = e.Args.FirstOrDefault(x => x.StartsWith(DirArgument, StringComparison.OrdinalIgnoreCase))?.Substring(DirArgument.Length);
        // 静默安装的参数原样交给 Inno Setup，没有指定位置时用同样的默认位置
        if (e.Args.Any(x => x.Equals("/SILENT", StringComparison.OrdinalIgnoreCase) || x.Equals("/VERYSILENT", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(RunSilent(e.Args, location));
            return;
        }
        Theme.Apply(Resources);
        MainWindow = new MainWindow(location ?? InstallLocation.GetDefault());
        MainWindow.Show();
    }

    private const string DirArgument = "/DIR=";

    private static int RunSilent(string[] args, string? location)
    {
        try
        {
            using var package = new Package();
            return package.Run(location is null ? args.Append(DirArgument + InstallLocation.GetDefault()) : args);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return 1;
        }
    }
}
