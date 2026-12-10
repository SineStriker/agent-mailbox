namespace AgentMailbox.Hub;

/// <summary>
/// Settings of a hub instance.
/// </summary>
/// <param name="DataDirectory">The directory that holds the hub database. The directory is created with mode 0700.</param>
/// <param name="Urls">The URLs Kestrel listens on, for example <c>http://0.0.0.0:8765</c>.</param>
/// <param name="WebRoot">The directory of the console files, or <see langword="null"/> for <see cref="DefaultWebRoot"/>.</param>
/// <param name="FileRequestTimeout">The time to wait for the target of a file request, or <see langword="null"/> for <see cref="DefaultFileRequestTimeout"/>.</param>
internal sealed record HubOptions(string DataDirectory, string Urls, string? WebRoot = null, TimeSpan? FileRequestTimeout = null)
{
    /// <summary>
    /// The default of <see cref="FileRequestTimeout"/>. It is shorter than the timeout of the daemon,
    /// therefore the requesting daemon receives <c>timeout</c> rather than no answer.
    /// </summary>
    public static readonly TimeSpan DefaultFileRequestTimeout = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Returns the default directory of the console files, <c>wwwroot</c> next to the hub executable.
    /// </summary>
    /// <remarks>
    /// The directory is resolved against the executable rather than the working directory, so that an
    /// installed hub serves its own console from any working directory.
    /// </remarks>
    public static string DefaultWebRoot => Path.Combine(AppContext.BaseDirectory, "wwwroot");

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
