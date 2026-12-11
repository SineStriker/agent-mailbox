using System.Security.Cryptography;

namespace AgentMailbox.Hub.Relay;

/// <summary>
/// The OpenSSH public key types and fingerprints, see <c>docs/Design.md</c> section 10.
/// </summary>
internal static class SshPublicKey
{
    /// <summary>
    /// The key types accepted in a public key file and recognized in <c>authorized_keys</c>.
    /// </summary>
    public static readonly IReadOnlyList<string> KeyTypes =
    [
        "ssh-ed25519", "ssh-rsa", "ecdsa-sha2-nistp256", "ecdsa-sha2-nistp384", "ecdsa-sha2-nistp521",
        "sk-ssh-ed25519@openssh.com", "sk-ecdsa-sha2-nistp256@openssh.com",
    ];

    /// <summary>
    /// Returns the SHA256 fingerprint of the Base64 key data, in the form that <c>ssh-keygen -lf</c> prints.
    /// </summary>
    /// <returns>The fingerprint, or <see langword="null"/> if the data is not valid Base64.</returns>
    public static string? Fingerprint(string base64)
    {
        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }

        return "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');
    }
}
