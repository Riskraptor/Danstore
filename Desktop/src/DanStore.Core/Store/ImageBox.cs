namespace DanStore.Core.Store;

/// <summary>
/// Sizes a picture's box before the picture arrives, from the width and
/// height the Store lists for it, so the page doesn't shift when it loads.
/// </summary>
public static class ImageBox
{
    /// <summary>Screenshots without a listed size are assumed to be 16:9.</summary>
    public const double DefaultAspect = 16.0 / 9.0;

    /// <summary>Narrowest box: a tall phone screenshot is still a usable tile.</summary>
    public const double MinAspect = 9.0 / 20.0;

    /// <summary>Widest box: a panorama doesn't take over the row.</summary>
    public const double MaxAspect = 21.0 / 9.0;

    /// <summary>The width of a box <paramref name="boxHeight"/> tall that fits the picture exactly.</summary>
    public static double WidthFor(int width, int height, double boxHeight)
    {
        var aspect = width > 0 && height > 0 ? (double)width / height : DefaultAspect;
        return Math.Round(boxHeight * Math.Clamp(aspect, MinAspect, MaxAspect), MidpointRounding.AwayFromZero);
    }

    public static double WidthFor(this StoreImage image, double boxHeight) => WidthFor(image.Width, image.Height, boxHeight);
}
