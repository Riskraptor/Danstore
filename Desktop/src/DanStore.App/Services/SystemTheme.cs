using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using DanStore.App.ViewModels;
using DanStore.Core.Settings;

namespace DanStore.App.Services;

/// <summary>
/// The colours Windows uses while high contrast is on (Settings › Accessibility ›
/// Contrast themes): its system colours, which every app should use instead of
/// its own.
/// </summary>
public sealed record HighContrastColors(Color Window, Color WindowText, Color Highlight, Color HighlightText, Color GrayText, Color Hotlight)
{
    /// <summary>Windows' "Night sky" contrast theme, for when Windows can't be asked.</summary>
    public static HighContrastColors NightSky { get; } = new(
        Window: Colors.Black, WindowText: Colors.White, Highlight: Color.Parse("#8EE3F0"), HighlightText: Color.Parse("#263B50"),
        GrayText: Color.Parse("#A6A6A6"), Hotlight: Color.Parse("#FFFF00"));

    /// <summary>The colours of the contrast theme Windows is using now.</summary>
    public static HighContrastColors FromWindows()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            return new(Sys(ColorWindow), Sys(ColorWindowText), Sys(ColorHighlight), Sys(ColorHighlightText), Sys(ColorGrayText), Sys(ColorHotlight));
        }
#endif
        return NightSky;
    }

#if WINDOWS
    private const int ColorWindow = 5, ColorWindowText = 8, ColorHighlight = 13, ColorHighlightText = 14, ColorGrayText = 17, ColorHotlight = 26;

    /// <summary>A system colour: Windows gives it as 0x00BBGGRR.</summary>
    private static Color Sys(int index)
    {
        var bgr = Native.GetSysColor(index);
        return Color.FromRgb((byte)(bgr & 0xFF), (byte)((bgr >> 8) & 0xFF), (byte)((bgr >> 16) & 0xFF));
    }
#endif
}

#if WINDOWS
internal static partial class Native
{
    [LibraryImport("user32.dll")]
    internal static partial uint GetSysColor(int index);
}
#endif

/// <summary>The accent colours one theme uses, worked out from Windows' accent colour.</summary>
/// <param name="Fill">Filled buttons, switches and progress, behind <c>OnAccentBrush</c> text.</param>
/// <param name="Hover">A filled button under the pointer.</param>
/// <param name="Soft">A faint tint behind accent text (chips).</param>
/// <param name="Text">Links and accent text on the window, the page, cards and pop-ups.</param>
public sealed record AccentColors(Color Fill, Color Hover, Color Soft, Color Text)
{
    /// <summary>
    /// The accent made readable: the fill keeps its label at 4.5:1 or more,
    /// and the text keeps 4.5:1 on every surface it can sit on. Windows lets
    /// people pick any colour, so a pale yellow is darkened for the light
    /// theme and a deep navy lightened for the dark one.
    /// </summary>
    public static AccentColors From(Color accent, bool dark, Color onAccent, IReadOnlyList<Color> surfaces)
    {
        var fill = Contrast.AtLeast(accent, Contrast.Text, darken: !dark, onAccent);
        // A little lighter under the pointer, or darker when lighter would make the label hard to read.
        var hover = Contrast.Mix(fill, Colors.White, dark ? 0.12 : 0.08);
        if (Contrast.Ratio(onAccent, hover) < Contrast.Text) hover = Contrast.Mix(fill, Colors.Black, 0.1);
        var text = Contrast.AtLeast(dark ? Contrast.Mix(accent, Colors.White, 0.3) : accent, Contrast.Text, darken: !dark, [.. surfaces]);
        return new(fill, hover, Contrast.WithAlpha(fill, dark ? (byte)0x26 : (byte)0x14), text);
    }
}

/// <summary>
/// Follows Windows' colours: its accent colour instead of DanStore's blue
/// (made readable, see <see cref="AccentColors"/>), and while high contrast
/// is on, its contrast theme's colours for everything, whatever the theme
/// chosen in Settings.
/// </summary>
public static class SystemTheme
{
    /// <summary>The theme while a dark contrast theme is on; anything it doesn't set comes from Dark.</summary>
    public static ThemeVariant HighContrastDark { get; } = new("HighContrastDark", ThemeVariant.Dark);

