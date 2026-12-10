using System.Security.Cryptography;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Generates and validates message identifiers in the ULID format.
/// </summary>
/// <remarks>
/// A ULID is 26 characters of Crockford base32. The first 10 characters encode the creation time
/// in milliseconds, therefore identifiers sort by creation time. The remaining 16 characters
/// encode 80 random bits.
/// </remarks>
public static class MessageId
{
    /// <summary>
    /// The length of a message identifier.
    /// </summary>
    public const int Length = 26;

    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>
    /// Returns a new identifier for the current time.
    /// </summary>
    public static string New() => New(DateTimeOffset.UtcNow);

    /// <summary>
    /// Returns a new identifier for <paramref name="time"/>.
    /// </summary>
    public static string New(DateTimeOffset time)
    {
        Span<byte> bytes = stackalloc byte[16];
        ulong millis = (ulong)time.ToUnixTimeMilliseconds();
        for (int i = 0; i < 6; i++)
        {
            bytes[i] = (byte)(millis >> (8 * (5 - i)));
        }

        RandomNumberGenerator.Fill(bytes[6..]);
        return Encode(bytes);
    }

    /// <summary>
    /// Returns whether <paramref name="value"/> is a well-formed identifier.
    /// </summary>
    public static bool IsValid(ReadOnlySpan<char> value)
    {
        if (value.Length != Length)
        {
            return false;
        }

        // The first character carries only 3 bits because 128 bits do not fill 26 base32 digits.
        if (value[0] > '7')
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!Alphabet.Contains(c))
            {
                return false;
            }
        }

        return true;
    }

    private static string Encode(ReadOnlySpan<byte> bytes)
    {
        UInt128 value = 0;
        foreach (byte b in bytes)
        {
            value = (value << 8) | b;
        }

        Span<char> chars = stackalloc char[Length];
        for (int i = Length - 1; i >= 0; i--)
        {
            chars[i] = Alphabet[(int)(value & 31)];
            value >>= 5;
        }

        return new string(chars);
    }
}
