using System.Diagnostics;
using System.Text;

namespace AgentMailbox.Cli;

/// <summary>
/// Reads passwords from the console and starts the editor named by <c>$VISUAL</c> or <c>$EDITOR</c>.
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

    /// <inheritdoc />
    /// <remarks>
    /// The editor command is run by <c>/bin/sh</c> so that it may contain arguments, as Git does.
    /// The file path is passed as a positional parameter and is not interpreted by the shell.
    /// </remarks>
    public async Task<bool> EditAsync(string path, CancellationToken cancellationToken)
    {
        string editor = Environment.GetEnvironmentVariable("VISUAL") is { Length: > 0 } visual ? visual
            : Environment.GetEnvironmentVariable("EDITOR") is { Length: > 0 } configured ? configured
            : "vi";
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add($"{editor} \"$1\"");
        start.ArgumentList.Add("sh");
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start) ?? throw new IOException($"Cannot start the editor '{editor}'.");
        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode == 0;
    }
}
