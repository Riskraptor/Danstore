using Avalonia.Controls;
using Avalonia.Interactivity;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class DownloadsView : UserControl
{
    public DownloadsView() => InitializeComponent();

    private async void InstallFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadsViewModel vm) return;
        var files = await Pickers.OpenFilesAsync("Choose app packages to install", "App packages",
            ["*.msix", "*.msixbundle", "*.appx", "*.appxbundle"], multiple: true);
        if (files.Count > 0) vm.InstallFiles(files);
    }
}
