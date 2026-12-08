using Avalonia.Controls;
using Avalonia.Interactivity;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private async void ChangeFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var folder = await Pickers.FolderAsync("Choose where DanStore saves downloads");
        if (folder is not null) vm.SetDownloadFolder(folder);
    }
}
