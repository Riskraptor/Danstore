using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using DanStore.App.Services;
using DanStore.App.Views;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>The window fits the screen it opens on, so its search box and Close button are always there.</summary>
public sealed class WindowFitTests
{
    private static readonly Size Wanted = new(1280, 820), Minimum = new(780, 540);

    [Theory]
    [InlineData(1920, 1032, 1280, 820)] // 1920 × 1080 at 100%: as designed
    [InlineData(1536, 912, 1280, 820)]  // 1920 × 1200 at 125%
    [InlineData(1536, 816, 1280, 784)]  // 1920 × 1080 at 125%: 4 too few
    [InlineData(1280, 672, 1280, 640)]  // 1920 × 1080 at 150%, and 1280 × 720
    [InlineData(1366, 720, 1280, 688)]  // 1366 × 768
    [InlineData(1093, 566, 1061, 534)]  // 1366 × 768 at 125%
    [InlineData(910, 464, 878, 432)]    // 1366 × 768 at 150%
    [InlineData(1024, 720, 992, 688)]   // 1024 × 768
    public void A_window_is_never_bigger_than_the_room_on_the_screen(double roomWidth, double roomHeight, double width, double height)
    {
        var (size, minimum) = WindowFit.Sizes(new Size(roomWidth, roomHeight), Wanted, Minimum);
        Assert.Equal(new Size(width, height), size);
        // Windows adds a title bar and borders to the minimum (47 pixels at 125%): with those it must still
        // be no bigger than the window, or Windows makes the window taller than the screen again.
        Assert.Equal(new Size(Math.Min(780, width - 20), Math.Min(540, height - 44)), minimum);
        Assert.True(minimum.Height + 40 <= size.Height && minimum.Width + 16 <= size.Width);
    }

    [Fact]
    public void A_window_made_as_tall_as_the_screen_stays_that_tall()
    {
        var tall = new Size(1280, 825.7);
        Assert.Equal(tall, WindowFit.Sizes(new Size(1536, 825.6), tall, Minimum).Size);
    }

    [Fact]
    public void A_screen_that_doesnt_say_its_size_changes_nothing() =>
        Assert.Equal((Wanted, Minimum), WindowFit.Sizes(new Size(0, 0), Wanted, Minimum));

    [Theory]
    [InlineData(43, -34, 43, 0)]        // above the screen, as 1.4.1 opened at 1366 × 768
    [InlineData(43, 16, 43, 16)]        // whole
    [InlineData(-600, 100, -600, 100)]  // half off the side, as someone may want it
    [InlineData(-1270, 100, 0, 32)]     // all but gone to the left: all of it comes back
    [InlineData(1360, 100, 86, 32)]     // all but gone to the right
    [InlineData(43, 700, 43, 32)]       // its top behind the taskbar
    [InlineData(5000, 3000, 86, 32)]    // on a screen that was unplugged
    public void A_window_moves_only_when_its_top_is_out_of_reach(int x, int y, int toX, int toY) =>
        Assert.Equal(new PixelPoint(toX, toY), WindowFit.Place(new PixelRect(0, 0, 1366, 720), new PixelRect(x, y, 1280, 688), 48));

    [Fact]
    public void A_second_screen_beside_the_first_keeps_its_window()
    {
        var left = new PixelRect(-1920, 0, 1920, 1040);
        Assert.Equal(new PixelPoint(-1800, 50), WindowFit.Place(left, new PixelRect(-1800, 50, 1280, 820), 48));
        Assert.Equal(new PixelPoint(-1800, 0), WindowFit.Place(left, new PixelRect(-1800, -90, 1280, 820), 48));
    }

    [AvaloniaFact]
    public async Task The_real_window_is_brought_back_and_made_smaller_when_it_doesnt_fit()
    {
        using var s = Open(width: 1280, height: 820);
        var room = s.Window.Screens.Primary!.WorkingArea;
        s.Window.Position = new PixelPoint(100, -200);
        (s.Window.Width, s.Window.Height) = (1280, room.Height + 200);
        await Settle(100);

        s.Window.KeepOnScreen();
        await Settle(100);

        Assert.Equal(new Size(1280, room.Height - MainWindow.DesktopTitleBar - 2 * WindowFit.Gap), new Size(s.Window.Width, s.Window.Height));
        Assert.Equal(new PixelPoint(100, 0), s.Window.Position);
    }

    [AvaloniaFact]
    public async Task A_window_that_fits_is_left_where_it_is()
    {
        using var s = Open(width: 1280, height: 820);
        s.Window.Position = new PixelPoint(300, 120);
        await Settle(100);
        s.Window.KeepOnScreen();
        Assert.Equal((new PixelPoint(300, 120), 1280d, 820d, 780d, 540d),
            (s.Window.Position, s.Window.Width, s.Window.Height, s.Window.MinWidth, s.Window.MinHeight));
    }
}
