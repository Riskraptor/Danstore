using System.Buffers.Binary;
using System.Formats.Asn1;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DanStore.Core.Packages;

namespace DanStore.Tests;

/// <summary>
/// Writes zips the way MSIX tools do: local headers with the sizes up front,
/// optional zip64 records, stored or deflated entries.
/// </summary>
internal sealed class ZipWriter(bool zip64)
{
    private readonly MemoryStream _out = new();
    private readonly List<byte[]> _central = [];

    public long Position => _out.Length;
    public int Count => _central.Count;

    /// <summary>Adds a file; returns where its local header and its data start.</summary>
    public (long Header, int HeaderLength, long Data) Add(string name, byte[] data, bool deflate)
    {
        var raw = deflate ? Deflate(data) : data;
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var header = _out.Length;
        var crc = Crc32(data);
        var local = new byte[30 + nameBytes.Length + (zip64 ? 20 : 0)];
        var s = local.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s, 0x04034b50);
        BinaryPrimitives.WriteUInt16LittleEndian(s[4..], (ushort)(zip64 ? 45 : 20));
        BinaryPrimitives.WriteUInt16LittleEndian(s[8..], (ushort)(deflate ? 8 : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(s[14..], crc);
        BinaryPrimitives.WriteUInt32LittleEndian(s[18..], zip64 ? 0xFFFFFFFF : (uint)raw.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(s[22..], zip64 ? 0xFFFFFFFF : (uint)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(s[26..], (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(s[28..], (ushort)(zip64 ? 20 : 0));
        nameBytes.CopyTo(s[30..]);
        if (zip64)
        {
            var e = s[(30 + nameBytes.Length)..];
            BinaryPrimitives.WriteUInt16LittleEndian(e, 1);
            BinaryPrimitives.WriteUInt16LittleEndian(e[2..], 16);
            BinaryPrimitives.WriteUInt64LittleEndian(e[4..], (ulong)data.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(e[12..], (ulong)raw.Length);
        }
        _out.Write(local);
        var dataStart = _out.Length;
        _out.Write(raw);

        var record = new byte[46 + nameBytes.Length + (zip64 ? 28 : 0)];
        var r = record.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(r, 0x02014b50);
        BinaryPrimitives.WriteUInt16LittleEndian(r[4..], 45);
        BinaryPrimitives.WriteUInt16LittleEndian(r[6..], (ushort)(zip64 ? 45 : 20));
        BinaryPrimitives.WriteUInt16LittleEndian(r[10..], (ushort)(deflate ? 8 : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(r[16..], crc);
        BinaryPrimitives.WriteUInt32LittleEndian(r[20..], zip64 ? 0xFFFFFFFF : (uint)raw.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(r[24..], zip64 ? 0xFFFFFFFF : (uint)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(r[28..], (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(r[30..], (ushort)(zip64 ? 28 : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(r[42..], zip64 ? 0xFFFFFFFF : (uint)header);
        nameBytes.CopyTo(r[46..]);
        if (zip64)
        {
            var e = r[(46 + nameBytes.Length)..];
            BinaryPrimitives.WriteUInt16LittleEndian(e, 1);
            BinaryPrimitives.WriteUInt16LittleEndian(e[2..], 24);
            BinaryPrimitives.WriteUInt64LittleEndian(e[4..], (ulong)data.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(e[12..], (ulong)raw.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(e[20..], (ulong)header);
        }
        _central.Add(record);
        return (header, local.Length, dataStart);
    }

    public byte[] BytesSoFar() => _out.ToArray();

    public byte[] CentralDirectory() => _central.SelectMany(r => r).ToArray();

    /// <summary>The end records for a directory of <see cref="Count"/> entries at <paramref name="offset"/>.</summary>
    public byte[] EndRecords(long offset, long size, string comment = "")
    {
        var commentBytes = Encoding.ASCII.GetBytes(comment);
        var end = new MemoryStream();
        var b = new byte[56];
        if (zip64)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(b, 0x06064b50);
            BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(4), 44);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(12), 45);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(14), 45);
            BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(24), (ulong)Count);
            BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(32), (ulong)Count);
            BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(40), (ulong)size);
            BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(48), (ulong)offset);
            end.Write(b);
            var locator = new byte[20];
            BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064b50);
            BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), (ulong)(offset + size));
            BinaryPrimitives.WriteUInt32LittleEndian(locator.AsSpan(16), 1);
            end.Write(locator);
        }
        var eocd = new byte[22];
        BinaryPrimitives.WriteUInt32LittleEndian(eocd, 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(8), zip64 ? (ushort)0xFFFF : (ushort)Count);
        BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(10), zip64 ? (ushort)0xFFFF : (ushort)Count);
        BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(12), zip64 ? 0xFFFFFFFF : (uint)size);
        BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(16), zip64 ? 0xFFFFFFFF : (uint)offset);
        BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(20), (ushort)commentBytes.Length);
        end.Write(eocd);
        end.Write(commentBytes);
        return end.ToArray();
    }

    public byte[] Finish(string comment = "")
    {
        var directory = CentralDirectory();
        var offset = _out.Length;
        _out.Write(directory);
        _out.Write(EndRecords(offset, directory.Length, comment));
        return _out.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data);
        return output.ToArray();
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFF;
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }
}

