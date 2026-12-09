using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace DanStore.Core.Store;

/// <summary>
/// Windows Update's FE3 delivery service: the same SOAP endpoint the
/// Microsoft Store uses to turn a product into package files and signed CDN
/// links. Free apps need no Microsoft account; the public device ticket below
/// is the one Windows sends before anyone signs in.
/// </summary>
public sealed class Fe3Client(StoreHttp http)
{
    private const string Endpoint = "https://fe3cr.delivery.mp.microsoft.com/ClientWebService/client.asmx";
    private const string SecuredEndpoint = Endpoint + "/secured";

    private const string DeviceTicket = "<Device>dAA9AEUAdwBBAHcAQQBzAE4AMwBCAEEAQQBVADEAYgB5AHMAZQBtAGIAZQBEAFYAQwArADMAZgBtADcAbwBXAHkASAA3AGIAbgBnAEcAWQBtAEEAQQBMAGoAbQBqAFYAVQB2AFEAYwA0AEsAVwBFAC8AYwBDAEwANQBYAGUANABnAHYAWABkAGkAegBHAGwAZABjADEAZAAvAFcAeQAvAHgASgBQAG4AVwBRAGUAYwBtAHYAbwBjAGkAZwA5AGoAZABwAE4AawBIAG0AYQBzAHAAVABKAEwARAArAFAAYwBBAFgAbQAvAFQAcAA3AEgAagBzAEYANAA0AEgAdABsAC8AMQBtAHUAcgAwAFMAdQBtAG8AMABZAGEAdgBqAFIANwArADQAcABoAC8AcwA4ADEANgBFAFkANQBNAFIAbQBnAFIAQwA2ADMAQwBSAEoAQQBVAHYAZgBzADQAaQB2AHgAYwB5AEwAbAA2AHoAOABlAHgAMABrAFgAOQBPAHcAYQB0ADEAdQBwAFMAOAAxAEgANgA4AEEASABzAEoAegBnAFQAQQBMAG8AbgBBADIAWQBBAEEAQQBpAGcANQBJADMAUQAvAFYASABLAHcANABBAEIAcQA5AFMAcQBhADEAQgA4AGsAVQAxAGEAbwBLAEEAdQA0AHYAbABWAG4AdwBWADMAUQB6AHMATgBtAEQAaQBqAGgANQBkAEcAcgBpADgAQQBlAEUARQBWAEcAbQBXAGgASQBCAE0AUAAyAEQAVwA0ADMAZABWAGkARABUAHoAVQB0AHQARQBMAEgAaABSAGYAcgBhAGIAWgBsAHQAQQBUAEUATABmAHMARQBGAFUAYQBRAFMASgB4ADUAeQBRADgAagBaAEUAZQAyAHgANABCADMAMQB2AEIAMgBqAC8AUgBLAGEAWQAvAHEAeQB0AHoANwBUAHYAdAB3AHQAagBzADYAUQBYAEIAZQA4AHMAZwBJAG8AOQBiADUAQQBCADcAOAAxAHMANgAvAGQAUwBFAHgATgBEAEQAYQBRAHoAQQBYAFAAWABCAFkAdQBYAFEARQBzAE8AegA4AHQAcgBpAGUATQBiAEIAZQBUAFkAOQBiAG8AQgBOAE8AaQBVADcATgBSAEYAOQAzAG8AVgArAFYAQQBiAGgAcAAwAHAAUgBQAFMAZQBmAEcARwBPAHEAdwBTAGcANwA3AHMAaAA5AEoASABNAHAARABNAFMAbgBrAHEAcgAyAGYARgBpAEMAUABrAHcAVgBvAHgANgBuAG4AeABGAEQAbwBXAC8AYQAxAHQAYQBaAHcAegB5AGwATABMADEAMgB3AHUAYgBtADUAdQBtAHAAcQB5AFcAYwBLAFIAagB5AGgAMgBKAFQARgBKAFcANQBnAFgARQBJADUAcAA4ADAARwB1ADIAbgB4AEwAUgBOAHcAaQB3AHIANwBXAE0AUgBBAFYASwBGAFcATQBlAFIAegBsADkAVQBxAGcALwBwAFgALwB2AGUATAB3AFMAawAyAFMAUwBIAGYAYQBLADYAagBhAG8AWQB1AG4AUgBHAHIAOABtAGIARQBvAEgAbABGADYASgBDAGEAYQBUAEIAWABCAGMAdgB1AGUAQwBKAG8AOQA4AGgAUgBBAHIARwB3ADQAKwBQAEgAZQBUAGIATgBTAEUAWABYAHoAdgBaADYAdQBXADUARQBBAGYAZABaAG0AUwA4ADgAVgBKAGMAWgBhAEYASwA3AHgAeABnADAAdwBvAG4ANwBoADAAeABDADYAWgBCADAAYwBZAGoATAByAC8ARwBlAE8AegA5AEcANABRAFUASAA5AEUAawB5ADAAZAB5AEYALwByAGUAVQAxAEkAeQBpAGEAcABwAGgATwBQADgAUwAyAHQANABCAHIAUABaAFgAVAB2AEMAMABQADcAegBPACsAZgBHAGsAeABWAG0AKwBVAGYAWgBiAFEANQA1AHMAdwBFAD0AJgBwAD0A</Device>";

