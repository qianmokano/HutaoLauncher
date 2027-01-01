using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace HutaoLauncher.Pages;

public sealed partial class AchievementPage : Page
{
    public AchievementViewModel ViewModel { get; } = new(App.Achievements, App.GachaRecords, App.Miyoushe);

    public AchievementPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await ViewModel.OpenAsync();

    private void Message_Close(InfoBar sender, object args) => ViewModel.ClearMessage();

    private async void Owner_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is RecordOwner owner)
            await ViewModel.SelectAsync(owner);
    }

    private void Goal_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (((ListView)sender).SelectedItem is AchievementGoalItem goal)
            ViewModel.Goal = goal;
    }

    private void Search_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) => args.Handled = SearchBox.Focus(FocusState.Keyboard);

    private void OnlyUnfinished_Click(object sender, RoutedEventArgs e) => ViewModel.OnlyUnfinished = ((ToggleButton)sender).IsChecked == true;

    private async void Row_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        await ViewModel.MarkAsync((AchievementRow)box.Tag, box.IsChecked == true);
    }

    private async void Uiaf_Click(object sender, RoutedEventArgs e)
        => await Windows.System.Launcher.LaunchUriAsync(new Uri("https://uigf.org/zh/standards/uiaf.html"));

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { FileTypeFilter = { ".json" } };
        if (await picker.PickSingleFileAsync() is { } file)
            await ViewModel.ImportAsync(file.Path);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker(App.Window.AppWindow.Id)
        {
            SuggestedFileName = $"UIAF_{(ViewModel.Owner?.Uid is { Length: > 0 } uid ? $"{uid}_" : "")}{DateTime.Now:yyyyMMdd}",
            DefaultFileExtension = ".json",
            FileTypeChoices = { ["UIAF"] = [".json"] },
        };
        if (await picker.PickSaveFileAsync() is { } file)
            await ViewModel.ExportAsync(file.Path);
    }
}
