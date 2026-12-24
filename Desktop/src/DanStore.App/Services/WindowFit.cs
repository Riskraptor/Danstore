using Avalonia;

namespace DanStore.App.Services;

/// <summary>
/// The size and place that keep all of a window on the screen. The usual 1280 × 820 is taller
/// than many laptops have room for (a 1920 × 1080 screen at 150% has 672 above the taskbar), and
/// a window centred there starts above the screen: its search box and Close button can't be seen.
/// </summary>
public static class WindowFit
{
    /// <summary>Left free on each side of a window made smaller, so it still looks like a window and not a maximised one.</summary>
    public const double Gap = 16;

    /// <summary>
    /// How far below its size a window's minimum stays. On Windows, Avalonia adds the usual title bar and
    /// borders (39 high) to the minimum, though DanStore draws its own: a minimum as big as the window makes it bigger.
    /// </summary>
    private static readonly Size Frame = new(20, 44);

    /// <summary>Less than this isn't a screen's real room (some Linux desktops don't say): it's left alone.</summary>
    private static readonly Size Least = new(320, 240);

    /// <summary>
    /// The size for a window that would like to be <paramref name="wanted"/>, where there is
    /// <paramref name="room"/>, and the smallest it may be made: never more than fits.
    /// </summary>
    public static (Size Size, Size Minimum) Sizes(Size room, Size wanted, Size minimum)
    {
        if (room.Width < Least.Width || room.Height < Least.Height) return (wanted, minimum);
        var size = new Size(Fit(room.Width, wanted.Width), Fit(room.Height, wanted.Height));
        return (size, new Size(Math.Min(minimum.Width, size.Width - Frame.Width), Math.Min(minimum.Height, size.Height - Frame.Height)));
    }

    /// <summary>1 more than there is still fits: at 125% a window as tall as the screen can come out a fraction taller.</summary>
    private static double Fit(double room, double wanted) => wanted <= room + 1 ? wanted : room - 2 * Gap;

    /// <summary>
    /// Where <paramref name="window"/> goes in <paramref name="area"/> (a screen without its taskbar):
    /// where it is, unless its top <paramref name="bar"/> pixels, which move and close it, are out of reach.
    /// Then all of it comes back.
    /// </summary>
    public static PixelPoint Place(PixelRect area, PixelRect window, int bar)
    {
        var enough = Math.Min(window.Width, 4 * bar);
        var reachable = window.Y >= area.Y && window.Y + bar <= area.Bottom
            && window.Right - enough >= area.X && window.X + enough <= area.Right;
        if (reachable) return window.Position;
        return new PixelPoint(
            Math.Clamp(window.X, area.X, Math.Max(area.X, area.Right - window.Width)),
            Math.Clamp(window.Y, area.Y, Math.Max(area.Y, area.Bottom - window.Height)));
    }
}
