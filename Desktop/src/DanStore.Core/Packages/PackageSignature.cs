using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace DanStore.Core.Packages;

/// <summary>A package (or part of one) isn't exactly what Microsoft signed. The message is for the log.</summary>
public sealed class PackageVerificationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The digests an APPX/MSIX signature covers: "APPX" followed by 4-byte tags,
/// each with a SHA-256: AXPC (every zip record before the signature), AXCD
/// (the central directory without the signature), AXCT ([Content_Types].xml),
/// AXBM (AppxBlockMap.xml) and AXCI (AppxMetadata/CodeIntegrity.cat, when the
/// package has one).
/// </summary>
public sealed class AppxDigests
{
    private readonly Dictionary<string, byte[]> _values;

    private AppxDigests(Dictionary<string, byte[]> values) => _values = values;

    public IReadOnlyCollection<string> Tags => _values.Keys;

    public byte[]? this[string tag] => _values.GetValueOrDefault(tag);

    public bool Matches(string tag, ReadOnlySpan<byte> sha256) =>
        _values.TryGetValue(tag, out var expected) && CryptographicOperations.FixedTimeEquals(expected, sha256);

    public static AppxDigests Parse(ReadOnlySpan<byte> blob)
    {
        if (blob.Length < 4 || !blob[..4].SequenceEqual("APPX"u8)) throw new PackageVerificationException("The signature doesn't carry APPX digests.");
        if ((blob.Length - 4) % 36 != 0) throw new PackageVerificationException("The signature's APPX digests are cut short.");
        var values = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (var p = 4; p < blob.Length; p += 36)
        {
            var tag = System.Text.Encoding.ASCII.GetString(blob.Slice(p, 4));
            if (!tag.StartsWith("AX", StringComparison.Ordinal) || !values.TryAdd(tag, blob.Slice(p + 4, 32).ToArray()))
                throw new PackageVerificationException($"The signature's APPX digests are malformed ({tag}).");
        }
        foreach (var required in (string[])["AXPC", "AXCD", "AXCT", "AXBM"])
        {
            if (!values.ContainsKey(required)) throw new PackageVerificationException($"The signature has no {required} digest.");
        }
        return new AppxDigests(values);
    }
}

/// <summary>
/// Checks an AppxSignature.p7x completely, without asking Windows: the PKCS#7
/// signature itself, its RFC 3161 timestamp, a certificate chain that must
/// end at one of Microsoft's own roots (pinned by thumbprint, nothing from the
/// PC's certificate store), a code-signing certificate issued to the
/// package's publisher by Microsoft (the Store's marketplace CAs, or
/// Microsoft itself), and finally hands back the APPX digests it signs.
/// Windows checks the signature again when it installs the package.
/// </summary>
public sealed class PackageSignatureVerifier
{
    private const string ContentTypeSpcIndirectData = "1.3.6.1.4.1.311.2.1.4";
    private const string Rfc3161Timestamp = "1.3.6.1.4.1.311.3.3.1";
    private const string CodeSigning = "1.3.6.1.5.5.7.3.3";
    private const string TimeStamping = "1.3.6.1.5.5.7.3.8";
    private const string MicrosoftStore = "1.3.6.1.4.1.311.76.3.1";
    private const string Sha256 = "2.16.840.1.101.3.4.2.1";

    /// <summary>Microsoft Root Certificate Authority 2011 (the Store's marketplace chain) and 2010 (Microsoft's code signing and timestamps).</summary>
    public static readonly IReadOnlyList<string> MicrosoftRootThumbprints =
    [
        "8F43288AD272F3103B6FB1428485EA3014C0BCFE",
        "3B1EFD3A66EA28B16697394703A72CA340A05BD5",
    ];

    private static readonly Lazy<PackageSignatureVerifier> Default = new(() => new PackageSignatureVerifier(LoadMicrosoftRoots(), requireMicrosoftIssuer: true));

    /// <summary>Trusts Microsoft's package-signing roots only.</summary>
    public static PackageSignatureVerifier Microsoft => Default.Value;

    private readonly X509Certificate2Collection _roots;
    private readonly HashSet<string> _thumbprints;
    private readonly bool _requireMicrosoftIssuer;

