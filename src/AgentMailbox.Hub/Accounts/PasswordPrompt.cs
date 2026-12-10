using System.Text;

using AgentMailbox.Foundation.Security;

namespace AgentMailbox.Hub.Accounts;

/// <summary>
/// Reads passwords for the administration commands.
/// </summary>
internal static class PasswordPrompt
{
    /// <summary>
    /// Reads a new password, twice if standard input is a terminal.
    /// </summary>
    /// <returns>The password, or <see langword="null"/> if it is too short, the entries differ or input ended.</returns>
    public static string? ReadNew(TextWriter error)
    {
        string? password = Read("Password: ");
        if (password is null)
        {
            error.WriteLine("No password was entered.");
            return null;
        }

        if (password.Length < PasswordHasher.MinimumLength)
        {
            error.WriteLine($"The password must have at least {PasswordHasher.MinimumLength} characters.");
            return null;
        }

        if (!Console.IsInputRedirected && Read("Repeat password: ") != password)
        {
            error.WriteLine("The passwords differ.");
            return null;
        }

        return password;
    }

    /// <summary>
    /// Reads one line without echo from the terminal, or one line from redirected standard input.
    /// </summary>
    private static string? Read(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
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
}
