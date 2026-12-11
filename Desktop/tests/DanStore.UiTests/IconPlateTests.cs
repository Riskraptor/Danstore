using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DanStore.App.Controls;
using DanStore.App.Services;
using DanStore.Core.Settings;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Icons the Store draws for a coloured tile: Telegram's is a white plane on
/// nothing, which vanishes on a white starter-pack tile. Such a picture gets
/// a plate behind it; one that shows well enough is left as it is.
/// </summary>
public sealed class IconPlateTests
{
    /// <summary>A 32 x 32 picture: a disc of <paramref name="mark"/> on nothing, or a full square of it.</summary>
    private static Bitmap Picture(Color mark, bool square = false)
    {
        var bitmap = new WriteableBitmap(new PixelSize(32, 32), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var frame = bitmap.Lock())
        {
            var row = new byte[frame.RowBytes];
            for (var y = 0; y < 32; y++)
            {
                Array.Clear(row);
                for (var x = 0; x < 32; x++)
                {
                    var inside = square || (x - 15.5) * (x - 15.5) + (y - 15.5) * (y - 15.5) <= 13 * 13;
                    if (!inside) continue;
                    row[x * 4] = mark.B;
                    row[x * 4 + 1] = mark.G;
                    row[x * 4 + 2] = mark.R;
                    row[x * 4 + 3] = 255;
                }
                Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, row.Length);
            }
        }
        return bitmap;
    }

    /// <summary>An icon on a starter-pack tile: a 36 px square in the pop-up colour, as on Home.</summary>
    private static (Border Tile, AppIcon Icon) OnTile(AppServices services, string productId, Bitmap picture)
    {
        services.Images.RememberIcon(productId, 26, picture);
        var icon = new AppIcon { Width = 26, Height = 26, DecodeWidth = 26, CornerRadius = new CornerRadius(7), ProductId = productId, Source = $"https://example.invalid/{productId}.png" };
        var tile = new Border { Width = 36, Height = 36, Padding = new Thickness(4), Child = icon };
        tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable("FlyoutBrush"));
        return (tile, icon);
    }

    [AvaloniaFact]
    public async Task Light_icons_get_a_plate_on_light_tiles()
    {
        using var services = BrowsingUiTests.Services(BrowsingUiTests.TempRoot(), new BrowsingUiTests.FakeStore { Online = false });
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var (whiteTile, white) = OnTile(services, "9WHITEPLANE0", Picture(Colors.White));
        var (paleTile, pale) = OnTile(services, "9PALEYELLOW0", Picture(Color.Parse("#FFF4C0")));
        var (blackTile, black) = OnTile(services, "9BLACKMARK00", Picture(Color.Parse("#111111")));
        var (blueTile, blue) = OnTile(services, "9BLUEMARK000", Picture(Color.Parse("#2B7DE9")));
        var (squareTile, square) = OnTile(services, "9WHITESQUARE", Picture(Colors.White, square: true));
        var window = new Window
        {
            Width = 400, Height = 100,
            Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { whiteTile, paleTile, blackTile, blueTile, squareTile } },
        };
        window.Show();
        try
        {
            AppIcon[] all = [white, pale, black, blue, square];
            await Until(() => all.All(i => i.State == ImageState.Loaded));
            await Settle(100);

            // Light marks on the light tile: a plate, dark enough for them to stand out (3:1, as for any graphic).
            foreach (var icon in new[] { white, pale })
            {
                Assert.True(icon.ShowsPlate, $"{icon.ProductId} should have a plate on a light tile");
                var plate = Assert.IsAssignableFrom<ISolidColorBrush>(icon.PlateBrush).Color;
                Assert.True(Contrast.Ratio(plate, Colors.White) >= Contrast.Large);
            }
            // Ones that show well, and a full square that brings its own background: as they are.
            Assert.False(black.ShowsPlate);
            Assert.False(blue.ShowsPlate);
            Assert.False(square.ShowsPlate);

            // The same the other way round: a dark mark on a dark tile gets a light plate; the white one no longer needs one.
            DanStore.App.App.ApplyTheme(ThemeChoice.Dark);
            await Settle(100);
            Assert.True(black.ShowsPlate, "a dark mark should have a plate on a dark tile");
            var light = Assert.IsAssignableFrom<ISolidColorBrush>(black.PlateBrush).Color;
            Assert.True(Contrast.Ratio(light, Color.Parse("#111111")) >= Contrast.Large);
            Assert.False(white.ShowsPlate);
            Assert.False(pale.ShowsPlate);
            Assert.False(blue.ShowsPlate);
            Assert.False(square.ShowsPlate);
        }
        finally
        {
            DanStore.App.App.ApplyTheme(ThemeChoice.Light);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void An_unreadable_picture_is_looked_at_and_logged_once()
    {
        // The log goes with reports (its last 64 KB): an icon that can't be read is said once, not on every
        // theme change or state change that asks again.
        var root = BrowsingUiTests.TempRoot();
        Directory.CreateDirectory(root);
        var log = Path.Combine(root, "danstore.log");
        DanStore.Core.Log.Initialize(log);
        var unreadable = Picture(Colors.White);
        unreadable.Dispose();

        Assert.Null(PictureLook.Of(unreadable));
        Assert.Null(PictureLook.Of(unreadable));

        var said = File.ReadAllLines(log).Count(line => line.Contains("Couldn't look at an icon's pixels", StringComparison.Ordinal));
        Assert.Equal(1, said);
        // One that can be read is still looked at.
        Assert.NotNull(PictureLook.Of(Picture(Colors.White)));
    }

    [AvaloniaFact]
    public async Task A_plate_goes_when_the_picture_does()
    {
        using var services = BrowsingUiTests.Services(BrowsingUiTests.TempRoot(), new BrowsingUiTests.FakeStore { Online = false });
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var (tile, icon) = OnTile(services, "9WHITEPLANE1", Picture(Colors.White));
        icon.Title = "Telegram";
        var window = new Window { Width = 200, Height = 100, Content = tile };
        window.Show();
        try
        {
            await Until(() => icon.State == ImageState.Loaded && icon.ShowsPlate);
            // No picture: the coloured initial tile, with no plate under it.
            icon.ProductId = null;
            icon.Source = null;
            await Until(() => icon.ShowsInitial);
            Assert.False(icon.ShowsPlate);
        }
        finally
        {
            window.Close();
        }
    }
}
