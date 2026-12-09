using Avalonia.Controls;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class SearchView : UserControl
{
    /// <summary>How close to the end of the list (in pixels) the next page is asked for.</summary>
    public const double LoadMoreDistance = 800;

    public SearchView()
    {
        InitializeComponent();
        Scroller.ScrollChanged += (_, _) => LoadMoreIfNearEnd();
    }

    private void LoadMoreIfNearEnd()
    {
        if (DataContext is not SearchViewModel { CanLoadMore: true } vm) return;
        if (Scroller.Offset.Y + Scroller.Viewport.Height < Scroller.Extent.Height - LoadMoreDistance) return;
        vm.ScrolledNearEnd();
    }
}
