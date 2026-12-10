namespace AgentMailbox.Hub.Review;

/// <summary>
/// Specifies the review stage of a review item.
/// </summary>
internal enum ReviewStage
{
    /// <summary>
    /// The review by an owner of the sending machine.
    /// </summary>
    Outbound,

    /// <summary>
    /// The review by an owner of a receiving machine.
    /// </summary>
    Inbound,
}

/// <summary>
/// Converts <see cref="ReviewStage"/> to and from the lowercase names stored in the database.
/// </summary>
internal static class ReviewStageText
{
    /// <summary>
    /// Returns the lowercase name of <paramref name="stage"/>.
    /// </summary>
    public static string Format(ReviewStage stage) => stage == ReviewStage.Outbound ? "outbound" : "inbound";

    /// <summary>
    /// Parses a name produced by <see cref="Format"/>.
    /// </summary>
    /// <exception cref="FormatException">Thrown if <paramref name="text"/> is not a known name.</exception>
    public static ReviewStage Parse(string text) => text switch
    {
        "outbound" => ReviewStage.Outbound,
        "inbound" => ReviewStage.Inbound,
        _ => throw new FormatException($"Unknown review stage '{text}'."),
    };
}