    private string? _cookie;
    private DateTime _cookieExpiresUtc;
    private readonly SemaphoreSlim _cookieLock = new(1, 1);

    /// <summary>Every file Windows Update offers for a product's category: the app's versions and its frameworks.</summary>
    public async Task<IReadOnlyList<Fe3File>> GetFilesAsync(string wuCategoryId, CancellationToken ct)
    {
        // Now and then the service answers a valid request with no updates at
        // all; a second ask with a fresh session gets the real list.
        for (var attempt = 1; ; attempt++)
        {
            var cookie = await GetCookieAsync(ct).ConfigureAwait(false);
            var body = string.Format(CultureInfo.InvariantCulture, Template("WUIDRequest.xml"), cookie, SecurityElement(wuCategoryId), DeviceTicket);
            var xml = await PostAsync(Endpoint, body, ct).ConfigureAwait(false);
            var files = Fe3UpdateParser.Parse(WebUtility.HtmlDecode(xml));
            if (files.Any(f => !f.IsFramework) || attempt == 3) return files;
            _cookie = null;
            await Task.Delay(300 * attempt, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The signed CDN link of one file; it stays valid for a few hours.</summary>
    public async Task<Uri> GetDownloadUrlAsync(Fe3File file, CancellationToken ct)
    {
        var body = string.Format(CultureInfo.InvariantCulture, Template("FE3FileUrl.xml"), SecurityElement(file.UpdateId), SecurityElement(file.RevisionNumber), DeviceTicket);
        var xml = await PostAsync(SecuredEndpoint, body, ct).ConfigureAwait(false);
        var locations = ParseFileLocations(xml);
        return SelectPackageUrl(locations, file.Digest)
               ?? throw new StoreServiceException($"Windows Update didn't return a download link for {file.PackageFullName}.");
    }

    /// <summary>Opens the session (or keeps the current one) ahead of the file list, so the two needn't run one after the other.</summary>
    public async Task WarmUpAsync(CancellationToken ct) => await GetCookieAsync(ct).ConfigureAwait(false);

    internal static IReadOnlyList<(Uri Url, string? Digest)> ParseFileLocations(string xml)
    {
        var doc = Fe3UpdateParser.LoadXml(xml);
        var list = new List<(Uri, string?)>();
        foreach (XmlNode node in doc.GetElementsByTagName("FileLocation"))
        {
            string? url = null, digest = null;
            foreach (XmlNode child in node.ChildNodes)
            {
                if (child.LocalName == "Url") url = child.InnerText.Trim();
                else if (child.LocalName == "FileDigest") digest = child.InnerText.Trim();
            }
            if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)) list.Add((uri, digest));
        }
        return list;
    }

    /// <summary>
    /// The service answers with the package and its blockmap. Each carries
    /// the digest of its file, which picks the package; the blockmap's URL is
    /// the bare 99-character path, the package's carries signed parameters.
    /// </summary>
    internal static Uri? SelectPackageUrl(IReadOnlyList<(Uri Url, string? Digest)> locations, string? digest)
    {
        if (!string.IsNullOrEmpty(digest))
        {
            foreach (var (url, d) in locations)
            {
                if (string.Equals(d, digest, StringComparison.Ordinal)) return url;
            }
        }
        foreach (var (url, _) in locations)
        {
            if (url.OriginalString.Length != 99) return url;
        }
        return null;
    }

    private async Task<string> GetCookieAsync(CancellationToken ct)
    {
        if (_cookie is not null && DateTime.UtcNow < _cookieExpiresUtc) return _cookie;
        await _cookieLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cookie is not null && DateTime.UtcNow < _cookieExpiresUtc) return _cookie;
            var xml = await PostAsync(Endpoint, Template("GetCookie.xml"), ct).ConfigureAwait(false);
            var doc = Fe3UpdateParser.LoadXml(xml);
            var data = doc.GetElementsByTagName("EncryptedData");
            if (data.Count == 0 || string.IsNullOrWhiteSpace(data[0]!.InnerText))
                throw new StoreServiceException("Windows Update didn't start a session.");
            _cookie = data[0]!.InnerText.Trim();
            _cookieExpiresUtc = DateTime.UtcNow.AddMinutes(30);
            return _cookie;
        }
        finally
        {
            _cookieLock.Release();
        }
    }

    private async Task<string> PostAsync(string url, string body, CancellationToken ct)
    {
        using var response = await http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/soap+xml"),
        }, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new StoreServiceException($"Windows Update answered HTTP {(int)response.StatusCode}.", (int)response.StatusCode);
        return text;
    }

    private static string SecurityElement(string value) => System.Security.SecurityElement.Escape(value) ?? "";

    private static readonly Dictionary<string, string> Templates = new(StringComparer.Ordinal);

    private static string Template(string name)
    {
        lock (Templates)
        {
            if (Templates.TryGetValue(name, out var cached)) return cached;
            using var stream = typeof(Fe3Client).Assembly.GetManifestResourceStream("DanStore.Core.Xml." + name)
                               ?? throw new InvalidOperationException($"Missing embedded template {name}.");
            using var reader = new StreamReader(stream);
            return Templates[name] = reader.ReadToEnd();
        }
    }
}

