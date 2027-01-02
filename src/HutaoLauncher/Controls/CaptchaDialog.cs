using System.Text.Json;
using HutaoLauncher.Core.Miyoushe;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace HutaoLauncher.Controls;

/// <summary>显示米游社的人机验证，由用户手动完成。网页里只有验证编号，没有登录凭据。</summary>
public static class CaptchaDialog
{
    /// <summary>虚拟域名，只对应安装目录里的 Assets\Captcha。</summary>
    private const string Host = "captcha.hutaolauncher.example";
    private const string Page = $"https://{Host}/index.html";

    /// <summary>默认位置在安装目录里，要放到用户数据目录。</summary>
    private static readonly string DataFolder = Path.Combine(Path.GetDirectoryName(Core.SettingsStore.DefaultPath)!, "webview");

    /// <summary>用户取消时返回 null。</summary>
    /// <exception cref="IOException">验证页面无法打开。</exception>
    public static async Task<CaptchaResult?> ShowAsync(XamlRoot? root, Captcha captcha)
    {
        if (root is null)
            return null;
        CaptchaResult? result = null;
        Exception? error = null;
        var web = new WebView2 { Width = 360, Height = 440, DefaultBackgroundColor = Microsoft.UI.Colors.Transparent };
        var loading = new ProgressRing { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = "完成米游社验证",
            CloseButtonText = "取消",
            Content = new Grid { Children = { loading, web } },
        };

        void Fail(string message)
        {
            error = new IOException(message);
            dialog.Hide();
        }

        void OnMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.Source != Page)
                return;
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            switch (message.RootElement.GetProperty("type").GetString())
            {
                case "ready":
                    loading.IsActive = false;
                    break;
                case "success":
                    result = CaptchaResult.Parse(message.RootElement.GetProperty("result"));
                    if (result is null)
                        Fail("验证组件返回的内容不正确，请重试。");
                    else
                        dialog.Hide();
                    break;
                case "close":
                    dialog.Hide();
                    break;
                case "error":
                    Fail($"验证没有完成，请检查网络后重试。{message.RootElement.GetProperty("text").GetString()}");
                    break;
            }
        }

        async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateWithOptionsAsync("", DataFolder, new CoreWebView2EnvironmentOptions());
                await web.EnsureCoreWebView2Async(environment);
                var core = web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "Assets", "Captcha"), CoreWebView2HostResourceAccessKind.Deny);
                // 验证组件里的外部链接都不打开，这个窗口以管理员身份运行
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.WebMessageReceived += OnMessage;
                core.ProcessFailed += (_, e) =>
                {
                    // 其他进程会自动重启，不影响验证
                    if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                        Fail("验证页面意外关闭，请重试。");
                };
                core.NavigationCompleted += (_, e) =>
                {
                    if (e.IsSuccess)
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { gt = captcha.Gt, challenge = captcha.Challenge }));
                    else
                        Fail($"无法打开验证页面：{e.WebErrorStatus}");
                };
                core.Navigate(Page);
            }
            catch (Exception e)
            {
                // 可能在加载时已经取消，或系统没有安装 WebView2
                App.Log(e);
                Fail("无法打开验证页面。请确认已安装 Microsoft Edge WebView2 运行时，也可以在米游社 App 里完成验证。");
            }
        }

        dialog.Opened += OnOpened;
        var canceled = false;
        dialog.CloseButtonClick += (_, _) => canceled = true;
        await dialog.ShowInTurnAsync();
        web.Close();
        return canceled ? null : error is null ? result : throw error;
    }
}
