using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using DanStore.Core;

namespace DanStore.UiTests;

/// <summary>Program icons are saved by DanStore's own PNG writer; Skia must read them back unchanged.</summary>
public sealed class PngTests
{
    [AvaloniaFact]
    public void Skia_reads_back_the_pixels_written()
    {
        // 2×2 opaque BGRA: red, green / blue, white.
        byte[] pixels = [0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255];
        var path = Path.Combine(Path.GetTempPath(), $"danstore-{Guid.NewGuid():N}.png");
        try
        {
            Png.SaveBgra(pixels, 2, 2, path);
            using var bitmap = new Bitmap(path);
            Assert.Equal(new PixelSize(2, 2), bitmap.PixelSize);

            var buffer = Marshal.AllocHGlobal(16);
            try
            {
                bitmap.CopyPixels(new PixelRect(0, 0, 2, 2), buffer, 16, 8);
                var read = new byte[16];
                Marshal.Copy(buffer, read, 0, 16);
                if (bitmap.Format == Avalonia.Platform.PixelFormat.Rgba8888)
                    for (var i = 0; i < 16; i += 4) (read[i], read[i + 2]) = (read[i + 2], read[i]);
                Assert.Equal(pixels, read);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
