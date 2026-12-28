using HutaoLauncher.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Pages;

public sealed partial class SettingsPage : Page
{
    public MainViewModel ViewModel => App.ViewModel;

    public SettingsPage() => InitializeComponent();
}
