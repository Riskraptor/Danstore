using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using DanStore.App.Services;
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
        // Leaving the box hides its matches, unless it's for one of them (a click).
        FindBox.LostFocus += (_, _) =>
        {
            if (!FindResults.IsPointerOver) Vm?.Finder.Close();
        };
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    /// <summary>
    /// Whether <paramref name="theme"/> is one of Windows' high-contrast themes. Settings' views
    /// carry the "contrast" class then, for the hover and highlight looks those themes need.
    /// </summary>
    internal static bool IsContrast(ThemeVariant theme) => theme == SystemTheme.HighContrastDark || theme == SystemTheme.HighContrastLight;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThemeVariantScope.ActualThemeVariantProperty) Classes.Set("contrast", IsContrast(ActualThemeVariant));
    }

    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.KeyModifiers != KeyModifiers.None || (e.Handled && e.Key != Key.Escape)) return;
        var finder = vm.Finder;
        if (!finder.HandleKey(e.Key)) return;
        e.Handled = true;
        // The focus stays in the box, so say which line the arrows moved to.
        if (e.Key is Key.Up or Key.Down && finder.IsOpen)
        {
            var index = finder.HighlightedIndex;
            vm.Main.Announce(index >= 0 && index < finder.Results.Count
                ? $"{finder.Results[index].AccessibleName}, {index + 1} of {finder.Results.Count}"
                : finder.Text);
        }
    }
}
