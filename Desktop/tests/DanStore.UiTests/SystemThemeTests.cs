using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.Core.Settings;

namespace DanStore.UiTests;

/// <summary>
/// Windows' accent colour and its high contrast themes, given as Windows
/// would give them: nothing on this PC is changed.
/// </summary>
public sealed class SystemThemeTests
{
    /// <summary>Windows' "Desert" contrast theme: dark text on a light background.</summary>
    private static readonly HighContrastColors Desert = new(
        Window: Color.Parse("#FFFAEF"), WindowText: Color.Parse("#3D3D3D"), Highlight: Color.Parse("#903909"),
        HighlightText: Color.Parse("#FFF5E3"), GrayText: Color.Parse("#676767"), Hotlight: Color.Parse("#1C5E75"));

    /// <summary>A made-up dark contrast theme whose colours match nothing DanStore or Fluent use.</summary>
    private static readonly HighContrastColors Odd = new(
        Window: Color.Parse("#101820"), WindowText: Color.Parse("#F0F0A0"), Highlight: Color.Parse("#40E0A0"),
        HighlightText: Color.Parse("#002010"), GrayText: Color.Parse("#A0A0B0"), Hotlight: Color.Parse("#FFC0FF"));

    private static Application App => Application.Current!;

    private static Color Get(string key, ThemeVariant variant)
    {
        Assert.True(App.TryGetResource(key, variant, out var value), $"{key} is missing for {variant}");
        return ColorOf(key, value);
    }

    private static Color ColorOf(string key, object? value) => value switch
    {
        ISolidColorBrush brush => brush.Color,
        Color color => color,
        _ => throw new InvalidOperationException($"{key} is a {value?.GetType().Name}"),
    };

    private static PlatformColorValues HighContrast => new() { ContrastPreference = ColorContrastPreference.High, ThemeVariant = PlatformThemeVariant.Dark };

    [AvaloniaFact]
    public void With_high_contrast_on_everything_takes_the_contrast_themes_colours()
    {
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var night = HighContrastColors.NightSky;
        SystemTheme.Apply(App, HighContrast, night);

        // Whatever was chosen in Settings.
        Assert.True(SystemTheme.IsHighContrast(App));
        Assert.Equal(SystemTheme.HighContrastDark, App.RequestedThemeVariant);
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        Assert.Equal(SystemTheme.HighContrastDark, App.RequestedThemeVariant);

        var hc = SystemTheme.HighContrastDark;
        Assert.Equal(night.WindowText, Get("TextBrush", hc));
        Assert.Equal(night.WindowText, Get("TextSecondaryBrush", hc));
        Assert.Equal(night.WindowText, Get("TextTertiaryBrush", hc));
        Assert.Equal(night.Window, Get("WindowBrush", hc));
        Assert.Equal(night.Window, Get("CardBrush", hc));
        Assert.Equal(night.WindowText, Get("CardStrokeBrush", hc));
        Assert.Equal(night.Highlight, Get("AccentBrush", hc));
        Assert.Equal(night.HighlightText, Get("OnAccentBrush", hc));
        Assert.Equal(night.Hotlight, Get("AccentTextBrush", hc));
        // The standard controls too (switches, boxes, focus rectangles).
        Assert.Equal(night.WindowText, Get("SystemBaseHighColor", hc));
        Assert.Equal(night.Window, Get("SystemAltHighColor", hc));
        Assert.Equal(night.Highlight, Get("SystemAccentColor", hc));
        // Things it doesn't set come from the dark theme.
        Assert.True(App.TryGetResource("ControlCornerRadius", hc, out _));

        // Off again: the theme chosen in Settings.
        SystemTheme.Apply(App, new PlatformColorValues());
        Assert.False(SystemTheme.IsHighContrast(App));
        Assert.Equal(ThemeVariant.Light, App.RequestedThemeVariant);
    }

    [AvaloniaFact]
    public void A_light_contrast_theme_builds_on_the_light_theme()
    {
        SystemTheme.Apply(App, HighContrast, Desert);
        Assert.Equal(SystemTheme.HighContrastLight, App.RequestedThemeVariant);
        Assert.Equal(Desert.WindowText, Get("TextBrush", SystemTheme.HighContrastLight));
        Assert.Equal(Desert.Window, Get("FlyoutBrush", SystemTheme.HighContrastLight));
        Assert.Equal(Desert.Highlight, Get("DangerFillBrush", SystemTheme.HighContrastLight));
        Assert.Equal(Desert.HighlightText, Get("OnDangerBrush", SystemTheme.HighContrastLight));
    }

