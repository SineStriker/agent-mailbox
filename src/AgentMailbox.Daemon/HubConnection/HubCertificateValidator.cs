using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace AgentMailbox.Daemon.HubConnection;

/// <summary>
/// Validates the TLS certificate of the hub against the certificates of <c>hub_certificate</c>, see <c>docs/Design.md</c> section 10.
/// </summary>
internal static class HubCertificateValidator
{
    /// <summary>
    /// Validates a server certificate against <paramref name="trusted"/> only, ignoring the trust store of the system.
    /// </summary>
    /// <param name="trusted">The trusted certificates: the self-signed server certificate itself, or the certificate authorities that issued it.</param>
    /// <param name="certificate">The certificate presented by the server.</param>
    /// <param name="presented">The chain that the TLS implementation built, whose intermediate certificates are used.</param>
    /// <param name="errors">The errors that the TLS implementation reported.</param>
    /// <returns>Whether the certificate matches the requested host name and chains to a trusted certificate.</returns>
    public static bool Validate(X509Certificate2Collection trusted, X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors)
    {
        // A missing certificate or a host name mismatch is never accepted. Chain errors are expected,
        // because the system does not trust the certificates of this collection.
        if (certificate is null || (errors & (SslPolicyErrors.RemoteCertificateNotAvailable | SslPolicyErrors.RemoteCertificateNameMismatch)) != 0)
        {
            return false;
        }

        using X509Certificate2 leaf = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(trusted);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (presented is not null)
        {
            foreach (X509ChainElement element in presented.ChainElements)
            {
                chain.ChainPolicy.ExtraStore.Add(element.Certificate);
            }
        }

        return chain.Build(leaf);
    }

}
