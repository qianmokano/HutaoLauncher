using HutaoLauncher.Core.Storage;
using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace HutaoLauncher.Pages;

public sealed partial class SettingsPage : Page
{
    public MainViewModel ViewModel => App.ViewModel;
    public UpdateViewModel Update => App.Update;
    public BackupViewModel Backup => App.Backup;

    public SettingsPage() => InitializeComponent();

    private Visibility HasText(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void CreateShortcut_Click(object sender, RoutedEventArgs e) => ViewModel.CreateShortcut();

    private async void BrowseBetterGi_Click(object sender, RoutedEventArgs e)
        => await ExePicker.PickAsync(this, ViewModel.SetBetterGi, "请选择 BetterGI 安装目录中的 BetterGI.exe。");

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker(App.Window.AppWindow.Id)
        {
            SuggestedFileName = $"HutaoLauncher_{DateTime.Now:yyyyMMdd}",
            DefaultFileExtension = DataBackup.Extension,
            FileTypeChoices = { ["HutaoLauncher 备份"] = [DataBackup.Extension] },
        };
        if (await picker.PickSaveFileAsync() is { } file)
            await Backup.ExportAsync(file.Path);
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { FileTypeFilter = { DataBackup.Extension } };
        if (await picker.PickSingleFileAsync() is { } file)
            await Backup.RestoreAsync(file.Path, ConfirmRestoreAsync);
    }

    private async Task<bool> ConfirmRestoreAsync(BackupFile backup)
    {
        // 检查文件时用户可能已经离开这一页，这时无法显示对话框
        if (this.DialogRoot() is not { } root)
            return false;
        var counts = string.Join("\n", backup.Counts.Select(x => $"{x.Name}：{x.Count} 条"));
        return await new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = "恢复这份备份？",
            Content = new TextBlock
            {
                Text = $"备份时间：{backup.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}\n\n{counts}\n\n会与本机的记录合并。备份之后取消的成就和删除的养成目标会重新出现。",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "恢复",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        }.ShowInTurnAsync() == ContentDialogResult.Primary;
    }

    private void BackupMessage_Close(InfoBar sender, object args) => Backup.ClearMessage();
}