    [AvaloniaFact]
    public async Task Turning_high_contrast_on_while_DanStore_is_open_repaints_it()
    {
        using var s = AccessibilityTests.Open();
        // Dark first, so the standard controls' dark brushes are already made and in use.
        DanStore.App.App.ApplyTheme(ThemeChoice.Dark);
        await AccessibilityTests.Settle(200);
        SystemTheme.Apply(App, HighContrast, Odd);
        await AccessibilityTests.Settle(200);

        Assert.Equal(SystemTheme.HighContrastDark, s.Window.ActualThemeVariant);
        var title = s.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("title") && t.IsEffectivelyVisible);
        Assert.Equal(Odd.WindowText, Assert.IsAssignableFrom<ISolidColorBrush>(title.Foreground).Color);
        // A standard control's brushes too, not only DanStore's own.
        foreach (var key in new[] { "SystemControlForegroundBaseHighBrush", "TextControlForeground" })
        {
            Assert.True(s.Window.TryFindResource(key, s.Window.ActualThemeVariant, out var value), key);
            Assert.Equal(Odd.WindowText, ColorOf(key, value));
        }
        foreach (var (key, colour) in new[] { ("ToggleSwitchFillOn", Odd.Highlight), ("ButtonBackground", Odd.Window), ("ButtonBorderBrush", Odd.WindowText), ("ComboBoxBackground", Odd.Window) })
        {
            Assert.True(s.Window.TryFindResource(key, s.Window.ActualThemeVariant, out var value), key);
            Assert.Equal(colour, ColorOf(key, value));
        }

        // Off again: the standard controls go back to DanStore's dark theme.
        SystemTheme.UseHighContrast(App, null);
        DanStore.App.App.ApplyTheme(ThemeChoice.Dark);
        await AccessibilityTests.Settle(100);
        Assert.True(s.Window.TryFindResource("TextControlForeground", ThemeVariant.Dark, out var text));
        Assert.Equal(Colors.White, ColorOf("TextControlForeground", text));
    }

    [AvaloniaTheory]
    [InlineData("#FFE600")] // a pale yellow: unreadable on white as it is
    [InlineData("#001F5C")] // a deep navy: unreadable on the dark theme as it is
    [InlineData("#0078D4")] // Windows' default blue
    [InlineData("#E81123")] // red
    public void The_Windows_accent_colour_is_used_and_kept_readable(string windows)
    {
        var accent = Color.Parse(windows);
        SystemTheme.Apply(App, new PlatformColorValues { AccentColor1 = accent });
        Assert.Equal(accent, SystemTheme.Accent(App));

        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var fill = Get("AccentBrush", variant);
            var onAccent = Get("OnAccentBrush", variant);
            Assert.True(Contrast.Ratio(onAccent, fill) >= Contrast.Text, $"{variant}: button label on {fill} is {Contrast.Ratio(onAccent, fill):0.00}:1");
            Assert.True(Contrast.Ratio(onAccent, Get("AccentHoverBrush", variant)) >= Contrast.Text);
            Assert.Equal(fill, Get("AccentColor", variant));
            // The standard controls (switches, progress bars) take it too.
            Assert.Equal(fill, Get("SystemAccentColor", variant));

            var text = Get("AccentTextBrush", variant);
            var window = Get("WindowBrush", variant);
            var page = Contrast.Over(Get("LayerBrush", variant), window);
            foreach (var surface in new[] { window, page, Contrast.Over(Get("CardBrush", variant), page), Contrast.Over(Get("SubtleHoverBrush", variant), page), Get("FlyoutBrush", variant) })
            {
                Assert.True(Contrast.Ratio(text, surface) >= Contrast.Text, $"{variant}: accent text {text} on {surface} is {Contrast.Ratio(text, surface):0.00}:1");
            }
        }
        // It keeps Windows' hue: still a blue, a red, a yellow.
        Assert.Equal(Hue(accent), Hue(Get("AccentBrush", ThemeVariant.Light)), tolerance: 12);
        Assert.Equal(Hue(accent), Hue(Get("AccentBrush", ThemeVariant.Dark)), tolerance: 12);
    }

    [AvaloniaFact]
    public void Without_a_Windows_accent_DanStores_own_blue_comes_back()
    {
        SystemTheme.UseAccent(App, Color.Parse("#E81123"));
        Assert.NotEqual(Color.Parse("#0D5CD3"), Get("AccentBrush", ThemeVariant.Light));
        SystemTheme.UseAccent(App, null);
        Assert.Null(SystemTheme.Accent(App));
        Assert.Equal(Color.Parse("#0D5CD3"), Get("AccentBrush", ThemeVariant.Light));
        Assert.Equal(Color.Parse("#4C9AFF"), Get("AccentBrush", ThemeVariant.Dark));
        Assert.Equal(Color.Parse("#0A4DB3"), Get("AccentTextBrush", ThemeVariant.Light));
        Assert.Equal(Color.Parse("#0D5CD3"), Get("SystemAccentColor", ThemeVariant.Light));
    }

    private static double Hue(Color c) => c.ToHsv().H;
}
