using Avalonia.Controls;
using Avalonia.Interactivity;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView() => InitializeComponent();

    private LibraryViewModel? Vm => DataContext as LibraryViewModel;

    private async void ExportList(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        if (vm.ExportableCount == 0)
        {
            vm.Main.Toast(ToastKind.Info, "Nothing to export yet", "Store apps appear here once DanStore has matched them to their listings — check for updates first.");
            return;
        }
        var path = await Pickers.SaveFileAsync("Save your app list", $"{Environment.MachineName}-apps.danstore.json", "DanStore app list", "*.json");
        if (path is null) return;
        try
        {
            await File.WriteAllTextAsync(path, vm.ExportList());
            vm.Main.Toast(ToastKind.Success, $"Saved {Fmt.Plural(vm.ExportableCount, "app")}", "Open the file in DanStore on another PC to install them all.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Warn($"Saving the app list failed: {Core.Log.Causes(ex)}");
            vm.Main.Toast(ToastKind.Error, "Couldn't save the list", "DanStore couldn't save it there. Try another folder.");
        }
    }

    private async void ImportList(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var files = await Pickers.OpenFilesAsync("Open an app list", "DanStore app list", ["*.json"], multiple: false);
        if (files.Count == 0) return;
        try
        {
            await vm.ImportListAsync(await File.ReadAllTextAsync(files[0]));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Warn($"Reading an app list failed: {Core.Log.Causes(ex)}");
            vm.Main.Toast(ToastKind.Error, "Couldn't read that file", LibraryViewModel.ListUnreadable);
        }
    }
}
