using System.Text.RegularExpressions;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The rules of an agent appearance, see <c>docs/Review.md</c> section 8.5.
/// </summary>
internal static partial class AgentAppearanceRules
{
    /// <summary>
    /// The number of colors of the avatar palette of the console.
    /// </summary>
    public const int Colors = 8;

    /// <summary>
    /// The largest number of characters of a display name.
    /// </summary>
    public const int MaxDisplayNameLength = 40;

    /// <summary>
    /// Returns the appearance with a trimmed display name and empty values replaced by <see langword="null"/>, or the
    /// reason why the values are invalid.
    /// </summary>
    public static (AgentAppearance? Appearance, string? Reason) Normalize(string? displayName, int color, string? icon)
    {
        string? name = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        if (name is not null && (name.Length > MaxDisplayNameLength || name.Any(char.IsControl)))
        {
            return (null, $"display_name must have at most {MaxDisplayNameLength} characters and no control characters.");
        }

        if (color is < 0 or >= Colors)
        {
            return (null, $"color must be from 0 to {Colors - 1}.");
        }

        string? image = string.IsNullOrEmpty(icon) ? null : icon;
        if (image is not null && !IconPattern().IsMatch(image))
        {
            return (null, "icon must have at most 32 lowercase letters, digits and hyphens.");
        }

        return (new AgentAppearance(name, color, image), null);
    }

    [GeneratedRegex(@"^[a-z0-9-]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IconPattern();
}
