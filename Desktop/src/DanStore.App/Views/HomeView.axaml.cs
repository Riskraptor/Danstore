using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        // The banner holds still while it is being looked at or used.
        HeroArea.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) HoldHero();
        };
    }

    private void HoldHero() =>
        (DataContext as HomeViewModel)?.HoldHero(HeroArea.IsPointerOver || HeroArea.IsKeyboardFocusWithin);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        (DataContext as HomeViewModel)?.HoldHero(false);
    }

    private void ScrollRowBack(object? sender, RoutedEventArgs e) => ScrollRow(sender, -1);
    private void ScrollRowForward(object? sender, RoutedEventArgs e) => ScrollRow(sender, 1);

    /// <summary>Pages a row of tiles left or right by most of its visible width.</summary>
    internal static void ScrollRow(object? sender, int direction)
    {
        if (sender is not Control button) return;
        var row = button.GetVisualAncestors().OfType<StackPanel>().FirstOrDefault(p => p.Children.OfType<ScrollViewer>().Any());
        if (row?.Children.OfType<ScrollViewer>().FirstOrDefault() is not { } scroller) return;
        var step = Math.Max(200, scroller.Viewport.Width * 0.85) * direction;
        var max = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
        scroller.Offset = new Vector(Math.Clamp(scroller.Offset.X + step, 0, max), scroller.Offset.Y);
    }
}
