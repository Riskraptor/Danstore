using Avalonia.Controls;
using Avalonia.Interactivity;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class BrowseView : UserControl
{
    public BrowseView()
    {
        InitializeComponent();
        // Also when the grid grows or the window does: a page that doesn't fill the window asks for the next.
        Scroller.ScrollChanged += (_, _) => LoadMoreIfNearEnd();
    }

    private void LoadMoreIfNearEnd()
    {
        if (DataContext is not BrowseViewModel { CanLoadMore: true } vm) return;
        if (Scroller.Offset.Y + Scroller.Viewport.Height < Scroller.Extent.Height - SearchView.LoadMoreDistance) return;
        vm.ScrolledNearEnd();
    }

    private void ScrollRowBack(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, -1);
    private void ScrollRowForward(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, 1);
}
