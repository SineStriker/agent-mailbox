namespace AgentMailbox.Protocol.Addressing;

/// <summary>
/// Validates machine identifiers and agent names.
/// </summary>
/// <remarks>
/// A valid identifier consists of 1 to 32 characters from <c>a-z</c>, <c>0-9</c> and <c>-</c>,
/// and starts with a letter or digit. The restriction keeps identifiers safe for use in file
/// names, socket paths and URLs without escaping.
/// </remarks>
public static class Identifier
{
    /// <summary>
    /// The maximum length of an identifier.
    /// </summary>
    public const int MaxLength = 32;

    /// <summary>
    /// Returns whether <paramref name="value"/> is a valid identifier.
    /// </summary>
    public static bool IsValid(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty || value.Length > MaxLength)
        {
            return false;
        }

        if (value[0] == '-')
        {
            return false;
        }

        foreach (char c in value)
        {
            bool allowed = c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
