using System.Security.Cryptography;
using System.Text;

namespace AgentMailbox.Hub.Authentication;

/// <summary>
/// Generates and hashes machine tokens.
/// </summary>
/// <remarks>
/// A token carries 256 random bits. The hub stores only the SHA-256 of a token. A salt is unnecessary
/// because the token is not chosen by a person and cannot be found with a dictionary.
/// </remarks>
internal static class MachineToken
{
    /// <summary>
    /// Returns a new token as unpadded base64url text.
    /// </summary>
    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// Returns the lowercase hexadecimal SHA-256 of <paramref name="token"/>.
    /// </summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
