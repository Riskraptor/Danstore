using Avalonia.Media;

namespace DanStore.App.Services;

/// <summary>
/// Colour contrast as the Web Content Accessibility Guidelines measure it:
/// text needs at least 4.5:1 against what is behind it (3:1 for large text
/// and for the edges of buttons and boxes).
/// </summary>
public static class Contrast
{
    /// <summary>Normal-size text.</summary>
    public const double Text = 4.5;

    /// <summary>Large text, icons and the parts of a control.</summary>
    public const double Large = 3.0;

    /// <summary>How bright a colour looks, from 0 (black) to 1 (white). Transparency is ignored.</summary>
    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>The contrast ratio of two solid colours: 1 (none) to 21 (black on white).</summary>
    public static double Ratio(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>
    /// The solid colour seen when <paramref name="top"/> (which may be
    /// partly transparent) is painted over <paramref name="bottom"/>.
    /// </summary>
    public static Color Over(Color top, Color bottom)
    {
        var a = top.A / 255.0;
        var under = Opaque(bottom);
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    /// <summary>The ratio of <paramref name="text"/> painted on <paramref name="background"/>, both possibly translucent, over <paramref name="page"/>.</summary>
    public static double RatioOn(Color text, Color background, Color page)
    {
        var behind = Over(background, page);
        return Ratio(Over(text, behind), behind);
    }

    /// <summary>
    /// <paramref name="color"/> made darker (or lighter) in small steps until
    /// it reaches <paramref name="minimum"/> against every colour in
    /// <paramref name="against"/>, going as far as black (or white) if it
    /// must. Unchanged when it already does.
    /// </summary>
    public static Color AtLeast(Color color, double minimum, bool darken, params Color[] against)
    {
        var c = Opaque(color);
        var end = darken ? Colors.Black : Colors.White;
        for (var step = 0; step < 100 && c != end && !against.All(b => Ratio(c, b) >= minimum); step++)
        {
            var next = Mix(c, end, 0.05);
            // Near the end a 5% step rounds to nothing (#0A0A0A stays #0A0A0A): finish the way.
            c = next == c ? end : next;
        }
        return c;
    }

    /// <summary><paramref name="a"/> moved <paramref name="amount"/> (0 to 1) of the way towards <paramref name="b"/>.</summary>
    public static Color Mix(Color a, Color b, double amount)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * Math.Clamp(amount, 0, 1));
        return Color.FromRgb(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }

    /// <summary>The same colour with a new opacity (0 to 255).</summary>
    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);
}
