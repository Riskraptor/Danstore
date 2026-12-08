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

    public static bool Validate(object sender, X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        // Only a chain the system couldn't anchor is reconsidered; a wrong host
        // name or a missing certificate never is.
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || certificate is null) return false;
        return ChainsToMicrosoftRoot(certificate, presented);
    }

    public static bool ChainsToMicrosoftRoot(X509Certificate certificate, X509Chain? presented)
    {
        if (Roots.Value.Count == 0) return false;
        using var leaf = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(Roots.Value);
        // As the handler itself does by default; intermediates the server
        // leaves out are fetched from the address in the certificate.
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (presented is not null)
            foreach (var element in presented.ChainElements)
                chain.ChainPolicy.ExtraStore.Add(element.Certificate);
        return chain.Build(leaf);
    }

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
