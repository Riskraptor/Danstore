using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DanStore.Core.Packages;

/// <summary>One file in a zip's central directory.</summary>
/// <param name="RecordOffset">Where its central directory record starts, from the start of the central directory.</param>
public sealed record ZipEntry(
    string Name,
    ushort Method,
    long CompressedSize,
    long Size,
    long LocalHeaderOffset,
    uint Crc32,
    int RecordOffset,
    int RecordLength)
{
    public const ushort Stored = 0;
    public const ushort Deflated = 8;
}

/// <summary>Where a zip's central directory is, read from its end records.</summary>
/// <param name="EndRecordsOffset">Start of the end records (the zip64 end record when there is one, else the end of central directory record).</param>
public readonly record struct ZipEnd(long CentralDirectoryOffset, long CentralDirectorySize, long EntryCount, long EndRecordsOffset, bool Zip64);

/// <summary>
/// Reads the table of contents of a zip (MSIX packages and bundles are zips,
/// usually zip64) from its last bytes, so a remote package can be listed with
/// a range request or two instead of downloading it. Strict on purpose: an
/// MSIX is written by Microsoft's tools in one fixed layout, so anything
/// unusual (gaps, duplicate names, encryption, odd methods) is refused rather
/// than guessed at.
/// </summary>
public static class ZipDirectory
{
    private const uint LocalHeaderSignature = 0x04034b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;

    /// <summary>The smallest tail that always holds the end records (they can carry a 64 KiB comment).</summary>
    public const int MaxEndRecordsSize = 22 + 0xFFFF + 20 + 56;