    /// <summary>The theme while a light contrast theme ("Desert") is on.</summary>
    public static ThemeVariant HighContrastLight { get; } = new("HighContrastLight", ThemeVariant.Light);

    private static readonly string[] AccentKeys = ["AccentColor", "AccentBrush", "AccentHoverBrush", "AccentSoftBrush", "AccentTextBrush"];
    private static readonly ThemeVariant[] Themes = [ThemeVariant.Light, ThemeVariant.Dark];

    /// <summary>What one app is following (tests start a fresh app for each test).</summary>
    private sealed class State
    {
        public ThemeChoice Choice = ThemeChoice.System;
        public ThemeVariant? HighContrast;
        public HighContrastColors? ContrastColors;
        public Color? Accent;
        /// <summary>DanStore's own accent colours, to go back to when Windows stops giving one.</summary>
        public Dictionary<(ThemeVariant, string), object?>? OwnAccent;
        /// <summary>The standard controls' colours as App.axaml sets them, to go back to after high contrast.</summary>
        public Dictionary<ThemeVariant, Color[]>? OwnPalette;
        /// <summary>The accent fill each theme uses now.</summary>
        public Dictionary<ThemeVariant, Color> Fill = [];
    }

    private static readonly ConditionalWeakTable<Application, State> States = new();

    private static State StateOf(Application app) => States.GetValue(app, _ => new State());

    /// <summary>Windows high contrast is on.</summary>
    public static bool IsHighContrast(Application app) => StateOf(app).HighContrast is not null;

    /// <summary>The accent colour in use, when Windows has given one.</summary>
    public static Color? Accent(Application app) => StateOf(app).Accent;

    /// <summary>Starts following Windows' colours. Call once the app's resources are loaded.</summary>
    public static void Follow(Application app)
    {
        if (app.PlatformSettings is not { } settings) return;
        settings.ColorValuesChanged += (_, values) => Dispatcher.UIThread.Post(() => Apply(app, values));
        Apply(app, settings.GetColorValues());
    }

    /// <summary>Uses one set of Windows' colours (tests pass their own contrast theme).</summary>
    public static void Apply(Application app, PlatformColorValues values, HighContrastColors? contrastTheme = null)
    {
        UseAccent(app, values.AccentColor1.A == 0 ? null : values.AccentColor1);
        UseHighContrast(app, values.ContrastPreference == ColorContrastPreference.High ? contrastTheme ?? HighContrastColors.FromWindows() : null);
    }

    /// <summary>The theme chosen in Settings, unless Windows high contrast is on.</summary>
    public static void UseTheme(Application app, ThemeChoice choice)
    {
        var state = StateOf(app);
        state.Choice = choice;
        app.RequestedThemeVariant = state.HighContrast ?? SettingsViewModel.VariantFor(choice);
    }

    // ── Accent ─────────────────────────────────────────────────────────

    /// <summary>Uses <paramref name="accent"/>, made readable, in place of DanStore's blue; null brings the blue back.</summary>
    public static void UseAccent(Application app, Color? accent)
    {
        var state = StateOf(app);
        if (state.OwnAccent is not null && Equals(state.Accent, accent)) return;
        Remember(app, state);
        state.Accent = accent;

        foreach (var theme in Themes)
        {
            if (ThemeResources(app, theme) is not { } d) continue;
            if (accent is { } a)
            {
                var dark = theme == ThemeVariant.Dark;
                var colors = AccentColors.From(a, dark, ColorOf(d, "OnAccentBrush") ?? (dark ? Colors.Black : Colors.White), Surfaces(d));
                d["AccentColor"] = colors.Fill;
                d["AccentBrush"] = new SolidColorBrush(colors.Fill);
                d["AccentHoverBrush"] = new SolidColorBrush(colors.Hover);
                d["AccentSoftBrush"] = new SolidColorBrush(colors.Soft);
                d["AccentTextBrush"] = new SolidColorBrush(colors.Text);
                state.Fill[theme] = colors.Fill;
            }
            else
            {
                foreach (var key in AccentKeys)
                {
                    if (state.OwnAccent!.TryGetValue((theme, key), out var v) && v is not null) d[key] = v;
                }
                state.Fill.Remove(theme);
            }
        }
        UsePaletteAccents(app, state);
    }

