using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace DanStore.App.Controls;

/// <summary>
/// The window's content behind a dialog or the picture viewer. While
/// <see cref="IsInert"/> is set, screen readers don't see anything in it, so
/// the dialog on top is all there is to read; the dialog keeps the keyboard in
/// itself (see MainWindow).
/// </summary>
public class InertGrid : Grid
{
    public static readonly StyledProperty<bool> IsInertProperty =
        AvaloniaProperty.Register<InertGrid, bool>(nameof(IsInert));

    private InertPeer? _peer;

    public bool IsInert
    {
        get => GetValue(IsInertProperty);
        set => SetValue(IsInertProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new InertPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsInertProperty) _peer?.Refresh();
    }

    private sealed class InertPeer(InertGrid owner) : ControlAutomationPeer(owner)
    {
        public void Refresh() => InvalidateChildren();

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => owner.IsInert ? null : base.GetChildrenCore();

        // Only a layout grid: nothing to say about it itself.
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
    }
}
