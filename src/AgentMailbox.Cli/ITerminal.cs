namespace AgentMailbox.Cli;

/// <summary>
/// Provides the interactive input of the review commands.
/// </summary>
/// <remarks>
/// Tests replace the console implementation, <see cref="ConsoleTerminal"/>.
/// </remarks>
internal interface ITerminal
{
    /// <summary>
    /// Reads a password without echo.
    /// </summary>
    /// <param name="prompt">The prompt.</param>
    /// <returns>The password, or <see langword="null"/> if standard input is not a terminal.</returns>
    string? ReadPassword(string prompt);

    /// <summary>
    /// Reads one line of input after writing <paramref name="prompt"/>.
    /// </summary>
    /// <returns>The line without the line terminator, or <see langword="null"/> if input ended or no line arrived within <paramref name="timeout"/>.</returns>
    Task<string?> ReadLineAsync(string prompt, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>
    /// Opens <paramref name="path"/> in the editor of the user and waits until the editor exits.
    /// </summary>
    /// <returns>Whether the editor exited with status 0.</returns>
    Task<bool> EditAsync(string path, CancellationToken cancellationToken);
}
