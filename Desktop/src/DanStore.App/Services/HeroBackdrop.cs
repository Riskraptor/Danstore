using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;

namespace DanStore.App.Services;

/// <summary>The colours an app's tinted panel uses: which theme's text reads on the colour, and what is changed so every line stays readable.</summary>
public sealed record TintPalette(ThemeVariant Variant, IReadOnlyDictionary<string, Color> Colors);

/// <summary>
/// What sits behind the top of an app's page: the app's own colour, when its
/// listing gives one, or its artwork, softened.
/// </summary>
public static class HeroBackdrop
{
    /// <summary>The artwork is shrunk to this many pixels across, then stretched back: a blur for the price of two resizes.</summary>
    public const int BlurWidth = 64;

    /// <summary>How much bigger than <see cref="BlurWidth"/> it is stretched back to, smoothly, so no blocks show.</summary>
    private const int Stretch = 8;

    /// <summary>
    /// The app's colour from its listing, or null when it has none worth
    /// showing: the Store gives nearly every app plain white, which is no
    /// colour at all, and some "transparent".
    /// </summary>
    public static Color? Tint(string? backgroundColor)
    {
        var text = backgroundColor?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (!text.StartsWith('#') && text.Length is 6 or 8 && text.All(Uri.IsHexDigit)) text = "#" + text;
        if (!Color.TryParse(text, out var color) || color.A < 0xFF) return null;
        if (color.R == 0xFF && color.G == 0xFF && color.B == 0xFF) return null;
        return color;
    }

    /// <summary>
    /// The artwork, blurred: shrunk to <see cref="BlurWidth"/> pixels across
    /// and stretched back smoothly. Slow enough to keep off the UI thread.
    /// </summary>
    public static Bitmap? Render(Bitmap source)
    {
        var size = source.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) return null;
        var height = Math.Max(1, (int)Math.Round(BlurWidth * (double)size.Height / size.Width));
        using var small = source.CreateScaledBitmap(new PixelSize(BlurWidth, height), BitmapInterpolationMode.HighQuality);
        return small.CreateScaledBitmap(new PixelSize(BlurWidth * Stretch, height * Stretch), BitmapInterpolationMode.HighQuality);
    }

    /// <summary>The brushes a tinted panel may change (see <see cref="PaletteFor"/>).</summary>
    public static readonly IReadOnlyList<string> TintedKeys =
        ["TextBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentTextBrush", "AccentHoverBrush", "SuccessBrush", "WarningBrush",
         "AccentBrush", "OnAccentBrush"];

    /// <summary>
    /// How a panel in <paramref name="tint"/> keeps its text readable: the
    /// theme whose text reads best on it (dark text on a light colour, white on
    /// a dark one), and any of that theme's text colours that would fall short
    /// of 4.5:1 on the colour (or on a chip over it) made darker or lighter
    /// until they don't. When the colour is too close to the accent for the
    /// button to stand out, the button turns plain: the text colour, filled.
    /// </summary>
    /// <param name="colorOf">A theme's colour for a resource key, or null.</param>
    public static TintPalette PaletteFor(Color tint, Func<ThemeVariant, string, Color?> colorOf)
    {
        Color TextOn(ThemeVariant v) => Contrast.Over(colorOf(v, "TextBrush") ?? (v == ThemeVariant.Dark ? Colors.White : Colors.Black), tint);
        var variant = Contrast.Ratio(TextOn(ThemeVariant.Light), tint) >= Contrast.Ratio(TextOn(ThemeVariant.Dark), tint)
            ? ThemeVariant.Light
            : ThemeVariant.Dark;
        var dark = variant == ThemeVariant.Dark;
        var chip = Contrast.Over(colorOf(variant, "SubtleHoverBrush") ?? Colors.Transparent, tint);
        Color[] behind = [tint, chip];

        var colors = new Dictionary<string, Color>();
        foreach (var key in (string[])["TextBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentTextBrush", "AccentHoverBrush", "SuccessBrush", "WarningBrush"])
        {
            if (colorOf(variant, key) is not { } color) continue;
            if (behind.All(b => Contrast.Ratio(Contrast.Over(color, b), b) >= Contrast.Text)) continue;
            colors[key] = Contrast.AtLeast(Contrast.Over(color, tint), Contrast.Text, !dark, behind);
        }

        if (colorOf(variant, "AccentBrush") is { } accent && Contrast.Ratio(Contrast.Over(accent, tint), tint) < Contrast.Large)
        {
            var fill = Contrast.Over(colorOf(variant, "TextBrush") ?? (dark ? Colors.White : Colors.Black), tint);
            colors["AccentBrush"] = fill;
            colors["AccentHoverBrush"] = Contrast.Mix(fill, tint, 0.15);
            colors["OnAccentBrush"] = Contrast.Ratio(Colors.White, fill) >= Contrast.Ratio(Colors.Black, fill) ? Colors.White : Colors.Black;
        }
        return new TintPalette(variant, colors);
    }

    /// <summary>A theme's colour for <paramref name="key"/> from the app's resources, or null.</summary>
    public static Color? ColorOf(ThemeVariant variant, string key) =>
        Application.Current?.TryGetResource(key, variant, out var value) == true
            ? value switch
            {
                ISolidColorBrush brush => brush.Color,
                Color color => color,
                _ => null,
            }
            : null;
}
