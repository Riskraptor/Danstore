using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class AppDetailsView : UserControl
{
    public AppDetailsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Columns.Classes.Set("narrow", e.NewSize.Width < 1000);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is AppDetailsViewModel vm)
            {
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(AppDetailsViewModel.DescriptionExpanded))
                        DescriptionText.MaxLines = vm.DescriptionExpanded ? 0 : 10;
                };
            }
        };
    }

    private AppDetailsViewModel? Vm => DataContext as AppDetailsViewModel;

    private async void DownloadFiles(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var folder = await Pickers.FolderAsync($"Save {vm.DisplayTitle}'s installer files to");
        if (folder is not null) vm.DownloadTo(folder);
    }

    private async void CopyLink(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await Pickers.CopyAsync(vm.ShareLink);
        vm.Main.Toast(ToastKind.Success, "Link copied", vm.ShareLink);
    }

    private async void CopyId(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await Pickers.CopyAsync(vm.ProductId);
        vm.Main.Toast(ToastKind.Success, "Product ID copied", vm.ProductId);
    }

    private void ScrollBack(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, -1);
    private void ScrollForward(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, 1);
}
