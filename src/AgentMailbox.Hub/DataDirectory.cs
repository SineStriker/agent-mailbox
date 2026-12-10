namespace AgentMailbox.Hub;

/// <summary>
/// Creates the data directory of the hub.
/// </summary>
internal static class DataDirectory
{
    /// <summary>
    /// Creates <paramref name="path"/> with mode 0700 if it does not exist.
    /// </summary>
    /// <remarks>
    /// The mode keeps other system users from reading the database, which contains all messages and
    /// the token hashes. If the hub runs on a machine with agents, the hub must run as a separate system
    /// user, see <c>docs/Design.md</c> section 11.1.
    /// </remarks>
    public static void Create(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