    /// <summary>For tests: trust these roots instead.</summary>
    internal PackageSignatureVerifier(X509Certificate2Collection roots, bool requireMicrosoftIssuer)
    {
        _roots = roots;
        _thumbprints = roots.Select(r => r.Thumbprint).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _requireMicrosoftIssuer = requireMicrosoftIssuer;
    }

    /// <summary>The time used when a signature has no timestamp. Replaceable for tests.</summary>
    internal Func<DateTime> Now { get; init; } = () => DateTime.Now;

    /// <summary>Checks the signature and returns the digests it covers; throws <see cref="PackageVerificationException"/> otherwise.</summary>
    /// <param name="p7x">The whole AppxSignature.p7x ("PKCX" and a PKCS#7 SignedData).</param>
    /// <param name="publisher">The publisher the package's manifest names; the signing certificate must be issued to it.</param>
    public AppxDigests Verify(ReadOnlySpan<byte> p7x, string publisher)
    {
        if (p7x.Length < 8 || !p7x[..4].SequenceEqual("PKCX"u8)) throw new PackageVerificationException("AppxSignature.p7x isn't an APPX signature.");
        var cms = new SignedCms();
        try
        {
            cms.Decode(p7x[4..]);
        }
        catch (CryptographicException ex)
        {
            throw new PackageVerificationException("AppxSignature.p7x can't be read.", ex);
        }
        if (cms.ContentInfo.ContentType.Value != ContentTypeSpcIndirectData) throw new PackageVerificationException("The signature isn't over package digests.");
        if (cms.SignerInfos.Count != 1) throw new PackageVerificationException($"The signature has {cms.SignerInfos.Count} signers instead of one.");
        var signer = cms.SignerInfos[0];
        if (signer.DigestAlgorithm.Value != Sha256) throw new PackageVerificationException("The signature doesn't use SHA-256.");

        try
        {
            // The signer's signature over its attributes, including the digest of the content.
            signer.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException ex)
        {
            throw new PackageVerificationException("The package signature doesn't verify.", ex);
        }
        var certificate = signer.Certificate ?? throw new PackageVerificationException("The signature doesn't include its certificate.");

        var signedAt = Timestamp(signer, cms);
        Chain(certificate, cms.Certificates, signedAt ?? Now(), CodeSigning, "signing");

        if (!SameName(certificate.SubjectName, publisher))
            throw new PackageVerificationException($"The package is signed by \"{certificate.Subject}\", not by its publisher \"{publisher}\".");
        if (_requireMicrosoftIssuer && !HasEku(certificate, MicrosoftStore) && !IsMicrosoftCorporation(certificate.SubjectName))
            throw new PackageVerificationException("The signing certificate is neither the Microsoft Store's nor Microsoft's own.");

        return AppxDigests.Parse(IndirectDataDigest(cms.ContentInfo.Content));
    }

    /// <summary>The time a valid RFC 3161 timestamp vouches for, or null when there is none.</summary>
    private DateTime? Timestamp(SignerInfo signer, SignedCms cms)
    {
        foreach (var attribute in signer.UnsignedAttributes)
        {
            if (attribute.Oid.Value != Rfc3161Timestamp) continue;
            if (attribute.Values.Count != 1 || !Rfc3161TimestampToken.TryDecode(attribute.Values[0].RawData, out var token, out _))
                throw new PackageVerificationException("The signature's timestamp can't be read.");
            var tokenCms = token.AsSignedCms();
            var candidates = new X509Certificate2Collection();
            candidates.AddRange(tokenCms.Certificates);
            candidates.AddRange(cms.Certificates);
            if (!token.VerifySignatureForSignerInfo(signer, out var tsa, candidates) || tsa is null)
                throw new PackageVerificationException("The signature's timestamp doesn't match the signature.");
            var at = token.TokenInfo.Timestamp.UtcDateTime;
            Chain(tsa, candidates, at.ToLocalTime(), TimeStamping, "timestamp");
            return at.ToLocalTime();
        }
        return null;
    }

