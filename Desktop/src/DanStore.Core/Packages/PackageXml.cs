using System.Globalization;
using System.Security.Cryptography;
using System.Xml;

namespace DanStore.Core.Packages;

/// <summary>One file of a package as AppxBlockMap.xml describes it: its size and the SHA-256 of each 64 KiB block.</summary>
public sealed record BlockMapFile(string Name, long Size, int LocalHeaderSize, IReadOnlyList<byte[]> Blocks);

/// <summary>
/// AppxBlockMap.xml: the SHA-256 of every 64 KiB block of every file in the
/// package. The signature covers this file (AXBM), so through it every byte
/// of every file is covered too.
/// </summary>
public sealed class BlockMap
{
    public const int BlockSize = 64 * 1024;

    private BlockMap(Dictionary<string, BlockMapFile> files) => Files = files;

    /// <summary>By name, as the block map writes it (backslashes, not URL-encoded).</summary>
    public IReadOnlyDictionary<string, BlockMapFile> Files { get; }

    public static BlockMap Parse(byte[] xml)
    {
        var files = new Dictionary<string, BlockMapFile>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var reader = PackageXml.Reader(xml);
            reader.MoveToContent();
            if (reader.LocalName != "BlockMap") throw new PackageVerificationException("AppxBlockMap.xml has no BlockMap.");
            if (reader.GetAttribute("HashMethod") != "http://www.w3.org/2001/04/xmlenc#sha256")
                throw new PackageVerificationException("AppxBlockMap.xml doesn't use SHA-256.");
            if (reader.IsEmptyElement) return new BlockMap(files);
            var depth = reader.Depth;
            while (reader.Read() && reader.Depth > depth)
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "File" || reader.Depth != depth + 1) continue;
                var name = reader.GetAttribute("Name") ?? throw new PackageVerificationException("A block map file has no name.");
                var size = PackageXml.Long(reader.GetAttribute("Size"), "Size");
                var lfh = (int)PackageXml.Long(reader.GetAttribute("LfhSize"), "LfhSize");
                var blocks = new List<byte[]>();
                if (!reader.IsEmptyElement)
                {
                    var fileDepth = reader.Depth;
                    while (reader.Read() && reader.Depth > fileDepth)
                    {
                        if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Block") continue;
                        var hash = reader.GetAttribute("Hash") ?? throw new PackageVerificationException($"A block of {name} has no hash.");
                        var bytes = Convert.FromBase64String(hash);
                        if (bytes.Length != 32) throw new PackageVerificationException($"A block hash of {name} isn't SHA-256.");
                        blocks.Add(bytes);
                    }
                }
                if (blocks.Count != (size + BlockSize - 1) / BlockSize) throw new PackageVerificationException($"The block map has the wrong number of blocks for {name}.");
                if (!files.TryAdd(name, new BlockMapFile(name, size, lfh, blocks))) throw new PackageVerificationException($"The block map lists {name} twice.");
            }
        }
        catch (Exception ex) when (ex is XmlException or FormatException or OverflowException)
        {
            throw new PackageVerificationException("AppxBlockMap.xml can't be read.", ex);
        }
        return new BlockMap(files);
    }

    /// <summary>Checks a file's whole content against its blocks.</summary>
    public static void Verify(BlockMapFile file, Stream content)
    {
        var buffer = new byte[BlockSize];
        long total = 0;
        foreach (var expected in file.Blocks)
        {
            var read = content.ReadAtLeast(buffer, BlockSize, throwOnEndOfStream: false);
            total += read;
            if (read == 0 || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(buffer.AsSpan(0, read)), expected))
                throw new PackageVerificationException($"{file.Name} doesn't match its block map.");
            if (read < BlockSize) break;
        }
        if (content.Read(buffer, 0, 1) != 0 || total != file.Size) throw new PackageVerificationException($"{file.Name} has the wrong size.");
    }

    /// <summary>The block map's name for a zip entry: URL-decoded, with backslashes.</summary>
    public static string NameOf(string zipName) => Uri.UnescapeDataString(zipName).Replace('/', '\\');
}

/// <summary>A package's identity, from AppxManifest.xml or a bundle manifest.</summary>
public sealed record PackageIdentity(string Name, string Publisher, Version Version, string Architecture, string? ResourceId);

