namespace AgentMailbox.Hub.Relay;

/// <summary>
/// Builds the line of <c>authorized_keys</c> that restricts the SSH key of a machine to <c>mailbox-hub relay</c>, see <c>docs/Design.md</c> section 10.
/// </summary>
internal static class AuthorizedKeyLine
{
    /// <summary>
    /// Returns the absolute path of the running <c>mailbox-hub</c> executable, for the forced command.
    /// </summary>
    public static string HubExecutablePath() =>
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "mailbox-hub.exe" : "mailbox-hub");

    /// <summary>
    /// Returns the SHA256 fingerprint of the public key in the content of a public key file.
    /// </summary>
    /// <exception cref="FormatException">Thrown if the content is not one OpenSSH public key.</exception>
    public static string Fingerprint(string publicKey)
    {
        string[] lines = publicKey.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] fields = lines.Length == 1 ? lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
        return fields.Length >= 2 && SshPublicKey.KeyTypes.Contains(fields[0]) && SshPublicKey.Fingerprint(fields[1]) is { } fingerprint
            ? fingerprint
            : throw new FormatException("The file is not an OpenSSH public key. Pass the .pub file, never the private key.");
    }

    /// <summary>
    /// Returns the line for the public key <paramref name="publicKey"/> of <paramref name="machineId"/>.
    /// </summary>
    /// <param name="publicKey">The content of a public key file: the key type, the Base64 key and an optional comment.</param>
    /// <param name="machineId">The machine that the key authenticates.</param>
    /// <param name="hubPath">The absolute path of the <c>mailbox-hub</c> executable.</param>
    /// <param name="dataDirectory">The absolute data directory of the hub.</param>
    /// <exception cref="FormatException">Thrown if the public key or a path cannot be used.</exception>
    public static string Create(string publicKey, string machineId, string hubPath, string dataDirectory)
    {
        string[] lines = publicKey.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != 1)
        {
            throw new FormatException("The public key file must contain exactly one key.");
        }

        string[] fields = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 2 || !SshPublicKey.KeyTypes.Contains(fields[0]))
        {
            throw new FormatException("The file is not an OpenSSH public key. Pass the .pub file, never the private key.");
        }

        Span<byte> buffer = new byte[fields[1].Length];
        if (!Convert.TryFromBase64String(fields[1], buffer, out _))
        {
            throw new FormatException("The key data of the public key is not valid Base64.");
        }

        string command = $"{Quote(hubPath)} relay --machine {machineId} --data {Quote(dataDirectory)}";

        // restrict disables port, agent and X11 forwarding, PTY allocation and ~/.ssh/rc. command
        // replaces any command that the client requests, also for shell and subsystem requests.
        return $"restrict,command=\"{command}\" {fields[0]} {fields[1]} mailbox-{machineId}";
    }

    /// <summary>
    /// Quotes a path for the shell that sshd uses to run the forced command.
    /// </summary>
    private static string Quote(string path)
    {
        if (path.Contains('\'', StringComparison.Ordinal) || path.Contains('"', StringComparison.Ordinal)
            || path.Contains('\\', StringComparison.Ordinal) || path.Any(char.IsControl))
        {
            throw new FormatException($"The path '{path}' contains a quote, a backslash or a control character, which the forced command cannot contain.");
        }

        return "'" + path + "'";
    }
}