/// <summary>One downloadable file from a SyncUpdates answer.</summary>
public sealed record Fe3File
{
    public required string UpdateId { get; init; }
    public required string RevisionNumber { get; init; }
    /// <summary>Package full name ("Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe").</summary>
    public required string PackageFullName { get; init; }
    /// <summary>Lower-case extension without the dot ("appx", "msixbundle"...).</summary>
    public string? Extension { get; init; }
    public long Size { get; init; }
    /// <summary>Base64 digest published by Windows Update.</summary>
    public string? Digest { get; init; }
    /// <summary>"SHA1" or "SHA256".</summary>
    public string? DigestAlgorithm { get; init; }
    public DateTime? ModifiedUtc { get; init; }
    public string? IdentityName { get; init; }
    public bool IsFramework { get; init; }
    public bool IsBundle { get; init; }
    public IReadOnlyList<string> BundledArchitectures { get; init; } = [];
    public Version? MinWindowsVersion { get; init; }

    public bool IsEncrypted => Extension is "eappx" or "emsix" or "eappxbundle" or "emsixbundle";

    public string Architecture => PackageNames.TryParseFullName(PackageFullName, out _, out _, out var arch, out _) ? arch : "neutral";

    public Version Version => PackageNames.TryParseFullName(PackageFullName, out _, out var v, out _, out _) ? v : new Version(0, 0);

    public string FileName => PackageFullName + "." + (Extension ?? (IsBundle ? "msixbundle" : "msix"));
}

