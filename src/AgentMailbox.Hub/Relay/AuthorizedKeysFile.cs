namespace AgentMailbox.Hub.Relay;

/// <summary>
/// Locates and reads the <c>authorized_keys</c> file of the user who runs the hub. The hub never writes the file.
/// </summary>
internal static class AuthorizedKeysFile
{
    /// <summary>
    /// The state of a machine whose relay line cannot be checked, because the file cannot be read.
    /// </summary>
    public const string Unknown = "unknown";

    /// <summary>
    /// Returns <c>~/.ssh/authorized_keys</c> of the current user, the default <c>AuthorizedKeysFile</c> of sshd.
    /// </summary>
    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "authorized_keys");

    /// <summary>
    /// Reads the lines of the file. A file that does not exist has no lines.
    /// </summary>
    /// <exception cref="IOException">Thrown if the file exists but cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown if the file exists but cannot be read.</exception>
    public static string[] ReadLines(string path) => File.Exists(path) ? File.ReadAllLines(path) : [];
}
