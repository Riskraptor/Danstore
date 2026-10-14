using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Xml;
using StoreLib.Utilities;

namespace StoreLib.Services
{
    /// <summary>
    /// One downloadable file described by a SyncUpdates response.
    /// </summary>
    public sealed class FE3UpdateFile
    {
        public string UpdateId { get; init; }
        public string RevisionNumber { get; init; }
        /// <summary>Package full name, e.g. "Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe".</summary>
        public string PackageMoniker { get; init; }
        /// <summary>Extension of the file on the CDN, lower case without the dot ("appx", "msixbundle" ...).</summary>
        public string Extension { get; init; }
        public long Size { get; init; }
        /// <summary>Base64 file digest as published by Windows Update.</summary>
        public string Digest { get; init; }
        public string DigestAlgorithm { get; init; }
        public DateTime? ModifiedUtc { get; init; }
        public string PackageIdentityName { get; init; }
        public bool IsFramework { get; init; }
        public bool IsBundle { get; init; }
        /// <summary>PackageType attribute of the AppxMetadata node ("UAP", "AppX" ...).</summary>
        public string PackageType { get; init; }
        public IReadOnlyList<string> BundledArchitectures { get; init; } = Array.Empty<string>();
        public string MinWindowsVersion { get; init; }
        /// <summary>The raw ApplicabilityBlob JSON, kept for callers that deserialize it.</summary>
        public string ApplicabilityBlobJson { get; init; }
    }

    /// <summary>
    /// Parses the (HTML-decoded) SyncUpdates response into downloadable files.
    ///
    /// The response describes each file in two places that must be joined on
    /// the numeric update &lt;ID&gt;:
    ///   NewUpdates/UpdateInfo        → UpdateIdentity (needed to request the
    ///                                  URL), SecuredFragment (marks a file that
    ///                                  has a URL) and AppxMetadata;
    ///   ExtendedUpdateInfo/Updates/Update → the File element (real file name,
    ///                                  size, digest, modified date) and
    ///                                  ExtendedProperties (framework flag,
    ///                                  identity name).
    /// Pairing them by ID, rather than by position, means a package's label,
    /// size and digest always describe the file its URL points to.
    /// </summary>
    public static class FE3UpdateParser
    {
        private sealed class ExtendedInfo
        {
            public XmlElement File;
            public XmlElement Properties;
        }

