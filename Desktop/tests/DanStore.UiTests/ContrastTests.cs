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
}
