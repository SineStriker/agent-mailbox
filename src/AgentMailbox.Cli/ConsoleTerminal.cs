using System.Text;

namespace AgentMailbox.Cli;

/// <summary>
/// Reads passwords and lines from the console.
/// </summary>
internal sealed class ConsoleTerminal : ITerminal
{
    /// <inheritdoc />
    /// <remarks>
    /// The password is read only from a terminal, never from redirected input, so that a program
    /// cannot supply it through a pipe, see <c>docs/Review.md</c> section 7.
    /// </remarks>
    public string? ReadPassword(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            return null;
        }

        Console.Error.Write(prompt);
        var password = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Length > 0)
                {
                    password.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return password.ToString();
    }

    /// <inheritdoc />
    /// <remarks>
    /// A read that times out leaves a thread blocked in <see cref="Console.ReadLine"/>. The caller
    /// exits after a timeout, which ends that thread.
    /// </remarks>
    public async Task<string?> ReadLineAsync(string prompt, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Console.Error.Write(prompt);
        try
        {
            return await Task.Run(Console.ReadLine, CancellationToken.None).WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine();
            return null;
        }
    }
}
