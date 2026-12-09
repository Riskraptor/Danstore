using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DanStore.App.Services;

/// <summary>
/// Fetches an app's page ahead when the pointer rests on its tile (or the
/// tile gets keyboard focus), so it opens at once when clicked. A quick pass
/// across a row fetches nothing: only a pause on one tile does.
/// </summary>
public static class Prefetch
{
    public static readonly AttachedProperty<string?> ProductIdProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("ProductId", typeof(Prefetch));

    /// <summary>How long the pointer has to rest on a tile.</summary>
    public static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(220);

    /// <summary>Does the fetching; set at start-up (left empty, hovering does nothing).</summary>
    public static Action<string>? Handler { get; set; }

    // One tile is under the pointer at a time, so one timer serves them all.
    private static DispatcherTimer? _timer;
    private static Control? _pending;

    static Prefetch()
    {
        ProductIdProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            control.PointerEntered -= OnEntered;
            control.PointerExited -= OnExited;
            control.GotFocus -= OnFocused;
            control.LostFocus -= OnExited;
            if (e.NewValue is not string) return;
            control.PointerEntered += OnEntered;
            control.PointerExited += OnExited;
            control.GotFocus += OnFocused;
            control.LostFocus += OnExited;
        });
    }

    public static string? GetProductId(Control control) => control.GetValue(ProductIdProperty);
    public static void SetProductId(Control control, string? value) => control.SetValue(ProductIdProperty, value);

    private static void OnEntered(object? sender, PointerEventArgs e) => Start(sender as Control);
    private static void OnFocused(object? sender, GotFocusEventArgs e) => Start(sender as Control);

    private static void OnExited(object? sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, _pending)) return;
        _pending = null;
        _timer?.Stop();
    }

    private static void Start(Control? control)
    {
        if (control is null || Handler is null) return;
        _pending = control;
        _timer ??= new DispatcherTimer(HoverDelay, DispatcherPriority.Background, (_, _) => Fire());
        _timer.Stop();
        _timer.Start();
    }

    private static void Fire()
    {
        _timer?.Stop();
        var control = _pending;
        _pending = null;
        if (control is not null && GetProductId(control) is { Length: > 0 } id) Handler?.Invoke(id);
    }
}
