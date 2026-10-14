using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace StoreLib.Models
{
    public class PackageInstance
    {
        public string PackageMoniker;
        public Uri PackageUri;
        public PackageType PackageType;
        public ApplicabilityBlob ApplicabilityBlob;
        public String UpdateId;
        public Version Version;
        public string ResourceId;
        public long SizeInBytes;
        public string FileDigest;
        public string RawPackageType;

        // Filled in from the update's file metadata (see FE3UpdateParser).
        // Null when the package came from the legacy index-matched path.
        public string RevisionNumber;
        /// <summary>The file's real extension, lower case and without the dot ("appx", "msixbundle", ...).</summary>
        public string FileExtension;
        /// <summary>Algorithm of <see cref="FileDigest"/> as reported by the service (normally "SHA1").</summary>
        public string DigestAlgorithm;
        public DateTime? ModifiedUtc;
        /// <summary>Package identity name, e.g. "Microsoft.VCLibs.140.00.UWPDesktop".</summary>
        public string PackageIdentityName;
        /// <summary>True for framework packages (VCLibs, UI.Xaml, .NET Native ...).</summary>
        public bool IsFramework;
        public bool IsBundle;
        /// <summary>Architectures of the packages inside a bundle, e.g. ["x64", "arm64"].</summary>
        public IReadOnlyList<string> BundledArchitectures;
        /// <summary>Lowest Windows version any target platform accepts, e.g. "10.0.17763.0".</summary>
        public string MinWindowsVersion;
        /// <summary>When the signed download link stops working (the URL's P1 parameter).</summary>
        public DateTime? LinkExpiresUtc;

        public PackageInstance(string PackageMoniker, Uri PackageUri, PackageType PackageType, ApplicabilityBlob ApplicabilityBlob, String UpdateId, Version Version = null, string ResourceId = null, long SizeInBytes = 0, string FileDigest = null)
        {
            this.PackageMoniker = PackageMoniker;
            this.PackageUri = PackageUri;
            this.PackageType = PackageType;
            this.ApplicabilityBlob = ApplicabilityBlob;
            this.UpdateId = UpdateId;
            this.Version = Version;
            this.ResourceId = ResourceId;
            this.SizeInBytes = SizeInBytes;
            this.FileDigest = FileDigest;
        }
    }

    // Root myDeserializedClass = JsonConvert.DeserializeObject<Root>(myJsonResponse); 
    public class ContentTargetPlatform
    {
        [JsonProperty("platform.maxVersionTested")]
        public long PlatformMaxVersionTested { get; set; }

        [JsonProperty("platform.minVersion")]
        public long PlatformMinVersion { get; set; }

        [JsonProperty("platform.target")]
        public int PlatformTarget { get; set; }
    }

    public class Policy
    {
        [JsonProperty("category.first")]
        public string CategoryFirst { get; set; }

        [JsonProperty("category.second")]
        public string CategorySecond { get; set; }

        [JsonProperty("category.third")]
        public string CategoryThird { get; set; }

        [JsonProperty("optOut.backupRestore")]
        public bool OptOutBackupRestore { get; set; }

        [JsonProperty("optOut.removeableMedia")]
        public bool OptOutRemoveableMedia { get; set; }
    }

    public class ThirdPartyAppRating
    {
        [JsonProperty("level")]
        public int Level { get; set; }

        [JsonProperty("systemId")]
        public int SystemId { get; set; }
    }

    public class Policy2
    {
        [JsonProperty("ageRating")]
        public int AgeRating { get; set; }

        [JsonProperty("optOut.DVR")]
        public bool OptOutDVR { get; set; }

        [JsonProperty("thirdPartyAppRatings")]
        public List<ThirdPartyAppRating> ThirdPartyAppRatings { get; set; }
    }

    public class ApplicabilityBlob
    {
        [JsonProperty("blob.version")]
        public long BlobVersion { get; set; }

        [JsonProperty("content.isMain")]
        public bool ContentIsMain { get; set; }

        [JsonProperty("content.packageId")]
        public string ContentPackageId { get; set; }

        [JsonProperty("content.productId")]
        public string ContentProductId { get; set; }

        [JsonProperty("content.targetPlatforms")]
        public List<ContentTargetPlatform> ContentTargetPlatforms { get; set; }

        [JsonProperty("content.type")]
        public int ContentType { get; set; }

        [JsonProperty("policy")]
        public Policy Policy { get; set; }

        [JsonProperty("policy2")]
        public Policy2 Policy2 { get; set; }
    }
}