/// <summary>
/// Parses the HTML-decoded SyncUpdates response. Each file is described in
/// two places joined on the numeric update ID: NewUpdates/UpdateInfo carries
/// the identity needed to ask for the URL and the AppxMetadata, and
/// ExtendedUpdateInfo carries the File element (name, size, digest) and
/// whether it is a framework.
/// </summary>
public static class Fe3UpdateParser
{
    public static XmlDocument LoadXml(string xml)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        doc.Load(reader);
        return doc;
    }

    public static IReadOnlyList<Fe3File> Parse(string decodedXml)
    {
        var doc = LoadXml(decodedXml);
        var extended = new Dictionary<string, (XmlElement File, XmlElement? Properties)>(StringComparer.Ordinal);
        foreach (var update in Descendants(doc.DocumentElement, "ExtendedUpdateInfo").SelectMany(e => Descendants(e, "Update")))
        {
            var id = ChildText(update, "ID");
            if (id is null) continue;
            var file = Descendants(update, "File").FirstOrDefault(f => f.HasAttribute("InstallerSpecificIdentifier") && f.HasAttribute("FileName"));
            if (file is null) continue;
            extended[id] = (file, Descendants(update, "ExtendedProperties").FirstOrDefault());
        }

        var results = new List<Fe3File>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in Descendants(doc.DocumentElement, "NewUpdates").SelectMany(e => Descendants(e, "UpdateInfo")))
        {
            // Only updates with a SecuredFragment have a downloadable file.
            if (!Descendants(info, "SecuredFragment").Any()) continue;
            var id = ChildText(info, "ID");
            if (id is null || !extended.TryGetValue(id, out var ext)) continue;
            var identity = Descendants(info, "UpdateIdentity").FirstOrDefault();
            var updateId = identity?.GetAttribute("UpdateID");
            if (string.IsNullOrEmpty(updateId)) continue;

            var appx = Descendants(info, "AppxMetadata").FirstOrDefault();
            var fullName = NullIfEmpty(ext.File.GetAttribute("InstallerSpecificIdentifier")) ?? NullIfEmpty(appx?.GetAttribute("PackageMoniker"));
            if (fullName is null) continue;
            var digest = NullIfEmpty(ext.File.GetAttribute("Digest"));
            // Some frameworks are listed under more than one update; same file.
            if (!seen.Add(fullName + "|" + digest)) continue;

            var blob = appx is null ? null : Descendants(appx, "ApplicabilityBlob").FirstOrDefault()?.InnerText;
            ReadBlob(blob, out var bundled, out var minVersion);
            var extension = ExtensionOf(ext.File.GetAttribute("FileName"));

            results.Add(new Fe3File
            {
                UpdateId = updateId,
                RevisionNumber = NullIfEmpty(identity!.GetAttribute("RevisionNumber")) ?? "1",
                PackageFullName = fullName,
                Extension = extension,
                Size = long.TryParse(ext.File.GetAttribute("Size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0,
                Digest = digest,
                DigestAlgorithm = NullIfEmpty(ext.File.GetAttribute("DigestAlgorithm")),
                ModifiedUtc = DateTime.TryParse(ext.File.GetAttribute("Modified"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var modified) ? modified : null,
                IdentityName = NullIfEmpty(ext.Properties?.GetAttribute("PackageIdentityName"))
                               ?? (PackageNames.TryParseFullName(fullName, out var name, out _, out _, out _) ? name : null),
                IsFramework = string.Equals(ext.Properties?.GetAttribute("IsAppxFramework"), "true", StringComparison.OrdinalIgnoreCase),
                IsBundle = string.Equals(appx?.GetAttribute("IsAppxBundle"), "true", StringComparison.OrdinalIgnoreCase)
                           || (extension?.EndsWith("bundle", StringComparison.Ordinal) ?? false),
                BundledArchitectures = bundled,
                MinWindowsVersion = minVersion,
            });
        }
        return results;
    }

    private static void ReadBlob(string? json, out IReadOnlyList<string> bundledArchitectures, out Version? minWindowsVersion)
    {
        bundledArchitectures = [];
        minWindowsVersion = null;
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var blob = JsonDocument.Parse(json);
            var root = blob.RootElement;
            bundledArchitectures = root.Strings("content.bundledPackages")
                .Select(p => PackageNames.TryParseFullName(p, out _, out _, out var arch, out _) ? arch : "neutral")
                .Where(a => a != "neutral")
                .Distinct()
                .ToList();
            ulong lowest = 0;
            foreach (var platform in root.Items("content.targetPlatforms"))
            {
                if (platform.ULong("platform.minVersion") is { } value and > 0 && (lowest == 0 || value < lowest)) lowest = value;
            }
            minWindowsVersion = PackageNames.DecodeVersion(lowest);
        }
        catch (JsonException)
        {
            // A malformed blob only costs these optional details.
        }
    }

    private static string? ExtensionOf(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return null;
        var dot = fileName.LastIndexOf('.');
        return dot < 0 || dot == fileName.Length - 1 ? null : fileName[(dot + 1)..].ToLowerInvariant();
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? ChildText(XmlElement parent, string localName)
    {
        foreach (XmlNode child in parent.ChildNodes)
        {
            if (child is XmlElement e && e.LocalName == localName) return NullIfEmpty(e.InnerText.Trim());
        }
        return null;
    }

    private static IEnumerable<XmlElement> Descendants(XmlElement? root, string localName)
    {
        if (root is null) yield break;
        foreach (XmlNode node in root.GetElementsByTagName("*"))
        {
            if (node is XmlElement e && e.LocalName == localName) yield return e;
        }
    }
}
