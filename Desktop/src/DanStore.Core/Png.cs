using System.Buffers.Binary;
using System.IO.Compression;

namespace DanStore.Core;

/// <summary>
/// Writes 32-bit pixels as a PNG file. It needs no graphics stack, so the
/// command line and the elevated worker can save icons as well as the window.
/// </summary>
public static class Png
{
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Saves top-down BGRA pixels (straight alpha), replacing the file atomically.</summary>
    public static void SaveBgra(ReadOnlySpan<byte> bgra, int width, int height, string path)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (bgra.Length != width * height * 4) throw new ArgumentException("Expected width × height × 4 bytes.", nameof(bgra));

        var tmp = path + ".tmp";
        using (var file = File.Create(tmp)) Encode(bgra, width, height, file);
        File.Move(tmp, path, overwrite: true);
    }

    public static void Encode(ReadOnlySpan<byte> bgra, int width, int height, Stream output)
    {
        output.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;  // bits per channel
        header[9] = 6;  // RGBA
        // compression, filter and interlace methods: 0
        WriteChunk(output, "IHDR"u8, header);

        // Each row: filter type 0 (none), then RGBA.
        var rows = new byte[height * (1 + width * 4)];
        for (int y = 0, o = 0; y < height; y++)
        {
            rows[o++] = 0;
            var row = bgra.Slice(y * width * 4, width * 4);
            for (var x = 0; x < row.Length; x += 4)
            {
                rows[o++] = row[x + 2];
                rows[o++] = row[x + 1];
                rows[o++] = row[x];
                rows[o++] = row[x + 3];
            }
        }
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true)) zlib.Write(rows);
        WriteChunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND"u8, []);
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(Crc(0xFFFFFFFFu, type), data) ^ 0xFFFFFFFFu);
        output.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
