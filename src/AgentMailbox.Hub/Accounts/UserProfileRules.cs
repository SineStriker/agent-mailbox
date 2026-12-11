using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Hub.Accounts;

/// <summary>
/// The rules of the display name, the group and the note of a user, see <c>docs/Review.md</c> section 8.1.
/// </summary>
internal static class UserProfileRules
{
    /// <summary>
    /// The largest number of characters of a display name.
    /// </summary>
    public const int MaxDisplayNameLength = 64;

    /// <summary>
    /// The largest number of characters of a note.
    /// </summary>
    public const int MaxNoteLength = 500;

    /// <summary>
    /// Returns the reason why <paramref name="displayName"/> is invalid, or <see langword="null"/> if it is valid.
    /// </summary>
    public static string? ValidateDisplayName(string displayName) =>
        displayName.Length > MaxDisplayNameLength || displayName.Any(char.IsControl)
            ? $"The display name must have at most {MaxDisplayNameLength} characters and no control characters."
            : null;

    /// <summary>
    /// Returns the reason why the profile is invalid, or <see langword="null"/> if it is valid.
    /// </summary>
    public static string? Validate(string displayName, string group, string note)
    {
        if (ValidateDisplayName(displayName) is { } reason)
        {
            return reason;
        }

        if (group.Length > 0 && !Identifier.IsValid(group))
        {
            return $"Invalid group '{group}'. Use 1 to 32 characters from a-z, 0-9 and '-', or leave it empty.";
        }

        // Line breaks are allowed in a note; other control characters are not.
        return note.Length > MaxNoteLength || note.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t')
            ? $"The note must have at most {MaxNoteLength} characters and no control characters other than line breaks and tabs."
            : null;
    }
}