        public static IReadOnlyList<FE3UpdateFile> Parse(string decodedXml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(decodedXml);

            var extended = new Dictionary<string, ExtendedInfo>(StringComparer.Ordinal);
            foreach (var update in Descendants(doc.DocumentElement, "ExtendedUpdateInfo").SelectMany(e => Descendants(e, "Update")))
            {
                var id = ChildText(update, "ID");
                if (id == null) continue;
                var file = Descendants(update, "File").FirstOrDefault(f =>
                    f.HasAttribute("InstallerSpecificIdentifier") && f.HasAttribute("FileName"));
                if (file == null) continue;
                extended[id] = new ExtendedInfo
                {
                    File = file,
                    Properties = Descendants(update, "ExtendedProperties").FirstOrDefault(),
                };
            }

            var results = new List<FE3UpdateFile>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var info in Descendants(doc.DocumentElement, "NewUpdates").SelectMany(e => Descendants(e, "UpdateInfo")))
            {
                // Only updates with a SecuredFragment have a downloadable file.
                if (!Descendants(info, "SecuredFragment").Any()) continue;
                var id = ChildText(info, "ID");
                if (id == null || !extended.TryGetValue(id, out var ext)) continue;
                var identity = Descendants(info, "UpdateIdentity").FirstOrDefault();
                var updateId = identity?.GetAttribute("UpdateID");
                if (string.IsNullOrEmpty(updateId)) continue;

                var appx = Descendants(info, "AppxMetadata").FirstOrDefault();
                var moniker = NullIfEmpty(ext.File.GetAttribute("InstallerSpecificIdentifier"))
                              ?? NullIfEmpty(appx?.GetAttribute("PackageMoniker"));
                if (moniker == null) continue;

                var digest = NullIfEmpty(ext.File.GetAttribute("Digest"));
                // Microsoft lists some framework packages under more than one
                // update; they are the same file, so show it once.
                if (!seen.Add(moniker + "|" + digest)) continue;

                var blobJson = appx == null ? null : Descendants(appx, "ApplicabilityBlob").FirstOrDefault()?.InnerText;
                ReadBlob(blobJson, out var bundled, out var minVersion);
                var extension = ExtensionOf(ext.File.GetAttribute("FileName"));

                results.Add(new FE3UpdateFile
                {
                    UpdateId = updateId,
                    RevisionNumber = NullIfEmpty(identity.GetAttribute("RevisionNumber")) ?? "1",
                    PackageMoniker = moniker,
                    Extension = extension,
                    Size = long.TryParse(ext.File.GetAttribute("Size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0,
                    Digest = digest,
                    DigestAlgorithm = NullIfEmpty(ext.File.GetAttribute("DigestAlgorithm")),
                    ModifiedUtc = DateTime.TryParse(ext.File.GetAttribute("Modified"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var modified) ? modified : null,
                    PackageIdentityName = NullIfEmpty(ext.Properties?.GetAttribute("PackageIdentityName"))
                                          ?? (PackageHelpers.TryParseMoniker(moniker, out var name, out _, out _) ? name : null),
                    IsFramework = string.Equals(ext.Properties?.GetAttribute("IsAppxFramework"), "true", StringComparison.OrdinalIgnoreCase),
                    IsBundle = string.Equals(appx?.GetAttribute("IsAppxBundle"), "true", StringComparison.OrdinalIgnoreCase)
                               || (extension?.EndsWith("bundle", StringComparison.Ordinal) ?? false),
                    PackageType = NullIfEmpty(appx?.GetAttribute("PackageType")),
                    BundledArchitectures = bundled,
                    MinWindowsVersion = minVersion,
                    ApplicabilityBlobJson = blobJson,
                });
            }
            return results;
        }

        // The applicability blob lists the packages inside a bundle and the
        // Windows versions each target platform accepts. Both are optional.
        private static void ReadBlob(string json, out IReadOnlyList<string> bundledArchitectures, out string minWindowsVersion)
        {
            bundledArchitectures = Array.Empty<string>();
            minWindowsVersion = null;
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                using var blob = JsonDocument.Parse(json);
                var root = blob.RootElement;
                if (root.TryGetProperty("content.bundledPackages", out var packages) && packages.ValueKind == JsonValueKind.Array)
                {
                    bundledArchitectures = packages.EnumerateArray()
                        .Where(p => p.ValueKind == JsonValueKind.String)
                        .Select(p => PackageHelpers.ArchitectureFromMoniker(p.GetString()))
                        .Where(a => a != "neutral")
                        .Distinct()
                        .ToList();
                }
                if (root.TryGetProperty("content.targetPlatforms", out var platforms) && platforms.ValueKind == JsonValueKind.Array)
                {
                    ulong lowest = 0;
                    foreach (var platform in platforms.EnumerateArray())
                    {
                        if (platform.ValueKind == JsonValueKind.Object
                            && platform.TryGetProperty("platform.minVersion", out var min)
                            && min.TryGetUInt64(out var value)
                            && value > 0
                            && (lowest == 0 || value < lowest))
                        {
                            lowest = value;
                        }
                    }
                    minWindowsVersion = PackageHelpers.DecodeWindowsVersion(lowest);
                }
            }
            catch (JsonException)
            {
                // A malformed blob only costs the optional details above.
            }
        }

        private static string ExtensionOf(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            var dot = fileName.LastIndexOf('.');
            if (dot < 0 || dot == fileName.Length - 1) return null;
            return fileName.Substring(dot + 1).ToLowerInvariant();
        }

        private static string NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

        private static string ChildText(XmlElement parent, string localName)
        {
            foreach (XmlNode child in parent.ChildNodes)
            {
                if (child is XmlElement e && e.LocalName == localName) return NullIfEmpty(e.InnerText?.Trim());
            }
            return null;
        }

        private static IEnumerable<XmlElement> Descendants(XmlElement root, string localName)
        {
            if (root == null) yield break;
            foreach (XmlNode node in root.GetElementsByTagName("*"))
            {
                if (node is XmlElement e && e.LocalName == localName) yield return e;
            }
        }
    }
}
