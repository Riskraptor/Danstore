using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace DanStore.Core.Store;

/// <summary>
/// Windows Update's servers (FE3, where every install starts) chain to
/// Microsoft root certificates that Windows trusts but Linux and macOS don't
/// ship, so off Windows those connections fail. This adds exactly those roots
/// as trust anchors: a connection the system already accepts is accepted as
/// is; otherwise it must have the right host name and chain to one of these
/// roots. Nothing else is accepted. The same three roots the website's
/// backend bundles (certs/ at the repository root).
/// </summary>
public static class MicrosoftRoots
{
    private static readonly Lazy<X509Certificate2Collection> Roots = new(Load);

    public static int Count => Roots.Value.Count;

    public static bool Validate(object sender, X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors) =>
        RootTrust.Validate(sender, certificate, presented, errors);

    public static bool ChainsToMicrosoftRoot(X509Certificate certificate, X509Chain? presented) =>
        RootTrust.ChainsTo(certificate, presented, Roots.Value);

    internal static X509Certificate2Collection All => Roots.Value;

    private static X509Certificate2Collection Load()
    {
        var roots = new X509Certificate2Collection();
        var assembly = typeof(MicrosoftRoots).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("DanStore.Core.Roots.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            using var reader = new StreamReader(stream);
            roots.Add(X509Certificate2.CreateFromPem(reader.ReadToEnd()));
        }
        return roots;
    }
}

/// <summary>
/// Certificate checking that still works on a Windows whose root store went
/// stale (tweaked builds often turn off root certificate updates, so Windows
/// never learns roots like ISRG Root X1 or DigiCert Global Root G2 and every
/// download from those servers fails). A connection the system accepts is
/// accepted as is. One it rejects only because it couldn't anchor the chain
/// gets a second check against the Microsoft roots above and Mozilla's root
/// store (the one Firefox uses, bundled from ca-certificates): it must chain
/// to one of those, be in date and have the right host name. Revoked,
/// distrusted, expired or badly signed certificates are never accepted.
/// </summary>
public static class RootTrust
{
    private static readonly Lazy<X509Certificate2Collection> Public = new(LoadPublic);

    public static int PublicCount => Public.Value.Count;

    public static bool Validate(object sender, X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        // Only a chain the system couldn't anchor is reconsidered; a wrong host
        // name or a missing certificate never is.
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || certificate is null) return false;
        if (presented is not null && presented.ChainStatus.Any(s => !Reconsiderable(s.Status))) return false;
        return ChainsTo(certificate, presented, MicrosoftRoots.All) || ChainsTo(certificate, presented, Public.Value);
    }

    private static bool Reconsiderable(X509ChainStatusFlags status) =>
        (status & ~(X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain
                    | X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation)) == 0;

    public static bool ChainsTo(X509Certificate certificate, X509Chain? presented, X509Certificate2Collection roots)
    {
        if (roots.Count == 0) return false;
        using var leaf = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(roots);
        // As the handler itself does by default; intermediates the server
        // leaves out are fetched from the address in the certificate.
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (presented is not null)
            foreach (var element in presented.ChainElements)
                chain.ChainPolicy.ExtraStore.Add(element.Certificate);
        return chain.Build(leaf);
    }

    private static X509Certificate2Collection LoadPublic()
    {
        var roots = new X509Certificate2Collection();
        try
        {
            using var stream = typeof(RootTrust).Assembly.GetManifestResourceStream("DanStore.Core.PublicRoots.pem.gz");
            if (stream is null) return roots;
            using var gzip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress);
            using var reader = new StreamReader(gzip);
            roots.ImportFromPem(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            Log.Warn($"Couldn't load the bundled root certificates: {ex.Message}");
        }
        return roots;
    }
}
