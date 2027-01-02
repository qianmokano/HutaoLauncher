using HutaoLauncher.Core.Miyoushe;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace HutaoLauncher.Controls;

/// <summary>
/// 打开 HoYoLAB 官网，用户登录后只取出需要的 Cookie。
/// 启动器以管理员身份运行，所以只允许打开官方页面，也不保存浏览器数据。
/// </summary>
public static class HoyolabLoginDialog
{
    private const string Page = "https://www.hoyolab.com/home";

    private static readonly string DataFolder = Path.Combine(Path.GetDirectoryName(Core.SettingsStore.DefaultPath)!, "webview");
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>用户取消时返回 null。</summary>
    /// <exception cref="IOException">登录页面无法打开。</exception>
    public static async Task<Credentials?> ShowAsync(XamlRoot root)
    {
        Credentials? result = null;
        IOException? error = null;
        var closed = false;
        var web = new WebView2
        {
            Width = Math.Clamp(root.Size.Width - 120, 320, 960),
            Height = Math.Clamp(root.Size.Height - 260, 240, 640),
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = "登录 HoYoLAB",
            CloseButtonText = "取消",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Style = (Style)Application.Current.Resources["TileLabelStyle"],
                        Text = "点网页右上角的头像，用邮箱或用户名和密码登录，不支持 Google、Facebook 等第三方登录。登录后会自动继续。"
                            + "这不是官方功能，可能触发账号风控。登录凭据加密后保存在本机，只会发送给 HoYoverse。",
                    },
                    web,
                },
            },
        };
        // 默认最宽 548，放不下网页
        dialog.Resources["ContentDialogMaxWidth"] = 1080.0;
        dialog.Resources["ContentDialogMaxHeight"] = 1000.0;

        var timer = dialog.DispatcherQueue.CreateTimer();
        timer.Interval = CheckInterval;

        void Fail(string message)
        {
            error = new IOException(message);
            dialog.Hide();
        }

        var checking = false;
        timer.Tick += async (_, _) =>
        {
            if (checking || closed)
                return;
            checking = true;
            try
            {
                var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.hoyolab.com");
                if (closed || Credentials.FromHoyolabCookies(cookies.Select(x => (x.Name, x.Value))) is not { } credentials)
                    return;
                result = credentials;
                dialog.Hide();
            }
            catch (Exception e)
            {
                // 可能正在关闭
                if (closed)
                    return;
                App.Log(e);
                Fail("无法读取登录结果，请重试。");
            }
            finally
            {
                checking = false;
            }
        };

        dialog.Opened += async (_, _) =>
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateWithOptionsAsync("", DataFolder, new CoreWebView2EnvironmentOptions());
                var options = environment.CreateCoreWebView2ControllerOptions();
                // Cookie 只留在内存里
                options.IsInPrivateModeEnabled = true;
                await web.EnsureCoreWebView2Async(environment, options);
                if (closed)
                    return;
                var core = web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.NavigationStarting += (_, e) => e.Cancel = !IsOfficial(e.Uri);
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.DownloadStarting += (_, e) => e.Cancel = true;
                core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
                core.ProcessFailed += (_, e) =>
                {
                    if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited && !closed)
                        Fail("登录页面意外关闭，请重试。");
                };
                core.Navigate(Page);
                timer.Start();
            }
            catch (Exception e)
            {
                // 可能在加载时已经取消，或系统没有安装 WebView2
                App.Log(e);
                Fail("无法打开登录页面。请确认已安装 Microsoft Edge WebView2 运行时。");
            }
        };

        var canceled = false;
        dialog.CloseButtonClick += (_, _) => canceled = true;
        await dialog.ShowInTurnAsync();
        closed = true;
        timer.Stop();
        web.Close();
        return canceled ? null : error is null ? result : throw error;
    }

    private static bool IsOfficial(string address)
        => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && new[] { "hoyolab.com", "hoyoverse.com" }.Any(x => uri.Host == x || uri.Host.EndsWith("." + x, StringComparison.Ordinal));
}
