namespace AgentMailbox.Hub;

/// <summary>
/// Settings of a hub instance.
/// </summary>
/// <param name="DataDirectory">The directory that holds the hub database. The directory is created with mode 0700.</param>
/// <param name="Urls">The URLs Kestrel listens on, for example <c>http://0.0.0.0:8765</c>.</param>
internal sealed record HubOptions(string DataDirectory, string Urls)
{
    /// <summary>
    /// The default listening URL.
    /// </summary>
    public const string DefaultUrls = "http://127.0.0.1:8765";

    /// <summary>
    /// Returns the default data directory, <c>$XDG_DATA_HOME/agent-mailbox/hub</c> or <c>~/.local/share/agent-mailbox/hub</c>.
    /// </summary>
    public static string DefaultDataDirectory()
    {
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string baseDir = string.IsNullOrEmpty(dataHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : dataHome;
        return Path.Combine(baseDir, "agent-mailbox", "hub");
    }

    /// <summary>
    /// Returns the path of the hub database inside <see cref="DataDirectory"/>.
    /// </summary>
    public string DatabasePath => Path.Combine(DataDirectory, "hub.db");
}
