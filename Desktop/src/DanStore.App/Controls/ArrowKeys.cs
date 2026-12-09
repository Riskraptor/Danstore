using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DanStore.App.Controls;

/// <summary>How the arrow keys move through a list of cards.</summary>
public enum ArrowMode
{
    None,

    /// <summary>
    /// A row of cards that scrolls sideways (Home): Left and Right move along
    /// the row; Up and Down move to the row above or below, to the card
    /// nearest the one that had the focus.
    /// </summary>
    Row,

    /// <summary>
    /// Cards that wrap into lines (a grid, or a list of one card per line):
    /// Left and Right go to the card before or after, Up and Down to the card
    /// in the same place on the line above or below.
    /// </summary>
    Grid,
}

/// <summary>
/// Makes a list of cards one stop for the Tab key, with the arrow keys moving
/// between its cards (and Home and End going to the first and last). Without
/// it, Home alone has about 250 tab stops.
/// </summary>
/// <remarks>
/// The list's cards are its items' first focusable controls; anything else in a
/// card (a tile's "Get" pill) is still there for the mouse, and its page has
/// the same action.
/// </remarks>
public static class ArrowKeys
{
    public static readonly AttachedProperty<ArrowMode> ModeProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, ArrowMode>("Mode", typeof(ArrowKeys));

    public static ArrowMode GetMode(ItemsControl items) => items.GetValue(ModeProperty);
    public static void SetMode(ItemsControl items, ArrowMode value) => items.SetValue(ModeProperty, value);

    static ArrowKeys()
    {
        ModeProperty.Changed.AddClassHandler<ItemsControl>(static (items, e) =>
        {
            items.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            if (e.GetNewValue<ArrowMode>() == ArrowMode.None)
            {
                items.ClearValue(KeyboardNavigation.TabNavigationProperty);
                return;
            }
            // Tab goes into the list once and straight out again.
            KeyboardNavigation.SetTabNavigation(items, KeyboardNavigationMode.Once);
            // On the way down, ahead of the list's own arrow keys: a virtualizing
            // panel's would recycle the focused card under the keyboard.
            items.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        });
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || sender is not ItemsControl items || e.Source is not Control source) return;
        // Typing in a box inside a card keeps its own arrows.
        if (source is TextBox) return;
        var index = IndexOf(items, source, out var container);
        if (index < 0 || container is null) return;
        var mode = GetMode(items);

        var target = e.Key switch
        {
            Key.Left => CardAt(items, index - 1),
            Key.Right => CardAt(items, index + 1),
            Key.Home => CardAt(items, 0),
            Key.End => CardAt(items, items.ItemCount - 1),
            Key.Up when mode == ArrowMode.Grid => CardAt(items, index - Columns(items)),
            Key.Down when mode == ArrowMode.Grid => CardAt(items, Below(items, index)),
            Key.Up when mode == ArrowMode.Row => NearestInRow(AdjacentRow(items, -1), container),
            Key.Down when mode == ArrowMode.Row => NearestInRow(AdjacentRow(items, 1), container),
            _ => null,
        };
        if (target is null) return;
        target.Focus(NavigationMethod.Directional);
        target.BringIntoView();
        e.Handled = true;
    }

    /// <summary>The item the control is in, and that item's container.</summary>
    internal static int IndexOf(ItemsControl items, Control control, out Control? container)
    {
        for (Control? c = control; c is not null && c != items; c = c.GetVisualParent() as Control)
        {
            var index = items.IndexFromContainer(c);
            if (index >= 0)
            {
                container = c;
                return index;
            }
        }
        container = null;
        return -1;
    }

    /// <summary>The card for item <paramref name="index"/>, made and scrolled to if it's out of view.</summary>
    internal static Control? CardAt(ItemsControl items, int index)
    {
        if (index < 0 || index >= items.ItemCount) return null;
        var container = items.ContainerFromIndex(index);
        if (container is null)
        {
            items.ScrollIntoView(index);
            container = items.ContainerFromIndex(index);
        }
        return container is null ? null : FirstFocusable(container);
    }

    internal static Control? FirstFocusable(Control container) =>
        container.GetSelfAndVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);

    /// <summary>How many cards fit on a line (the last line can have fewer).</summary>
    private static int Columns(ItemsControl items) =>
        items.GetRealizedContainers().Where(c => c.IsVisible)
            .GroupBy(c => Math.Round(c.Bounds.Top))
            .Select(line => line.Count())
            .DefaultIfEmpty(1)
            .Max();

    /// <summary>The card under item <paramref name="index"/>, or the last card when the line below is short.</summary>
    private static int Below(ItemsControl items, int index)
    {
        var columns = Columns(items);
        var below = index + columns;
        var last = items.ItemCount - 1;
        return below > last && index / columns < last / columns ? last : below;
    }

    /// <summary>
    /// The row of cards above or below: the next item of the list the rows are
    /// in (made if it's out of view), or else the next row on the page.
    /// </summary>
    private static ItemsControl? AdjacentRow(ItemsControl row, int direction)
    {
        for (var c = row.GetVisualParent() as Control; c is not null; c = c.GetVisualParent() as Control)
        {
            if (ItemsControl.ItemsControlFromItemContainer(c) is not { } rows || rows == row) continue;
            var index = rows.IndexFromContainer(c);
            if (index < 0) continue;
            for (var i = index + direction; i >= 0 && i < rows.ItemCount; i += direction)
            {
                var container = rows.ContainerFromIndex(i);
                if (container is null)
                {
                    rows.ScrollIntoView(i);
                    container = rows.ContainerFromIndex(i);
                }
                if (container is not null && RowIn(container) is { } found) return found;
            }
            return null;
        }
        return null;
    }

    private static ItemsControl? RowIn(Control container) =>
        container.GetVisualDescendants().OfType<ItemsControl>()
            .FirstOrDefault(r => GetMode(r) == ArrowMode.Row && r.IsEffectivelyVisible && r.ItemCount > 0);

    /// <summary>The card in <paramref name="row"/> nearest, side to side, to the one that had the focus.</summary>
    private static Control? NearestInRow(ItemsControl? row, Control from)
    {
        if (row is null || TopLevel.GetTopLevel(row) is not { } top) return null;
        var centre = from.TranslatePoint(new Point(from.Bounds.Width / 2, 0), top)?.X ?? 0;
        Control? best = null;
        var bestDistance = double.MaxValue;
        foreach (var container in row.GetRealizedContainers())
        {
            if (!container.IsEffectivelyVisible || container.TranslatePoint(new Point(container.Bounds.Width / 2, 0), top) is not { } p) continue;
            var distance = Math.Abs(p.X - centre);
            if (distance < bestDistance)
            {
                best = container;
                bestDistance = distance;
            }
        }
        return best is null ? CardAt(row, 0) : FirstFocusable(best);
    }
}
