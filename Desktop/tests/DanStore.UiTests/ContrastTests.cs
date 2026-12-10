using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using DanStore.App.Services;

namespace DanStore.UiTests;

/// <summary>
/// The colours in App.axaml, measured the way the accessibility guidelines
/// do: text at least 4.5:1 against what is behind it.
/// </summary>
public sealed class ContrastTests
{
    [Fact]
    public void Ratios_match_the_guidelines()
    {
        Assert.Equal(21, Contrast.Ratio(Colors.Black, Colors.White), 2);
        Assert.Equal(1, Contrast.Ratio(Colors.Red, Colors.Red), 2);
        // A well-known pair: #767676 on white is the lightest grey that passes (4.54:1).
        Assert.Equal(4.54, Contrast.Ratio(Color.Parse("#767676"), Colors.White), 2);
    }

    [Fact]
    public void Translucent_colours_are_measured_as_they_look()
    {
        // 128/255 black over white.
        Assert.Equal(Color.Parse("#7F7F7F"), Contrast.Over(Color.Parse("#80000000"), Colors.White));
        Assert.Equal(Colors.White, Contrast.Over(Color.Parse("#00000000"), Colors.White));
        // Half-transparent black text on white is grey on white, not black on white.
        Assert.True(Contrast.RatioOn(Color.Parse("#80000000"), Colors.White, Colors.White) < 4.5);
    }

    [Fact]
    public void A_colour_can_be_darkened_until_it_passes()
    {
        var pale = Color.Parse("#7FB2FF");
        Assert.True(Contrast.Ratio(pale, Colors.White) < Contrast.Text);
        var fixedUp = Contrast.AtLeast(pale, Contrast.Text, darken: true, Colors.White);
        Assert.True(Contrast.Ratio(fixedUp, Colors.White) >= Contrast.Text);
        // Already fine: left alone.
        Assert.Equal(Colors.Black, Contrast.AtLeast(Colors.Black, Contrast.Text, darken: true, Colors.White));
    }

    private static Color Get(string key, ThemeVariant variant)
    {
        Assert.True(Application.Current!.TryGetResource(key, variant, out var value), $"{key} is missing for {variant}");
        return value switch
        {
            ISolidColorBrush brush => brush.Color,
            Color color => color,
            _ => throw new InvalidOperationException($"{key} is a {value?.GetType().Name}"),
        };
    }

    /// <summary>The surfaces text sits on: the window, the page layer over it, cards, a hovered row and pop-ups.</summary>
    private static IEnumerable<(string Name, Color Colour)> Surfaces(ThemeVariant variant)
    {
        var window = Get("WindowBrush", variant);
        var page = Contrast.Over(Get("LayerBrush", variant), window);
        yield return ("window", window);
        yield return ("page", page);
        yield return ("card", Contrast.Over(Get("CardBrush", variant), page));
        yield return ("hovered row", Contrast.Over(Get("SubtleHoverBrush", variant), page));
        yield return ("pop-up", Get("FlyoutBrush", variant));
    }

    public static TheoryData<string> Variants => new() { "Light", "Dark" };

    private static ThemeVariant Variant(string name) => name == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;

    [AvaloniaTheory]
    [MemberData(nameof(Variants))]
    public void Every_text_colour_is_readable_on_every_surface(string name)
    {
        var variant = Variant(name);
        foreach (var key in new[] { "TextBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentTextBrush", "DangerBrush" })
        {
            var text = Get(key, variant);
            foreach (var (surface, colour) in Surfaces(variant))
            {
                var ratio = Contrast.Ratio(Contrast.Over(text, colour), colour);
                Assert.True(ratio >= Contrast.Text, $"{name}: {key} on the {surface} is {ratio:0.00}:1");
            }
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Variants))]
    public void Filled_buttons_keep_their_labels_readable(string name)
    {
        var variant = Variant(name);
        var onDanger = Get("OnDangerBrush", variant);
        foreach (var key in new[] { "DangerFillBrush", "DangerFillHoverBrush", "DangerFillPressedBrush" })
        {
            var ratio = Contrast.Ratio(onDanger, Get(key, variant));
            Assert.True(ratio >= Contrast.Text, $"{name}: the danger button label on {key} is {ratio:0.00}:1");
        }
        var onAccent = Get("OnAccentBrush", variant);
        foreach (var key in new[] { "AccentBrush", "AccentHoverBrush" })
        {
            var ratio = Contrast.Ratio(onAccent, Get(key, variant));
            Assert.True(ratio >= Contrast.Text, $"{name}: the accent button label on {key} is {ratio:0.00}:1");
        }
    }

    /// <summary>Every colour an app's listing could tint its panel with: each channel in 16 steps, and the greys between.</summary>
    private static IEnumerable<Color> Tints()
    {
        for (var r = 0; r < 256; r += 17)
        for (var g = 0; g < 256; g += 17)
        for (var b = 0; b < 256; b += 17)
            yield return Color.FromRgb((byte)r, (byte)g, (byte)b);
        for (var grey = 0; grey < 256; grey++) yield return Color.FromRgb((byte)grey, (byte)grey, (byte)grey);
    }

    /// <summary>
    /// An app's colour behind its panel (HeroBackdrop.PaletteFor): every text
    /// colour stays at least 4.5:1 on the colour and on the chips over it
    /// (at rest, under the pointer and pressed), and the main button stands
    /// out from the colour with a readable label, for any colour at all.
    /// </summary>
    [AvaloniaFact]
    public void Every_text_colour_is_readable_on_any_app_colour_and_its_chips()
    {
        string[] texts = ["TextBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentTextBrush", "AccentHoverBrush", "SuccessBrush", "WarningBrush"];
        string[] chips = ["SubtleBrush", "SubtleHoverBrush", "SubtlePressedBrush"];
        var failures = new List<string>();
        foreach (var tint in Tints())
        {
            var palette = HeroBackdrop.PaletteFor(tint, HeroBackdrop.ColorOf);
            Color Of(string key) => palette.Colors.TryGetValue(key, out var c) ? c : Get(key, palette.Variant);
            Assert.All(palette.Colors.Keys, key => Assert.Contains(key, HeroBackdrop.TintedKeys));

            var surfaces = chips.Select(chip => (chip, Contrast.Over(Of(chip), tint))).Prepend(("the colour", tint)).ToList();
            foreach (var text in texts)
            foreach (var (surface, behind) in surfaces)
            {
                var ratio = Contrast.Ratio(Contrast.Over(Of(text), behind), behind);
                if (ratio < Contrast.Text) failures.Add($"{tint}: {text} on {surface} is {ratio:0.00}:1");
            }

            var accent = Contrast.Over(Of("AccentBrush"), tint);
            var edge = Contrast.Ratio(accent, tint);
            if (edge < Contrast.Large) failures.Add($"{tint}: the main button is {edge:0.00}:1 on the colour");
            foreach (var fill in new[] { "AccentBrush", "AccentHoverBrush" })
            {
                var label = Contrast.Ratio(Of("OnAccentBrush"), Contrast.Over(Of(fill), tint));
                if (label < Contrast.Text) failures.Add($"{tint}: the main button's label on {fill} is {label:0.00}:1");
            }
        }
        Assert.True(failures.Count == 0, $"{failures.Count} problems, such as:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Take(15))}");
    }
}
