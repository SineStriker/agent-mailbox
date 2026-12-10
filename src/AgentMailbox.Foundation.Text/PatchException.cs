namespace AgentMailbox.Foundation.Text;

/// <summary>
/// The exception that <see cref="UnifiedPatch.Apply"/> throws if a patch is malformed or does not apply exactly.
/// </summary>
public sealed class PatchException : Exception
{
    /// <summary>
    /// Initializes a new instance with a message that describes the failure.
    /// </summary>
    public PatchException(string message)
        : base(message)
    {
    }
}