    private void Chain(X509Certificate2 leaf, X509Certificate2Collection extra, DateTime at, string usage, string what)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_roots);
        chain.ChainPolicy.ExtraStore.AddRange(extra);
        // Windows checks revocation itself when it installs; nothing here goes online.
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationTime = at;
        chain.ChainPolicy.VerificationTimeIgnored = false;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(usage));
        if (!chain.Build(leaf))
        {
            var status = string.Join(", ", chain.ChainStatus.Select(s => s.Status).Distinct());
            throw new PackageVerificationException($"The {what} certificate \"{leaf.Subject}\" doesn't chain to a Microsoft root ({status}).");
        }
        var elements = chain.ChainElements;
        if (elements.Count < 2 || !_thumbprints.Contains(elements[elements.Count - 1].Certificate.Thumbprint))
            throw new PackageVerificationException($"The {what} certificate \"{leaf.Subject}\" doesn't chain to a Microsoft root.");
        if (_requireMicrosoftIssuer)
        {
            // Every certificate above the signer belongs to Microsoft.
            for (var i = 1; i < elements.Count; i++)
            {
                if (!IsMicrosoftOrganization(elements[i].Certificate.SubjectName))
                    throw new PackageVerificationException($"The {what} certificate was issued by \"{elements[i].Certificate.Subject}\", not by Microsoft.");
            }
        }
    }

    /// <summary>The digest inside an Authenticode SpcIndirectDataContent: SEQUENCE { data, DigestInfo { algorithm, digest } }.</summary>
    internal static byte[] IndirectDataDigest(byte[] content)
    {
        try
        {
            var reader = new AsnReader(content, AsnEncodingRules.DER);
            var indirect = reader.ReadSequence();
            reader.ThrowIfNotEmpty();
            indirect.ReadEncodedValue(); // SpcAttributeTypeAndOptionalValue (the APPX SIP info)
            var digestInfo = indirect.ReadSequence();
            indirect.ThrowIfNotEmpty();
            var algorithm = digestInfo.ReadSequence();
            if (algorithm.ReadObjectIdentifier() != Sha256) throw new PackageVerificationException("The package digests aren't SHA-256.");
            var digest = digestInfo.ReadOctetString();
            digestInfo.ThrowIfNotEmpty();
            return digest;
        }
        catch (AsnContentException ex)
        {
            throw new PackageVerificationException("The signed package digests can't be read.", ex);
        }
    }

    private static bool HasEku(X509Certificate2 certificate, string oid) =>
        certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e => e.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == oid));

    private static bool SameName(X500DistinguishedName subject, string publisher)
    {
        try
        {
            var expected = new X500DistinguishedName(publisher);
            return string.Equals(subject.Name, expected.Name, StringComparison.Ordinal)
                   || subject.RawData.AsSpan().SequenceEqual(expected.RawData);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool IsMicrosoftCorporation(X500DistinguishedName name) =>
        Rdns(name).Contains(("CN", "Microsoft Corporation")) && IsMicrosoftOrganization(name);

    private static bool IsMicrosoftOrganization(X500DistinguishedName name) => Rdns(name).Contains(("O", "Microsoft Corporation"));

    private static HashSet<(string, string)> Rdns(X500DistinguishedName name)
    {
        var set = new HashSet<(string, string)>();
        foreach (var rdn in name.EnumerateRelativeDistinguishedNames())
        {
            if (rdn.HasMultipleElements) continue;
            var value = rdn.GetSingleElementValue();
            if (value is null) continue;
            var oid = rdn.GetSingleElementType().Value;
            var key = oid switch { "2.5.4.3" => "CN", "2.5.4.10" => "O", _ => oid ?? "" };
            set.Add((key, value));
        }
        return set;
    }

    private static X509Certificate2Collection LoadMicrosoftRoots()
    {
        var roots = new X509Certificate2Collection();
        var assembly = typeof(PackageSignatureVerifier).Assembly;
        foreach (var name in (string[])["DanStore.Core.SigningRoots.microsoft-root-ca-2011.crt", "DanStore.Core.Roots.microsoft-root-ca-2010.crt"])
        {
            using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} isn't embedded.");
            using var reader = new StreamReader(stream);
            var root = X509Certificate2.CreateFromPem(reader.ReadToEnd());
            if (!MicrosoftRootThumbprints.Contains(root.Thumbprint, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{name} isn't the Microsoft root it should be.");
            roots.Add(root);
        }
        return roots;
    }
}