/// <summary>One package listed in AppxBundleManifest.xml.</summary>
public sealed record BundlePackage
{
    public required string Type { get; init; }
    public required Version Version { get; init; }
    public required string Architecture { get; init; }
    public string? ResourceId { get; init; }
    /// <summary>As written: "Todos_2.182.9283.0_x64.msix", "AppxMetadata\Stub\…" for stubs.</summary>
    public required string FileName { get; init; }
    /// <summary>Where its bytes start in the bundle file.</summary>
    public long Offset { get; init; }
    public long Size { get; init; }
    public bool IsStub { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    public IReadOnlyList<int> Scales { get; init; } = [];
    /// <summary>Resource qualifiers DanStore doesn't choose by (DirectX feature levels...).</summary>
    public IReadOnlyList<string> OtherQualifiers { get; init; } = [];
    public IReadOnlyList<(string Name, Version? MinVersion)> DeviceFamilies { get; init; } = [];

    public bool IsApplication => string.Equals(Type, "application", StringComparison.OrdinalIgnoreCase);
    public bool IsResource => string.Equals(Type, "resource", StringComparison.OrdinalIgnoreCase);
}

/// <summary>AppxBundleManifest.xml: the bundle's identity and every package in it, with where it sits in the file.</summary>
public sealed record BundleManifest(PackageIdentity Identity, IReadOnlyList<BundlePackage> Packages)
{
    public static BundleManifest Parse(byte[] xml)
    {
        PackageIdentity? identity = null;
        var packages = new List<BundlePackage>();
        try
        {
            using var reader = PackageXml.Reader(xml);
            reader.MoveToContent();
            if (reader.LocalName != "Bundle") throw new PackageVerificationException("AppxBundleManifest.xml has no Bundle.");
            var depth = reader.Depth;
            while (reader.Read() && reader.Depth > depth)
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.LocalName == "Identity" && reader.Depth == depth + 1)
                {
                    identity = new PackageIdentity(
                        PackageXml.Required(reader, "Name"),
                        PackageXml.Required(reader, "Publisher"),
                        PackageXml.Version(reader.GetAttribute("Version")),
                        "neutral",
                        null);
                }
                else if (reader.LocalName == "Packages" && reader.Depth == depth + 1 && !reader.IsEmptyElement)
                {
                    var packagesDepth = reader.Depth;
                    while (reader.Read() && reader.Depth > packagesDepth)
                    {
                        if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Package" && reader.Depth == packagesDepth + 1)
                            packages.Add(ReadPackage(reader));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or FormatException or OverflowException or ArgumentException)
        {
            throw new PackageVerificationException("AppxBundleManifest.xml can't be read.", ex);
        }
        return new BundleManifest(identity ?? throw new PackageVerificationException("AppxBundleManifest.xml has no identity."), packages);
    }

    private static BundlePackage ReadPackage(XmlReader reader)
    {
        var languages = new List<string>();
        var scales = new List<int>();
        var other = new List<string>();
        var families = new List<(string, Version?)>();
        var package = new BundlePackage
        {
            Type = reader.GetAttribute("Type") ?? "application",
            Version = PackageXml.Version(reader.GetAttribute("Version")),
            Architecture = (reader.GetAttribute("Architecture") ?? "neutral").ToLowerInvariant(),
            ResourceId = reader.GetAttribute("ResourceId"),
            FileName = PackageXml.Required(reader, "FileName"),
            Offset = PackageXml.Long(reader.GetAttribute("Offset"), "Offset"),
            Size = PackageXml.Long(reader.GetAttribute("Size"), "Size"),
            IsStub = string.Equals(reader.GetAttribute("IsStub"), "true", StringComparison.OrdinalIgnoreCase),
        };
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            while (reader.Read() && reader.Depth > depth)
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.LocalName == "Resource")
                {
                    var found = false;
                    for (var i = 0; i < reader.AttributeCount; i++)
                    {
                        reader.MoveToAttribute(i);
                        if (reader.Prefix == "xmlns" || reader.Name == "xmlns") continue;
                        found = true;
                        switch (reader.LocalName)
                        {
                            case "Language": languages.Add(reader.Value.ToLowerInvariant()); break;
                            case "Scale": scales.Add(int.Parse(reader.Value, NumberStyles.None, CultureInfo.InvariantCulture)); break;
                            default: other.Add($"{reader.LocalName}={reader.Value}"); break;
                        }
                    }
                    reader.MoveToElement();
                    if (!found) other.Add("(empty)");
                }
                else if (reader.LocalName == "TargetDeviceFamily")
                {
                    families.Add((PackageXml.Required(reader, "Name"), reader.GetAttribute("MinVersion") is { } min ? PackageXml.Version(min) : null));
                }
            }
        }
        return package with { Languages = languages, Scales = scales, OtherQualifiers = other, DeviceFamilies = families };
    }
}

internal static class PackageXml
{
    /// <summary>No DTDs, no external anything: these files come from the network.</summary>
    public static XmlReader Reader(byte[] xml) => XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreWhitespace = true,
        IgnoreProcessingInstructions = true,
    });

    public static string Required(XmlReader reader, string attribute) =>
        reader.GetAttribute(attribute) is { Length: > 0 } value ? value : throw new PackageVerificationException($"<{reader.LocalName}> has no {attribute}.");

    public static long Long(string? value, string what)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) throw new PackageVerificationException($"A {what} isn't a number.");
        return number;
    }

    public static Version Version(string? value) =>
        System.Version.TryParse(value, out var version) ? version : throw new PackageVerificationException($"\"{value}\" isn't a version.");

    /// <summary>The Identity element of an AppxManifest.xml.</summary>
    public static PackageIdentity ReadPackageIdentity(byte[] manifest)
    {
        try
        {
            using var reader = Reader(manifest);
            reader.MoveToContent();
            if (reader.LocalName != "Package") throw new PackageVerificationException("AppxManifest.xml has no Package.");
            var depth = reader.Depth;
            while (reader.Read() && reader.Depth > depth)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Identity" && reader.Depth == depth + 1)
                {
                    return new PackageIdentity(
                        Required(reader, "Name"),
                        Required(reader, "Publisher"),
                        Version(reader.GetAttribute("Version")),
                        (reader.GetAttribute("ProcessorArchitecture") ?? "neutral").ToLowerInvariant(),
                        reader.GetAttribute("ResourceId"));
                }
            }
        }
        catch (XmlException ex)
        {
            throw new PackageVerificationException("AppxManifest.xml can't be read.", ex);
        }
        throw new PackageVerificationException("AppxManifest.xml has no identity.");
    }
}
