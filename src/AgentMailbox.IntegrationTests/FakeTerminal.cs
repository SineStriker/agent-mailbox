using AgentMailbox.Cli;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Supplies a fixed password and fixed input lines to the review commands.
/// </summary>
/// <param name="Password">The password returned for every prompt, or <see langword="null"/> to simulate input that is not a terminal.</param>
/// <param name="Lines">The lines returned by <see cref="ReadLineAsync"/> in order. Input ends after the last line.</param>
internal sealed record FakeTerminal(string? Password, params string[] Lines) : ITerminal
{
    private int _nextLine;

    /// <summary>
    /// The number of password prompts.
    /// </summary>
    public int Prompts { get; private set; }

    /// <inheritdoc />
    public string? ReadPassword(string prompt)
    {
        Prompts++;
        return Password;
    }

    /// <summary>
    /// The prompts written by <see cref="ReadLineAsync"/>.
    /// </summary>
    public List<string> LinePrompts { get; } = [];

    /// <inheritdoc />
    public Task<string?> ReadLineAsync(string prompt, TimeSpan timeout, CancellationToken cancellationToken)
    {
        LinePrompts.Add(prompt);
        return Task.FromResult(_nextLine < Lines.Length ? Lines[_nextLine++] : null);
    }
}
