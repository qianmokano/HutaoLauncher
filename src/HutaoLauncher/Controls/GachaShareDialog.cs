using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace HutaoLauncher.Controls;

/// <summary>预览、复制和保存祈愿统计的分享图。图片只在本机生成。</summary>
public static class GachaShareDialog
{
    /// <summary>图片的宽度，是卡片显示宽度的两倍，在手机上也清晰。</summary>
    private const int ImageWidth = 880;

    public static async Task ShowAsync(XamlRoot root, string uid, IReadOnlyList<GachaPoolCard> pools)
    {
        var preview = new ScrollViewer { MaxHeight = 380, HorizontalAlignment = HorizontalAlignment.Center };
        var hideUid = new CheckBox { Content = "隐藏部分 UID", IsChecked = true };
        var showFiveStars = new CheckBox { Content = "显示最近的五星", IsChecked = true };
        var status = new TextBlock { Style = (Style)Application.Current.Resources["TileLabelStyle"], Text = "图片只在本机生成，不会上传。", TextWrapping = TextWrapping.Wrap };
        void Update()
        {
            preview.Content = new GachaShareCard(uid, pools, hideUid.IsChecked == true, showFiveStars.IsChecked == true);
            status.Text = "图片只在本机生成，不会上传。";
        }
        hideUid.Click += (_, _) => Update();
        showFiveStars.Click += (_, _) => Update();
        Update();

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = "分享祈愿统计",
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { preview, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { hideUid, showFiveStars } }, status },
            },
            PrimaryButtonText = "复制图片",
            SecondaryButtonText = "另存为",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, e) => Run(e, async () =>
        {
            using var image = await RenderAsync((FrameworkElement)preview.Content);
            var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            data.SetBitmap(RandomAccessStreamReference.CreateFromStream(image));
            Clipboard.SetContent(data);
            // 启动器关闭后仍能粘贴
            Clipboard.Flush();
            status.Text = "已复制图片。";
        });
        dialog.SecondaryButtonClick += (_, e) => Run(e, async () =>
        {
            var picker = new FileSavePicker(App.Window.AppWindow.Id)
            {
                SuggestedFileName = $"祈愿统计_{DateTime.Now:yyyyMMdd}",
                DefaultFileExtension = ".png",
                FileTypeChoices = { ["PNG 图片"] = [".png"] },
            };
            if (await picker.PickSaveFileAsync() is not { } file)
                return;
            using var image = await RenderAsync((FrameworkElement)preview.Content);
            await using var output = File.Create(file.Path);
            await image.AsStreamForRead().CopyToAsync(output);
            status.Text = $"已保存到 {file.Path}";
        });
        await dialog.ShowInTurnAsync();

        // 完成后不关闭，可以接着保存或修改选项
        async void Run(ContentDialogButtonClickEventArgs e, Func<Task> action)
        {
            e.Cancel = true;
            dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
            try
            {
                await action();
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or COMException or ArgumentException)
            {
                status.Text = $"没有完成：{x.Message}";
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = true;
            }
        }
    }

    private static async Task<InMemoryRandomAccessStream> RenderAsync(FrameworkElement card)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(card, ImageWidth, (int)Math.Ceiling(ImageWidth * card.ActualHeight / card.ActualWidth));
        var pixels = (await bitmap.GetPixelsAsync()).ToArray();
        var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
        stream.Seek(0);
        return stream;
    }
}