/// <summary>A throwaway certificate chain (root, intermediate, code-signing leaf) that signs test packages.</summary>
internal sealed class TestSigner : IDisposable
{
    private TestSigner(X509Certificate2 root, X509Certificate2 intermediate, X509Certificate2 leaf)
    {
        Root = root;
        Intermediate = intermediate;
        Leaf = leaf;
    }

    public X509Certificate2 Root { get; }
    public X509Certificate2 Intermediate { get; }
    public X509Certificate2 Leaf { get; }

    /// <param name="organization">The O= of the root and intermediate ("Microsoft Corporation" to pass the Microsoft-issuer rule).</param>
    public static TestSigner Create(string publisher, string organization = "Contoso Test CA", bool storeEku = false, DateTimeOffset? leafNotAfter = null)
    {
        var now = DateTimeOffset.UtcNow;
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var rootRequest = new CertificateRequest($"CN=Test Root, O={organization}", rootKey, HashAlgorithmName.SHA256);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        rootRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootRequest.PublicKey, false));
        var root = rootRequest.CreateSelfSigned(now.AddDays(-30), now.AddYears(5));

        using var intermediateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var intermediateRequest = new CertificateRequest($"CN=Test Code Signing PCA, O={organization}", intermediateKey, HashAlgorithmName.SHA256);
        intermediateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        intermediateRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        intermediateRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(intermediateRequest.PublicKey, false));
        intermediateRequest.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(root, true, false));
        using var intermediatePublic = intermediateRequest.Create(root, now.AddDays(-20), now.AddYears(2), [1, 2, 3, 4]);
        var intermediate = intermediatePublic.CopyWithPrivateKey(intermediateKey);

        var leafKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var leafRequest = new CertificateRequest(publisher, leafKey, HashAlgorithmName.SHA256);
        leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var ekus = new OidCollection { new Oid("1.3.6.1.5.5.7.3.3") };
        if (storeEku) ekus.Add(new Oid("1.3.6.1.4.1.311.76.3.1"));
        leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(ekus, false));
        leafRequest.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(intermediate, true, false));
        using var leafPublic = leafRequest.Create(intermediate, now.AddDays(-10), leafNotAfter ?? now.AddDays(30), [5, 6, 7, 8]);
        var leaf = leafPublic.CopyWithPrivateKey(leafKey);
        return new TestSigner(root, intermediate, leaf);
    }

    /// <summary>A verifier that trusts this chain's root only.</summary>
    public PackageSignatureVerifier Verifier(bool requireMicrosoftIssuer = false) =>
        new(new X509Certificate2Collection(X509CertificateLoader.LoadCertificate(Root.RawData)), requireMicrosoftIssuer);

    /// <summary>An AppxSignature.p7x over these APPX digests.</summary>
    public byte[] Sign(byte[] appxDigests)
    {
        var info = new ContentInfo(new Oid("1.3.6.1.4.1.311.2.1.4"), IndirectData(appxDigests));
        var cms = new SignedCms(info, detached: false);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, Leaf)
        {
            DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"),
            IncludeOption = X509IncludeOption.EndCertOnly,
        };
        signer.Certificates.Add(X509CertificateLoader.LoadCertificate(Intermediate.RawData));
        cms.ComputeSignature(signer, silent: true);
        return [.. "PKCX"u8, .. cms.Encode()];
    }

    /// <summary>SpcIndirectDataContent { SpcAttributeTypeAndOptionalValue, DigestInfo { sha256, digests } }.</summary>
    private static byte[] IndirectData(byte[] appxDigests)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.3.6.1.4.1.311.2.1.30");
                using (writer.PushSequence())
                {
                    writer.WriteInteger(0x01010000);
                    writer.WriteOctetString(new byte[16]);
                }
            }
            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier("2.16.840.1.101.3.4.2.1");
                    writer.WriteNull();
                }
                writer.WriteOctetString(appxDigests);
            }
        }
        return writer.Encode();
    }

    public void Dispose()
    {
        Root.Dispose();
        Intermediate.Dispose();
        Leaf.Dispose();
    }
}

