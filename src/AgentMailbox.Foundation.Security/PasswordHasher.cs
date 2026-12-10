using System.Globalization;
using System.Security.Cryptography;

namespace AgentMailbox.Foundation.Security;

/// <summary>
/// Hashes and verifies passwords with PBKDF2-HMAC-SHA256. The hub stores the passwords of its users in this form, see <c>docs/Review.md</c> section 2.
/// </summary>
/// <remarks>
/// The stored form is <c>pbkdf2-sha256$&lt;iterations&gt;$&lt;salt&gt;$&lt;key&gt;</c> with Base64 salt and key.
/// The iteration count is stored with each hash, therefore the default can be raised without invalidating existing hashes.
/// </remarks>
public static class PasswordHasher
{
    /// <summary>
    /// The default iteration count.
    /// </summary>
    public const int DefaultIterations = 600_000;

    /// <summary>
    /// The minimum password length in characters.
    /// </summary>
    public const int MinimumLength = 8;

    private const string Scheme = "pbkdf2-sha256";
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;

    /// <summary>
    /// Returns the stored form of <paramref name="password"/> with a new random salt.
    /// </summary>
    /// <param name="password">The password.</param>
    /// <param name="iterations">The iteration count. Tests use a low count to stay fast.</param>
    public static string Hash(string password, int iterations = DefaultIterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        return string.Join('$', Scheme, iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(key));
    }

    /// <summary>
    /// Returns whether <paramref name="password"/> matches the stored form <paramref name="stored"/>.
    /// </summary>
    /// <returns>Whether the password matches. Returns <see langword="false"/> for a malformed stored form.</returns>
    public static bool Verify(string password, string stored)
    {
        string[] parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) || iterations < 1)
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);

        // A constant-time comparison prevents an attacker from learning the key byte by byte from response times.
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
