namespace AgentMailbox.IntegrationTests;

/// <summary>
/// The outcome of a <c>mailbox</c> command run in the test process.
/// </summary>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Output">The text written to standard output.</param>
/// <param name="Error">The text written to standard error.</param>
internal sealed record CliResult(int ExitCode, string Output, string Error)
{
    /// <summary>
    /// Returns the first line of <see cref="Output"/>, for example the identifier printed by <c>send</c>.
    /// </summary>
    public string FirstLine => Output.Split('\n', 2)[0].Trim();
}