/// <summary>Builds complete, signed MSIX packages and bundles.</summary>
internal static class TestPackages
{
    public const string Publisher = "CN=Contoso Software, O=Contoso, C=US";

    public sealed record MsixOptions
    {
        public bool Zip64 { get; init; } = true;
        public bool CodeIntegrity { get; init; }
        /// <summary>Signs a block map that has one wrong block hash.</summary>
        public bool WrongBlockHash { get; init; }
        /// <summary>Adds a file the block map doesn't list.</summary>
        public bool UnlistedFile { get; init; }
        public string? ResourceId { get; init; }
        public string Architecture { get; init; } = "x64";
    }

    /// <summary>Content a test package carries: some compressible, some not, and more than one 64 KiB block.</summary>
    public static Dictionary<string, byte[]> SampleFiles(int seed)
    {
        var random = new Random(seed);
        var big = new byte[150_000];
        random.NextBytes(big);
        return new Dictionary<string, byte[]>
        {
            ["App.exe"] = big,
            ["Assets/logo big.png"] = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat($"logo {seed} ", 9000))),
            ["resources.pri"] = Encoding.UTF8.GetBytes($"resources for {seed}"),
        };
    }

    public static byte[] Msix(string name, Version version, IReadOnlyDictionary<string, byte[]> files, TestSigner signer, MsixOptions? options = null, string publisher = Publisher)
    {
        options ??= new MsixOptions();
        var zip = new ZipWriter(options.Zip64);
        var manifest = Encoding.UTF8.GetBytes(
            $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Identity Name="{name}" Publisher="{publisher}" Version="{version}" ProcessorArchitecture="{options.Architecture}"{(options.ResourceId is { } r ? $" ResourceId=\"{r}\"" : "")} />
            </Package>
            """);
        var listed = new List<(string Name, byte[] Data, int HeaderLength)>();
        foreach (var (logical, data) in files.Prepend(new("AppxManifest.xml", manifest)))
        {
            var zipName = string.Join('/', logical.Split('/').Select(Uri.EscapeDataString));
            var (_, headerLength, _) = zip.Add(zipName, data, deflate: !logical.EndsWith(".exe", StringComparison.Ordinal));
            listed.Add((logical.Replace('/', '\\'), data, headerLength));
        }
        if (options.UnlistedFile) zip.Add("extra.dll", "not in the block map"u8.ToArray(), deflate: false);

        var blockMap = BlockMapXml(listed, options.WrongBlockHash);
        zip.Add("AppxBlockMap.xml", blockMap, deflate: true);
        var contentTypes = ContentTypes();
        zip.Add("[Content_Types].xml", contentTypes, deflate: true);
        byte[]? catalog = null;
        if (options.CodeIntegrity)
        {
            catalog = RandomNumberGenerator.GetBytes(3000);
            zip.Add("AppxMetadata/CodeIntegrity.cat", catalog, deflate: false);
        }
        return Sign(zip, signer, blockMap, contentTypes, catalog);
    }

    public sealed record BundlePart(string FileName, byte[] Package, string Type, string? Architecture, string? ResourceId, string[] Languages, int[] Scales, Version Version, bool IsStub = false);

    public static (byte[] Bundle, string ManifestXml) Bundle(string name, Version version, IReadOnlyList<BundlePart> parts, TestSigner signer, bool zip64 = true, string publisher = Publisher)
    {
        var zip = new ZipWriter(zip64);
        var listed = new List<(string Name, byte[] Data, int HeaderLength)>();
        var xml = new StringBuilder();
        xml.Append($"""
            <?xml version="1.0" encoding="UTF-8" standalone="no"?>
            <Bundle SchemaVersion="5.0" xmlns="http://schemas.microsoft.com/appx/2013/bundle" xmlns:b4="http://schemas.microsoft.com/appx/2018/bundle" xmlns:b5="http://schemas.microsoft.com/appx/2019/bundle">
              <Identity Name="{name}" Publisher="{publisher}" Version="{version}" />
              <Packages>

            """);
        foreach (var part in parts)
        {
            var (_, headerLength, data) = zip.Add(ZipName(part.FileName), part.Package, deflate: false);
            listed.Add((part.FileName, part.Package, headerLength));
            var element = part.IsStub ? "b5:Package" : "Package";
            xml.Append($"    <{element} Type=\"{part.Type}\" Version=\"{part.Version}\"")
               .Append(part.Architecture is { } a ? $" Architecture=\"{a}\"" : "")
               .Append(part.ResourceId is { } r ? $" ResourceId=\"{r}\"" : "")
               .Append($" FileName=\"{part.FileName}\" Offset=\"{data}\" Size=\"{part.Package.Length}\"")
               .Append(part.IsStub ? " IsStub=\"true\"" : "")
               .Append(">\n      <Resources>\n");
            foreach (var language in part.Languages) xml.Append($"        <Resource Language=\"{language}\" />\n");
            foreach (var scale in part.Scales) xml.Append($"        <Resource Scale=\"{scale}\" />\n");
            xml.Append("      </Resources>\n      <b4:Dependencies>\n        <b4:TargetDeviceFamily Name=\"Windows.Universal\" MinVersion=\"10.0.17763.0\" MaxVersionTested=\"10.0.19041.0\" />\n      </b4:Dependencies>\n")
               .Append($"    </{element}>\n");
        }
        xml.Append("  </Packages>\n</Bundle>\n");
        var manifest = Encoding.UTF8.GetBytes(xml.ToString());
        var (_, manifestHeader, _) = zip.Add("AppxMetadata/AppxBundleManifest.xml", manifest, deflate: true);
        listed.Add(("AppxMetadata\\AppxBundleManifest.xml", manifest, manifestHeader));

        var blockMap = BlockMapXml(listed, wrongHash: false);
        zip.Add("AppxBlockMap.xml", blockMap, deflate: true);
        var contentTypes = ContentTypes();
        zip.Add("[Content_Types].xml", contentTypes, deflate: true);
        return (Sign(zip, signer, blockMap, contentTypes, null), xml.ToString());
    }

    /// <summary>A file's name in the zip, URL-encoded as Microsoft's tools write it: "Big Notes_x64.msix" is "Big%20Notes_x64.msix".</summary>
    public static string ZipName(string fileName) => string.Join('/', fileName.Split('\\').Select(Uri.EscapeDataString));

    /// <summary>A small bundle like the Store's: x64, x86 and arm64 apps, two languages, three scales, and a stub.</summary>
    public static (byte[] Bundle, Dictionary<string, byte[]> Packages) SampleBundle(TestSigner signer, string name = "Contoso.Notes", string version = "1.2.3.0", string files = "Notes")
    {
        var v = new Version(version);
        var packages = new Dictionary<string, byte[]>();
        byte[] Package(string file, string arch, string? resource, int seed)
        {
            var bytes = Msix(name, v, SampleFiles(seed), signer, new MsixOptions { Architecture = arch, ResourceId = resource, CodeIntegrity = resource is null });
            packages[file] = bytes;
            return bytes;
        }
        string[] en = ["EN-US", "EN"];
        var parts = new List<BundlePart>
        {
            new("AppxMetadata\\Stub\\NotesStub_x64.msix", RandomNumberGenerator.GetBytes(5000), "application", "x64", null, en, [200], v, IsStub: true),
            new($"{files}_x64.msix", Package($"{files}_x64.msix", "x64", null, 1), "application", "x64", null, en, [200], v),
            new($"{files}_x86.msix", Package($"{files}_x86.msix", "x86", null, 2), "application", "x86", null, en, [200], v),
            new($"{files}_arm64.msix", Package($"{files}_arm64.msix", "arm64", null, 3), "application", "arm64", null, en, [200], v),
            new($"{files}_language-de.msix", Package($"{files}_language-de.msix", "neutral", "split.language-de", 4), "resource", null, "split.language-de", ["de", "de-de"], [], v),
            new($"{files}_language-fr.msix", Package($"{files}_language-fr.msix", "neutral", "split.language-fr", 5), "resource", null, "split.language-fr", ["fr"], [], v),
            new($"{files}_scale-100.msix", Package($"{files}_scale-100.msix", "neutral", "split.scale-100", 6), "resource", null, "split.scale-100", [], [100], v),
            new($"{files}_scale-125.msix", Package($"{files}_scale-125.msix", "neutral", "split.scale-125", 7), "resource", null, "split.scale-125", [], [125], v),
            new($"{files}_scale-150.msix", Package($"{files}_scale-150.msix", "neutral", "split.scale-150", 8), "resource", null, "split.scale-150", [], [150], v),
        };
        return (Bundle(name, v, parts, signer).Bundle, packages);
    }

    private static byte[] BlockMapXml(List<(string Name, byte[] Data, int HeaderLength)> files, bool wrongHash)
    {
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<BlockMap xmlns=\"http://schemas.microsoft.com/appx/2010/blockmap\" HashMethod=\"http://www.w3.org/2001/04/xmlenc#sha256\">\n");
        var first = true;
        foreach (var (name, data, headerLength) in files)
        {
            xml.Append($"  <File Name=\"{name}\" Size=\"{data.Length}\" LfhSize=\"{headerLength}\">\n");
            for (var p = 0; p < data.Length; p += BlockMap.BlockSize)
            {
                var hash = SHA256.HashData(data.AsSpan(p, Math.Min(BlockMap.BlockSize, data.Length - p)));
                if (wrongHash && first && name != "AppxManifest.xml")
                {
                    hash[0] ^= 1;
                    first = false;
                }
                xml.Append($"    <Block Hash=\"{Convert.ToBase64String(hash)}\" />\n");
            }
            xml.Append("  </File>\n");
        }
        xml.Append("</BlockMap>\n");
        return Encoding.UTF8.GetBytes(xml.ToString());
    }

    private static byte[] ContentTypes() => Encoding.UTF8.GetBytes(
        """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="msix" ContentType="application/vnd.ms-appx"/><Default Extension="xml" ContentType="application/vnd.ms-appx.manifest+xml"/><Override PartName="/AppxBlockMap.xml" ContentType="application/vnd.ms-appx.blockmap+xml"/><Override PartName="/AppxSignature.p7x" ContentType="application/vnd.ms-appx.signature"/></Types>""");

    /// <summary>Adds AppxSignature.p7x over everything written so far, and closes the zip.</summary>
    private static byte[] Sign(ZipWriter zip, TestSigner signer, byte[] blockMap, byte[] contentTypes, byte[]? catalog)
    {
        var axpc = SHA256.HashData(zip.BytesSoFar());
        var directory = zip.CentralDirectory();
        var axcd = SHA256.HashData([.. directory, .. zip.EndRecords(zip.Position, directory.Length)]);
        var blob = new MemoryStream();
        blob.Write("APPX"u8);
        void Digest(string tag, byte[] hash)
        {
            blob.Write(Encoding.ASCII.GetBytes(tag));
            blob.Write(hash);
        }
        Digest("AXPC", axpc);
        Digest("AXCD", axcd);
        Digest("AXCT", SHA256.HashData(contentTypes));
        Digest("AXBM", SHA256.HashData(blockMap));
        if (catalog is not null) Digest("AXCI", SHA256.HashData(catalog));
        zip.Add("AppxSignature.p7x", signer.Sign(blob.ToArray()), deflate: false);
        return zip.Finish();
    }
}

/// <summary>An in-memory download server for one file, with byte ranges and a hook to damage responses.</summary>
internal sealed class FileServer(byte[] data) : HttpMessageHandler
{
    private long _served;
    private int _requests;
    public bool SupportsRanges { get; init; } = true;
    private int _corruptions = 1;
    /// <summary>Flips this byte of the file in the first response that carries it (only once).</summary>
    public long? CorruptAt { get; set; }
    public long BytesServed => Interlocked.Read(ref _served);
    public int Requests => _requests;
    public System.Collections.Concurrent.ConcurrentQueue<(long From, long To)> Ranges { get; } = new();
    /// <summary>Awaited before answering a request for these bytes (to hold an answer back).</summary>
    public Func<long, long, Task>? Hold { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref _requests);
        long from = 0, to = data.Length - 1;
        var partial = false;
        if (SupportsRanges && request.Headers.Range?.Ranges.FirstOrDefault() is { } range)
        {
            from = range.From ?? 0;
            to = Math.Min(range.To ?? data.Length - 1, data.Length - 1);
            partial = true;
        }
        Ranges.Enqueue((from, to));
        if (Hold is { } hold) await hold(from, to).WaitAsync(ct).ConfigureAwait(false);
        var body = data.AsSpan((int)from, (int)(to - from + 1)).ToArray();
        if (CorruptAt is { } at && at >= from && at <= to && Interlocked.Decrement(ref _corruptions) >= 0) body[at - from] ^= 0xFF;
        Interlocked.Add(ref _served, body.Length);
        var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
        return response;
    }
}
