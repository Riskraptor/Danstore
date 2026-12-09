using DanStore.Core.Store;

namespace DanStore.Tests;

public class ImageBoxTests
{
    [Theory]
    [InlineData(1732, 980, 218, 385)]   // a landscape desktop screenshot
    [InlineData(1920, 1080, 218, 388)]  // 16:9
    [InlineData(1000, 1000, 218, 218)]  // square
    [InlineData(1080, 1920, 200, 113)]  // a tall phone screenshot
    public void Boxes_follow_the_picture_shape(int width, int height, double boxHeight, double expected) =>
        Assert.Equal(expected, ImageBox.WidthFor(width, height, boxHeight));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1280, 0)]
    [InlineData(0, 720)]
    [InlineData(-5, 720)]
    public void Unknown_sizes_are_taken_as_16_by_9(int width, int height) =>
        Assert.Equal(Math.Round(218 * 16.0 / 9.0), ImageBox.WidthFor(width, height, 218));

    [Fact]
    public void Extreme_shapes_are_kept_within_bounds()
    {
        Assert.Equal(Math.Round(100 * ImageBox.MaxAspect), ImageBox.WidthFor(10000, 100, 100));
        Assert.Equal(Math.Round(100 * ImageBox.MinAspect), ImageBox.WidthFor(100, 10000, 100));
    }

    [Fact]
    public void Store_images_carry_their_own_size() =>
        Assert.Equal(385, new StoreImage("screenshot", "https://x/1.png", 1732, 980).WidthFor(218));
}
