using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace HutaoLauncher.Setup;

public partial class MainWindow : Window
{
    /// <summary>与 HutaoLauncher.iss 一致，wParam 是千分比。</summary>
    private const int ProgressMessage = 0x8001;

    private static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

    private string _path;
    private bool _isBusy, _isDone;

    public MainWindow(string path)
    {
        _path = path;
        InitializeComponent();
        DesktopBox.IsChecked = InstallLocation.GetInstalled() is null
            || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "HutaoLauncher.lnk"));
        ShowOptions();
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void ShowOptions()
    {
        var installed = InstallLocation.GetInstalled();
        PathText.Text = _path;
        PathText.ToolTip = _path;
        Heading.Text = "HutaoLauncher";
        Subheading.Text = installed is null ? $"版本 {Version}"
            : InstallLocation.Same(installed, _path) ? $"更新到 {Version}，设置和数据会保留"
            : $"安装 {Version} 并移到新位置，设置和数据会保留";
        PrimaryButton.Content = installed is null ? "安装" : InstallLocation.Same(installed, _path) ? "更新" : "移动并更新";
        var problem = InstallLocation.Check(_path);
        PrimaryButton.IsEnabled = problem is null;
        ShowError(problem);
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message ?? "";
        ErrorPanel.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (FolderPicker.Show(Handle) is not { } folder)
            return;
        _path = InstallLocation.FromFolder(folder);
        ShowOptions();
    }

    private async void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (_isDone)
        {
            OpenLauncher();
            return;
        }
        SetBusy(true);
        var (path, desktop, window) = (_path, DesktopBox.IsChecked == true, Handle);
        try
        {
            await Task.Run(() => Installer.Run(path, desktop, window, x => Dispatcher.BeginInvoke(() => StatusText.Text = x)));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or Win32Exception)
        {
            SetBusy(false);
            ShowOptions();
            ShowError(x.Message);
            PrimaryButton.Content = "重试";
            PrimaryButton.IsEnabled = true;
            return;
        }
        SetBusy(false);
        _isDone = true;
        OptionsPanel.Visibility = Visibility.Collapsed;
        Heading.Text = "安装完成";
        Subheading.Text = $"HutaoLauncher {Version} 已安装到 {path}";
        SecondaryButton.Visibility = Visibility.Visible;
        PrimaryButton.Content = "打开启动器";
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        CloseButton.IsEnabled = !busy;
        PrimaryButton.Visibility = busy ? Visibility.Hidden : Visibility.Visible;
        OptionsPanel.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.Value = 0;
        ShowError(null);
    }

    private void OpenLauncher()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(_path, InstallLocation.Exe)) { UseShellExecute = false, WorkingDirectory = _path })?.Dispose();
            Close();
        }
        catch (Win32Exception e)
        {
            ShowError($"没有打开启动器：{e.Message}");
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>安装到一半不能退出。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _isBusy;
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(Handle);
        source.AddHook(OnMessage);
        // 去掉系统画的标题栏按钮，否则会透过透明背景和自己画的重叠
        SetWindowLong(Handle, StyleIndex, GetWindowLong(Handle, StyleIndex) & ~SystemMenuStyle);
        SetAttribute(20, Theme.IsDark ? 1 : 0);
        // 云母背景从 Windows 11 22H2 开始支持，之前的系统保留纯色
        if (SetAttribute(38, 2))
        {
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            Background = Brushes.Transparent;
        }
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == ProgressMessage)
        {
            Progress.Value = w.ToInt64();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private bool SetAttribute(int attribute, int value) => DwmSetWindowAttribute(Handle, attribute, ref value, sizeof(int)) == 0;

    private const int StyleIndex = -16, SystemMenuStyle = 0x80000;

    [DllImport("dwmapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