    /// <summary>
    /// Finds the end records in the last bytes of a zip.
    /// </summary>
    /// <param name="tail">The zip's last bytes.</param>
    /// <param name="tailStart">Where <paramref name="tail"/> starts in the zip.</param>
    /// <param name="length">The zip's length.</param>
    public static ZipEnd ReadEnd(ReadOnlySpan<byte> tail, long tailStart, long length)
    {
        if (tailStart < 0 || tailStart + tail.Length != length) throw Bad("the end of the file is missing");
        var eocd = -1;
        for (var i = tail.Length - 22; i >= 0 && tail.Length - i <= 22 + 0xFFFF; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail[i..]) != EndSignature) continue;
            // The comment must run exactly to the end of the file.
            if (i + 22 + BinaryPrimitives.ReadUInt16LittleEndian(tail[(i + 20)..]) != tail.Length) continue;
            eocd = i;
            break;
        }
        if (eocd < 0) throw Bad("it has no end of central directory record");

        var end = tail[eocd..];
        if (BinaryPrimitives.ReadUInt16LittleEndian(end[4..]) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(end[6..]) != 0)
            throw Bad("it spans several disks");
        long entries = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
        long cdSize = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
        long cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
        var endRecords = tailStart + eocd;
        var zip64 = false;

        var locator = eocd - 20;
        if (locator >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(tail[locator..]) == Zip64LocatorSignature)
        {
            var recordOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(tail[(locator + 8)..]);
            var at = recordOffset - tailStart;
            if (at < 0 || at + 56 > locator) throw Bad("its zip64 end record isn't where the locator says");
            var record = tail[(int)at..];
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != Zip64EndSignature) throw Bad("its zip64 end record is damaged");
            // Size of the rest of the record; nothing may sit between it and the locator.
            if (at + 12 + (long)BinaryPrimitives.ReadUInt64LittleEndian(record[4..]) != locator) throw Bad("its zip64 end record has an unexpected size");
            var total = (long)BinaryPrimitives.ReadUInt64LittleEndian(record[32..]);
            if (BinaryPrimitives.ReadUInt64LittleEndian(record[24..]) != (ulong)total) throw Bad("it spans several disks");
            entries = total;
            cdSize = (long)BinaryPrimitives.ReadUInt64LittleEndian(record[40..]);
            cdOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(record[48..]);
            endRecords = recordOffset;
            zip64 = true;
        }
        else if (entries == 0xFFFF || cdSize == 0xFFFFFFFF || cdOffset == 0xFFFFFFFF)
        {
            throw Bad("its zip64 locator is missing");
        }

        if (entries < 0 || cdSize < 0 || cdOffset < 0 || cdOffset + cdSize != endRecords)
            throw Bad("its central directory isn't right before the end records");
        return new ZipEnd(cdOffset, cdSize, entries, endRecords, zip64);
    }

    /// <summary>Parses a central directory (its exact bytes) into entries.</summary>
    public static IReadOnlyList<ZipEntry> ReadEntries(ReadOnlySpan<byte> centralDirectory, ZipEnd end)
    {
        if (centralDirectory.Length != end.CentralDirectorySize) throw Bad("its central directory has the wrong size");
        var list = new List<ZipEntry>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var p = 0;
        while (p < centralDirectory.Length)
        {
            var r = centralDirectory[p..];
            if (r.Length < 46 || BinaryPrimitives.ReadUInt32LittleEndian(r) != CentralHeaderSignature) throw Bad("its central directory is damaged");
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(r[8..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(r[10..]);
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(r[16..]);
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(r[20..]);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(r[24..]);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(r[28..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(r[30..]);
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(r[32..]);
            var disk = BinaryPrimitives.ReadUInt16LittleEndian(r[34..]);
            long localHeader = BinaryPrimitives.ReadUInt32LittleEndian(r[42..]);
            var recordLength = 46 + nameLength + extraLength + commentLength;
            if (r.Length < recordLength) throw Bad("its central directory is cut short");
            if ((flags & 1) != 0) throw Bad("it is encrypted");
            if (method is not (ZipEntry.Stored or ZipEntry.Deflated)) throw Bad($"it uses compression method {method}");

            var name = Encoding.UTF8.GetString(r.Slice(46, nameLength));
            if (name.Length == 0 || name.Contains('\0')) throw Bad("it has a file without a proper name");

            // Zip64 extra field: the real values of whichever fields are saturated, in this order.
            var extra = r.Slice(46 + nameLength, extraLength);
            var needSize = size == 0xFFFFFFFF;
            var needCompressed = compressed == 0xFFFFFFFF;
            var needOffset = localHeader == 0xFFFFFFFF;
            var needDisk = disk == 0xFFFF;
            while (extra.Length >= 4)
            {
                var id = BinaryPrimitives.ReadUInt16LittleEndian(extra);
                var length = BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]);
                if (extra.Length < 4 + length) throw Bad("a zip64 extra field is cut short");
                var data = extra.Slice(4, length);
                if (id == 1)
                {
                    var at = 0;
                    if (needSize) { size = Next(data, ref at); needSize = false; }
                    if (needCompressed) { compressed = Next(data, ref at); needCompressed = false; }
                    if (needOffset) { localHeader = Next(data, ref at); needOffset = false; }
                    if (needDisk)
                    {
                        if (at + 4 > data.Length) throw Bad("a zip64 extra field is too short");
                        disk = (ushort)BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
                        needDisk = false;
                    }
                }
                extra = extra[(4 + length)..];
            }
            if (needSize || needCompressed || needOffset || needDisk) throw Bad("a zip64 extra field is missing");
            if (disk != 0) throw Bad("it spans several disks");
            if (size < 0 || compressed < 0 || localHeader < 0 || localHeader >= end.CentralDirectoryOffset)
                throw Bad($"{name} has impossible sizes");
            if (method == ZipEntry.Stored && size != compressed) throw Bad($"{name} has two different sizes");
            if (!names.Add(name)) throw Bad($"it has {name} twice");

            list.Add(new ZipEntry(name, method, compressed, size, localHeader, crc, p, recordLength));
            p += recordLength;
        }
        if (list.Count != end.EntryCount) throw Bad("its central directory has the wrong number of files");
        return list;
    }

    private static long Next(ReadOnlySpan<byte> zip64Extra, ref int at)
    {
        if (at + 8 > zip64Extra.Length) throw Bad("a zip64 extra field is too short");
        var value = (long)BinaryPrimitives.ReadUInt64LittleEndian(zip64Extra[at..]);
        at += 8;
        return value;
    }

    /// <summary>The size of an entry's local header (signature to end of extra field), checked against its central record.</summary>
    /// <param name="localHeader">At least the first 30 bytes of the local header, plus its name when <paramref name="checkName"/> is set.</param>
    public static int LocalHeaderLength(ReadOnlySpan<byte> localHeader, ZipEntry entry, bool checkName)
    {
        if (localHeader.Length < 30 || BinaryPrimitives.ReadUInt32LittleEndian(localHeader) != LocalHeaderSignature)
            throw Bad($"the local header of {entry.Name} is damaged");
        if (BinaryPrimitives.ReadUInt16LittleEndian(localHeader[8..]) != entry.Method) throw Bad($"the local header of {entry.Name} disagrees with the central directory");
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(localHeader[26..]);
        int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(localHeader[28..]);
        if (checkName)
        {
            if (localHeader.Length < 30 + nameLength) throw Bad($"the local header of {entry.Name} is cut short");
            if (Encoding.UTF8.GetString(localHeader.Slice(30, nameLength)) != entry.Name) throw Bad($"the local header of {entry.Name} has another name");
        }
        return 30 + nameLength + extraLength;
    }

    /// <summary>
    /// The digest an APPX signature calls AXCD: the central directory as it
    /// was before AppxSignature.p7x was added (its record left out), followed
    /// by the end records rewritten to match.
    /// </summary>
    public static byte[] CentralDirectoryDigest(ReadOnlySpan<byte> centralDirectory, ReadOnlySpan<byte> endRecords, ZipEnd end, ZipEntry signature)
    {
        var withoutSignature = new byte[centralDirectory.Length - signature.RecordLength];
        centralDirectory[..signature.RecordOffset].CopyTo(withoutSignature);
        centralDirectory[(signature.RecordOffset + signature.RecordLength)..].CopyTo(withoutSignature.AsSpan(signature.RecordOffset));
        var newSize = (ulong)withoutSignature.Length;
        var newOffset = (ulong)signature.LocalHeaderOffset;

        var records = endRecords.ToArray();
        var span = records.AsSpan();
        var eocd = 0;
        if (end.Zip64)
        {
            if (span.Length < 56 + 20 + 22 || BinaryPrimitives.ReadUInt32LittleEndian(span) != Zip64EndSignature) throw Bad("its zip64 end record is damaged");
            var recordLength = 12 + (int)BinaryPrimitives.ReadUInt64LittleEndian(span[4..]);
            BinaryPrimitives.WriteUInt64LittleEndian(span[24..], BinaryPrimitives.ReadUInt64LittleEndian(span[24..]) - 1);
            BinaryPrimitives.WriteUInt64LittleEndian(span[32..], BinaryPrimitives.ReadUInt64LittleEndian(span[32..]) - 1);
            BinaryPrimitives.WriteUInt64LittleEndian(span[40..], newSize);
            BinaryPrimitives.WriteUInt64LittleEndian(span[48..], newOffset);
            var locator = recordLength;
            if (BinaryPrimitives.ReadUInt32LittleEndian(span[locator..]) != Zip64LocatorSignature) throw Bad("its zip64 locator is damaged");
            BinaryPrimitives.WriteUInt64LittleEndian(span[(locator + 8)..], newOffset + newSize);
            eocd = locator + 20;
        }
        if (span.Length < eocd + 22 || BinaryPrimitives.ReadUInt32LittleEndian(span[eocd..]) != EndSignature) throw Bad("its end record is damaged");
        var e = span[eocd..];
        if (BinaryPrimitives.ReadUInt16LittleEndian(e[8..]) is var onDisk and not 0xFFFF) BinaryPrimitives.WriteUInt16LittleEndian(e[8..], (ushort)(onDisk - 1));
        if (BinaryPrimitives.ReadUInt16LittleEndian(e[10..]) is var total and not 0xFFFF) BinaryPrimitives.WriteUInt16LittleEndian(e[10..], (ushort)(total - 1));
        if (BinaryPrimitives.ReadUInt32LittleEndian(e[12..]) != 0xFFFFFFFF) BinaryPrimitives.WriteUInt32LittleEndian(e[12..], (uint)newSize);
        if (BinaryPrimitives.ReadUInt32LittleEndian(e[16..]) != 0xFFFFFFFF) BinaryPrimitives.WriteUInt32LittleEndian(e[16..], (uint)newOffset);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(withoutSignature);
        hash.AppendData(records);
        return hash.GetHashAndReset();
    }

    private static PackageVerificationException Bad(string why) => new($"The package isn't a well-formed zip: {why}.");
}
