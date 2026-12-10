using AgentMailbox.Foundation.Text;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Generates and validates message identifiers, which are ULIDs, see <see cref="Ulid"/>.
/// </summary>
public static class MessageId
{
    /// <summary>
    /// The length of a message identifier.
    /// </summary>
    public const int Length = Ulid.Length;

    /// <summary>
    /// Returns a new identifier for the current time.
    /// </summary>
    public static string New() => Ulid.New();

    /// <summary>
    /// Returns a new identifier for <paramref name="time"/>.
    /// </summary>
    public static string New(DateTimeOffset time) => Ulid.New(time);

    /// <summary>
    /// Returns whether <paramref name="value"/> is a well-formed identifier.
    /// </summary>
    public static bool IsValid(ReadOnlySpan<char> value) => Ulid.IsValid(value);
}
