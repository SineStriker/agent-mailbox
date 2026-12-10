namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Converts <see cref="MessageKind"/> to and from the lowercase names used in JSON, on the command line and in exported files.
/// </summary>
public static class MessageKindText
{
    /// <summary>
    /// Returns the lowercase name of <paramref name="kind"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="kind"/> is not a defined value.</exception>
    public static string Format(MessageKind kind) => kind switch
    {
        MessageKind.Message => "message",
        MessageKind.Task => "task",
        MessageKind.Result => "result",
        MessageKind.Question => "question",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Parses a lowercase name produced by <see cref="Format"/>.
    /// </summary>
    /// <returns>The kind, or <see langword="null"/> if <paramref name="text"/> is not a known name.</returns>
    public static MessageKind? TryParse(string text) => text switch
    {
        "message" => MessageKind.Message,
        "task" => MessageKind.Task,
        "result" => MessageKind.Result,
        "question" => MessageKind.Question,
        _ => null,
    };
}
