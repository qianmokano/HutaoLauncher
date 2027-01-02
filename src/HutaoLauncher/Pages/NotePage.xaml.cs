using HutaoLauncher.Controls;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using QRCoder;

namespace HutaoLauncher.Pages;

public sealed partial class NotePage : Page
{
    public NoteViewModel ViewModel => App.Note;

    public NotePage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.OpenAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Role_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is GameRole role)
            await ViewModel.SelectAsync(role);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Sign_Click(object sender, RoutedEventArgs e) => await ViewModel.SignAsync(ShowCaptchaAsync);

    private async void Verify_Click(object sender, RoutedEventArgs e) => await ViewModel.VerifyAsync(ShowCaptchaAsync);

    private Task<CaptchaResult?> ShowCaptchaAsync(Captcha captcha) => CaptchaDialog.ShowAsync(this.DialogRoot(), captcha);

    private async void SignPage_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Role is { } role)
            await Windows.System.Launcher.LaunchUriAsync(new Uri(MiyousheService.SignPageOf(role)));
    }

    private async void Hoyolab_Click(object sender, RoutedEventArgs e) => await ViewModel.LoginHoyolabAsync(() => HoyolabLoginDialog.ShowAsync(XamlRoot));

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = App.Window.Theme,
            Title = "退出当前账号？",
            Content = "会删除本机保存的登录凭据和这个账号的角色。",
            PrimaryButtonText = "退出",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowInTurnAsync() == ContentDialogResult.Primary)
            await ViewModel.LogoutAsync();
    }

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        using var closing = new CancellationTokenSource();
        var image = new Image { Width = 220, Height = 220 };
        var status = new TextBlock { Text = "正在获取二维码…", HorizontalAlignment = HorizontalAlignment.Center };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = App.Window.Theme,
            Title = "扫码登录米游社",
            CloseButtonText = "取消",
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    // 深色主题下也用白底，否则手机识别不了
                    new Border { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center, Child = image },
                    status,
                    new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Style = (Style)Application.Current.Resources["TileLabelStyle"],
                        Text = "用米游社 App 扫码并确认。这不是官方功能，可能触发账号风控。登录凭据加密后保存在本机，只会发送给米哈游。",
                    },
                },
            },
        };
        dialog.Closing += (_, _) => closing.Cancel();

        string? shown = null;
        var progress = new Progress<(QrCode Code, QrState State)>(async x =>
        {
            status.Text = x.State switch
            {
                QrState.Created => "等待扫码",
                QrState.Scanned => "已扫码，请在手机上确认",
                _ => "登录成功，正在读取角色…",
            };
            if (shown == x.Code.Ticket)
                return;
            shown = x.Code.Ticket;
            using var data = QRCodeGenerator.GenerateQrCode(x.Code.Url, QRCodeGenerator.ECCLevel.M);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(new MemoryStream(new PngByteQRCode(data).GetGraphic(8)).AsRandomAccessStream());
            image.Source = bitmap;
        });
        var dialogClosed = dialog.ShowInTurnAsync();
        await ViewModel.LoginAsync(progress, closing.Token);
        dialog.Hide();
        await dialogClosed;
    }
}
