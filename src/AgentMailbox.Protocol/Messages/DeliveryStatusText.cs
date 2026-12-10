namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Converts <see cref="DeliveryStatus"/> to and from the lowercase names used in JSON and in databases.
/// </summary>
public static class DeliveryStatusText
{
    /// <summary>
    /// Returns the lowercase name of <paramref name="status"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="status"/> is not a defined value.</exception>
    public static string Format(DeliveryStatus status) => status switch
    {
        DeliveryStatus.Queued => "queued",
        DeliveryStatus.Submitted => "submitted",
        DeliveryStatus.OutboundReview => "outbound_review",
        DeliveryStatus.InboundReview => "inbound_review",
        DeliveryStatus.Routed => "routed",
        DeliveryStatus.Delivered => "delivered",
        DeliveryStatus.Read => "read",
        DeliveryStatus.Failed => "failed",
        DeliveryStatus.Rejected => "rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    /// <summary>
    /// Parses a lowercase name produced by <see cref="Format"/>.
    /// </summary>
    /// <exception cref="FormatException">Thrown if <paramref name="text"/> is not a known name.</exception>
    public static DeliveryStatus Parse(string text) => text switch
    {
        "queued" => DeliveryStatus.Queued,
        "submitted" => DeliveryStatus.Submitted,
        "outbound_review" => DeliveryStatus.OutboundReview,
        "inbound_review" => DeliveryStatus.InboundReview,
        "routed" => DeliveryStatus.Routed,
        "delivered" => DeliveryStatus.Delivered,
        "read" => DeliveryStatus.Read,
        "failed" => DeliveryStatus.Failed,
        "rejected" => DeliveryStatus.Rejected,
        _ => throw new FormatException($"Unknown delivery status '{text}'."),
    };
}
