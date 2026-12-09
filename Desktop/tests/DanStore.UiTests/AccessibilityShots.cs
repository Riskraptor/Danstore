using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.Core.Settings;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Pictures of the accessibility work: the light, dark and high contrast
/// looks, the keyboard focus on Home, and Library in a narrow window. They
/// run with every test; set DANSTORE_A11Y_SHOTS to a folder to keep the PNGs.
/// </summary>
public sealed class AccessibilityShots
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("DANSTORE_A11Y_SHOTS");

    private static async Task Save(Session s, string name)
    {
        await Settle(600);
        if (Folder is null) return;
        Directory.CreateDirectory(Folder);
        s.Window.CaptureRenderedFrame()?.Save(Path.Combine(Folder, name + ".png"));
    }

    private static async Task<Session> Home(ThemeChoice theme)
    {
        var s = Open(theme);
        s.Vm.Home.OnActivated();
        await Until(() => s.Vm.Home.Rows.Count > 0 && s.Window.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible));
        await Settle(1000);
        return s;
    }

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    [InlineData("high-contrast")]
    public async Task Home_in_each_look(string look)
    {
        using var s = await Home(look == "light" ? ThemeChoice.Light : ThemeChoice.Dark);
        if (look == "high-contrast")
        {
            SystemTheme.Apply(Application.Current!, new PlatformColorValues { ContrastPreference = ColorContrastPreference.High }, HighContrastColors.NightSky);
            Assert.True(SystemTheme.IsHighContrast(Application.Current!));
            // The standard controls are made again in the new colours; give the pictures time to come back.
            await Settle(1500);
        }
        await Save(s, "home-" + look);
    }

    [AvaloniaFact]
    public async Task Home_with_the_keyboard_on_a_card()
    {
        using var s = await Home(ThemeChoice.Light);
        await Until(() => Focused(s) is TextBlock { Text: "Home" });
        // Tab into the first row of apps, then one card along with the arrow keys.
        for (var i = 0; i < 20 && !InARow(Focused(s)); i++) await Press(s, Avalonia.Input.Key.Tab);
        Assert.True(InARow(Focused(s)), $"Tab should reach a row of apps, got {Focused(s)}");
        var first = Focused(s);
        await Press(s, Avalonia.Input.Key.Right);
        Assert.NotSame(first, Focused(s));
        Assert.Contains(":focus-visible", ((Control)Focused(s)!).Classes);
        await Save(s, "home-keyboard-focus");
    }

    private static bool InARow(object? focused) =>
        focused is Control c && c.GetVisualAncestors().OfType<ItemsControl>().Any(i => ArrowKeys.GetMode(i) == ArrowMode.Row);

    [AvaloniaFact]
    public async Task Library_in_a_narrow_window()
    {
        using var s = Open(width: 780);
        s.Vm.Navigate(NavItem.Library);
        await Until(() => !s.Vm.Library.IsLoading);
        await Save(s, "library-narrow");
    }
}
