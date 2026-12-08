using System.Buffers.Binary;
using System.IO.Compression;
using DanStore.Core;

namespace DanStore.Tests;

public class PngTests
{
    // 2×2 BGRA: red, green / blue, half-transparent white.
    internal static readonly byte[] Pixels =
    [
        0, 0, 255, 255,    0, 255, 0, 255,
        255, 0, 0, 255,    255, 255, 255, 128,
    ];

    [Fact]
    public void Writes_a_well_formed_rgba_png()
    {
        using var stream = new MemoryStream();
        Png.Encode(Pixels, 2, 2, stream);
        var png = stream.ToArray();

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);

        var chunks = new List<(string Type, byte[] Data)>();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            chunks.Add((System.Text.Encoding.ASCII.GetString(png, at + 4, 4), png.AsSpan(at + 8, length).ToArray()));
            at += 12 + length;
        }
        Assert.Equal(["IHDR", "IDAT", "IEND"], chunks.Select(c => c.Type));

        var header = chunks[0].Data;
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(header));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)));
        Assert.Equal(new byte[] { 8, 6, 0, 0, 0 }, header[8..]);

        // Every PNG ends with the same IEND chunk, whose CRC is AE 42 60 82.
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 }, png[^12..]);

        using var rows = new MemoryStream();
        using (var zlib = new ZLibStream(new MemoryStream(chunks[1].Data), CompressionMode.Decompress)) zlib.CopyTo(rows);
        Assert.Equal(new byte[]
        {
            0, 255, 0, 0, 255,    0, 255, 0, 255,
            0, 0, 0, 255, 255,    255, 255, 255, 128,
        }, rows.ToArray());
    }

    [Fact]
    public void Rejects_a_buffer_of_the_wrong_size()
    {
        var path = Path.Combine(Path.GetTempPath(), $"danstore-{Guid.NewGuid():N}.png");
        Assert.Throws<ArgumentException>(() => Png.SaveBgra(Pixels.AsSpan(4), 2, 2, path));
        Assert.False(File.Exists(path));
    }
}