    /// <summary>DanStore's own colours, before anything here changes them.</summary>
    private static void Remember(Application app, State state)
    {
        if (state.OwnAccent is not null) return;
        state.OwnAccent = [];
        state.OwnPalette = [];
        foreach (var theme in Themes)
        {
            if (ThemeResources(app, theme) is { } d)
            {
                foreach (var key in AccentKeys) state.OwnAccent[(theme, key)] = d.TryGetValue(key, out var v) ? v : null;
            }
            if (Palette(app, theme) is { } palette) state.OwnPalette[theme] = [.. PaletteColours.Select(p => p.Get(palette))];
        }
    }

    /// <summary>The accent fill on the standard controls (switches, sliders, progress bars, text selection).</summary>
    private static void UsePaletteAccents(Application app, State state)
    {
        foreach (var theme in Themes)
        {
            if (IsContrastBase(state, theme) || Palette(app, theme) is not { } palette) continue;
            if (state.Fill.TryGetValue(theme, out var fill)) palette.Accent = fill;
            else if (state.OwnPalette?.TryGetValue(theme, out var own) == true) palette.Accent = own[0];
        }
    }

    private static bool IsContrastBase(State state, ThemeVariant theme) => state.ContrastColors is not null && state.HighContrast?.InheritVariant == theme;

