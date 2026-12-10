using AgentMailbox.Cli;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Supplies a fixed password and an editor function to the review commands.
/// </summary>
/// <param name="Password">The password returned for every prompt, or <see langword="null"/> to simulate input that is not a terminal.</param>
/// <param name="Editor">Transforms the content of the edit file, or <see langword="null"/> if the test does not edit.</param>
internal sealed record FakeTerminal(string? Password, Func<string, string>? Editor = null) : ITerminal
{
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

    /// <inheritdoc />
    public async Task<bool> EditAsync(string path, CancellationToken cancellationToken)
    {
        if (Editor is null)
        {
            return false;
        }

        await File.WriteAllTextAsync(path, Editor(await File.ReadAllTextAsync(path, cancellationToken)), cancellationToken);
        return true;
    }
}
