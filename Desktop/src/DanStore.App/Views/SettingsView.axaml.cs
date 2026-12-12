using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

/// <summary>Settings' home. "Find a setting" keeps the focus while its matches show under it.</summary>
public partial class SettingsView : UserControl
{
    /// <summary>An icon from Assets/Icons.axaml by its name ("Box" for Icon.Box).</summary>
    public static readonly FuncValueConverter<string?, Geometry?> IconOf = new(name =>
        name is not null && Application.Current?.TryFindResource("Icon." + name, out var icon) == true ? icon as Geometry : null);

    public SettingsView()
    {
        InitializeComponent();
        // Escape too, though the window's own Escape (for its dialogs) has already seen it.
        FindBox.AddHandler(KeyDownEvent, OnFindKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        FindBox.GotFocus += (_, _) => Vm?.Finder.Show();
        // A click in the box brings its matches back, after the page was left too.
        FindBox.AddHandler(PointerPressedEvent, (_, _) => Vm?.Finder.Show(asked: true), RoutingStrategies.Tunnel, handledEventsToo: true);
        // Leaving the box hides its matches, unless it's for one of them: a press on the list
        // (which comes before the focus moves). Once let go, they close if the focus went elsewhere.
        FindBox.LostFocus += (_, _) =>
        {
            if (!_pressingMatch) Vm?.Finder.Close();
        };
        FindResults.AddHandler(PointerPressedEvent, (_, _) => _pressingMatch = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Let go anywhere on the page, before a match's click.
        AddHandler(PointerReleasedEvent, (_, _) => LetGo(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>A press on one of the matches is under way (see the constructor).</summary>
    private bool _pressingMatch;

    private void LetGo()
    {
        if (!_pressingMatch) return;
        _pressingMatch = false;
        // After the click: one chosen has closed them already; otherwise, if the focus isn't back in the box, they go.
        Dispatcher.UIThread.Post(() =>
        {
            if (!FindBox.IsFocused) Vm?.Finder.Close();
        });
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.KeyModifiers != KeyModifiers.None || (e.Handled && e.Key != Key.Escape)) return;
        var finder = vm.Finder;
        if (!finder.HandleKey(e.Key)) return;
        e.Handled = true;
        // The focus stays in the box, so say which line the arrows (or Enter, bringing the list back) moved to.
        if (e.Key is Key.Up or Key.Down or Key.Enter && finder.IsOpen)
        {
            var index = finder.HighlightedIndex;
            vm.Main.Announce(index >= 0 && index < finder.Results.Count
                ? $"{finder.Results[index].AccessibleName}, {index + 1} of {finder.Results.Count}"
                : finder.Text);
        }
    }
}
