namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Resolves the path of the local socket shared by the daemon and the CLI.
/// </summary>
public static class LocalSocket
{
    /// <summary>
    /// The file name of the socket.
    /// </summary>
    public const string FileName = "mailbox.sock";

    /// <summary>
    /// Returns the default socket path.
    /// </summary>
    /// <remarks>
    /// The path is <c>$XDG_RUNTIME_DIR/agent-mailbox/mailbox.sock</c> if <c>XDG_RUNTIME_DIR</c> is set,
    /// otherwise <c>~/.local/state/agent-mailbox/mailbox.sock</c>.
    /// </remarks>
    public static string DefaultPath()
    {
        string? runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        string baseDir = string.IsNullOrEmpty(runtimeDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state")
            : runtimeDir;
        return Path.Combine(baseDir, "agent-mailbox", FileName);
    }

    /// <summary>
    /// Returns the socket path from <see cref="ProtocolConstants.SocketEnvironmentVariable"/> if set, otherwise <see cref="DefaultPath"/>.
    /// </summary>
    public static string ResolvePath()
    {
        string? overridePath = Environment.GetEnvironmentVariable(ProtocolConstants.SocketEnvironmentVariable);
        return string.IsNullOrEmpty(overridePath) ? DefaultPath() : overridePath;
    }
}