    /// <summary>
    /// A fresh copy of Fluent, the standard controls' theme, with the contrast
    /// theme's colours for the theme it builds on and DanStore's own for the
    /// other. Fluent makes each brush once, from the palette as it is then, so
    /// changing a palette doesn't repaint brushes already in use; a fresh copy
    /// makes them again. Only needed when high contrast goes on or off.
    /// </summary>
    private static void RebuildFluent(Application app, State state)
    {
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is not { } old) return;
        var fresh = new FluentTheme { DensityStyle = old.DensityStyle };
        foreach (var theme in Themes)
        {
            var palette = new ColorPaletteResources();
            if (IsContrastBase(state, theme))
            {
                var c = state.ContrastColors!;
                foreach (var (_, set, role) in PaletteColours)
                {
                    set(palette, role switch
                    {
                        Role.Accent => c.Highlight,
                        Role.Text => c.WindowText,
                        Role.Disabled => c.GrayText,
                        _ => c.Window,
                    });
                }
            }
            else
            {
                if (state.OwnPalette?.TryGetValue(theme, out var own) == true)
                {
                    for (var i = 0; i < PaletteColours.Length; i++) PaletteColours[i].Set(palette, own[i]);
                }
                if (state.Fill.TryGetValue(theme, out var fill)) palette.Accent = fill;
            }
            fresh.Palettes[theme] = palette;
        }
        app.Styles[app.Styles.IndexOf(old)] = fresh;
    }

    private enum Role { Accent, Window, Text, Disabled }

    /// <summary>Every colour of a Fluent palette, and which contrast theme colour stands in for it.</summary>
    private static readonly (Func<ColorPaletteResources, Color> Get, Action<ColorPaletteResources, Color> Set, Role Role)[] PaletteColours =
    [
        (p => p.Accent, (p, c) => p.Accent = c, Role.Accent),
        (p => p.RegionColor, (p, c) => p.RegionColor = c, Role.Window),
        (p => p.AltHigh, (p, c) => p.AltHigh = c, Role.Window),
        (p => p.AltLow, (p, c) => p.AltLow = c, Role.Window),
        (p => p.AltMedium, (p, c) => p.AltMedium = c, Role.Window),
        (p => p.AltMediumHigh, (p, c) => p.AltMediumHigh = c, Role.Window),
        (p => p.AltMediumLow, (p, c) => p.AltMediumLow = c, Role.Window),
        (p => p.BaseHigh, (p, c) => p.BaseHigh = c, Role.Text),
        (p => p.BaseLow, (p, c) => p.BaseLow = c, Role.Window), // the background of standard buttons
        (p => p.BaseMedium, (p, c) => p.BaseMedium = c, Role.Text),
        (p => p.BaseMediumHigh, (p, c) => p.BaseMediumHigh = c, Role.Text),
        (p => p.BaseMediumLow, (p, c) => p.BaseMediumLow = c, Role.Text),
        (p => p.ChromeAltLow, (p, c) => p.ChromeAltLow = c, Role.Text),
        (p => p.ChromeBlackHigh, (p, c) => p.ChromeBlackHigh = c, Role.Window),
        (p => p.ChromeBlackLow, (p, c) => p.ChromeBlackLow = c, Role.Window),
        (p => p.ChromeBlackMedium, (p, c) => p.ChromeBlackMedium = c, Role.Window),
        (p => p.ChromeBlackMediumLow, (p, c) => p.ChromeBlackMediumLow = c, Role.Window),
        (p => p.ChromeDisabledHigh, (p, c) => p.ChromeDisabledHigh = c, Role.Disabled),
        (p => p.ChromeDisabledLow, (p, c) => p.ChromeDisabledLow = c, Role.Disabled),
        (p => p.ChromeGray, (p, c) => p.ChromeGray = c, Role.Text),
        (p => p.ChromeHigh, (p, c) => p.ChromeHigh = c, Role.Text),
        (p => p.ChromeLow, (p, c) => p.ChromeLow = c, Role.Window),
        (p => p.ChromeMedium, (p, c) => p.ChromeMedium = c, Role.Window),
        (p => p.ChromeMediumLow, (p, c) => p.ChromeMediumLow = c, Role.Window),
        (p => p.ChromeWhite, (p, c) => p.ChromeWhite = c, Role.Window),
        (p => p.ErrorText, (p, c) => p.ErrorText = c, Role.Text),
        (p => p.ListLow, (p, c) => p.ListLow = c, Role.Window),
        (p => p.ListMedium, (p, c) => p.ListMedium = c, Role.Window),
    ];

    /// <summary>What text sits on in a theme: the window, the page over it, cards, a hovered row and pop-ups.</summary>
    internal static IReadOnlyList<Color> Surfaces(ResourceDictionary d)
    {
        var window = ColorOf(d, "WindowBrush") ?? Colors.White;
        var page = Contrast.Over(ColorOf(d, "LayerBrush") ?? Colors.Transparent, window);
        return
        [
            window,
            page,
            Contrast.Over(ColorOf(d, "CardBrush") ?? Colors.Transparent, page),
            Contrast.Over(ColorOf(d, "SubtleHoverBrush") ?? Colors.Transparent, page),
            ColorOf(d, "FlyoutBrush") ?? window,
        ];
    }

    private static Color? ColorOf(ResourceDictionary d, string key) =>
        d.TryGetValue(key, out var v) ? v switch
        {
            ISolidColorBrush brush => brush.Color,
            Color color => color,
            _ => null,
        } : null;

    private static ResourceDictionary? ThemeResources(Application app, ThemeVariant theme) =>
        app.Resources is ResourceDictionary r && r.ThemeDictionaries.TryGetValue(theme, out var d) ? d as ResourceDictionary : null;

    private static ColorPaletteResources? Palette(Application app, ThemeVariant theme) =>
        app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent && fluent.Palettes.TryGetValue(theme, out var palette) ? palette : null;

    // ── High contrast ──────────────────────────────────────────────────

    /// <summary>Uses a contrast theme's colours for everything, whatever the theme chosen in Settings; null turns it off.</summary>
    public static void UseHighContrast(Application app, HighContrastColors? colors)
    {
        var state = StateOf(app);
        Remember(app, state);
        if (Equals(state.ContrastColors, colors))
        {
            UseTheme(app, state.Choice);
            return;
        }
        if (colors is null)
        {
            state.HighContrast = null;
        }
        else
        {
            // DanStore's own brushes for it; anything not set there comes from Dark (or Light).
            var variant = Contrast.Luminance(colors.Window) < 0.5 ? HighContrastDark : HighContrastLight;
            if (app.Resources is ResourceDictionary r) r.ThemeDictionaries[variant] = HighContrastResources(colors);
            state.HighContrast = variant;
        }
        state.ContrastColors = colors;
        RebuildFluent(app, state);
        UseTheme(app, state.Choice);
    }

    /// <summary>
    /// DanStore's brushes and the standard controls' colours in a contrast
    /// theme's colours: text, edges and highlights only, no tints or shadows.
    /// </summary>
    internal static ResourceDictionary HighContrastResources(HighContrastColors c)
    {
        var d = new ResourceDictionary();
        void Brush(string key, Color color) => d[key] = new SolidColorBrush(color);
        void Brushes(Color color, params string[] keys) { foreach (var key in keys) Brush(key, color); }
        void Colours(Color color, params string[] keys) { foreach (var key in keys) d[key] = color; }

        // DanStore's own.
        d["AccentColor"] = c.Highlight;
        Brushes(c.Highlight, "AccentBrush", "AccentHoverBrush", "DangerFillBrush", "DangerFillHoverBrush", "DangerFillPressedBrush");
        Brushes(c.HighlightText, "OnAccentBrush", "OnDangerBrush");
        Brush("AccentTextBrush", c.Hotlight);
        Brushes(c.Window, "WindowBrush", "LayerBrush", "CardBrush", "CardHoverBrush", "SubtleBrush", "SubtleHoverBrush", "SubtlePressedBrush",
            "ControlBrush", "FlyoutBrush", "HeaderVeilBrush", "HeaderFadeBrush", "AccentSoftBrush", "SuccessSoftBrush", "DangerSoftBrush");
        // Edges show where every card, box and button is.
        Brushes(c.WindowText, "LayerStrokeBrush", "CardStrokeBrush", "ControlStrokeBrush", "DividerBrush");
        Brushes(c.WindowText, "TextBrush", "TextSecondaryBrush", "TextTertiaryBrush", "StarBrush", "SuccessBrush", "DangerBrush", "WarningBrush");
        Brush("SmokeBrush", Contrast.WithAlpha(c.Window, 0xCC));
        Brush("SkeletonBrush", c.GrayText);
        Brush("SkeletonHighlightBrush", Colors.Transparent);
        var none = new BoxShadows(new BoxShadow());
        d["CardShadow"] = none;
        d["CardHoverShadow"] = none;
        d["FlyoutShadow"] = none;

        // The standard controls: switches, sliders, boxes, menus, focus rectangles.
        Colours(c.Highlight, "SystemAccentColor", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
            "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3");
        Colours(c.Window, "SystemRegionColor", "SystemAltHighColor", "SystemAltLowColor", "SystemAltMediumColor", "SystemAltMediumHighColor",
            "SystemAltMediumLowColor", "SystemChromeBlackHighColor", "SystemChromeBlackLowColor", "SystemChromeBlackMediumColor",
            "SystemChromeBlackMediumLowColor", "SystemChromeLowColor", "SystemChromeMediumColor", "SystemChromeMediumLowColor",
            "SystemChromeWhiteColor", "SystemListLowColor", "SystemListMediumColor");
        Colours(c.WindowText, "SystemBaseHighColor", "SystemBaseLowColor", "SystemBaseMediumColor", "SystemBaseMediumHighColor",
            "SystemBaseMediumLowColor", "SystemChromeAltLowColor", "SystemChromeGrayColor", "SystemChromeHighColor", "SystemErrorTextColor");
        Colours(c.GrayText, "SystemChromeDisabledHighColor", "SystemChromeDisabledLowColor");
        // Standard buttons get an edge, and turn to the highlight colours under the pointer, as Windows draws them.
        Brushes(c.WindowText, "ButtonBorderBrush", "RepeatButtonBorderBrush", "ToggleButtonBorderBrush", "SplitButtonBorderBrush");
        Brushes(c.Highlight, "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed",
            "RepeatButtonBackgroundPointerOver", "RepeatButtonBackgroundPressed", "ToggleButtonBackgroundPointerOver", "ToggleButtonBackgroundPressed",
            "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed");
        Brushes(c.HighlightText, "ButtonForegroundPointerOver", "ButtonForegroundPressed", "RepeatButtonForegroundPointerOver",
            "RepeatButtonForegroundPressed", "ToggleButtonForegroundPointerOver", "ToggleButtonForegroundPressed", "ToggleButtonForegroundChecked",
            "ToggleButtonForegroundCheckedPointerOver", "ToggleButtonForegroundCheckedPressed");
        Brushes(c.GrayText, "ButtonForegroundDisabled", "ToggleButtonForegroundDisabled", "RepeatButtonForegroundDisabled", "TextControlForegroundDisabled");
        // Menu and list items under the pointer or chosen: the highlight colours, as Windows draws them.
        Brushes(c.Highlight, "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed",
            "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundPressed", "ComboBoxItemBackgroundSelected",
            "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed");
        Brushes(c.HighlightText, "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed",
            "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundPressed", "ComboBoxItemForegroundSelected",
            "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed");
        return d;
    }
}
